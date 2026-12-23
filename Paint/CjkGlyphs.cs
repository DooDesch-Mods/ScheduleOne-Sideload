using System;
using System.Collections.Generic;
using System.IO;
using DooDesch.Localization;
using Il2CppTMPro;
using UnityEngine;

namespace Sideload.Paint
{
    /// <summary>
    /// Japanese and Chinese characters for every TextMeshPro text in the game.
    ///
    /// Game 0.4.7 ships no face with these characters, so a translated text draws as a row of boxes. Windows carries faces
    /// for both, and TMP builds an asset straight from the file, as <see cref="TextSupport"/> does for the monospace face.
    /// The asset goes to the end of TMP's global fallback list: TMP asks it only for a character that neither the text's own
    /// face nor a fallback of the game has. That reaches phone pages and the texts other mods put into the game alike.
    ///
    /// <para>One face per language, because the same code point is drawn differently in Japanese and in Chinese. Nothing is
    /// read or built while the language is another one.</para>
    /// </summary>
    internal static class CjkGlyphs
    {
        // A page of Chinese holds a few hundred different characters; at 48 px about 1300 fit into one atlas, and TMP adds
        // another atlas when that one is full.
        private const int SamplingPoint = 48;
        private const int Padding = 5;
        private const int AtlasSize = 2048;

        // File names under the system font folder, in the order they are tried.
        private static readonly Dictionary<string, string[]> Files = new(StringComparer.Ordinal)
        {
            ["ja"] = new[] { "YuGothM.ttc", "meiryo.ttc", "msgothic.ttc" },
            ["zh"] = new[] { "msyh.ttc", "simhei.ttf", "simsun.ttc" },
        };

        private static readonly Dictionary<string, TMP_FontAsset> Built = new(StringComparer.Ordinal);

        private static string _language;

        /// <summary>Follows the language. Cheap enough for every frame: L10n asks the game at most once a second.</summary>
        internal static void Tick()
        {
            string now = L10n.Language;
            if (now == _language) return;
            _language = now;

            if (!Files.TryGetValue(now, out string[] files)) return;

            try
            {
                if (!Built.TryGetValue(now, out TMP_FontAsset face))
                {
                    // A null is kept as well, so a machine without the fonts is asked and warned once.
                    face = Build(now, files);
                    Built[now] = face;
                }

                if (face != null) PutLast(face, now);
            }
            catch (Exception e)
            {
                Core.Log?.Error("glyphs: the face for '" + now + "' could not be added, its texts draw as boxes: " + e);
            }
        }

        private static TMP_FontAsset Build(string language, string[] files)
        {
            string folder = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            foreach (string file in files)
            {
                string path = string.IsNullOrEmpty(folder) ? file : Path.Combine(folder, file);
                if (!File.Exists(path)) continue;

                TMP_FontAsset face = TMP_FontAsset.CreateFontAsset(
                    path, 0, SamplingPoint, Padding, UnityEngine.TextCore.LowLevel.GlyphRenderMode.SDFAA, AtlasSize, AtlasSize);
                if (face == null)
                {
                    Core.Log?.Warning("glyphs: the font engine refused '" + path + "', trying the next one.");
                    continue;
                }

                // Nothing in a scene holds it, so a load screen would collect it.
                UnityEngine.Object.DontDestroyOnLoad(face);
                face.hideFlags = HideFlags.HideAndDontSave;
                face.name = "Sideload " + language;
                face.isMultiAtlasTexturesEnabled = true;
                Core.Log?.Msg("glyphs: '" + language + "' reads missing characters from '" + path + "'.");
                return face;
            }

            Core.Log?.Warning("glyphs: none of " + string.Join(", ", files) + " is in '" + folder + "', so texts in '" + language
                              + "' draw as boxes. Set Language in MelonPreferences.cfg under [DooDesch] to en to read them.");
            return null;
        }

        /// <summary>The game's own fallbacks stay in front. Of ours only the face of the current language is in the list.</summary>
        private static void PutLast(TMP_FontAsset face, string language)
        {
            var list = TMP_Settings.fallbackFontAssets;
            if (list == null)
            {
                list = new Il2CppSystem.Collections.Generic.List<TMP_FontAsset>();
                TMP_Settings.fallbackFontAssets = list;
            }

            foreach (TMP_FontAsset ours in Built.Values)
                if (ours != null) list.Remove(ours);
            list.Add(face);
            Core.Log?.Msg("glyphs: '" + language + "' is the last of " + list.Count + " fallback face(s).");
        }
    }
}
