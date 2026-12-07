using Il2CppTMPro;
using Sideload.Css;
using Sideload.Layout;
using UnityEngine;
using UnityEngine.UI;

namespace Sideload.Paint
{
    /// <summary>
    /// Walks a laid-out tree and produces the uGUI objects for it: one RectTransform per node, a box mesh where the
    /// style paints something, and a TextMeshPro component for every text leaf.
    /// </summary>
    internal static class Painter
    {
        /// <summary>One painted node, kept so a later restyle can repaint it without rebuilding the page.</summary>
        internal readonly struct PaintedBox
        {
            internal readonly LayoutNode Node;
            internal readonly RectTransform Rect;

            /// <summary>The text this box painted for ITSELF, if any. Held rather than searched for: a box's subtree
            /// contains its children's text too, and recolouring the first one found repaints a child that has a
            /// colour of its own - which is how hovering a chat row turned its white avatar letter dark.</summary>
            internal readonly Il2CppTMPro.TextMeshProUGUI Text;

            /// <summary>
            /// The clip this box was FIRST painted under, so a later repaint can put it back.
            ///
            /// This is not bookkeeping for its own sake. Clipping lives on the CanvasRenderer and is set from the
            /// static <see cref="BoxRenderer.ActiveClip"/>, which is only meaningful while the paint walk is inside
            /// a scroll area. A repaint happens long afterwards - a hover, a transition frame - with that static
            /// back at null, so the box was redrawn UNCLIPPED and reappeared at whatever position its rect holds.
            ///
            /// What that looked like: hovering a list row that had scrolled up out of its viewport repainted the
            /// row's background across the sticky bar above the list, hiding it completely - and with no text,
            /// because a TMP component carries its own clip from build time and was never touched.
            ///
            /// Read through the `overflow: hidden` box it was painted under, when there is one: that box's rectangle
            /// is measured again when an ancestor moves (see <see cref="Rescope"/>), and a box repainted afterwards
            /// has to take the new one.
            /// </summary>
            internal Rect? Clip => Scope != null ? Scope.Clip : _clip;

            private readonly Rect? _clip;

            /// <summary>The innermost `overflow: hidden` box this one was painted under, or null.</summary>
            internal readonly ClipScope Scope;

            /// <summary>The scroll area this box was painted in, or null. Its <see cref="Clip"/> is then the part
            /// that moves with the list - see <see cref="ClipMemory"/>.</summary>
            internal readonly ScrollFrame Frame;

            /// <summary>Every `overflow: hidden` box of the render this box belongs to, in paint order.</summary>
            internal readonly List<ClipScope> Scopes;

            internal PaintedBox(LayoutNode node, RectTransform rect, Il2CppTMPro.TextMeshProUGUI text = null)
            {
                Node = node;
                Rect = rect;
                Text = text;
                _clip = BoxRenderer.ActiveClip;
                Scope = _scope;
                Scopes = _scopes;
                Frame = ClipMemory.Frame;
            }
        }

        /// <summary>
        /// One `overflow: hidden` box that is not a scroll area, kept so its clip can be measured again.
        ///
        /// The clip is a rectangle in canvas space, taken where the box sat when the page was painted. A `transform`
        /// written afterwards moves the pixels without a rebuild and leaves the rectangle behind - so everything
        /// inside a clipping box under a panned map was cut away, because its clip now covered somewhere else.
        /// </summary>
        internal sealed class ClipScope
        {
            internal RectTransform Rect;
            internal LayoutNode Node;
            internal float AbsX;
            internal float AbsY;

            /// <summary>The clip the box itself sits under.</summary>
            internal Rect? Outer;

            /// <summary>The enclosing `overflow: hidden` box that <see cref="Outer"/> came from, or null when it
            /// came from a scroll area or the viewport.</summary>
            internal ClipScope Parent;

            /// <summary>What its contents are clipped to now.</summary>
            internal Rect? Clip;

            internal RectTransform ViewRoot;
            internal Vector2 ViewSize;

            /// <summary>The scroll area the box sits in, or null. <see cref="Clip"/> and <see cref="Outer"/> are then
            /// measured without the scroll area's own rectangle, which <see cref="ClipMemory"/> adds.</summary>
            internal ScrollFrame Frame;
        }

        /// <summary>The scopes of the render in progress, and the innermost one the walk is inside.</summary>
        private static List<ClipScope> _scopes;
        private static ClipScope _scope;

        /// <summary>
        /// The form controls of the render in progress, and where keystrokes from them go. Both belong to ONE view:
        /// two apps are mounted at once, so a process-wide map would hand app A's keystrokes to app B's script the
        /// moment B rendered last. The host passes its own map in and keeps it.
        /// </summary>
        private static Dictionary<AngleSharp.Dom.IElement, TMP_InputField> _inputs;
        private static Action<AngleSharp.Dom.IElement, string> _inputChanged;
        private static Action<AngleSharp.Dom.IElement, string> _inputSubmitted;

        /// <summary>
        /// True while the engine writes a field's text itself, so the change is not reported back as typing.
        ///
        /// `el.value = x` raises no `input` event on the web - the event means a person changed the field - and a
        /// page that keeps its state in JavaScript writes the value back on every render. TMP_InputField raises
        /// onValueChanged for a programmatic assignment just as it does for a keystroke, so without this the write
        /// fed straight back into the page as if the player had typed it: a controlled field could hold its own
        /// handler in a loop, and a field that reformatted what was typed fought the caret on every character.
        /// </summary>
        private static bool _writingValue;

        private static Vector2 _viewSize;
        private static RectTransform _viewRoot;
        private static Bundle.AppBundle _bundle;   // resolves <img src="..."> against the app's own files
        private static string _appId;
        private static Dictionary<AngleSharp.Dom.IElement, RectTransform> _reuse;
        private static List<LayoutNode> _topLayer;   // `position: fixed` boxes deferred to the end of the pass

        /// <summary><paramref name="reuse"/> maps elements whose GameObject must SURVIVE this pass onto that object.
        /// Only form controls qualify: a TMP_InputField owns the caret, the selection and the half-typed word, and all
        /// three are gone the moment it is recreated - which is what made every keystroke swallow itself.</summary>
        internal static Dictionary<AngleSharp.Dom.IElement, PaintedBox> Paint(
            LayoutNode root, RectTransform host, Vector2 viewSize,
            Dictionary<AngleSharp.Dom.IElement, TMP_InputField> inputs,
            Action<AngleSharp.Dom.IElement, string> inputChanged,
            Action<AngleSharp.Dom.IElement, string> inputSubmitted,
            Dictionary<AngleSharp.Dom.IElement, RectTransform> reuse = null,
            Bundle.AppBundle bundle = null, string appId = null, ComputedStyle canvas = null)
        {
            var painted = new Dictionary<AngleSharp.Dom.IElement, PaintedBox>();
            if (root == null || host == null) return painted;

            _inputs = inputs;
            _inputChanged = inputChanged;
            _inputSubmitted = inputSubmitted;
            _inputs?.Clear();
            SweepPlacements();

            _viewSize = viewSize;
            _viewRoot = host;
            _reuse = reuse;
            _bundle = bundle;
            _appId = appId ?? "";

            // The viewport is a clip, and it is the one clip that is never optional: a page taller or wider than the
            // screen has to stop AT the screen. Nothing else enforces that here - every graphic is opted out of the
            // phone's own RectMask2D (see ClipTo), because that mask collapses the moment a scroll area moves - so
            // without this the page simply drew on across the bezel and over the game. A page that overflows now
            // scrolls (WebView gives the document the viewport's scrollport) and, whatever it does, ends at the edge.
            Rect? viewport = ClipRectInCanvasSpace(0f, 0f, viewSize.x, viewSize.y);
            BoxRenderer.ActiveClip = viewport;
            BoxRenderer.BeginPass(host.GetInstanceID());

            _scopes = new List<ClipScope>();
            _scope = null;
            ClipMemory.Frame = null;
            ClipMemory.Sweep();

            var topLayer = new List<LayoutNode>();
            _topLayer = topLayer;
            try
            {
                // The root background, over the whole viewport and under everything else (Css/CanvasBackground).
                // First child of the view root, so it draws first.
                if (canvas != null)
                {
                    RectTransform back = UiFactory.Rect("canvas-background", host);
                    UiFactory.PlaceFromTopLeft(back, 0f, 0f, viewSize.x, viewSize.y);
                    BoxRenderer.Paint(back, ToVisual(canvas, viewSize.x, viewSize.y), viewSize.x, viewSize.y);
                }

                PaintNode(root, host, 0, painted, 0f, 0f);

                // The top layer: every `position: fixed` box, hoisted out of wherever it was written and drawn here
                // instead. Three things follow from doing it at this point, and all three are the reason overlays
                // work at all:
                //
                //   * AFTER the page, so it draws on top. `z-index` orders siblings WITHIN one parent (see
                //     Layout/StackingOrder) and cannot lift a box out of the subtree it was written in, so for
                //     something that has to be above the whole page "last" is still the only way.
                //   * UNDER THE VIEW ROOT, so no ancestor's `overflow` crops it and no scroll area carries it off
                //     screen - and, because uGUI raycasts front-most first, so a backdrop over the page actually
                //     swallows the clicks meant for what is behind it.
                //   * With the clip stack back at the viewport, which the walk above restores on its way out. Back at
                //     the viewport and not at nothing: an overlay is exempt from the page's scroll areas, not from
                //     the screen.
                //
                // The list grows while it is being walked: a fixed box nested inside another one appends to it and is
                // picked up by the same loop, which is why this is an index loop and not a foreach.
                //
                // And why the top layer itself is NOT sorted by z-index: growing is exactly what a sort cannot cope
                // with, so it would order the overlays present at the start and append the nested ones after them
                // whatever they asked for. Half of an ordering is worse than none. Two fixed boxes therefore paint in
                // the order they were collected - which follows each parent's stacking order, because that is the
                // order the walk above visited them in.
                BoxRenderer.ActiveClip = viewport;
                for (int i = 0; i < topLayer.Count; i++)
                    PaintNode(topLayer[i], host, 0, painted, 0f, 0f, hoisted: true);
            }
            finally
            {
                _topLayer = null;
                _scopes = null;
                _scope = null;
                ClipMemory.Frame = null;
                BoxRenderer.EndPass();
                _reuse = null;
                _inputs = null;
                _inputChanged = null;
                _inputSubmitted = null;
                _bundle = null;
            }

            return painted;
        }

