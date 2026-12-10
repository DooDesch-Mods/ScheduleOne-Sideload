using System.Linq;
using System.Text;

namespace Sideload.Calls
{
    /// <summary>
    /// What the Calls app remembers: the player's ringtone settings, kept for every save, and a call history kept
    /// per save.
    ///
    /// Plain files under UserData/Sideload/Calls rather than MelonPreferences: saving preferences from inside a page
    /// callback fires every installed mod's preference listeners, which has taken the game down before. The history
    /// stays out of the game's save folder so nothing here can disturb what the game writes there.
    /// </summary>
    internal static class CallStore
    {
        internal sealed class Entry
        {
            internal string CallId;
            internal string Caller;
            internal string NpcId;
            internal string Outcome;   // answered, declined, missed
            internal int Day;
            internal int Time;         // the game's HHMM clock
            internal string[] Lines;   // what was said, without markup; empty for a call nobody took
        }

        // Separates the lines of one call inside its TSV field: a control character no call text contains.
        private const char LineSeparator = '\u001f';

        private const int MaxEntries = 100;

        internal static string Ringtone = Ringtones.DefaultId;
        internal static float Volume = 0.8f;
        /// <summary>How a call announces itself: "ring" (the ringtone), "vibrate" (a buzz only) or "silent".</summary>
        internal static string Mode = "ring";
        internal static bool Muted => Mode == "silent";

        internal static bool IsMode(string mode) => mode == "ring" || mode == "vibrate" || mode == "silent";

        private static readonly List<Entry> _history = new List<Entry>();
        private static string _historyFile;
        private static bool _settingsLoaded;

        internal static IReadOnlyList<Entry> History => _history;

        private static string Folder => Path.Combine(MelonLoader.Utils.MelonEnvironment.UserDataDirectory, "Sideload", "Calls");

        private static string SettingsFile => Path.Combine(Folder, "settings.json");

        internal static void LoadSettings()
        {
            if (_settingsLoaded) return;
            _settingsLoaded = true;
            try
            {
                if (!File.Exists(SettingsFile)) { Core.Log?.Msg("calls: no settings file yet, using the defaults."); return; }
                Dictionary<string, string> map = Script.MiniJson.ParseObject(File.ReadAllText(SettingsFile));
                if (map.TryGetValue("ringtone", out string tone) && !string.IsNullOrWhiteSpace(tone)) Ringtone = tone;
                if (map.TryGetValue("volume", out string vol) && float.TryParse(vol, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out float v))
                    Volume = Math.Max(0f, Math.Min(1f, v));
                if (map.TryGetValue("mode", out string mode) && IsMode(mode)) Mode = mode;
                else if (map.TryGetValue("muted", out string muted) && muted == "true") Mode = "silent";
                Core.Log?.Msg($"calls: settings loaded (ringtone {Ringtone}, volume {Volume:0.##}, mode {Mode}).");
            }
            catch (Exception e)
            {
                Core.Log?.Warning("calls: reading the settings failed, the defaults are used: " + e.Message);
            }
        }

        internal static void SaveSettings()
        {
            try
            {
                Directory.CreateDirectory(Folder);
                var map = new Dictionary<string, string>
                {
                    ["ringtone"] = Ringtone,
                    ["volume"] = Volume.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture),
                    ["mode"] = Mode,
                };
                File.WriteAllText(SettingsFile, Script.MiniJson.WriteObject(map));
                Core.Log?.Msg($"calls: settings saved (ringtone {Ringtone}, volume {Volume:0.##}, mode {Mode}).");
            }
            catch (Exception e)
            {
                Core.Log?.Error("calls: saving the settings failed, they last until the game closes: " + e.Message);
            }
        }

        /// <summary>Switches the history to the save that is loaded now. Null or empty (the menu) empties it.</summary>
        internal static void UseSave(string saveFolder)
        {
            _history.Clear();
            _historyFile = null;
            if (string.IsNullOrWhiteSpace(saveFolder)) return;

            string name = Path.GetFileName(saveFolder.TrimEnd('/', '\\'));
            _historyFile = Path.Combine(Folder, $"history-{Sanitize(name)}-{Hash(saveFolder.ToLowerInvariant()):x8}.tsv");
            try
            {
                if (!File.Exists(_historyFile)) { Core.Log?.Msg($"calls: no history for save '{name}' yet."); return; }
                foreach (string line in File.ReadAllLines(_historyFile))
                {
                    string[] f = line.Split('\t');
                    if (f.Length < 6) continue;
                    _history.Add(new Entry
                    {
                        Day = int.TryParse(f[0], out int d) ? d : 0,
                        Time = int.TryParse(f[1], out int t) ? t : 0,
                        Outcome = f[2],
                        CallId = f[3],
                        Caller = f[4],
                        NpcId = f[5],
                        Lines = f.Length > 6 && f[6].Length > 0 ? f[6].Split(LineSeparator) : new string[0],
                    });
                }
                Core.Log?.Msg($"calls: {_history.Count} history entries for save '{name}'.");
            }
            catch (Exception e)
            {
                Core.Log?.Warning($"calls: reading the history of save '{name}' failed, it starts empty: {e.Message}");
                _history.Clear();
            }
        }

        internal static void Add(Entry entry)
        {
            _history.Insert(0, entry);
            if (_history.Count > MaxEntries) _history.RemoveRange(MaxEntries, _history.Count - MaxEntries);
            WriteHistory();
        }

        private static void WriteHistory()
        {
            if (_historyFile == null) { Core.Log?.Warning("calls: no save is loaded, the history entry is not written."); return; }
            try
            {
                Directory.CreateDirectory(Folder);
                var sb = new StringBuilder();
                foreach (Entry e in _history)
                    sb.Append(e.Day).Append('\t').Append(e.Time).Append('\t').Append(Clean(e.Outcome)).Append('\t')
                      .Append(Clean(e.CallId)).Append('\t').Append(Clean(e.Caller)).Append('\t').Append(Clean(e.NpcId))
                      .Append('\t').Append(string.Join(LineSeparator.ToString(), (e.Lines ?? new string[0]).Select(l => Clean(l).Replace(LineSeparator, ' ')))).Append('\n');
                File.WriteAllText(_historyFile, sb.ToString());
            }
            catch (Exception e)
            {
                Core.Log?.Error("calls: writing the history failed: " + e.Message);
            }
        }

        private static string Clean(string s) => (s ?? "").Replace('\t', ' ').Replace('\n', ' ').Replace('\r', ' ');

        private static string Sanitize(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s ?? "") sb.Append(char.IsLetterOrDigit(c) || c == '-' || c == '_' ? c : '_');
            return sb.Length > 0 ? sb.ToString() : "save";
        }

        private static uint Hash(string s)
        {
            uint h = 2166136261;
            foreach (char c in s) { h ^= c; h *= 16777619; }
            return h;
        }
    }
}
