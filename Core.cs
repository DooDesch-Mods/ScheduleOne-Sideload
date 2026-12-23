using System.Reflection;
using MelonLoader;
using MelonLoader.Utils;

[assembly: MelonInfo(typeof(Sideload.Core), "Sideload", DooDesch.ModVersion.Current, "DooDesch", "https://github.com/DooDesch-Mods/ScheduleOne-Sideload")]
[assembly: MelonGame("TVGS", "Schedule I")]
// AngleSharp, Jint and Acornima are referenced by this assembly and shipped INSIDE it as embedded resources
// (Sideload.csproj, EmbedRuntimeDependencies), so nothing of them lies on disk for MelonLoader to find.
// Its DependencyGraph walks the reference list before any melon runs, well before the resolver below is
// registered, and reported all three as missing on every clean install - a warning naming three files a
// player has no way to obtain. Declaring them optional is what that warning itself asks for; it changes
// nothing else, the graph uses the list for the missing-dependency report only.
[assembly: MelonOptionalDependencies("AngleSharp", "Jint", "Acornima")]

namespace Sideload
{
    /// <summary>
    /// Mod entry point. Sideload is a framework: it renders web bundles that other mods register, and on its own it
    /// only ships the engine plus - in Debug builds - a self-test app so the render path can be exercised without a
    /// second mod installed.
    /// </summary>
    public class Core : MelonMod
    {
        internal static MelonLogger.Instance Log;

        /// <summary>
        /// Puts the resolve hook on as soon as MelonLoader creates this melon. It creates every melon before it calls
        /// the first OnInitializeMelon, so the hook is in place before any other mod's init code runs. Waiting for our
        /// own OnInitializeMelon was too late: a mod that initialises earlier and walks every loaded assembly's types
        /// (HarmonyLib's AccessTools.AllTypes) made the runtime bind Sideload's references to AngleSharp and Jint, which
        /// are not on disk, and Harmony logged a ReflectionTypeLoadException for Sideload.
        /// </summary>
        static Core() => InstallResolveHook();

        private static int _hookInstalled;

        /// <summary>Registers ResolveRuntimeDependency once per process, from whichever of the static constructor,
        /// the module initializer or OnInitializeMelon gets here first.</summary>
        internal static void InstallResolveHook()
        {
            if (Interlocked.Exchange(ref _hookInstalled, 1) != 0) return;

            // LoggerInstance does not exist before OnInitializeMelon; a bind answered before then still has to be
            // logged, so an own instance under the same name stands in until OnInitializeMelon replaces it.
            Log ??= new MelonLogger.Instance("Sideload");
            AppDomain.CurrentDomain.AssemblyResolve += ResolveRuntimeDependency;
            Log.Msg("runtime dependency resolver registered.");
        }