        /// <summary><paramref name="absX"/>/<paramref name="absY"/> accumulate the node's position from the view root,
        /// in CSS pixels with y growing downwards - the clip rectangle is derived from these instead of from a
        /// RectTransform, which has no usable rect until the canvas has laid it out.</summary>
        /// <param name="hoisted">This node IS the top-layer box being drawn, so it must not defer itself again. Its
        /// X/Y are viewport coordinates rather than parent-relative ones, which is what makes the view root the right
        /// parent for it.</param>
        private static void PaintNode(LayoutNode node, Transform parent, int depth,
                                      Dictionary<AngleSharp.Dom.IElement, PaintedBox> painted,
                                      float absX, float absY, bool hoisted = false)
        {
            if (node.Style.Display == DisplayKind.None) return;

            if (!hoisted && node.Style.Position == PositionKind.Fixed)
            {
                _topLayer?.Add(node);
                return;
            }

            absX += node.X;
            absY += node.Y;

            if (node.Tag is AngleSharp.Dom.IElement surviving && _reuse != null
                && _reuse.TryGetValue(surviving, out RectTransform kept) && kept != null)
            {
                painted[surviving] = new PaintedBox(node, ReuseControl(node, kept, parent, surviving, absX, absY));
                return;
            }

            RectTransform rt = UiFactory.Rect(NameOf(node, depth), parent);
            UiFactory.PlaceFromTopLeft(rt, node.X, node.Y, node.Width, node.Height);
            ApplyTransform(rt, node.Style);
            ApplyOpacity(rt, node.Style.Opacity);

            // A text leaf shares its element with the box around it; the box wins, because that is what gets restyled.
            if (node.Tag is AngleSharp.Dom.IElement owner && !painted.ContainsKey(owner))
                painted[owner] = new PaintedBox(node, rt);

            if (Paints(node.Style))
                BoxRenderer.Paint(rt, ToVisual(node.Style, node.Width, node.Height), node.Width, node.Height);

            PaintOutline(rt, node.Style, node.Width, node.Height);

#if DEBUG
            if (Devtools.LayoutOverlay.Outlines) DrawOutline(rt, node);
#endif

            if (IsFormControl(node, out bool multiline))
            {
                PaintInput(node, rt, multiline, absX, absY);
                return;
            }

            if (IsToggle(node))
            {
                PaintToggle(node, rt);
                return;
            }

            if (IsImage(node))
            {
                PaintImage(node, rt);
                return;
            }

            if (node.IsTextLeaf)
            {
                Il2CppTMPro.TextMeshProUGUI text = PaintText(node, rt, absX, absY);
                if (node.Tag is AngleSharp.Dom.IElement leaf) painted[leaf] = new PaintedBox(node, rt, text);
                return;
            }

            if (!NeedsScrolling(node))
            {
                // `overflow: hidden` clips without scrolling. Until this existed it did nothing at all, so a box
                // meant as a window onto something bigger - a map, a graph - let its contents draw right across the
                // rest of the screen.
                Rect? own = NeedsClipping(node) ? ClipRectOf(rt, node, absX, absY) : null;

                // In stacking order rather than document order, which is the whole of z-index: later is on top, so
                // the order the children are handed to this loop IS their paint order. StackingOrder hands the very
                // same list back when nothing asked to move, so the ordinary box pays nothing for it.
                if (!own.HasValue)
                {
                    foreach (LayoutNode child in StackingOrder.Of(node.Children))
                        PaintNode(child, rt, depth + 1, painted, absX, absY);
                    return;
                }

                Rect? outerClip = BoxRenderer.ActiveClip;
                BoxRenderer.ActiveClip = Narrow(own, outerClip);

                var scope = new ClipScope
                {
                    Rect = rt, Node = node, AbsX = absX, AbsY = absY,
                    Outer = outerClip, Parent = _scope, Clip = BoxRenderer.ActiveClip,
                    ViewRoot = _viewRoot, ViewSize = _viewSize, Frame = ClipMemory.Frame,
                };
                _scopes?.Add(scope);

                ClipScope outerScope = _scope;
                _scope = scope;
                try
                {
                    foreach (LayoutNode child in StackingOrder.Of(node.Children))
                        PaintNode(child, rt, depth + 1, painted, absX, absY);
                }
                finally
                {
                    BoxRenderer.ActiveClip = outerClip;
                    _scope = outerScope;
                }

                return;
            }

            Transform content = BuildScrollArea(node, rt, absX, absY, out ScrollFrame frame);

            // Everything painted below here clips to the scroll area's rectangle, which ClipMemory adds to every
            // clip set under the frame. ActiveClip starts again from nothing: inside the list it carries only what
            // moves with the rows - the `overflow: hidden` boxes in it - so a scroll can shift that part on its own.
            // A nested scroll area restores the outer frame on the way out, so the stack unwinds correctly, and the
            // scope chain starts again from nothing as well.
            Rect? previous = BoxRenderer.ActiveClip;
            ClipScope previousScope = _scope;
            ScrollFrame previousFrame = ClipMemory.Frame;
            frame.Clip ??= previous;
            BoxRenderer.ActiveClip = null;
            ClipMemory.Frame = frame;
            _scope = null;
            try
            {
                foreach (LayoutNode child in StackingOrder.Of(node.Children))
                    PaintNode(child, content, depth + 1, painted, absX, absY);
            }
            finally
            {
                BoxRenderer.ActiveClip = previous;
                ClipMemory.Frame = previousFrame;
                _scope = previousScope;
            }
        }

        /// <summary>
        /// Measure the `overflow: hidden` boxes inside a box again, after a repaint moved it.
        ///
        /// Walked in paint order, so an enclosing box is measured before the ones inside it and they narrow against
        /// its new rectangle. Each box's children are clipped again in that order too, which leaves a nested box's
        /// contents on the nested rectangle rather than on the outer one.
        /// </summary>
        private static void Rescope(PaintedBox box)
        {
            List<ClipScope> scopes = box.Scopes;
            if (scopes == null || scopes.Count == 0 || box.Rect == null) return;

            RectTransform viewRoot = _viewRoot;
            Vector2 viewSize = _viewSize;
            ScrollFrame frame = ClipMemory.Frame;
            var moved = new HashSet<ClipScope>();

            try
            {
                for (int s = 0; s < scopes.Count; s++)
                {
                    ClipScope scope = scopes[s];
                    if (scope.Rect == null || !scope.Rect.IsChildOf(box.Rect)) continue;

                    // ClipRectOf measures against the view the page is drawn in, and the last render may have been
                    // another app's.
                    _viewRoot = scope.ViewRoot;
                    _viewSize = scope.ViewSize;

                    Rect? outer = scope.Parent != null && moved.Contains(scope.Parent) ? scope.Parent.Clip : scope.Outer;
                    scope.Clip = Narrow(ClipRectOf(scope.Rect, scope.Node, scope.AbsX, scope.AbsY), outer);
                    moved.Add(scope);

                    ClipMemory.Frame = scope.Frame;
                    for (int i = 0; i < scope.Rect.childCount; i++) Reclip(scope.Rect.GetChild(i), scope.Clip);
                }
            }
            finally
            {
                _viewRoot = viewRoot;
                _viewSize = viewSize;
                ClipMemory.Frame = frame;
            }
        }

        /// <summary>Whether writing a transform changed where a box sits, which is when its clips need measuring.</summary>
        private static bool Moved(RectTransform rt, Vector3 position, Quaternion rotation, Vector3 scale) =>
            rt.localPosition != position || rt.localRotation != rotation || rt.localScale != scale;

        /// <summary>
        /// Where a box actually ENDS UP, as a clip rectangle - transforms included.
        ///
        /// The layout knows where a box would sit; it does not know that an ancestor was moved or scaled by a
        /// `transform`, because a transform is applied after layout and deliberately changes nothing about it. A
        /// clip derived from the layout alone therefore lands somewhere else than the pixels do, and everything
        /// inside a panned or zoomed window disappears - which is exactly what a map or a graph is.
        ///
        /// The box's own corners carry the whole ancestor chain, so they are the honest source. The layout figure
        /// stays as the fallback: a node the canvas has not measured yet reports a degenerate rectangle, and a
        /// degenerate clip culls everything.
        ///
        /// The rectangle is the PADDING box, inside the border, which is where CSS cuts overflow. Clipping at the
        /// outer edge let a child paint over the border it is meant to sit inside.
        /// </summary>
        private static Rect? ClipRectOf(RectTransform rt, LayoutNode node, float absX, float absY)
        {
            Border(node, out float bTop, out float bRight, out float bBottom, out float bLeft);
            Rect? fromLayout = ClipRectInCanvasSpace(absX + bLeft, absY + bTop,
                                                     node.Width - bLeft - bRight, node.Height - bTop - bBottom);
            if (rt == null || _viewRoot == null) return fromLayout;

            try
            {
                Canvas canvas = _viewRoot.GetComponentInParent<Canvas>();
                if (canvas == null) return fromLayout;

                Transform space = (canvas.rootCanvas != null ? canvas.rootCanvas : canvas).transform;

                // The corners are taken through the transform one at a time rather than read from
                // GetWorldCorners. That call fills a Vector3[] the caller owns, and under Il2CppInterop the array
                // is copied INTO interop memory and never copied back - it returns four zeroes, every time. The
                // rectangle then collapsed, the guard below read that as "not measured yet", and the fallback won
                // silently: this whole method was dead in an IL2CPP build, and a panned or zoomed window clipped
                // where its layout said rather than where its pixels were.
                Rect border = rt.rect;
                var local = Rect.MinMaxRect(border.xMin + bLeft, border.yMin + bBottom,
                                            border.xMax - bRight, border.yMax - bTop);

                var corners = new Vector3[4];
                corners[0] = rt.TransformPoint(new Vector3(local.xMin, local.yMin, 0f));
                corners[1] = rt.TransformPoint(new Vector3(local.xMin, local.yMax, 0f));
                corners[2] = rt.TransformPoint(new Vector3(local.xMax, local.yMax, 0f));
                corners[3] = rt.TransformPoint(new Vector3(local.xMax, local.yMin, 0f));

                float xMin = float.MaxValue, yMin = float.MaxValue, xMax = float.MinValue, yMax = float.MinValue;

                for (int i = 0; i < 4; i++)
                {
                    // Sorted rather than taken in order: a rotated ancestor hands the corners back in whatever
                    // order the rotation produced, and assuming [0] is the bottom-left gives a negative size.
                    Vector3 p = space.InverseTransformPoint(corners[i]);
                    if (p.x < xMin) xMin = p.x;
                    if (p.y < yMin) yMin = p.y;
                    if (p.x > xMax) xMax = p.x;
                    if (p.y > yMax) yMax = p.y;
                }

                return xMax - xMin > 0.5f && yMax - yMin > 0.5f
                    ? new Rect(xMin, yMin, xMax - xMin, yMax - yMin)
                    : fromLayout;
            }
            catch
            {
                return fromLayout;
            }
        }

        /// <summary>The four border widths of a box in css px, which is how far its padding box sits inside it.</summary>
        private static void Border(LayoutNode node, out float top, out float right, out float bottom, out float left)
        {
            Edges b = node.Style.BorderWidth;
            top = Math.Max(b.Top.Resolve(node.Width), 0f);
            right = Math.Max(b.Right.Resolve(node.Width), 0f);
            bottom = Math.Max(b.Bottom.Resolve(node.Width), 0f);
            left = Math.Max(b.Left.Resolve(node.Width), 0f);
        }

        /// <summary>
        /// The clip rectangle CanvasRenderer.EnableRectClipping expects: ROOT CANVAS space, and a Rect of
        /// position-plus-size rather than min/max corners.
        ///
        /// Derived from the layout, not from a RectTransform: a freshly created stretched node still measures 0x0
        /// until the canvas lays it out, which is what made an earlier attempt compute a degenerate rectangle.
        /// </summary>
        private static Rect? ClipRectInCanvasSpace(float absX, float absY, float width, float height)
        {
            if (_viewRoot == null) return null;

            Canvas canvas = _viewRoot.GetComponentInParent<Canvas>();
            if (canvas == null) return null;
            Transform space = (canvas.rootCanvas != null ? canvas.rootCanvas : canvas).transform;

            // View-root local space: origin at the centre, y growing UP. absX/absY come from the top-left, y down.
            var topLeft = new Vector3(absX - _viewSize.x * 0.5f, _viewSize.y * 0.5f - absY, 0f);
            var bottomRight = new Vector3(absX + width - _viewSize.x * 0.5f, _viewSize.y * 0.5f - (absY + height), 0f);

            Vector3 a = space.InverseTransformPoint(_viewRoot.TransformPoint(topLeft));
            Vector3 b = space.InverseTransformPoint(_viewRoot.TransformPoint(bottomRight));

            float xMin = Math.Min(a.x, b.x), xMax = Math.Max(a.x, b.x);
            float yMin = Math.Min(a.y, b.y), yMax = Math.Max(a.y, b.y);
            return new Rect(xMin, yMin, xMax - xMin, yMax - yMin);
        }

        private static bool NeedsScrolling(LayoutNode node)
        {
            OverflowKind overflow = node.Style.OverflowY;
            if (overflow == OverflowKind.Scroll) return true;
            if (overflow != OverflowKind.Auto) return false;
            return ContentBottom(node) > node.Height + 0.5f;
        }

        /// <summary>
        /// Whether this box cuts its children off at its own edge.
        ///
        /// Either axis counts: CSS has no way to clip one and not the other, so a box that says hidden on either is
        /// a box whose contents stop at its border. A scrolling box does its own clipping and is handled separately.
        /// </summary>
        private static bool NeedsClipping(LayoutNode node) =>
            node.Style.OverflowX == OverflowKind.Hidden || node.Style.OverflowY == OverflowKind.Hidden;

        /// <summary>Auto is 6 CSS px, thin is 3 - the two widths `scrollbar-width` distinguishes.</summary>
        private static float ScrollbarWidthOf(ScrollbarKind kind) => kind == ScrollbarKind.Thin ? 3f : 6f;

