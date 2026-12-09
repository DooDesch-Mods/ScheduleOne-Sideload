using Jint;
using Jint.Native;
using Jint.Native.Object;
using Jint.Native.Promise;

namespace Sideload.Script
{
    /// <summary>
    /// Promises the host creates and settles later, from C#, on a frame of its own choosing, plus the report of
    /// rejections nobody handled.
    ///
    /// Two things in Jint make this less obvious than it looks, both measured against this build:
    ///
    /// 1. <c>Engine.Advanced.RegisterPromise()</c> - the API that appears to be for exactly this - is tied to
    ///    <c>ExecuteWithEventLoop</c>. The promise is therefore built in JavaScript, where it is an ordinary
    ///    <c>new Promise</c> with nothing special about it, and the resolve/reject functions are kept on the C# side.
    /// 2. The engine's time budget is reset only by an entry point (<c>Execute</c>, <c>Evaluate</c>, <c>Invoke</c>),
    ///    at entry AND at exit. <c>ProcessTasks()</c> is not one, so a continuation drained more than 250 ms after the
    ///    last script call dies with a TimeoutException before it runs a single statement. Settling goes through
    ///    <c>Engine.Invoke</c>, and <see cref="Pump"/> resets the budget itself - which is what "250 ms per handler"
    ///    was always meant to say.
    ///
    /// <c>await</c> on a promise the host settles on a later frame suspends the async function and resumes it from
    /// <see cref="Pump"/>, as in a browser. Jint 3 blocked the main thread on it instead, which froze the game.
    /// </summary>
    internal sealed class Promises
    {
        /// <summary>One deferred: a plain promise plus the functions that settle it.</summary>
        private const string Factory = @"(function () {
  var settle, fail;
  var promise = new Promise(function (ok, no) { settle = ok; fail = no; });
  return {
    promise: promise,
    resolve: settle,
    reject: function (message) { fail(new Error(message)); }
  };
})";

        private readonly Engine _engine;
        private readonly JsValue _factory;
        private readonly Action<string> _onUnhandledRejection;

        /// <summary>Promises rejected with no handler attached yet, with their reason. A handler attached later in the
        /// same frame takes the promise back out; what is left after <see cref="Pump"/> drained the jobs is reported.
        /// Keyed by the promise object, so one rejection is one entry however often the engine signals it.</summary>
        private readonly Dictionary<JsValue, JsValue> _unhandled = new Dictionary<JsValue, JsValue>();

        internal Promises(Engine engine, Action<string> onUnhandledRejection)
        {
            _engine = engine;
            _onUnhandledRejection = onUnhandledRejection;
            _factory = engine.Evaluate(Factory);

            // The engine's HostPromiseRejectionTracker: "reject" for a rejection with no handler, "handle" when a
            // handler is attached to such a promise afterwards. It sees every consumer - then, catch, finally and
            // await alike - so a chain reports once, at its end, and `try { await p } catch {}` stays quiet.
            engine.Advanced.PromiseRejectionTracker += OnRejectionTracked;
        }

        private void OnRejectionTracked(object sender, PromiseRejectionTrackerEventArgs e)
        {
            if (e.Operation == PromiseRejectionOperation.Reject) _unhandled[e.Promise] = e.Value;
            else _unhandled.Remove(e.Promise);
        }

        /// <summary>A fresh pending promise plus the two handles that settle it. The page may hold it for as many
        /// frames as it likes.</summary>
        internal Deferred Create()
        {
            ObjectInstance parts = _engine.Invoke(_factory).AsObject();
            return new Deferred(_engine, parts.Get("promise"), parts.Get("resolve"), parts.Get("reject"));
        }

        /// <summary>
        /// One frame of promise work: give the engine a fresh time budget, run every continuation that became
        /// runnable since the last frame, then report the rejections that are still unhandled. Called from
        /// <see cref="ScriptHost.Tick"/> and nowhere else.
        /// </summary>
        internal void Pump()
        {
            _engine.Constraints.Reset();
            _engine.Advanced.ProcessTasks();
            ReportUnhandled();
        }

        private void ReportUnhandled()
        {
            if (_unhandled.Count == 0) return;

            var reasons = new List<JsValue>(_unhandled.Values);
            _unhandled.Clear();
            foreach (JsValue reason in reasons)
                _onUnhandledRejection?.Invoke(Describe(reason));
        }

        /// <summary>The message of an Error, the text of anything else - what `String(e.message || e)` gives.</summary>
        private static string Describe(JsValue reason)
        {
            try
            {
                if (reason is ObjectInstance obj)
                {
                    JsValue message = obj.Get("message");
                    if (!message.IsUndefined() && !message.IsNull() && message.ToString().Length > 0)
                        return message.ToString();
                }
                return reason?.ToString() ?? "undefined";
            }
            catch (Exception e)
            {
                return $"(rejection reason could not be read: {e.Message})";
            }
        }
    }

    /// <summary>A promise handed to the page, with the host's end of it kept here.</summary>
    internal sealed class Deferred
    {
        private readonly Engine _engine;
        private readonly JsValue _resolve;
        private readonly JsValue _reject;

        internal Deferred(Engine engine, JsValue promise, JsValue resolve, JsValue reject)
        {
            _engine = engine;
            Promise = promise;
            _resolve = resolve;
            _reject = reject;
        }

        /// <summary>The value to hand back to the script.</summary>
        internal JsValue Promise { get; }

        /// <summary>Settle it. Must run on the main thread; the continuations it queues run in the same frame's
        /// <see cref="Promises.Pump"/>.</summary>
        internal void Resolve(JsValue value) => _engine.Invoke(_resolve, value ?? JsValue.Undefined);

        /// <summary>Reject with an <c>Error</c> carrying this message, so `catch (e) { e.message }` reads as it does
        /// in a browser.</summary>
        internal void Reject(string message) => _engine.Invoke(_reject, message ?? "");
    }
}
