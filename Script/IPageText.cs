namespace Sideload.Script
{
    /// <summary>
    /// What the script engine needs from a page's translations: the language code and the lookup. Kept apart from
    /// the bundle-reading implementation (<c>PageText</c> in Host/) so the engine stays free of Unity and the game.
    /// </summary>
    internal interface IPageText
    {
        /// <summary>Two-letter code of the language the page is shown in ("en", "de", "ja", ...).</summary>
        string Language { get; }

        /// <summary>The translation of an English text, or the text itself when there is none.</summary>
        string T(string english);
    }
}