        /// <summary>How short the thumb is allowed to get. A 700-entry list would otherwise put a two-pixel mark on
        /// the edge, which says "there is more" without saying where you are - the one thing the bar is for.</summary>
        private const float MinThumbHeight = 24f;

        /// <summary>
        /// The bar down the right edge of a scrolling box, or null when there is nothing to show.
        ///
        /// A THUMB AND NO TRACK, on purpose. A groove needs a second colour that works on any page this engine
        /// might be asked to draw, and there is no such colour; the thumb can be the page's own text colour faded,
        /// which is legible by construction wherever the text is. It also never takes the pointer - dragging it
        /// would need a scrollbar the ScrollRect owns, and the wheel already moves the list.
        ///
        /// Nothing is built when the content fits, so a short list is drawn exactly as it was before - unless the box
        /// says `overflow-y: scroll`, which is CSS for "the bar is always there". Then a list that fits gets a thumb
        /// the full height of the box, the way a Unity scrollbar set to stay visible draws it.
        /// </summary>
        private static RectTransform BuildScrollbar(LayoutNode node, RectTransform viewport, RectTransform content, Rect? clip)
        {
            if (node.Style.ScrollbarWidth == ScrollbarKind.None) return null;
            if (content == null || viewport == null) return null;
            bool always = node.Style.OverflowY == OverflowKind.Scroll;
            if (!always && content.rect.height <= node.Height + 0.5f) return null;

            float width = ScrollbarWidthOf(node.Style.ScrollbarWidth);

            RectTransform bar = UiFactory.Rect("scrollbar", viewport);
            bar.anchorMin = new Vector2(1f, 1f);
            bar.anchorMax = new Vector2(1f, 1f);
            bar.pivot = new Vector2(1f, 1f);
            bar.sizeDelta = new Vector2(width, MinThumbHeight);
            bar.anchoredPosition = new Vector2(-2f, 0f);

            RgbaColor ink = node.Style.Color;
            Color colour = node.Style.ScrollbarThumb is RgbaColor set
                ? new Color(set.R, set.G, set.B, set.A)
                : new Color(ink.R, ink.G, ink.B, 0.35f);
            Image fill = UiFactory.Fill(bar, colour);
            fill.raycastTarget = false;
            ClipTo(fill, clip);

            return bar;
        }

        /// <summary>
        /// Put the thumb where the list is: as tall a fraction of the track as the viewport is of the content, and
        /// as far down as the content has scrolled.
        ///
        /// Read off the CONTENT's position rather than the ScrollRect's normalized value. The elastic movement type
        /// takes that value past 0 and 1 while the list bounces, and a thumb driven by it walks off both ends of
        /// its own track; the content's offset is the truth in either state and needs no clamping of its own.
        /// </summary>
        private static void PlaceThumb(RectTransform thumb, RectTransform viewport, RectTransform content)
        {
            if (thumb == null || viewport == null || content == null) return;

            float visible = viewport.rect.height;
            float total = content.rect.height;
            if (visible <= 0f) return;

            // Only an `overflow-y: scroll` box has a thumb while its content fits, and that thumb is the whole track.
            if (total <= visible + 0.5f)
            {
                thumb.sizeDelta = new Vector2(thumb.sizeDelta.x, visible);
                thumb.anchoredPosition = new Vector2(thumb.anchoredPosition.x, 0f);
                return;
            }

            float height = Math.Max(MinThumbHeight, visible * visible / total);
            float travel = visible - height;

            // anchoredPosition.y of the content is 0 at the top and grows as the list moves up past the viewport.
            float scrolled = Math.Max(0f, Math.Min(total - visible, content.anchoredPosition.y));
            float y = travel * (scrolled / (total - visible));

            thumb.sizeDelta = new Vector2(thumb.sizeDelta.x, height);
            thumb.anchoredPosition = new Vector2(thumb.anchoredPosition.x, -y);
        }

        /// <summary>The part of an inner clip that survives an outer one. Null outer means nothing narrows it.</summary>
        private static Rect? Narrow(Rect? inner, Rect? outer) => ClipMemory.Narrow(inner, outer);

        /// <summary>Furthest a child reaches down, in the box's own coordinates - the height the scroll content needs.</summary>
        private static float ContentBottom(LayoutNode node)
        {
            float bottom = 0f;
            foreach (LayoutNode child in node.Children)
            {
                if (child.Style.Display == DisplayKind.None) continue;
                bottom = Math.Max(bottom, child.Y + child.Height);
            }
            return bottom + node.Style.Padding.Bottom.Resolve(node.Width);
        }

        /// <summary>
        /// Wrap the children in a ScrollRect so an overflowing box becomes scrollable.
        ///
        /// The clipping mask and the scroll machinery go on their OWN node rather than on the box: a Graphic - and the
        /// transparent one here is needed so the wheel has something to hit - takes over the CanvasRenderer it sits on
        /// and would erase the box's mesh. Children keep the coordinates the layout gave them, because the content
        /// node starts at the box's top-left.
        /// </summary>
        private static Transform BuildScrollArea(LayoutNode node, RectTransform box, float absX, float absY, out ScrollFrame frame)
        {
            RectTransform viewport = UiFactory.Rect("scroll-viewport", box);
            UiFactory.Stretch(viewport);

            var catcher = viewport.gameObject.AddComponent<Image>();
            catcher.color = new Color(0f, 0f, 0f, 0f);
            catcher.raycastTarget = true;

            // Deliberately NO RectMask2D. It derives its clip rectangle from world corners taken in fixed order, so a
            // rotated ancestor hands it a rectangle with negative width and height - and a phone in portrait rotates
            // the whole panel by 90 degrees. The intersection then comes out empty and every masked child is culled:
            // an app with a scrolling list simply loses its text. Clipping runs through ActiveClip instead, which
            // sorts its corners, and which the box meshes already used because RectMask2D never drove them anyway.

            RectTransform content = UiFactory.Rect("scroll-content", viewport);
            UiFactory.PlaceFromTopLeft(content, 0f, 0f, node.Width, ContentBottom(node));

            Canvas canvas = _viewRoot != null ? _viewRoot.GetComponentInParent<Canvas>() : null;
            frame = new ScrollFrame
            {
                Content = content,
                Home = content.anchoredPosition,
                Space = canvas == null ? null : (canvas.rootCanvas != null ? canvas.rootCanvas : canvas).transform,
            };

            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.content = content;
            scroll.viewport = viewport;
            scroll.horizontal = false;
            scroll.vertical = true;
            scroll.movementType = ScrollRect.MovementType.Elastic;
            scroll.elasticity = 0.1f;
            scroll.scrollSensitivity = 24f;
            scroll.inertia = true;
            scroll.decelerationRate = 0.135f;

            // Hand the wheel to Input.SmoothScroll unless this box opted out with `-s1-scroll: instant`. It zeroes
            // the sensitivity above and catches the event on the viewport, because over empty space uGUI dispatches
            // straight to the ScrollRect and never passes through anything Sideload wired.
            if (node.Style.SmoothScroll) Input.SmoothScroll.Install(scroll, viewport, 24f);

            Border(node, out float bTop, out float bRight, out float bBottom, out float bLeft);
            Rect? clip = ClipRectInCanvasSpace(absX + bLeft, absY + bTop,
                                               node.Width - bLeft - bRight, node.Height - bTop - bBottom);
            frame.Clip = clip;

            // Put the clips back on every child each time the list moves - each child its own, as it was painted.
            //
            // Scrolling is not a passive act in uGUI: moving the content makes every MaskableGraphic under it
            // recompute which mask it belongs to, and the phone's own panel HAS a RectMask2D that our content sits
            // outside of while scrolled. Whatever we set at paint time is therefore not what survives the first
            // wheel notch - images and text were being culled outright, and the boxes, which are not Graphics at
            // all and so were never re-examined, carried on drawing past the edge of the screen. Reapplying on the
            // scroll event is the only point at which both are true again.
            // The bar, if this box is to have one. Built before the listener so the same listener can move it -
            // one subscription rather than two, and no chance of the two drifting a frame apart.
            RectTransform thumb = BuildScrollbar(node, viewport, content, clip);

            ScrollFrame settled = frame;
            RectTransform viewportRect = viewport;
            scroll.onValueChanged.AddListener((UnityEngine.Events.UnityAction<Vector2>)(_ =>
            {
                Reassert(content, settled.Clip);
                CullHitTargets(content, viewportRect);
                PlaceThumb(thumb, viewportRect, content);
            }));

            PlaceThumb(thumb, viewport, content);

            // Once at build time as well: a list that is already scrolled when it is rebuilt - a rebuild during a
            // scroll, or a page that restores its position - would otherwise wait for the next wheel notch.
            CullHitTargets(content, viewport);

            // One line per scroll area per build, so it follows the same developer switch as the build report itself.
            if (Config.Preferences.LogPageBuilds)
                Core.Log?.Msg($"scroll area at ({absX:0.#},{absY:0.#}) size {node.Width:0.#}x{node.Height:0.#}, " +
                              $"content {ContentBottom(node):0.#}, clip={clip}");

            return content;
        }

        /// <summary>
        /// Repaint one box with a freshly computed style. Used when an interaction state changes: only the box's
        /// appearance is redone, never the layout - which is why state rules are documented as paint-only.
        /// </summary>
        internal static void Repaint(PaintedBox box, ComputedStyle style)
        {
            if (box.Rect == null || style == null) return;

            // Under the clip it was built with - see PaintedBox.Clip. Restored rather than assigned, because a
            // repaint can be triggered from inside a paint walk and must not leave the walk's clip behind.
            RectTransform rt = box.Rect;
            Vector3 position = rt.localPosition;
            Quaternion rotation = rt.localRotation;
            Vector3 scale = rt.localScale;

            ApplyTransform(rt, style);
            if (Moved(rt, position, rotation, scale)) Rescope(box);
            ApplyOpacity(box.Rect, style.Opacity);

            Rect? outer = BoxRenderer.ActiveClip;
            ScrollFrame outerFrame = ClipMemory.Frame;
            BoxRenderer.ActiveClip = box.Clip;
            ClipMemory.Frame = box.Frame;
            try
            {
                // A native control draws itself. Handing this one the element's own computed style would paint a
                // checkbox as what its CSS says it is - transparent and borderless - which is how a checkbox used
                // to vanish the moment the pointer touched it.
                BoxVisual visual = IsToggle(box.Node)
                    ? ToggleVisual(box.Node, style, out _)
                    : ToVisual(style, box.Node.Width, box.Node.Height);

                BoxRenderer.Paint(box.Rect, visual, box.Node.Width, box.Node.Height);
                PaintOutline(box.Rect, style, box.Node.Width, box.Node.Height);
            }
            finally
            {
                BoxRenderer.ActiveClip = outer;
                ClipMemory.Frame = outerFrame;
            }

            if (box.Text != null)
                box.Text.color = new Color(style.Color.R, style.Color.G, style.Color.B, style.Color.A);
        }