        public override void OnInitializeMelon()
        {
            Log = LoggerInstance;

            // The network allowlist is deliberately free of the loader so it can be tested headlessly; this is where
            // it is given somewhere to write a blocked request to.
            Net.HostAllowlist.Log = line => Log.Warning(line);

            // Same arrangement for the script engine, which is free of the loader for the same reason.
            Model.Platform.LogMsg = line => Log.Msg(line);
            Model.Platform.LogWarning = line => Log.Warning(line);
            Model.Platform.LogError = line => Log.Error(line);
            Model.Platform.UserDataDirectory = () => MelonLoader.Utils.MelonEnvironment.UserDataDirectory;
            Model.Platform.IsPortrait = id => Registry.Find(id)?.Portrait == true;
            Model.Platform.SetOrientation = Registry.SetOrientation;

            // MelonLoader's own UserLibs probing does not satisfy these bindings (it reports a FileLoadException even
            // with the correct Windows build present), so load them into the default context ourselves before
            // anything can ask for them. AngleSharp registers the code-page encoding provider in a static
            // constructor, and a failure there takes the whole HTML parser down with it.
            // System.Text.Encoding.CodePages is deliberately absent from this list: it is part of
            // Microsoft.NETCore.App 6.0, which is the framework MelonLoader's runtimeconfig asks for, so it never
            // ships next to the mod. AngleSharp asks for a newer version of it than the framework has; the resolve
            // hook below answers that bind with the framework copy (ResolveFrameworkCodePages).
            // The hook goes on FIRST, and it is not optional. Eager loading alone gets each assembly into the
            // process but does not make it findable BY NAME from another one: Jint resolves Acornima in its own
            // constructor, and an assembly that came from a byte array is not in the set that bind probes. Measured
            // outside the game: without this, every Jint.Engine() throws FileNotFoundException for its parser - which is
            // every app's JavaScript, on every machine.
            // Normally already registered by the static constructor; this call is the fallback and does nothing twice.
            InstallResolveHook();

            HandleStaleLibraries(FindStaleLibraries());

            PreloadRuntimeDependency("AngleSharp.dll");
            PreloadRuntimeDependency("Acornima.dll");
            PreloadRuntimeDependency("Jint.dll");

            // The parser warm-up used to run right here, inside MelonLoader's mod initialisation. It now waits for
            // the first scene (OnSceneWasLoaded): a crash report showed the runtime dying natively while it
            // JIT-compiled AngleSharp at this point, with dozens of other mods still initialising and patching
            // around it. Nothing needs the parsers before a scene exists, and the first page still finds them warm.

            // Patching at init is safe here because the only patch targets a UI method (HomeScreen.Start). The
            // crash-on-early-patch problem other mods hit comes from touching gameplay/FishNet types before the
            // scene exists, which this does not do.
            try
            {
                HarmonyInstance.PatchAll();
                Log.Msg("patches applied.");
            }
            catch (Exception e)
            {
                Log.Error("PatchAll failed - no app will reach the phone: " + e);
            }

            // Separate from PatchAll on purpose. These targets are TextMeshPro's, not the game's, and their protected
            // overload set has moved between Unity versions - a missing one must cost a page its arrow keys, not cost
            // every app the HomeScreen patch that puts it on the phone in the first place.
            Input.TmpCaretGuard.Apply(HarmonyInstance);

            Config.Preferences.Initialize();

            // Apps that are nothing but files: a folder with a sideload.json and a bundle, no mod of their own.
            Bundle.ManifestApps.LoadAll(typeof(Core).Assembly);

            // Game data by name for every page, when S1API is installed. Nothing is loaded when it is not.
            Integrations.S1ApiLoader.TryInstall();

            // Opt-in and off by default: with the preference unset nothing is constructed and no port is opened, in
            // any build configuration.
            if (Config.Preferences.DevTools) Devtools.Cdp.CdpServer.Start(Config.Preferences.DevToolsPort);

            // The Calls app, in every build: calls other mods place through the API are answered there.
            Calls.CallsApp.Register();

#if DEBUG
            Devtools.SelfTestApp.Register();
#endif
        }

        /// <summary>
        /// Run the parsers once on nothing, so the first real page does not pay for them.
        ///
        /// Loading an assembly is not the same as being ready to use it. Measured on the live build, the first
        /// page of a session spent 168 ms inside AngleSharp and 255 ms inside Jint; the second spent 3 ms and
        /// 96 ms for comparable work. The difference is static initialisation and the JIT compiling both engines'
        /// hot paths - a cost that belongs to the first caller by accident.
        ///
        /// Here that caller is the loading screen, where nobody is waiting on a frame, instead of the player who
        /// just opened an app. The documents are the smallest that still walk the whole path: an element with a
        /// stylesheet and a script that touches the DOM.
        /// </summary>
        /// <summary>Set by the first scene load, so the warm-up runs once per session.</summary>
        private static bool _warmedUp;

        private static void WarmUp()
        {
            try
            {
                System.Diagnostics.Stopwatch watch = System.Diagnostics.Stopwatch.StartNew();

                AngleSharp.Html.Dom.IHtmlDocument document =
                    new AngleSharp.Html.Parser.HtmlParser().ParseDocument(
                        "<style>b{color:#fff;padding:1px}</style><div id=w><b>x</b></div>");

                Css.CssParser.Parse("b{color:#fff;padding:1px}");

                var engine = new Jint.Engine();   // defaults are fine: this script cannot loop and is thrown away
                engine.Execute("var a=[1,2,3].map(function(v){return v*2;}).join(',');");

                Log.Msg($"warmed the parsers in {watch.ElapsedMilliseconds} ms"
                        + $" (document has {document.All.Length} node(s), script returned {engine.Evaluate("a")}).");
            }
            catch (Exception e)
            {
                // A warm-up that fails costs nothing but the warmth: the real page builds its own parser anyway.
                Log.Warning("warming the parsers failed, the first page will pay for it: " + e.Message);
            }
        }

