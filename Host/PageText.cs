using AngleSharp.Dom;
using DooDesch.Localization;
using Sideload.Bundle;
using Sideload.Script;

namespace Sideload.Host
{
    /// <summary>
    /// One page's translations, in the player's language.
    ///
    /// The page ships <c>Localization/&lt;code&gt;.json</c> in its bundle: the English text as key, the translation as
    /// value - the same files and the same format a DooDesch mod uses for its C# text, so one translation pipeline
    /// serves both. A player overrides or adds a language through <c>Mods/&lt;appId&gt;/Localization/&lt;code&gt;.json</c>,
    /// the same override path every other bundle file has.
    ///
    /// The language is the game's own setting (0.4.8 and newer), else the OS language, decided by the shared L10n.
    /// English needs no file: a missing file or a missing line shows the English text, so a page without any
    /// translations behaves exactly as before.
    /// </summary>
    internal sealed class PageText : IPageText
    {
        private const string Folder = "Localization/";
        private const string Attribute = "data-l10n";

        private static readonly Dictionary<string, string> NoTable = new(StringComparer.Ordinal);

        private readonly string _appId;
        private readonly AppBundle _bundle;
        private Dictionary<string, string> _table = NoTable;

        internal PageText(string appId, AppBundle bundle)
        {
            _appId = appId;
            _bundle = bundle;
            Load(L10n.Language);
        }

        /// <summary>Two-letter code of the language the page is shown in ("en", "de", "ja", ...).</summary>
        public string Language { get; private set; } = "en";

        /// <summary>
        /// Picks up a language switch. True when the language changed and the page has to be translated again.
        /// Cheap enough for every frame: L10n asks the game at most once a second.
        /// </summary>
        internal bool Refresh()
        {
            string now = L10n.Language;
            if (now == Language) return false;

            Load(now);
            return true;
        }

        /// <summary>The translation of an English text, or the text itself when there is none.</summary>
        public string T(string english)
        {
            if (english == null) return null;
            return _table.TryGetValue(english, out string text) && !string.IsNullOrEmpty(text) ? text : english;
        }

        /// <summary>
        /// Translates every element marked <c>data-l10n</c>. The English text is moved into the attribute on the first
        /// pass, so a later language switch still knows the key after the visible text has been replaced.
        /// Inputs and text areas translate their placeholder; other elements their text, and only when they hold no
        /// child elements, because replacing the text of a parent would delete its children.
        /// Returns how many texts changed.
        /// </summary>
        internal int Apply(IDocument document)
        {
            if (document == null) return 0;

            int changed = 0;
            foreach (IElement element in document.QuerySelectorAll("[" + Attribute + "]"))
            {
                bool field = element.LocalName == "input" || element.LocalName == "textarea";
                string key = element.GetAttribute(Attribute);
                if (string.IsNullOrEmpty(key))
                {
                    key = field ? element.GetAttribute("placeholder") : element.TextContent?.Trim();
                    if (string.IsNullOrEmpty(key))
                    {
                        Core.Log?.Warning($"{_appId}: <{element.LocalName} {Attribute}> has no text to translate - skipped.");
                        continue;
                    }
                    element.SetAttribute(Attribute, key);
                }

                string text = T(key);
                if (field)
                {
                    if (element.GetAttribute("placeholder") == text) continue;
                    element.SetAttribute("placeholder", text);
                }
                else
                {
                    if (element.ChildElementCount > 0)
                    {
                        Core.Log?.Warning($"{_appId}: <{element.LocalName} {Attribute}=\"{key}\"> has child elements - "
                                          + "put the attribute on the element that holds only the text. Skipped.");
                        continue;
                    }
                    if (element.TextContent == text) continue;
                    element.TextContent = text;
                }
                changed++;
            }

            document.DocumentElement?.SetAttribute("lang", Language);
            return changed;
        }

        private void Load(string language)
        {
            Language = string.IsNullOrEmpty(language) ? "en" : language;
            _table = NoTable;

            string path = Folder + Language + ".json";
            string json = _bundle?.ReadText(path);
            if (json == null)
            {
                if (Language != "en")
                    Core.Log?.Msg($"{_appId}: language {Language}, no {path} - English text.");
                return;
            }

            try
            {
                _table = MiniJson.ParseObject(json);
                Core.Log?.Msg($"{_appId}: language {Language}, {_table.Count} line(s) from {path}.");
            }
            catch (Exception e)
            {
                Core.Log?.Error($"{_appId}: {path} could not be read, showing English text: {e.Message}");
            }
        }
    }
}