        /// <summary>
        /// Repaint a box part-way between two styles. This is what a `transition` actually is: the same paint the
        /// state change would have done at once, with every animatable value read from somewhere along the line
        /// between where it was and where it is going.
        ///
        /// Only values that cannot move another box are interpolated - colours, opacity and the transform. A width
        /// or a padding would need the whole page laid out again on every frame of the animation, which is the
        /// promise this engine does not make.
        /// </summary>
        internal static void RepaintBetween(PaintedBox box, ComputedStyle from, ComputedStyle to, float t)
        {
            if (box.Rect == null || from == null || to == null) return;

            float w = box.Node.Width, h = box.Node.Height;

            // Same reasoning as Repaint: a native control draws itself, at both ends of the line.
            bool toggle = IsToggle(box.Node);
            BoxVisual before = toggle ? ToggleVisual(box.Node, from, out _) : ToVisual(from, w, h);

            // The border is blended per side in the STYLE and only then turned into geometry. Its two ends need not
            // be drawn the same way - a uniform red border is the shader's ring, the same box with a green top is
            // edge quads - so lerping the finished visuals would fade a quad in from a colour it never had.
            BoxVisual visual;
            if (toggle)
            {
                visual = ToggleVisual(box.Node, to, out _);
                visual.BorderColor = Color.Lerp(before.BorderColor, visual.BorderColor, t);
            }
            else
            {
                ComputedStyle mid = to.Clone();
                mid.BorderColor = SideColors.Lerp(from.BorderColor, to.BorderColor, t);
                visual = ToVisual(mid, w, h);
            }

            visual.FillTL = Color.Lerp(before.FillTL, visual.FillTL, t);
            visual.FillTR = Color.Lerp(before.FillTR, visual.FillTR, t);
            visual.FillBR = Color.Lerp(before.FillBR, visual.FillBR, t);
            visual.FillBL = Color.Lerp(before.FillBL, visual.FillBL, t);
            visual.ShadowColor = Color.Lerp(before.ShadowColor, visual.ShadowColor, t);

            RectTransform rt = box.Rect;
            Vector3 position = rt.localPosition;
            Quaternion rotation = rt.localRotation;
            Vector3 scale = rt.localScale;

            ApplyTransform(rt, from, to, t);
            if (Moved(rt, position, rotation, scale)) Rescope(box);
            ApplyOpacity(box.Rect, from.Opacity + (to.Opacity - from.Opacity) * t);

            // Same as Repaint: a transition frame is a repaint, and an unclipped one escapes its scroll area.
            Rect? outer = BoxRenderer.ActiveClip;
            ScrollFrame outerFrame = ClipMemory.Frame;
            BoxRenderer.ActiveClip = box.Clip;
            ClipMemory.Frame = box.Frame;
            try { BoxRenderer.Paint(box.Rect, visual, w, h); }
            finally
            {
                BoxRenderer.ActiveClip = outer;
                ClipMemory.Frame = outerFrame;
            }

            if (box.Text != null)
                box.Text.color = Color.Lerp(new Color(from.Color.R, from.Color.G, from.Color.B, from.Color.A),
                                            new Color(to.Color.R, to.Color.G, to.Color.B, to.Color.A), t);
        }

        private static void ApplyOpacity(RectTransform rt, float opacity)
        {
            if (rt == null) return;

            // `opacity` fades the box and everything inside it as one: the fill, the picture, the text and every
            // child box. A CanvasGroup on the box's object is exactly that. It is added only to a box that fades and
            // kept at 1 afterwards, so a box that never fades carries no extra component.
            CanvasGroup group = rt.GetComponent<CanvasGroup>();
            if (group == null)
            {
                if (opacity >= 1f) return;
                group = rt.gameObject.AddComponent<CanvasGroup>();
            }

            group.alpha = opacity;
        }

        /// <summary>
        /// Push a transform onto the placed node. It runs AFTER layout by construction - the anchored position the
        /// layout chose is kept and the translation is added on top - so a transformed box cannot disturb a sibling.
        /// </summary>
        private static void ApplyTransform(RectTransform rt, ComputedStyle style)
        {
            if (rt == null || style == null) return;

            Place(rt, style, style.TranslateX, style.TranslateY, style.ScaleX, style.ScaleY, style.RotateDeg);
        }

        /// <summary>
        /// How far a box has to MOVE so that scaling and rotating it look like they happened around its
        /// `transform-origin` instead of around its top-left corner.
        ///
        /// uGUI transforms around the pivot, and every box here is placed from its top-left, so the pivot is there.
        /// The obvious fix - move the pivot to the origin and compensate the position - is the one this used to do,
        /// and it is wrong: a rect's CHILDREN are positioned relative to its pivot too, so moving it slid every
        /// child of the box sideways. On a button that is the label leaving the button, and on a hover that
        /// animates it is the label leaving first and the button following. Both were on screen.
        ///
        /// Moving the box instead touches nothing else. A point <c>p</c> that must stay still is at <c>p</c> before
        /// the transform and at <c>T(p)</c> after it, so translating by <c>p - T(p)</c> puts it back - which is the
        /// textbook way to change the centre of a linear transform, and it composes with the page's own translate.
        /// </summary>
        private static Vector2 OriginShift(RectTransform rt, ComputedStyle style, float sx, float sy, float rotation)
        {
            if (sx == 1f && sy == 1f && rotation == 0f) return Vector2.zero;

            Rect rect = rt.rect;
            float w = rect.width, h = rect.height;
            if (w <= 0f || h <= 0f) return Vector2.zero;

            // CSS measures the origin down from the top; Unity's local y grows up, so the point is below the pivot.
            var p = new Vector2(style.TransformOriginX.Resolve(w), -style.TransformOriginY.Resolve(h));

            var scaled = new Vector2(p.x * sx, p.y * sy);

            // Place() turns a CSS rotation into Euler(0, 0, -rotation), so the same sign belongs here.
            float radians = -rotation * Mathf.Deg2Rad;
            float cos = Mathf.Cos(radians), sin = Mathf.Sin(radians);
            var moved = new Vector2(scaled.x * cos - scaled.y * sin, scaled.x * sin + scaled.y * cos);

            return p - moved;
        }

        private static void ApplyTransform(RectTransform rt, ComputedStyle from, ComputedStyle to, float t)
        {
            if (rt == null) return;

            // `to` supplies the origin: it is a length, not an animated value, and the box has to turn around the
            // same point for every frame of the transition or it walks across the screen while it animates.
            Place(rt, to,
                  Mathf.Lerp(from.TranslateX, to.TranslateX, t),
                  Mathf.Lerp(from.TranslateY, to.TranslateY, t),
                  Mathf.Lerp(from.ScaleX, to.ScaleX, t),
                  Mathf.Lerp(from.ScaleY, to.ScaleY, t),
                  Mathf.Lerp(from.RotateDeg, to.RotateDeg, t));
        }

        private static void Place(RectTransform rt, ComputedStyle style,
                                  float tx, float ty, float sx, float sy, float rotation)
        {
            // The layout's own offset is remembered the first time, so repeated transforms compose against the
            // placement rather than against each other.
            if (!_placement.TryGetValue(rt.GetInstanceID(), out Placement placed))
                _placement[rt.GetInstanceID()] = placed = new Placement(rt, rt.anchoredPosition);

            // CSS y grows downwards, Unity's grows up.
            rt.anchoredPosition = placed.At + new Vector2(tx, -ty) + OriginShift(rt, style, sx, sy, rotation);
            rt.localScale = new Vector3(sx, sy, 1f);
            rt.localRotation = Quaternion.Euler(0f, 0f, -rotation);
        }

        /// <summary>
        /// Drop the remembered placements of boxes that no longer exist.
        ///
        /// Every app shares this table, and a build of one app must not wipe the entries of another. A cleared entry
        /// is taken again from the box's current position, which already carries its last transform, so the next
        /// transform lands on top of the previous one: a box moved after another app has built shows up shifted by
        /// the translate it had before.
        /// </summary>
        private static void SweepPlacements()
        {
            List<int> gone = null;
            foreach (KeyValuePair<int, Placement> entry in _placement)
                if (entry.Value.Rect == null) (gone ??= new List<int>()).Add(entry.Key);

            if (gone == null) return;
            foreach (int id in gone) _placement.Remove(id);
        }

        private readonly struct Placement
        {
            public readonly RectTransform Rect;
            public readonly Vector2 At;

            public Placement(RectTransform rect, Vector2 at)
            {
                Rect = rect;
                At = at;
            }
        }

        private static readonly Dictionary<int, Placement> _placement = new();

#if DEBUG
        /// <summary>A hairline around the box itself, drawn on its own node so it cannot disturb the real geometry.</summary>
        private static void DrawOutline(RectTransform box, LayoutNode node)
        {
            // Placed explicitly rather than stretched: a stretched rect still measures 0x0 when the mesh is handed to
            // the CanvasRenderer, and the outline never appeared. Every box that works goes through this same path.
            RectTransform rt = UiFactory.Rect("outline", box);
            UiFactory.PlaceFromTopLeft(rt, 0f, 0f, node.Width, node.Height);

            // Fully opaque and 2px wide: a 1px hairline at 45% is below half a screen pixel once the view is scaled
            // down onto the phone and simply disappears, which makes the overlay useless exactly when it is needed.
            var visual = BoxVisual.Solid(new Color(0f, 0f, 0f, 0f));
            visual.BorderWidth = 2f;
            visual.BorderColor = node.IsTextLeaf
                ? new Color(0.2f, 1f, 1f, 1f)    // text leaves in cyan
                : new Color(1f, 0f, 1f, 1f);     // boxes in magenta

            BoxRenderer.Paint(rt, visual, node.Width, node.Height);
        }
#endif

        /// <summary>A field with a caret. A checkbox is an input too and is emphatically not one of these.</summary>
        private static bool IsFormControl(LayoutNode node, out bool multiline)
        {
            multiline = false;
            if (node.Tag is not AngleSharp.Dom.IElement element) return false;
            if (Dom.ControlKinds.Of(element) != Dom.ControlKind.Text) return false;

            multiline = string.Equals(element.LocalName, "textarea", StringComparison.OrdinalIgnoreCase);
            return true;
        }

        private static bool IsToggle(LayoutNode node) =>
            node.Tag is AngleSharp.Dom.IElement element && Dom.ControlKinds.Of(element) == Dom.ControlKind.Toggle;

        /// <summary>
        /// A checkbox or a radio: the box, and the mark inside it when it is on.
        ///
        /// The mark is a glyph in the page's own font rather than a sprite, because there is no sprite to ship and
        /// a checkbox has to work at any size the CSS gives it. The colour follows the text, so a checkbox in a
        /// muted row reads as muted without anyone styling its tick.
        ///
        /// A page that styled nothing still gets something to look at. There is no user-agent stylesheet here, so
        /// an unstyled checkbox would be an invisible transparent square - present, clickable and impossible to
        /// see, which is exactly how it looked before this existed. The fallback below is only used when the page
        /// gave it neither a background nor a border, so any real styling wins outright.
        /// </summary>
        /// <summary>
        /// What a checkbox or a radio LOOKS like, in one place, so that every path which draws a box can draw this
        /// one - the first paint, a hover restyle, the frame of a transition.
        ///
        /// It has to be a function rather than something the painter does once, and that is the whole lesson here.
        /// The chrome used to be painted inside the toggle branch of the build walk, and everything else that ever
        /// repaints a box - <see cref="Repaint"/> on hover, on active, on focus - went through
        /// <see cref="ToVisual"/> with the element's own computed style, which for a checkbox is transparent and
        /// borderless. So the box was drawn, and the first time the pointer crossed it, it was erased.
        ///
        /// <paramref name="native"/> says the engine supplied the appearance because the page did not. A page that
        /// gave the box a background or a border of its own gets exactly that and nothing added; a page that said
        /// `appearance: none` is asking for no widget at all and gets none.
        /// </summary>
        private static BoxVisual ToggleVisual(LayoutNode node, ComputedStyle s, out bool native)
        {
            bool round = node.Tag is AngleSharp.Dom.IElement element
                         && string.Equals(element.GetAttribute("type"), "radio", StringComparison.OrdinalIgnoreCase);

            native = s.Appearance != AppearanceKind.None
                     && s.BackgroundColor.IsTransparent
                     && s.BorderWidth.Left.Resolve(0f) <= 0f && s.BorderWidth.Top.Resolve(0f) <= 0f;

            if (!native) return ToVisual(s, node.Width, node.Height);

            bool on = node.Tag is AngleSharp.Dom.IElement box && Dom.ControlKinds.IsChecked(box);

            ComputedStyle chrome = s.Clone();
            chrome.BorderWidth = Edges.All(Len.Px(1f));
            chrome.BorderColor = SideColors.All(new RgbaColor(s.Color.R, s.Color.G, s.Color.B, s.Color.A * 0.5f));
            chrome.BorderRadius = round
                ? Corners.All(node.Width * 0.5f)
                : Corners.All(MathF.Max(2f, node.Width * 0.2f));

            // An off checkbox needs a FILL, not just an outline. A one-pixel hairline at half alpha over a dark
            // panel is invisible at thirteen pixels square - the box was there, was clickable, and could not be
            // found. Browsers fill theirs too, which is why an unchecked box reads as a box rather than a gap.
            chrome.BackgroundColor = on
                ? s.Color
                : new RgbaColor(s.Color.R, s.Color.G, s.Color.B, s.Color.A * 0.16f);

            return ToVisual(chrome, node.Width, node.Height);
        }