        private static string _lastCallError;

        /// <summary>Drives every mounted page: script timers, and the single rebuild that a frame's worth of DOM
        /// changes adds up to.</summary>
        public override void OnUpdate()
        {
            // Before the views, so a page that switches to Japanese or Chinese is laid out with the characters in place.
            if (_warmedUp) Paint.CjkGlyphs.Tick();

            // Every phase below is named for the profiler. Without Snitch compiled in these are empty structs the JIT
            // removes; with it, the overlay names the phase that costs the frame instead of charging all of it to
            // OnUpdate and leaving the reader to guess.
            using (Profiling.Phase.Of("sideload.views")) Host.WebView.TickAll(UnityEngine.Time.deltaTime);

            // The rotate keys, and the "Rotate Phone" line in the game's key strip that explains them.
            using (Profiling.Phase.Of("sideload.turninput")) Phone.TurnInput.Tick();

            // The home button on the phone's frame, which vanilla apps poll themselves and ours have to as well.
            using (Profiling.Phase.Of("sideload.homebutton")) Phone.HomeButton.Tick();

            // Keys that reach an app with the phone still in the player's pocket. Returns on the first line when no
            // app claimed one, which is every frame unless something asked.
            using (Profiling.Phase.Of("sideload.globalkeys")) Input.GlobalKeys.Tick();

            // Escape and right-click while one of our fields holds the keyboard - the game refuses to raise the exit
            // action at all in that state, and an app that keeps the caret would otherwise have no way out.
            using (Profiling.Phase.Of("sideload.typingexit")) Phone.TypingExit.Tick();

            // Ringing, the incoming-call card, the call screen and the side panel at the wheel. Returns early when no
            // call is waiting, apart from noticing a save change.
            using (Profiling.Phase.Of("sideload.calls"))
            {
                try { Calls.CallCenter.Tick(); }
                catch (Exception e)
                {
                    // Once per distinct failure: this runs every frame, and the same exception each frame would bury
                    // the log.
                    if (e.Message != _lastCallError) Log.Error("calls: the call tick failed: " + e);
                    _lastCallError = e.Message;
                }
            }

            // The first-open fade. Does nothing on a frame with no fade running.
            using (Profiling.Phase.Of("sideload.appfade")) Phone.AppFade.Tick(UnityEngine.Time.unscaledDeltaTime);

            // Where the devtools protocol crosses onto the main thread. Returns immediately when the server is off.
            using (Profiling.Phase.Of("sideload.cdp")) Devtools.Cdp.CdpServer.Pump();
#if DEBUG
            Devtools.AutoOpen.Tick();
#if !SNITCH
            Devtools.DevOverlay.Tick();
#endif
#endif
        }

        /// <summary>Quitting the game must not leave a stray DevTools window behind - it belongs to the session.</summary>
        /// <summary>A new scene takes the key strip with it, so the turn hint has to be told that what it put up
        /// is gone.</summary>
        public override void OnSceneWasLoaded(int buildIndex, string sceneName)
        {
            if (!_warmedUp)
            {
                _warmedUp = true;
                Log.Msg($"warming the parsers now that scene '{sceneName}' is loaded.");
                WarmUp();
            }

            Phone.TurnPrompt.SceneChanged();
            Calls.CallPrompt.SceneChanged();
        }

        public override void OnDeinitializeMelon()
        {
            Devtools.Cdp.CdpServer.Stop();
            Devtools.Cdp.ChromeLauncher.Close();
        }

