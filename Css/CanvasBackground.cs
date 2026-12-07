using AngleSharp.Dom;

namespace Sideload.Css
{
    /// <summary>
    /// The rule that colours the whole screen: background propagation from the root element to the canvas.
    ///
    /// In a browser the background of &lt;html&gt; is not painted on the &lt;html&gt; box - it covers the whole canvas,
    /// the viewport included. When &lt;html&gt; has none, the background of &lt;body&gt; takes its place, and &lt;body&gt;
    /// itself then paints nothing (CSS Backgrounds 3, section 2.11.2). That is why `body { background: #222 }` turns
    /// the whole window dark even on a page with three lines of text.
    ///
    /// Here the rendered root is &lt;body&gt;, and its height follows its content, as `height: auto` means anywhere.
    /// Without this rule a short page painted its background only as far as its last line, and the game world showed
    /// through the rest of the phone screen.
    /// </summary>
    internal static class CanvasBackground
    {
        /// <summary>
        /// The background to paint under the whole viewport, or null when neither &lt;html&gt; nor &lt;body&gt; has one.
        /// A background taken from &lt;body&gt; is removed from &lt;body&gt;, so a translucent colour is not painted twice.
        /// </summary>
        internal static ComputedStyle Take(IElement body, Dictionary<IElement, ComputedStyle> styles)
        {
            if (body == null || styles == null) return null;

            IElement html = body.Owner?.DocumentElement;
            ComputedStyle source = WithBackground(styles, html);
            bool fromBody = false;
            if (source == null && body != html)
            {
                source = WithBackground(styles, body);
                fromBody = source != null;
            }
            if (source == null) return null;

            var canvas = new ComputedStyle
            {
                BackgroundColor = source.BackgroundColor,
                HasGradient = source.HasGradient,
                GradientFrom = source.GradientFrom,
                GradientTo = source.GradientTo,
                GradientAngleDeg = source.GradientAngleDeg,
            };

            if (fromBody)
            {
                source.BackgroundColor = RgbaColor.Transparent;
                source.HasGradient = false;
            }

            return canvas;
        }

        private static ComputedStyle WithBackground(Dictionary<IElement, ComputedStyle> styles, IElement element) =>
            element != null && styles.TryGetValue(element, out ComputedStyle s) && s != null
            && (!s.BackgroundColor.IsTransparent || s.HasGradient)
                ? s : null;
    }
}