        /// <summary>
        /// One stroke of a control's mark: a rounded bar of solid colour, centred on the control and turned.
        ///
        /// Placed against the CENTRE rather than the top-left, because a rotation turns a rect about its pivot and
        /// the arithmetic for a tick is far easier to read as "this far from the middle, this long, at this angle"
        /// than as four corners.
        /// </summary>
        private static void Mark(RectTransform parent, Vector2 offset, float length, float thickness,
                                 float degrees, float radius, Color colour)
        {
            RectTransform bar = UiFactory.Rect("toggle-mark", parent);
            bar.anchorMin = bar.anchorMax = bar.pivot = new Vector2(0.5f, 0.5f);
            bar.sizeDelta = new Vector2(length, thickness);
            bar.anchoredPosition = offset;
            bar.localRotation = Quaternion.Euler(0f, 0f, degrees);

            var visual = new BoxVisual
            {
                FillTL = colour, FillTR = colour, FillBR = colour, FillBL = colour,
                RadiusTL = radius, RadiusTR = radius, RadiusBR = radius, RadiusBL = radius,
            };

            BoxRenderer.Paint(bar, visual, length, thickness);
        }

        private static void PaintToggle(LayoutNode node, RectTransform rt)
        {
            var element = (AngleSharp.Dom.IElement)node.Tag;
            bool on = Dom.ControlKinds.IsChecked(element);
            bool round = string.Equals(element.GetAttribute("type"), "radio", StringComparison.OrdinalIgnoreCase);

            ComputedStyle s = node.Style;

            BoxRenderer.Paint(rt, ToggleVisual(node, s, out bool unstyled), node.Width, node.Height);

            if (!on) return;

            // DRAWN, not typed. A tick is U+2713 and a radio's dot is U+25CF, and the game's font atlas has
            // neither - TextMeshPro answers a missing glyph with a hollow rectangle, so a "ticked" checkbox came
            // out holding a little box. Two rotated bars and a circle need no font at all and scale with the
            // control, which a glyph at a fixed point size does not.
            //
            // The mark sits on the fill, so it takes its contrast from there: against the engine's own fill - the
            // text colour - that is the panel behind it, and against a fill the page chose, the text colour is the
            // only thing the page has told us about and is right far more often than white.
            float side = MathF.Min(node.Width, node.Height);
            Color ink = unstyled
                ? new Color(0f, 0f, 0f, 0.85f)
                : new Color(s.Color.R, s.Color.G, s.Color.B, s.Color.A);

            if (round)
            {
                Mark(rt, Vector2.zero, side * 0.42f, side * 0.42f, 0f, side * 0.21f, ink);
                return;
            }

            // A tick is two bars meeting at a right angle: a short one down to the left foot and a long one back up
            // to the right. Fractions of the box rather than pixels, so it holds its shape at thirteen and at
            // forty. Y points UP here and a positive angle turns anticlockwise, which is why the short arm is the
            // negative one - it is the stroke going DOWN.
            float thick = MathF.Max(1.5f, side * 0.15f);
            Mark(rt, new Vector2(-side * 0.175f, -side * 0.11f), side * 0.36f, thick, -45f, thick * 0.5f, ink);
            Mark(rt, new Vector2(side * 0.11f, side * 0.045f), side * 0.60f, thick, 45f, thick * 0.5f, ink);
        }

        /// <summary>
        /// A real TMP_InputField inside our box. Caret, selection, clipboard, umlauts and IME all come from Unity -
        /// the same component the game's own console uses. Writing a text editor by hand would be a project of its own.
        ///
        /// Focus flips GameInput.IsTyping, otherwise typing "w" would walk the player forward while editing.
        /// </summary>
        /// <summary>
        /// Slot a surviving control back into the freshly built tree: move it, resize it, repaint the box around it,
        /// and hand it whatever the DOM now says its value is. Everything inside it - the caret position, the
        /// selection, the field's own text buffer - is deliberately left alone.
        /// </summary>
        private static RectTransform ReuseControl(LayoutNode node, RectTransform kept, Transform parent,
                                                  AngleSharp.Dom.IElement element, float absX, float absY)
        {
            kept.SetParent(parent, worldPositionStays: false);
            UiFactory.PlaceFromTopLeft(kept, node.X, node.Y, node.Width, node.Height);
            _placement.Remove(kept.GetInstanceID());
            ApplyOpacity(kept, node.Style.Opacity);

            if (Paints(node.Style))
                BoxRenderer.Paint(kept, ToVisual(node.Style, node.Width, node.Height), node.Width, node.Height);

            // The interaction pass adds a fresh EventTrigger to every wired element, so the one from the previous
            // build has to go or the control fires every handler twice.
            foreach (UnityEngine.EventSystems.EventTrigger stale in kept.GetComponents<UnityEngine.EventSystems.EventTrigger>())
                UnityEngine.Object.Destroy(stale);

            var field = kept.GetComponent<TMP_InputField>();
            if (field != null)
            {
                if (_inputs != null) _inputs[element] = field;

                // Only when the document disagrees: assigning the same string still moves the caret to the end.
                string wanted = element.GetAttribute("value") ?? "";
                if (!string.Equals(field.text, wanted, StringComparison.Ordinal))
                {
                    _writingValue = true;
                    try
                    {
                        field.text = wanted;
                        PutCaretAtEnd(field);
                    }
                    finally { _writingValue = false; }
                }

                field.interactable = !element.HasAttribute("disabled");

                // The rest of the control's attributes have to be re-read too. A reused node keeps the TMP children it
                // was built with, so without this a placeholder changed from script - or from the Elements panel -
                // would be the one edit on the page that silently does nothing.
                if (field.placeholder != null)
                {
                    var placeholder = field.placeholder.TryCast<TextMeshProUGUI>();
                    string hint = element.GetAttribute("placeholder") ?? "";
                    if (placeholder != null && !string.Equals(placeholder.text, hint, StringComparison.Ordinal))
                        placeholder.text = hint;
                }

                field.characterLimit = int.TryParse(element.GetAttribute("maxlength"), out int max) && max > 0 ? max : 0;

                // The suggestion changes with every keystroke, and the control survives the rebuild that carries it.
                foreach (TextMeshProUGUI child in kept.GetComponentsInChildren<TextMeshProUGUI>(true))
                    if (child != null && child.gameObject.name == "input-ghost") WriteGhost(child, element, node.Style);

                // The control moved and may have changed size - most visibly when the phone turns - so the rectangle
                // its text clips to has to be recomputed. Nothing else maintains it: the clip lives on the
                // CanvasRenderer, which survives the rebuild along with the control.
                ComputedStyle s = node.Style;
                Rect? clip = InputClip(node, absX, absY,
                                       s.Padding.Left.Resolve(node.Width) + s.BorderWidth.Left.Resolve(node.Width),
                                       s.Padding.Right.Resolve(node.Width) + s.BorderWidth.Right.Resolve(node.Width),
                                       s.Padding.Top.Resolve(node.Width) + s.BorderWidth.Top.Resolve(node.Width),
                                       s.Padding.Bottom.Resolve(node.Width) + s.BorderWidth.Bottom.Resolve(node.Width));

                ClipTo(field.textComponent != null ? field.textComponent.TryCast<TextMeshProUGUI>() : null, clip);
                ClipTo(field.placeholder != null ? field.placeholder.TryCast<TextMeshProUGUI>() : null, clip);
            }

            return kept;
        }

        /// <summary>
        /// Put the inline suggestion in place: the typed text made invisible, then the part that would be added.
        ///
        /// `data-ghost` holds only the REMAINDER - a page that has worked out `give` from `gi` sets "ve". The typed
        /// text is read back from the element so the two cannot disagree about where the visible part starts.
        ///
        /// The typed run goes inside noparse, because a player typing `give &lt;item&gt;` would otherwise watch their
        /// argument disappear into a tag that does not exist.
        /// </summary>
        private static void WriteGhost(TextMeshProUGUI ghost, AngleSharp.Dom.IElement element, ComputedStyle s)
        {
            if (ghost == null) return;

            string rest = element.GetAttribute("data-ghost") ?? "";
            if (rest.Length == 0) { ghost.text = ""; return; }

            string typed = element.GetAttribute("value") ?? "";

            RgbaColor colour = s.GhostColor ?? new RgbaColor(s.Color.R, s.Color.G, s.Color.B, s.Color.A * 0.45f);
            ghost.color = new Color(colour.R, colour.G, colour.B, colour.A);

            ghost.text = typed.Length > 0
                ? "<color=#00000000><noparse>" + typed + "</noparse></color>" + rest
                : rest;
        }

        /// <summary>Keep the horizontal alignment, move the line to the vertical middle.</summary>
        private static void CentreVertically(TextMeshProUGUI tmp)
        {
            tmp.alignment = tmp.alignment switch
            {
                TextAlignmentOptions.Top => TextAlignmentOptions.Center,
                TextAlignmentOptions.TopRight => TextAlignmentOptions.Right,
                TextAlignmentOptions.TopLeft => TextAlignmentOptions.Left,
                _ => tmp.alignment,
            };
        }