        /// <summary>
        /// Makes one runtime dependency available before anything asks for it.
        ///
        /// These ship inside Sideload.dll as embedded resources, so a normal install has no loose DLLs to lose, to
        /// wonder about, or to leave behind when the mod is removed. Disk is still checked FIRST, and on purpose: an
        /// install that already has these in UserLibs (every version before this one put them there) must keep loading
        /// exactly the file it loaded yesterday, and someone debugging a newer AngleSharp by dropping it next to the
        /// mod must still win over the copy baked in here.
        ///
        /// The two disk locations are both real: UserLibs is the intended home and where the Thunderstore package put
        /// them, but the Nexus/Vortex installer refuses to place a folder there (it redirects a UserLibs entry into
        /// MelonLoader/), so that package shipped them beside Sideload.dll in Mods/ instead.
        ///
        /// Loading it ourselves at all - rather than letting the runtime bind on first use - is unchanged and still
        /// necessary: MelonLoader's own UserLibs probing does not satisfy these bindings and reports a
        /// FileLoadException even with the correct build present.
        /// </summary>
        /// <summary>The three assemblies this mod carries, by simple name. Everything else that fails to bind in this
        /// process is somebody else's business - the resolve hook must stay silent for it.</summary>
        private static readonly string[] RuntimeDependencies = { "AngleSharp", "Acornima", "Jint" };

        /// <summary>What the preload actually got hold of, so a later bind is answered with the SAME assembly rather
        /// than a second copy of it (two copies of Acornima means Jint's types stop matching its own).</summary>
        private static readonly Dictionary<string, Assembly> _resolved =
            new Dictionary<string, Assembly>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Answers a failed bind for one of our three dependencies. Fires for every unresolved assembly in the
        /// process, so it returns null immediately for anything not ours.
        /// </summary>
        private static Assembly ResolveRuntimeDependency(object sender, ResolveEventArgs args)
        {
            string simple;
            try { simple = new AssemblyName(args.Name).Name; }
            catch (Exception e)
            {
                Log?.Warning($"assembly resolve: unreadable name '{args.Name}', not answered: {e.Message}");
                return null;
            }

            // Binds can arrive from any thread once the hook is on before init (another mod's type scan), and the
            // preload below reads the same table.
            lock (_resolved) return ResolveLocked(simple, args);
        }

        private static Assembly ResolveLocked(string simple, ResolveEventArgs args)
        {
            if (_resolved.TryGetValue(simple, out Assembly already)) return already;

            // AngleSharp's netstandard2.0 build is compiled against System.Text.Encoding.CodePages 8.0.0.0, and the
            // runtime MelonLoader hosts carries 6.0.0.0 in Microsoft.NETCore.App; the 8.0 assembly does not load
            // there (Sideload.csproj). The 6.0 copy has every member AngleSharp calls, so the failed bind is answered
            // with it. Only for AngleSharp's own request: anybody else asking for this name is not ours to answer.
            if (string.Equals(simple, CodePages, StringComparison.OrdinalIgnoreCase)
                && args.RequestingAssembly?.GetName().Name == "AngleSharp")
                return ResolveFrameworkCodePages(args.Name);

            if (Array.IndexOf(RuntimeDependencies, simple) < 0) return null;

            // Same source choice as the preload, so a bind that arrives before it (another mod scanning types before
            // Sideload's init) gets the copy the preload would have picked, and the preload then reuses it.
            Assembly loaded = LoadRuntimeDependency(simple + ".dll", out string source);
            if (loaded == null)
            {
                Log.Error($"could not resolve {simple} for {args.RequestingAssembly?.GetName().Name ?? "the runtime"}: neither on disk nor embedded.");
                return null;
            }
            _resolved[simple] = loaded;
            Log.Msg($"resolved {simple} {loaded.GetName().Version} {source} (requested by {args.RequestingAssembly?.GetName().Name ?? "the runtime"})");
            return loaded;
        }

        /// <summary>Loads one dependency from disk when a fitting copy is there (UserLibs, then beside Sideload.dll),
        /// otherwise from the embedded image. Callers hold the lock on _resolved.</summary>
        private static Assembly LoadRuntimeDependency(string fileName, out string source)
        {
            string path = Path.Combine(MelonEnvironment.UserLibsDirectory, fileName);
            if (!File.Exists(path))
            {
                string beside = Path.Combine(
                    Path.GetDirectoryName(typeof(Core).Assembly.Location) ?? MelonEnvironment.ModsDirectory,
                    fileName);
                path = File.Exists(beside) ? beside : null;
            }

            if (path != null && !DiskCopyFits(path, fileName)) path = null;

            source = path != null ? "from disk (" + path + ")" : "(embedded)";
            return path != null ? Assembly.LoadFrom(path) : LoadEmbeddedAssembly(fileName);
        }