        private static void PaintInput(LayoutNode node, RectTransform box, bool multiline, float absX, float absY)
        {
            ComputedStyle s = node.Style;
            var element = (AngleSharp.Dom.IElement)node.Tag;

            float padLeft = s.Padding.Left.Resolve(node.Width) + s.BorderWidth.Left.Resolve(node.Width);
            float padRight = s.Padding.Right.Resolve(node.Width) + s.BorderWidth.Right.Resolve(node.Width);
            float padTop = s.Padding.Top.Resolve(node.Width) + s.BorderWidth.Top.Resolve(node.Width);
            float padBottom = s.Padding.Bottom.Resolve(node.Width) + s.BorderWidth.Bottom.Resolve(node.Width);

            RectTransform viewport = UiFactory.Rect("input-viewport", box);
            UiFactory.Stretch(viewport, top: padTop, right: padRight, bottom: padBottom, left: padLeft);

            // No RectMask2D here either - see BuildScrollArea for why it cannot survive a rotated panel. The text and
            // the placeholder clip to the control's own content box instead, so overtyping still stops at the edge.
            Rect? clip = InputClip(node, absX, absY, padLeft, padRight, padTop, padBottom);

            RectTransform textRect = UiFactory.Rect("input-text", viewport);
            UiFactory.Stretch(textRect);
            var text = textRect.gameObject.AddComponent<TextMeshProUGUI>();
            TmpMeasure.Apply(text, s);
            text.text = "";
            ClipTo(text, clip);

            RectTransform placeholderRect = UiFactory.Rect("input-placeholder", viewport);
            UiFactory.Stretch(placeholderRect);
            // `::placeholder` when the page styled one, the field's own type faded when it did not. Faded rather
            // than a colour of our own: a hint has to read as the same text the player is about to replace, and
            // 45% is where every shell in the game already puts it.
            ComputedStyle hint = node.PlaceholderStyle ?? s;

            var placeholder = placeholderRect.gameObject.AddComponent<TextMeshProUGUI>();
            TmpMeasure.Apply(placeholder, hint);
            placeholder.text = element.GetAttribute("placeholder") ?? "";
            placeholder.color = node.PlaceholderStyle != null
                ? new Color(hint.Color.R, hint.Color.G, hint.Color.B, hint.Color.A)
                : new Color(s.Color.R, s.Color.G, s.Color.B, s.Color.A * 0.45f);
            ClipTo(placeholder, clip);

            // The inline suggestion, drawn behind the caret in the field's own font.
            //
            // Its own text leaf rather than something written into the field: the field's text is what the player
            // typed and what Enter submits, and a suggestion pushed in there would be both. Laid out by TMP instead
            // of positioned by hand - it holds the typed text in full, made invisible with an alpha-zero colour tag,
            // so the visible part starts exactly where the typing stops. No measuring, and nothing to drift.
            RectTransform ghostRect = UiFactory.Rect("input-ghost", viewport);
            UiFactory.Stretch(ghostRect);
            var ghost = ghostRect.gameObject.AddComponent<TextMeshProUGUI>();
            TmpMeasure.Apply(ghost, s);
            ghost.richText = true;
            ghost.raycastTarget = false;
            ClipTo(ghost, clip);
            WriteGhost(ghost, element, s);

            // A one-line field centres its line between the top and bottom padding, the way a browser draws an
            // `<input>`. The cascade picks TMP's top-aligned family for a box that is not a centred flex box, so a
            // field taller than its font showed the text glued to its top edge.
            if (!multiline)
            {
                CentreVertically(text);
                CentreVertically(placeholder);
                CentreVertically(ghost);
            }

            var field = box.gameObject.AddComponent<TMP_InputField>();
            field.textViewport = viewport;
            field.textComponent = text;
            field.placeholder = placeholder;
            field.lineType = multiline ? TMP_InputField.LineType.MultiLineNewline : TMP_InputField.LineType.SingleLine;
            field.text = element.GetAttribute("value") ?? "";
            field.interactable = !element.HasAttribute("disabled");
            field.richText = false;

            if (int.TryParse(element.GetAttribute("maxlength"), out int max) && max > 0)
                field.characterLimit = max;

            // TMP selects the whole text when a field takes focus, so the next character typed REPLACES everything -
            // which reads as "the field wipes itself every time I click back into it". Web inputs place the caret and
            // keep the text, so do that. resetOnDeActivation goes the same way: clicking a button elsewhere on the page
            // must not roll the field back to what it held when it was last focused.
            field.onFocusSelectAll = false;
            field.resetOnDeActivation = false;

            // The caret has its own colour and is invisible unless told to follow the text. Width 0 would hide it too.
            //
            // Both are stylable. `caret-color` is standard CSS and defaults to the text colour, which is what a form
            // field wants. `-s1-caret-width` has no standard equivalent and is the whole difference between a text
            // cursor and the block a terminal draws: set it to one character cell and the caret covers a glyph.
            RgbaColor caret = s.CaretColor ?? s.Color;

            field.customCaretColor = true;
            field.caretColor = new Color(caret.R, caret.G, caret.B, 1f);
            field.caretWidth = Math.Max(1, (int)Math.Round(s.CaretWidth));
            field.caretBlinkRate = 1.5f;
            field.selectionColor = new Color(0.369f, 0.416f, 0.824f, 0.5f);

            // TMP_InputField builds its caret object in OnEnable, and OnEnable runs the instant AddComponent returns -
            // at which point textComponent is still null, so it silently builds nothing and the field has no caret for
            // the rest of its life. Cycling `enabled` runs OnEnable again, now with everything wired up.
            field.enabled = false;
            field.enabled = true;

            // Captured now, not read at event time: by the time a key is pressed another view may have rendered,
            // and a shared field would send this app's keystrokes to that one's script.
            Action<AngleSharp.Dom.IElement, string> changed = _inputChanged;
            Action<AngleSharp.Dom.IElement, string> submitted = _inputSubmitted;

            // Enter. TMP raises onSubmit for exactly that, which is why the engine does not need a general key
            // listener to make the one keystroke every form actually depends on work. onEndEdit would be wrong here:
            // it also fires when the field merely loses focus, so clicking away would send the message.
            field.onSubmit.AddListener((UnityEngine.Events.UnityAction<string>)(v =>
            {
                try { submitted?.Invoke(element, v); }
                catch (Exception e) { Core.Log?.Warning("submit handler failed: " + e.Message); }
            }));

            field.onSelect.AddListener((UnityEngine.Events.UnityAction<string>)(_ => SetTyping(true)));
            field.onDeselect.AddListener((UnityEngine.Events.UnityAction<string>)(_ => SetTyping(false)));

            RejectLeadingCharacters(field, element.GetAttribute("data-reject-first"));

            // Mirroring every keystroke onto the element is what makes `el.value` work from script AND what lets a
            // rebuild restore the text: the DOM, not the Unity component, is the source of truth for what was typed.
            field.onValueChanged.AddListener((UnityEngine.Events.UnityAction<string>)(v =>
            {
                if (_writingValue) return;

                try { changed?.Invoke(element, v); }
                catch (Exception e) { Core.Log?.Warning("input handler failed: " + e.Message); }
            }));

            if (_inputs != null) _inputs[element] = field;
        }

        /// <summary>
        /// Refuse a set of characters at the very front of a field: <c>data-reject-first="^`´~"</c>.
        ///
        /// This exists for one problem, and it is a problem no page can solve for itself. A key that opens an app is
        /// often a DEAD KEY - `^` on German and Swiss layouts is the usual one - and a dead key emits nothing when
        /// pressed and then delivers its mark a moment later, into the field the app just focused. The player sees
        /// `^help` and never typed the caret.
        ///
        /// REFUSED, NOT DELETED, and that distinction is the whole feature. TMP asks this before inserting and drops
        /// the character when the answer is 0, so nothing is written and no caret needs repairing. Taking the mark
        /// out afterwards cannot be made to work: caret positions are mapped through the RENDERED text, so a field
        /// rewritten behind TMP's back pulls the caret back onto the old string and the next keystroke lands at the
        /// front - which turns `give` into `iveg`.
        ///
        /// Position 0 only. A mark anywhere else is somebody's argument, not the key that opened the app.
        /// </summary>
        private static void RejectLeadingCharacters(TMP_InputField field, string rejected)
        {
            if (field == null || string.IsNullOrEmpty(rejected)) return;

            string marks = rejected;

            try
            {
                // Converted rather than assigned: OnValidateInput is an Il2Cpp delegate and a managed method group
                // cannot be handed to it. Assigning also REPLACES TMP's own validator, which is fine here because
                // the field leaves characterValidation at None.
                field.onValidateInput = Il2CppInterop.Runtime.DelegateSupport
                    .ConvertDelegate<TMP_InputField.OnValidateInput>(
                        (Func<string, int, char, char>)((text, index, added) =>
                            index == 0 && marks.IndexOf(added) >= 0 ? '\0' : added));
            }
            catch (Exception e)
            {
                Core.Log?.Warning("data-reject-first could not be installed: " + e.Message);
            }
        }

        /// <summary>
        /// Put the caret after the text the page just wrote.
        ///
        /// A browser does this when script assigns <c>input.value</c>, and without it a page that completes a word
        /// for the player leaves the caret wherever it was - so typing the arguments after an accepted completion
        /// inserts them into the middle of the command.
        ///
        /// Two things make this fiddly, and both are load-bearing. The label is forced first: both cursors are
        /// mapped through <c>textInfo.characterInfo</c>, which describes the RENDERED text, and right after the
        /// assignment that is still the old, shorter string - so TMP clamps everything set here back onto it. And
        /// all six positions are set, because a TMP_InputField keeps the caret twice: <c>caretPosition</c> is where
        /// the bar is drawn and <c>stringPosition</c> is where the next character goes. Setting only the visible one
        /// leaves the field looking right and typing wrong, which turns `give` into `iveg`.
        /// </summary>
        private static void PutCaretAtEnd(TMP_InputField field)
        {
            try
            {
                int at = field.text?.Length ?? 0;

                field.ForceLabelUpdate();

                field.caretPosition = at;
                field.selectionAnchorPosition = at;
                field.selectionFocusPosition = at;
                field.stringPosition = at;
                field.selectionStringAnchorPosition = at;
                field.selectionStringFocusPosition = at;
            }
            catch (Exception e)
            {
                Core.Log?.Warning("could not move the caret to the end: " + e.Message);
            }
        }

        private static void SetTyping(bool typing)
        {
            try { Il2CppScheduleOne.GameInput.IsTyping = typing; }
            catch (Exception e) { Core.Log?.Warning("IsTyping toggle failed: " + e.Message); }
        }

        /// <summary>
        /// Drop keyboard focus and put the game's typing flag back, whatever is holding it.
        ///
        /// Called when a page leaves the screen. A field only fires onDeselect when something else takes the
        /// selection, and nothing does when the whole container is switched off - so the flag it raised stays
        /// raised, and a raised flag means the player cannot move and no key reaches the game. Deselecting first is
        /// what makes the field's own handler run; clearing the flag afterwards covers the case where it did not.
        /// </summary>
        internal static void ReleaseKeyboard()
        {
            try
            {
                UnityEngine.EventSystems.EventSystem events = UnityEngine.EventSystems.EventSystem.current;
                if (events != null && events.currentSelectedGameObject != null) events.SetSelectedGameObject(null);
            }
            catch (Exception e)
            {
                Core.Log?.Warning("could not drop keyboard focus: " + e.Message);
            }

            SetTyping(false);
        }

        private static bool IsImage(LayoutNode node) =>
            node.Tag is AngleSharp.Dom.IElement element
            && element.LocalName.Equals("img", StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// Draw an <c>&lt;img&gt;</c>: the file named by <c>src</c>, resolved against the app's own bundle, inside the
        /// node's content box.
        ///
        /// The box is sized by CSS alone. The layout runs without Unity - it cannot open a PNG, so it cannot know a
        /// picture's intrinsic size the way a browser does. An image with no width and height is therefore a box of
        /// nothing, which is why both are required rather than optional.
        ///
        /// The aspect ratio IS preserved inside whatever box you give it, so stating one dimension and a matching
        /// other is enough; a wrong pair letterboxes rather than stretching.
        /// </summary>
        private static void PaintImage(LayoutNode node, RectTransform box)
        {
            var element = (AngleSharp.Dom.IElement)node.Tag;
            string src = element.GetAttribute("src") ?? "";

            Sprite sprite = ImageCache.Get(_bundle, _appId, src);
            if (sprite == null) return;

            ComputedStyle s = node.Style;
            float padLeft = s.Padding.Left.Resolve(node.Width) + s.BorderWidth.Left.Resolve(node.Width);
            float padRight = s.Padding.Right.Resolve(node.Width) + s.BorderWidth.Right.Resolve(node.Width);
            float padTop = s.Padding.Top.Resolve(node.Width) + s.BorderWidth.Top.Resolve(node.Width);
            float padBottom = s.Padding.Bottom.Resolve(node.Width) + s.BorderWidth.Bottom.Resolve(node.Width);

            RectTransform rect = UiFactory.Rect("img", box);
            UiFactory.Stretch(rect, top: padTop, right: padRight, bottom: padBottom, left: padLeft);

            var image = rect.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.raycastTarget = false;

            // `contain` keeps the aspect ratio inside the box, `fill` stretches to it, and `scale-down` is the
            // smaller of contain and the picture's own size - which never overflows either, so none of the three
            // needs the box to crop. `cover` and `none` do, and are refused in the cascade rather than here.
            image.preserveAspect = s.ObjectFit != ObjectFitKind.Fill
                                   && !(s.ObjectFit == ObjectFitKind.ScaleDown && FitsUnscaled(sprite, node, s));

            // `color` tints the picture, which is how a white glyph becomes any colour the stylesheet asks for -
            // the cheapest way to ship one image and use it on both a light and a dark bar.
            // Its opacity is the box's CanvasGroup, which already covers the picture.
            image.color = new Color(s.Color.R, s.Color.G, s.Color.B, s.Color.A);

            ClipTo(image, BoxRenderer.ActiveClip);
        }

        /// <summary>Whether the picture is already smaller than the box it was given - the case where
        /// `scale-down` means "leave it alone" rather than "shrink it to fit".</summary>
        private static bool FitsUnscaled(Sprite sprite, LayoutNode node, ComputedStyle s)
        {
            if (sprite == null) return false;

            Rect natural = sprite.rect;
            float contentW = node.Width - s.Padding.Left.Resolve(node.Width) - s.Padding.Right.Resolve(node.Width);
            float contentH = node.Height - s.Padding.Top.Resolve(node.Width) - s.Padding.Bottom.Resolve(node.Width);

            return natural.width <= contentW && natural.height <= contentH;
        }

        private static Il2CppTMPro.TextMeshProUGUI PaintText(LayoutNode node, RectTransform box,
                                                            float absX, float absY)
        {
            ComputedStyle s = node.Style;

            // The text sits inside the padding box; the box itself already carries background and border.
            float padLeft = s.Padding.Left.Resolve(node.Width) + s.BorderWidth.Left.Resolve(node.Width);
            float padRight = s.Padding.Right.Resolve(node.Width) + s.BorderWidth.Right.Resolve(node.Width);
            float padTop = s.Padding.Top.Resolve(node.Width) + s.BorderWidth.Top.Resolve(node.Width);
            float padBottom = s.Padding.Bottom.Resolve(node.Width) + s.BorderWidth.Bottom.Resolve(node.Width);

            // A word wider than its box hangs out of it rather than being cut - see TmpMeasure.WidenForWholeWords.
            // The measurement already worked out how far, and the text has to be given exactly that room here: hand
            // TMP the narrower content box instead and it would wrap where the measured height says it does not,
            // and the box would come out a line short.
            float overhang = float.IsNaN(node.TextWrapWidth)
                ? 0f
                : Math.Max(node.TextWrapWidth - (node.Width - padLeft - padRight), 0f);

            // The same argument downwards, and it is the one that bites hardest. A content box shorter than the text
            // it holds does not squeeze the line and does not clip it - TMP paints NOTHING, the entire run, silently.
            // One pixel of extra border is enough to reach that state, so a box that looked right yesterday can lose
            // its first line today with no CSS anyone can point at. Growing the rect back to what the line needs puts
            // the line where the measurement said it goes and leaves the cutting to whatever clips the box, which is
            // what `overflow` promises in the first place.
            //
            // Capped at ONE line, and that cap is the difference between a fix and a new bug. Growing the rect to
            // the full measured height would hand a three-line run to a two-line box, which is exactly the
            // truncation `overflow: hidden` asked for - and after a scroll event repaints the clips (see Reclip)
            // those extra lines have nothing holding them in. One line is all TMP needs before it stops refusing
            // to paint, so one line is all it gets.
            float ceiling = TmpMeasure.OneLine(s);
            float need = float.IsNaN(ceiling) ? node.TextHeight : Math.Min(node.TextHeight, ceiling);

            float dropBelow = float.IsNaN(need)
                ? 0f
                : Math.Max(need - (node.Height - padTop - padBottom), 0f);

            // Which edge gives way follows the alignment TmpMeasure.Apply picks, or the line would be centred on a
            // rectangle that is no longer the box: a centred label grows both ways and stays on the middle, a
            // top-aligned one keeps its top edge and spills downwards.
            bool middle = TmpMeasure.IsMiddleAligned(s);
            float growTop = middle ? dropBelow / 2f : 0f;
            float growBottom = middle ? dropBelow / 2f : dropBelow;

            RectTransform rt = UiFactory.Rect("text", box);
            UiFactory.Stretch(rt, top: padTop - growTop, right: padRight - overhang,
                              bottom: padBottom - growBottom, left: padLeft);

            var tmp = rt.gameObject.AddComponent<TextMeshProUGUI>();
            TmpMeasure.Apply(tmp, s);
            tmp.text = TmpMeasure.Content(node.Text, s);
            tmp.raycastTarget = false;

            // The leaf's OWN overflow, which nothing else applies. PaintNode returns here before it reaches the
            // clipping branch, so a text leaf that says `overflow: hidden` has never had a clip of its own - it did
            // not show, because the rect handed to TMP was the box and the spill had nowhere to go. Both directions
            // this method widens the rect now DO have somewhere to go, so the promise has to be kept here: hidden
            // means the line stops at the border, visible means it spills and the author can see that it did.
            //
            // `hidden` only, deliberately. A text leaf never gets a scroll area - PaintNode returns above the branch
            // that would build one - so clipping an `overflow: auto` leaf would cut text off with no viewport, no
            // bar and no wheel to reach the rest with. Unreachable text is worse than text that spills, and today it
            // spills. `hidden` is the one value where cutting is the whole request.
            Rect? clip = BoxRenderer.ActiveClip;
            if (NeedsClipping(node))
                clip = Narrow(ClipRectOf(box, node, absX, absY), clip);

            ClipTo(tmp, clip);
            return tmp;
        }

        /// <summary>
        /// The rectangle a form control's own text may occupy: its content box, further narrowed by whatever scroll
        /// area it happens to sit inside. Intersecting matters - a field in a scrolled list has to disappear with the
        /// row it belongs to, not keep drawing over the container's edge.
        /// </summary>
        private static Rect? InputClip(LayoutNode node, float absX, float absY,
                                       float padLeft, float padRight, float padTop, float padBottom)
        {
            Rect? own = ClipRectInCanvasSpace(absX + padLeft, absY + padTop,
                                              Math.Max(0f, node.Width - padLeft - padRight),
                                              Math.Max(0f, node.Height - padTop - padBottom));

            return Narrow(own, BoxRenderer.ActiveClip);
        }

        /// <summary>
        /// Clip one graphic to a canvas-space rectangle, the same way the box meshes are clipped.
        ///
        /// Safe to set by hand only because nothing else claims it: a MaskableGraphic resets its CanvasRenderer's
        /// clipping when it LOSES an ancestor RectMask2D, and Sideload no longer creates any. Passing null leaves the
        /// graphic unclipped, which is what an element outside every scroll area wants.
        /// </summary>
        private static void ClipTo(Graphic graphic, Rect? clip)
        {
            if (graphic == null) return;

            // maskable = false FIRST, and it is the load-bearing line.
            //
            // A MaskableGraphic recomputes its clipping whenever the hierarchy moves - which a ScrollRect does on
            // every scroll - and it looks for a RectMask2D to obey. Sideload creates none, but the phone's own app
            // container HAS one, and our content deliberately sits outside it while scrolled. The vanilla mask then
            // culled every image and every line of text the moment the list moved: the mugshots vanished and the
            // rows went blank, while the boxes stayed because they are drawn on Sideload's own material.
            //
            // Opting out of masking leaves the rectangle set below as the only clip, which is the one that is
            // actually right for this page.
            if (graphic is MaskableGraphic maskable) maskable.maskable = false;

            ClipMemory.Set(graphic.canvasRenderer, clip);
        }

        /// <summary>
        /// Give every renderer in a subtree back the clip it was painted with - each its own, so an `overflow: hidden`
        /// box inside a scrolled list keeps its narrower rectangle instead of taking the list's. A renderer the
        /// painter never clipped gets <paramref name="fallback"/>.
        /// </summary>
        internal static void Reassert(Transform root, Rect? fallback)
        {
            try { ClipMemory.Reassert(root, fallback, useFallback: true); }
            catch (Exception e) { Core.Log?.Msg("reassert skipped: " + e.Message); }
        }

        /// <summary>
        /// Give a whole page its clips back after it was switched off and on again, which is when uGUI takes them -
        /// see <see cref="ClipMemory"/>. Renderers the painter never clipped are left as they are.
        /// </summary>
        internal static void ReassertPage(Transform root)
        {
            try
            {
                int n = ClipMemory.Reassert(root, null, useFallback: false);
                if (Config.Preferences.LogPageBuilds) Core.Log?.Msg($"reasserted {n} clip(s) on show.");
            }
            catch (Exception e) { Core.Log?.Warning("reasserting the page's clips failed: " + e.Message); }
        }

        /// <summary>
        /// Reassert one clip rectangle over a whole subtree.
        ///
        /// Cheap enough for a scroll event: it walks the components once and writes two fields per graphic. Doing
        /// it any less often does not work - see the note where this is hooked up.
        /// </summary>
        private static void Reclip(Transform root, Rect? clip)
        {
            if (root == null) return;

            try
            {
                var graphics = root.GetComponentsInChildren<Graphic>(true);
                for (int i = 0; graphics != null && i < graphics.Length; i++) ClipTo(graphics[i], clip);

                // The box meshes are bare CanvasRenderers with no Graphic on them, so they need reaching directly.
                var renderers = root.GetComponentsInChildren<CanvasRenderer>(true);
                for (int i = 0; renderers != null && i < renderers.Length; i++)
                {
                    CanvasRenderer cr = renderers[i];
                    if (cr == null) continue;

                    ClipMemory.Set(cr, clip);
                }
            }
            catch (Exception e)
            {
                // Usually a page torn down mid-scroll, with nothing left to reassert.
                Core.Log?.Msg("reclip skipped: " + e.Message);
            }
        }

        /// <summary>
        /// Shrink every hit target inside a scroll area to the part of it that is actually visible.
        ///
        /// CLIPPING DOES NOT REACH THE POINTER. `CanvasRenderer.EnableRectClipping` is a rendering instruction and
        /// nothing more - uGUI decides what a click hit by raycasting Graphics, and the only thing that filters that
        /// is a component implementing ICanvasRaycastFilter, which is what RectMask2D is. This engine cannot use
        /// RectMask2D (it collapses on a rotated panel, see BuildScrollArea) and cannot implement the interface
        /// either (a Unity interface on a managed type is the unreliable virtual-override path this file already
        /// rules out for Graphic). So a row that scrolled out of view stayed perfectly clickable at wherever its
        /// rect had moved to - and once a page put fixed chrome above its list, "wherever" was on top of that
        /// chrome. The reported symptom: after scrolling, pressing the filters or the red action pressed a list row
        /// instead.
        ///
        /// The fix needs no interface: the hit target is a child stretched over its element, so insetting it is
        /// enough, and the visible band is a plain vertical range because this engine only scrolls vertically.
        /// Working in the content's own local space keeps it correct under rotation for free - the panel's rotation
        /// is above the content, so nothing here has to know about it.
        /// </summary>
        /// <summary>
        /// The name Interaction gives a hit target. Shared because <see cref="CullHitTargets"/> finds them by it -
        /// two spellings of the same string would leave the culling silently doing nothing.
        /// </summary>
        internal const string HitTargetName = "hit";

        private static void CullHitTargets(Transform content, RectTransform viewport)
        {
            if (content == null || viewport == null) return;

            try
            {
                var contentRect = content as RectTransform;
                if (contentRect == null) return;

                // The band of content the viewport is showing, measured down from the content's own top edge.
                float bandTop = contentRect.anchoredPosition.y;
                float bandBottom = bandTop + viewport.rect.height;

                var hits = content.GetComponentsInChildren<Image>(true);
                for (int i = 0; hits != null && i < hits.Length; i++)
                {
                    Image hit = hits[i];
                    if (hit == null || hit.gameObject.name != HitTargetName) continue;

                    RectTransform rt = hit.rectTransform;
                    var owner = rt.parent as RectTransform;
                    if (owner == null) continue;

                    float top = TopWithin(owner, content);
                    float height = owner.rect.height;

                    float visibleTop = Math.Max(top, bandTop);
                    float visibleBottom = Math.Min(top + height, bandBottom);

                    if (visibleBottom <= visibleTop)
                    {
                        // Entirely outside. Left in place with no raycast rather than resized to nothing, because a
                        // zero-height rect still answers a raycast exactly on its own edge.
                        hit.raycastTarget = false;
                        continue;
                    }

                    hit.raycastTarget = true;

                    // Stretched to the owner, so offsetMax.y is the inset from the top and offsetMin.y from the
                    // bottom. Both are zero for a row that is fully in view, which is the overwhelming majority.
                    rt.offsetMax = new Vector2(rt.offsetMax.x, -(visibleTop - top));
                    rt.offsetMin = new Vector2(rt.offsetMin.x, (top + height) - visibleBottom);
                }
            }
            catch
            {
                // Torn down mid-scroll. Nothing to cull and nothing worth logging.
            }
        }

        /// <summary>
        /// How far an element's top edge sits below the scroll content's top, in the content's own units.
        ///
        /// Every box in a painted page is placed with <see cref="UiFactory.PlaceFromTopLeft"/>, which encodes the
        /// CSS y as a negative anchoredPosition, so walking up and summing is exact rather than approximate.
        /// </summary>
        private static float TopWithin(RectTransform node, Transform content)
        {
            float y = 0f;

            for (RectTransform at = node; at != null && at.transform != content; at = at.parent as RectTransform)
            {
                y += -at.anchoredPosition.y;
                if (at.parent == null) break;
            }

            return y;
        }

        /// <summary>Nothing to draw when the box is fully transparent - skip the mesh instead of adding an invisible one.</summary>
        /// <summary>
        /// Write a new string into a box that is already on screen, without building anything.
        ///
        /// The one case that has to be cheap: a page with a clock in it changes one text node a second, and until
        /// this that rebuilt the entire page - every GameObject destroyed and made again, hover and press dropped
        /// with them. The caller has already proved the new text measures exactly as the old one did, so nothing
        /// can have moved and there is nothing else to do.
        ///
        /// Goes through <see cref="TmpMeasure.Content"/> like every other write, so the tab stops and the mono
        /// advance are applied the same way rather than a second time in a second place.
        /// </summary>
        internal static void Retext(PaintedBox box, string text)
        {
            if (box.Text == null || box.Node == null) return;

            box.Node.Text = text;
            box.Text.text = TmpMeasure.Content(text, box.Node.Style);
        }

        /// <summary>The child a box's outline ring is drawn into. Named so a repaint finds the one it made last
        /// time instead of stacking a second ring on top of it.</summary>
        private const string OutlineName = "outline";

        /// <summary>
        /// The `outline` ring: a border drawn OUTSIDE the box, in its own child, taking no room.
        ///
        /// Its own child because it is bigger than the box it belongs to, and a box's mesh is built to the box's
        /// own rectangle. First child, so it sits above the fill and below everything the element contains - which
        /// is where a ring round the outside belongs, and it raycasts against nothing either way.
        ///
        /// A square box gets a square ring. Following the border radius is right when there IS one, and adding the
        /// offset to a zero radius would round the corners of a box whose corners are not round.
        /// </summary>
        private static void PaintOutline(RectTransform rt, ComputedStyle s, float width, float height)
        {
            if (rt == null) return;

            RectTransform ring = null;
            for (int i = 0; i < rt.childCount; i++)
            {
                Transform child = rt.GetChild(i);
                if (child != null && child.gameObject.name == OutlineName) { ring = child.TryCast<RectTransform>(); break; }
            }

            if (s == null || s.OutlineWidth <= 0f || s.OutlineColor.IsTransparent)
            {
                // A style change can take the ring away - :focus-visible ends when the caret moves on - and a ring
                // nobody removes stays on screen for the rest of the page's life.
                if (ring != null) UnityEngine.Object.Destroy(ring.gameObject);
                return;
            }

            float grow = s.OutlineOffset + s.OutlineWidth;

            if (ring == null)
            {
                ring = UiFactory.Rect(OutlineName, rt);
                ring.SetAsFirstSibling();
            }

            UiFactory.PlaceFromTopLeft(ring, -grow, -grow, width + 2f * grow, height + 2f * grow);

            var clear = new Color(0f, 0f, 0f, 0f);
            var visual = new BoxVisual
            {
                FillTL = clear, FillTR = clear, FillBR = clear, FillBL = clear,
                ShadowColor = clear,
                BorderColor = ToColor(s.OutlineColor),
                RadiusTL = Ring(s.BorderRadius.TopLeft, grow),
                RadiusTR = Ring(s.BorderRadius.TopRight, grow),
                RadiusBR = Ring(s.BorderRadius.BottomRight, grow),
                RadiusBL = Ring(s.BorderRadius.BottomLeft, grow),
            };

            // Four strips when the corners are square, the shader's ring when they are not - the same choice
            // ToVisual makes, and for the same reason: over a transparent fill there is nothing for the ring to
            // modulate, so a squared one would draw nothing at all.
            bool squared = visual.RadiusTL <= 0f && visual.RadiusTR <= 0f
                        && visual.RadiusBR <= 0f && visual.RadiusBL <= 0f;

            if (squared)
            {
                visual.EdgeTop = visual.EdgeRight = visual.EdgeBottom = visual.EdgeLeft = s.OutlineWidth;
                visual.SetEdgeColors(visual.BorderColor);
            }
            else
                visual.BorderWidth = s.OutlineWidth;

            BoxRenderer.Paint(ring, visual, ring.rect.width, ring.rect.height);
        }

        private static float Ring(float radius, float grow) => radius > 0f ? Math.Max(0f, radius + grow) : 0f;

        private static bool Paints(ComputedStyle s) =>
            !s.BackgroundColor.IsTransparent
            || s.HasGradient
            || (s.HasShadow && !s.ShadowColor.IsTransparent)
            || (!s.BorderColor.IsTransparent && MaxBorder(s) > 0f);

        private static float MaxBorder(ComputedStyle s) =>
            Math.Max(Math.Max(s.BorderWidth.Top.Resolve(0f), s.BorderWidth.Right.Resolve(0f)),
                     Math.Max(s.BorderWidth.Bottom.Resolve(0f), s.BorderWidth.Left.Resolve(0f)));

        /// <summary>The colour most of the four sides share; on a tie, the first of them in CSS order.</summary>
        private static Color SharedColour(Color top, Color right, Color bottom, Color left)
        {
            Color[] sides = { top, right, bottom, left };
            Color best = top;
            int bestCount = 0;

            foreach (Color candidate in sides)
            {
                int count = 0;
                foreach (Color other in sides) if (other == candidate) count++;
                if (count > bestCount) { best = candidate; bestCount = count; }
            }

            return best;
        }

        internal static BoxVisual ToVisual(ComputedStyle s, float width, float height)
        {
            Color fill = ToColor(s.BackgroundColor);

            var visual = new BoxVisual
            {
                FillTL = fill, FillTR = fill, FillBR = fill, FillBL = fill,
                RadiusTL = s.BorderRadius.TopLeft,
                RadiusTR = s.BorderRadius.TopRight,
                RadiusBR = s.BorderRadius.BottomRight,
                RadiusBL = s.BorderRadius.BottomLeft,
                HasShadow = s.HasShadow && !s.ShadowColor.IsTransparent,
                ShadowOffsetX = s.ShadowOffsetX,
                ShadowOffsetY = s.ShadowOffsetY,
                ShadowBlur = s.ShadowBlur,
                ShadowColor = ToColor(s.ShadowColor),
            };

            // A border of equal width all round is the shader's rounded ring, which follows the corner radii. Anything
            // else - the single hairline under a list row, say - becomes solid edge quads instead, because the ring is
            // one number in the vertex payload and cannot describe four different widths.
            float top = SnapBorder(s.BorderWidth.Top.Resolve(width)), right = SnapBorder(s.BorderWidth.Right.Resolve(width));
            float bottom = SnapBorder(s.BorderWidth.Bottom.Resolve(width)), left = SnapBorder(s.BorderWidth.Left.Resolve(width));

            bool uniform = top == right && right == bottom && bottom == left;

            /*
              A SQUARE UNIFORM BORDER OVER A TRANSPARENT FILL IS DRAWN AS FOUR STRIPS, which give an exact hairline
              on each side rather than an antialiased ring rounded to nothing.

              The reason the distinction was found is worth keeping: a quad whose four vertex colours are fully
              transparent never reaches the fragment shader, and the ring travels in that same quad - so an outlined
              chip with no background drew nothing at all, which is how an app shipped with `border: 1px solid` on
              its state chips and no outline anywhere on screen. That is now handled where it belongs, in
              BoxRenderer, by giving such a quad one step of alpha; a rounded transparent box therefore draws its
              ring, corners and all.
            */
            bool fillCarriesTheRing = !s.BackgroundColor.IsTransparent || s.HasGradient;
            bool squared = s.BorderRadius.TopLeft <= 0f && s.BorderRadius.TopRight <= 0f
                        && s.BorderRadius.BottomRight <= 0f && s.BorderRadius.BottomLeft <= 0f;

            SideColors colours = s.BorderColor;
            Color cTop = ToColor(colours.Top), cRight = ToColor(colours.Right);
            Color cBottom = ToColor(colours.Bottom), cLeft = ToColor(colours.Left);

            if (uniform && colours.IsUniform && (fillCarriesTheRing || !squared))
            {
                visual.BorderWidth = top;
                visual.BorderColor = cTop;
            }
            else if (uniform && !squared)
            {
                /*
                  ONE WIDTH, ROUNDED CORNERS, SIDES IN DIFFERENT COLOURS. The ring is one colour in the vertex payload,
                  and square edge quads alone would poke out past the curves. So the ring draws the whole rounded
                  border in the colour most sides share, and an edge quad repaints each side that differs along its
                  straight run only. The corners stay in the shared colour, where a browser would split each one
                  between its two sides.
                */
                Color ring = SharedColour(cTop, cRight, cBottom, cLeft);
                visual.BorderWidth = top;
                visual.BorderColor = ring;
                visual.EdgesClearCorners = true;

                if (cTop != ring) { visual.EdgeTop = top; visual.EdgeTopColor = cTop; }
                if (cRight != ring) { visual.EdgeRight = right; visual.EdgeRightColor = cRight; }
                if (cBottom != ring) { visual.EdgeBottom = bottom; visual.EdgeBottomColor = cBottom; }
                if (cLeft != ring) { visual.EdgeLeft = left; visual.EdgeLeftColor = cLeft; }
            }
            else
            {
                visual.EdgeTop = top;
                visual.EdgeRight = right;
                visual.EdgeBottom = bottom;
                visual.EdgeLeft = left;
                visual.EdgeTopColor = cTop;
                visual.EdgeRightColor = cRight;
                visual.EdgeBottomColor = cBottom;
                visual.EdgeLeftColor = cLeft;
            }

            if (s.HasGradient) ApplyGradient(ref visual, s, width, height);

            // No opacity here: that is the CanvasGroup ApplyOpacity puts on the box, which fades the fill together
            // with the text and children. Fading the fill as well would apply it twice.
            return visual;
        }

        /// <summary>
        /// Evaluates the gradient at the four corners. Because a linear gradient is an affine function of position and
        /// bilinear interpolation reproduces affine functions exactly, the rasteriser then draws the true gradient -
        /// no per-pixel work, no texture.
        /// </summary>
        private static void ApplyGradient(ref BoxVisual visual, ComputedStyle s, float width, float height)
        {
            // CSS angles: 0deg points up, 90deg right, 180deg down. Screen y grows downwards.
            float radians = s.GradientAngleDeg * (float)Math.PI / 180f;
            var dir = new Vector2((float)Math.Sin(radians), -(float)Math.Cos(radians));

            float halfSpan = (Math.Abs(width * dir.x) + Math.Abs(height * dir.y)) * 0.5f;
            if (halfSpan < 0.001f) halfSpan = 0.001f;

            Color from = ToColor(s.GradientFrom);
            Color to = ToColor(s.GradientTo);

            Color At(float x, float y)
            {
                float projection = x * dir.x + y * dir.y;
                float t = Math.Clamp((projection + halfSpan) / (2f * halfSpan), 0f, 1f);
                return Color.Lerp(from, to, t);
            }

            float hw = width * 0.5f, hh = height * 0.5f;
            visual.FillTL = At(-hw, -hh);
            visual.FillTR = At(hw, -hh);
            visual.FillBR = At(hw, hh);
            visual.FillBL = At(-hw, hh);
        }

        private static Color ToColor(RgbaColor c) => new Color(c.R, c.G, c.B, c.A);


        private static string NameOf(LayoutNode node, int depth)
        {
            if (node.Tag is AngleSharp.Dom.IElement element)
            {
                string id = element.GetAttribute("id");
                return string.IsNullOrEmpty(id) ? element.LocalName : element.LocalName + "#" + id;
            }
            return "node" + depth;
        }

        /// <summary>
        /// Round a border width up to a whole number of DEVICE pixels.
        ///
        /// The panel draws css pixels at about 1.64 device pixels, so a 1px border lands on 1.64 of them: it is
        /// antialiased across two rows and each row gets a fraction of the colour. In a browser the same declaration
        /// is one crisp row. The visible result is a hairline that reads on a design and disappears in the game -
        /// an outlined button whose label ends up floating with no button around it, which is exactly how this was
        /// found.
        ///
        /// Snapping the WIDTH rather than the position is enough because every border here is drawn from the box
        /// edge inwards. The floor of one device pixel keeps a sub-pixel border visible instead of letting it round
        /// away to nothing; a zero width still means "no border" and is passed through untouched.
        /// </summary>
        internal static float SnapBorder(float cssWidth)
        {
            if (cssWidth <= 0f) return 0f;
            float scale = CssToDevice;
            if (scale <= 0f) return cssWidth;
            float devicePixels = Mathf.Max(1f, Mathf.Round(cssWidth * scale));
            return devicePixels / scale;
        }

        /// <summary>How many device pixels one css pixel covers, published by the view that is currently painting.
        /// One number for the whole pass - every box in a page is drawn at the same scale.</summary>
        internal static float CssToDevice = 1f;
    }
}