        private const string CodePages = "System.Text.Encoding.CodePages";

        /// <summary>The framework's own CodePages assembly, for AngleSharp's bind to a newer version of it.</summary>
        private static Assembly ResolveFrameworkCodePages(string requested)
        {
            try
            {
                // No version in the name: the default context answers it from Microsoft.NETCore.App.
                Assembly framework = Assembly.Load(new AssemblyName(CodePages));
                _resolved[CodePages] = framework;
                Log.Msg($"resolved {requested} for AngleSharp with the framework copy {framework.GetName().Version}.");
                return framework;
            }
            catch (Exception e)
            {
                Log.Error($"could not resolve {requested} for AngleSharp, text encodings will fail: {e.Message}");
                return null;
            }
        }

        private static void PreloadRuntimeDependency(string fileName)
        {
            try
            {
                lock (_resolved)
                {
                    string simple = Path.GetFileNameWithoutExtension(fileName);
                    if (_resolved.TryGetValue(simple, out Assembly early))
                    {
                        // Something bound it before this init ran; loading it again would make a second copy whose
                        // types do not match the first.
                        Log.Msg($"{simple} {early.GetName().Version} was already resolved before init, keeping that copy.");
                        return;
                    }

                    Assembly loaded = LoadRuntimeDependency(fileName, out string source);
                    if (loaded == null)
                    {
                        Log.Error($"runtime dependency {fileName} is neither on disk nor embedded - no app will render.");
                        return;
                    }

                    AssemblyName name = loaded.GetName();
                    _resolved[name.Name] = loaded;   // the hook hands out this one, never a second copy
                    Log.Msg($"preloaded {name.Name} {name.Version} {source}");
                }
            }
            catch (Exception e)
            {
                Log.Warning($"preloading {fileName} failed: {e.Message}");
            }
        }

        /// <summary>
        /// Whether a copy on disk can stand in for the embedded one: same major version as the one this assembly was
        /// compiled against, and not older. Sideload 1.10 and older put Jint 3 and AngleSharp 1.1 into UserLibs, and
        /// those files are still there on many installs; loading them would hand a Jint 4 caller a Jint 3 engine.
        /// </summary>
        private static bool DiskCopyFits(string path, string fileName)
        {
            string simple = Path.GetFileNameWithoutExtension(fileName);
            AssemblyName wanted = Array.Find(typeof(Core).Assembly.GetReferencedAssemblies(),
                                             r => string.Equals(r.Name, simple, StringComparison.OrdinalIgnoreCase));
            if (wanted?.Version == null)
            {
                Log.Warning($"{simple} is not among Sideload's references; the copy at {path} is used unchecked.");
                return true;
            }

            Version found;
            try { found = AssemblyName.GetAssemblyName(path).Version; }
            catch (Exception e)
            {
                Log.Warning($"ignoring {path}: its version cannot be read ({e.Message}). Using the embedded {simple} {wanted.Version}.");
                return false;
            }

            if (found != null && found.Major == wanted.Version.Major && found >= wanted.Version) return true;

            Log.Warning($"ignoring {simple} {found} at {path}: Sideload needs {wanted.Version.Major}.x, at least {wanted.Version}. " +
                        $"Using the embedded copy. The file is left over from an older Sideload and can be deleted.");
            return false;
        }

        /// <summary>
        /// Load one of the embedded dependency images. Read into a byte array rather than handed to the loader as the
        /// manifest stream: the stream is backed by this assembly's image and the loader would keep it open for the
        /// process lifetime.
        /// </summary>
        private static Assembly LoadEmbeddedAssembly(string fileName)
        {
            string resource = "Sideload.Libs." + fileName;
            using Stream stream = typeof(Core).Assembly.GetManifestResourceStream(resource);
            if (stream == null)
            {
                Log.Warning($"embedded dependency '{resource}' is missing from this build.");
                return null;
            }

            byte[] image = new byte[stream.Length];
            int read = 0;
            while (read < image.Length)
            {
                int n = stream.Read(image, read, image.Length - read);
                if (n <= 0) break;
                read += n;
            }
            if (read != image.Length)
            {
                Log.Warning($"embedded dependency '{resource}' is truncated ({read} of {image.Length} bytes).");
                return null;
            }

            return Assembly.Load(image);
        }

        /// <summary>
        /// Finds copies of our libraries that something loaded into the process before Sideload ran, at a version
        /// other than ours. MelonLoader loads every DLL in UserLibs before any mod, and Sideload 1.10 and older put
        /// Jint 3, Esprima and AngleSharp 1.1 there. The runtime then binds Sideload's own references to those copies
        /// before a line of Sideload runs, so nothing in this process can repair it: every page with a script fails
        /// with a TypeLoadException. Only a start without those files helps.
        /// </summary>
        private static List<(string Name, Version Version, string Path)> FindStaleLibraries()
        {
            var stale = new List<(string, Version, string)>();
            AssemblyName[] references = typeof(Core).Assembly.GetReferencedAssemblies();
            foreach (Assembly loaded in AppDomain.CurrentDomain.GetAssemblies())
            {
                AssemblyName name = loaded.GetName();
                bool ours = Array.IndexOf(RuntimeDependencies, name.Name) >= 0;
                if (!ours && name.Name != "Esprima") continue;

                AssemblyName wanted = Array.Find(references, r => r.Name == name.Name);
                if (wanted != null && name.Version == wanted.Version) continue;

                string path;
                try { path = loaded.Location; }
                catch (Exception e) { path = ""; Log.Warning($"location of {name.Name} {name.Version} unreadable: {e.Message}"); }
                stale.Add((name.Name, name.Version, path));
            }
            return stale;
        }

        /// <summary>
        /// Moves the stale copies that sit in UserLibs out of the way, into UserLibs/_sideload-old, so the next start
        /// loads the embedded libraries. Nothing is deleted. Copies anywhere else belong to someone else and are only
        /// named in the log.
        /// </summary>
        private static void HandleStaleLibraries(List<(string Name, Version Version, string Path)> stale)
        {
            if (stale.Count == 0) return;

            string userLibs = Path.GetFullPath(MelonEnvironment.UserLibsDirectory);
            string target = Path.Combine(userLibs, "_sideload-old");
            var moved = new List<string>();
            var foreign = new List<string>();
            foreach (var (name, version, path) in stale)
            {
                bool inUserLibs = !string.IsNullOrEmpty(path)
                                  && string.Equals(Path.GetDirectoryName(Path.GetFullPath(path)), userLibs, StringComparison.OrdinalIgnoreCase);
                if (!inUserLibs)
                {
                    foreign.Add($"{name} {version} ({(string.IsNullOrEmpty(path) ? "loaded from memory" : path)})");
                    continue;
                }

                try
                {
                    Directory.CreateDirectory(target);
                    string destination = Path.Combine(target, Path.GetFileName(path));
                    if (File.Exists(destination)) File.Delete(destination);
                    File.Move(path, destination);
                    moved.Add($"{name} {version}");
                    Log.Msg($"moved the leftover {path} to {destination}.");
                }
                catch (Exception e)
                {
                    foreign.Add($"{name} {version} ({path}, could not be moved: {e.Message})");
                }
            }

            if (moved.Count > 0)
                Log.Error($"old copies of {string.Join(", ", moved)} from Sideload 1.10 or earlier were loaded from UserLibs " +
                          $"before Sideload, so app scripts cannot run in this session. They are now in {target}. " +
                          "Restart the game once and apps work again.");
            if (foreign.Count > 0)
                Log.Error($"other versions of Sideload's libraries were loaded before Sideload: {string.Join("; ", foreign)}. " +
                          "App scripts cannot run while they are present. Remove them, or the mod that ships them, and restart.");
        }
    }

    /// <summary>Runs before any code of this assembly, whichever runs first: the Core constructor, or another mod
    /// calling Sideload's API. Either way the resolve hook is on before Sideload's own types need AngleSharp or Jint.</summary>
    internal static class EarlyResolve
    {
#pragma warning disable CA2255 // a module initializer in a library is exactly what is wanted here
        [System.Runtime.CompilerServices.ModuleInitializer]
#pragma warning restore CA2255
        internal static void Run() => Core.InstallResolveHook();
    }
}
