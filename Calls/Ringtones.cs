using Il2CppScheduleOne.Audio;
using Il2CppScheduleOne.Core.Audio;
using Il2CppScheduleOne.DevUtilities;
using UnityEngine;

namespace Sideload.Calls
{
    /// <summary>
    /// The ringtones the Calls app offers, and the one speaker that plays them.
    ///
    /// The built-in tones are synthesised here rather than shipped as audio files: a tone made in code needs no
    /// licence and no asset, and the game's only ring is the pay phone's bell, which sounds wrong coming out of a
    /// pocket. Each clip is one full pattern including its trailing pause, so looping it is the whole ring.
    /// Other mods add tones of their own through <see cref="Register"/>.
    /// </summary>
    internal static class Ringtones
    {
        internal const string DefaultId = "marimba";

        /// <summary>The vibration buzz. Not in the list the player picks from: it plays in the vibrate mode.</summary>
        internal const string BuzzId = "vibrate";
        private static readonly Tone Buzz = new Tone { Id = BuzzId, Name = "Vibrate", Build = BuildBuzz, Source = "Sideload" };
        private const int Rate = 44100;

        internal sealed class Tone
        {
            internal string Id;
            internal string Name;
            internal AudioClip Clip;
            internal Func<AudioClip> Build;
            internal string Source;
        }

        private static readonly List<Tone> _tones = new List<Tone>
        {
            new Tone { Id = DefaultId, Name = "Marimba", Build = BuildMarimba, Source = "Sideload" },
            new Tone { Id = "sideload", Name = "Sideload", Build = BuildSideload, Source = "Sideload" },
            new Tone { Id = "digital", Name = "Digital", Build = BuildDigital, Source = "Sideload" },
            new Tone { Id = "chime", Name = "Chime", Build = BuildChime, Source = "Sideload" },
            new Tone { Id = "retro", Name = "Retro", Build = BuildRetro, Source = "Sideload" },
            new Tone { Id = "windchime", Name = "Wind Chime", Build = BuildWindChime, Source = "Sideload" },
        };

        private static AudioSource _speaker;
        private static string _playing;
        private static float _volume = 1f;

        internal static IReadOnlyList<Tone> All => _tones;

        internal static Tone Find(string id)
        {
            for (int i = 0; i < _tones.Count; i++)
                if (string.Equals(_tones[i].Id, id, StringComparison.OrdinalIgnoreCase)) return _tones[i];
            return null;
        }

        /// <summary>
        /// A tone from another mod. The clip crosses the API as object so the shim needs no Unity reference; anything
        /// that is not a live AudioClip is refused with a log line.
        /// </summary>
        internal static bool Register(string id, string name, object clip, string source)
        {
            if (string.IsNullOrWhiteSpace(id))
            {
                Core.Log?.Warning("ringtone not registered: the id is empty.");
                return false;
            }
            if (clip is not AudioClip audio || audio == null)
            {
                Core.Log?.Warning($"ringtone '{id}' not registered: the clip is not an AudioClip.");
                return false;
            }

            id = id.Trim();
            Tone existing = Find(id);
            if (existing != null && existing.Source == "Sideload")
            {
                Core.Log?.Warning($"ringtone '{id}' not registered: the id belongs to a built-in tone.");
                return false;
            }

            if (existing != null) _tones.Remove(existing);
            audio.hideFlags = HideFlags.DontUnloadUnusedAsset;
            _tones.Add(new Tone { Id = id, Name = string.IsNullOrWhiteSpace(name) ? id : name.Trim(), Clip = audio, Source = source ?? "?" });
            Core.Log?.Msg($"ringtone registered: {id} ('{name}') from {source}.");
            return true;
        }

        private static AudioClip ClipOf(Tone tone)
        {
            if (tone.Clip != null) return tone.Clip;
            if (tone.Build == null) return null;
            try
            {
                tone.Clip = tone.Build();
                tone.Clip.hideFlags = HideFlags.DontUnloadUnusedAsset;
            }
            catch (Exception e)
            {
                Core.Log?.Error($"building the ringtone '{tone.Id}' failed: {e.Message}");
            }
            return tone.Clip;
        }

        /// <summary>Starts the tone looping, or keeps it going if it already is. Volume is 0..1, before the game's
        /// own UI volume.</summary>
        internal static void Play(string id, float volume)
        {
            _volume = Mathf.Clamp01(volume);
            Tone tone = id == BuzzId ? Buzz : Find(id) ?? Find(DefaultId);
            if (_playing == tone.Id && _speaker != null && _speaker.isPlaying) { ApplyVolume(); return; }

            AudioClip clip = ClipOf(tone);
            if (clip == null) { Core.Log?.Warning($"ringtone '{tone.Id}' has no clip - the call rings silently."); return; }

            AudioSource speaker = Speaker();
            if (speaker == null) return;

            speaker.Stop();
            speaker.clip = clip;
            speaker.loop = true;
            ApplyVolume();
            speaker.Play();
            _playing = tone.Id;
            Core.Log?.Msg($"ringtone '{tone.Id}' plays at volume {_volume:0.##} (game UI volume applied: {speaker.volume:0.##}).");
        }

        /// <summary>One pass of a tone, for choosing it in the settings. A ringing call takes the speaker back.</summary>
        internal static bool Preview(string id, float volume)
        {
            Tone tone = id == BuzzId ? Buzz : Find(id);
            if (tone == null) { Core.Log?.Warning($"ringtone preview: no tone '{id}'."); return false; }
            AudioClip clip = ClipOf(tone);
            AudioSource speaker = Speaker();
            if (clip == null || speaker == null) return false;

            _volume = Mathf.Clamp01(volume);
            speaker.Stop();
            speaker.clip = clip;
            speaker.loop = false;
            ApplyVolume();
            speaker.Play();
            _playing = null;
            Core.Log?.Msg($"ringtone preview: {tone.Id} at volume {_volume:0.##}.");
            return true;
        }

        internal static void Stop()
        {
            if (_speaker != null && _speaker.isPlaying) _speaker.Stop();
            _playing = null;
        }

        internal static bool IsPlaying => _playing != null && _speaker != null && _speaker.isPlaying;

        /// <summary>Follows the game's volume sliders while the tone plays.</summary>
        internal static void Tick()
        {
            if (_playing != null && _speaker != null) ApplyVolume();
        }

        private static void ApplyVolume()
        {
            if (_speaker == null) return;
            float game = 1f;
            try
            {
                if (Singleton<AudioManager>.InstanceExists)
                    game = Singleton<AudioManager>.Instance.GetVolume(EAudioType.UI, true);
            }
            catch (Exception e)
            {
                Core.Log?.Warning("reading the game's UI volume failed, the ringtone uses its own volume only: " + e.Message);
            }
            _speaker.volume = _volume * game;
        }

        private static AudioSource Speaker()
        {
            if (_speaker != null) return _speaker;
            try
            {
                var go = new GameObject("Sideload.Ringtone");
                UnityEngine.Object.DontDestroyOnLoad(go);
                _speaker = go.AddComponent<AudioSource>();
                _speaker.playOnAwake = false;
                _speaker.spatialBlend = 0f;
                _speaker.priority = 32;
                if (Singleton<AudioManager>.InstanceExists && Singleton<AudioManager>.Instance.MainGameMixer != null)
                    _speaker.outputAudioMixerGroup = Singleton<AudioManager>.Instance.MainGameMixer;
                else
                    Core.Log?.Warning("no game audio mixer yet - the ringtone plays outside the game's master volume.");
            }
            catch (Exception e)
            {
                Core.Log?.Error("creating the ringtone speaker failed - calls ring silently: " + e.Message);
                _speaker = null;
            }
            return _speaker;
        }

        // ------------------------------------------------------------------ synthesis --

        private static float Note(int semitonesFromA4) => 440f * Mathf.Pow(2f, semitonesFromA4 / 12f);

        /// <summary>A struck bar: the fundamental plus the fourth partial a marimba bar is tuned to, each with its own
        /// decay, and a few milliseconds of attack so the onset does not click.</summary>
        private static void Mallet(float[] buf, float start, float freq, float gain, float decay)
        {
            int from = (int)(start * Rate);
            int length = (int)(decay * 6f * Rate);
            for (int i = 0; i < length && from + i < buf.Length; i++)
            {
                float t = i / (float)Rate;
                float attack = Mathf.Min(1f, t / 0.004f);
                float body = Mathf.Sin(2f * Mathf.PI * freq * t) * Mathf.Exp(-t / decay);
                float tine = 0.35f * Mathf.Sin(2f * Mathf.PI * freq * 4f * t) * Mathf.Exp(-t / (decay * 0.18f));
                buf[from + i] += gain * attack * (body + tine);
            }
        }

        /// <summary>A bell: inharmonic partials with long, staggered decays.</summary>
        private static void Bell(float[] buf, float start, float freq, float gain)
        {
            float[] ratios = { 1f, 2.0f, 2.76f, 5.4f };
            float[] amps = { 1f, 0.5f, 0.3f, 0.12f };
            float[] decays = { 1.1f, 0.7f, 0.45f, 0.2f };
            int from = (int)(start * Rate);
            for (int p = 0; p < ratios.Length; p++)
            {
                int length = (int)(decays[p] * 5f * Rate);
                for (int i = 0; i < length && from + i < buf.Length; i++)
                {
                    float t = i / (float)Rate;
                    float attack = Mathf.Min(1f, t / 0.003f);
                    buf[from + i] += gain * amps[p] * attack * Mathf.Sin(2f * Mathf.PI * freq * ratios[p] * t) * Mathf.Exp(-t / decays[p]);
                }
            }
        }

        /// <summary>A plain tone with soft edges; square=true makes it a gentle pulse wave instead of a sine.</summary>
        private static void Beep(float[] buf, float start, float length, float freq, float gain, bool square)
        {
            int from = (int)(start * Rate);
            int count = (int)(length * Rate);
            for (int i = 0; i < count && from + i < buf.Length; i++)
            {
                float t = i / (float)Rate;
                float edge = Mathf.Min(1f, Mathf.Min(t, length - t) / 0.006f);
                float phase = Mathf.Sin(2f * Mathf.PI * freq * t);
                float wave = square ? Mathf.Clamp(phase * 3f, -1f, 1f) * 0.6f : phase;
                buf[from + i] += gain * edge * wave;
            }
        }

        private static AudioClip Finish(string name, float[] buf)
        {
            float peak = 0f;
            for (int i = 0; i < buf.Length; i++) peak = Mathf.Max(peak, Mathf.Abs(buf[i]));
            float scale = peak > 0f ? 0.7f / peak : 1f;
            for (int i = 0; i < buf.Length; i++) buf[i] *= scale;

            // A ringing tail cut by the end of the buffer clicks where the loop starts over; fade the last 0.3 s out.
            int fade = Mathf.Min(buf.Length, (int)(0.3f * Rate));
            for (int i = 0; i < fade; i++) buf[buf.Length - 1 - i] *= i / (float)fade;

            AudioClip clip = AudioClip.Create("Sideload.Ringtone." + name, buf.Length, 1, Rate, false);
            clip.SetData(buf, 0);
            return clip;
        }

        /// <summary>
        /// Sideload's own tone: a four-bar techno loop on the Schedule I main theme's chords and its C - G - Eb motif,
        /// by DooDesch, based on the main theme by TVGS (for use in Schedule I mods only). Embedded as
        /// Calls/Sounds/sideload.wav and cut to loop seamlessly. When the resource cannot be read, the mallet runs
        /// below stand in.
        /// </summary>
        private static AudioClip BuildSideload()
        {
            AudioClip track = LoadWav("Sideload.Calls.sideload.wav", "sideload");
            if (track != null) return track;
            Core.Log?.Warning("the Sideload ringtone could not be loaded - the synthesised mallet runs play instead.");
            return BuildMalletRuns();
        }

        /// <summary>The synthesised stand-in: two rising four-note runs on a soft mallet, then a pause.</summary>
        private static AudioClip BuildMalletRuns()
        {
            var buf = new float[(int)(3.2f * Rate)];
            int[] run = { 7, 12, 16, 19 };   // E5 A5 C#6 E6, in semitones from A4
            for (int r = 0; r < 2; r++)
                for (int n = 0; n < run.Length; n++)
                    Mallet(buf, r * 0.75f + n * 0.13f, Note(run[n]), 1f, 0.22f);
            return Finish("sideload", buf);
        }

        /// <summary>The default: a rocking two-bar figure on a warm mallet.</summary>
        private static AudioClip BuildMarimba()
        {
            var buf = new float[(int)(3.0f * Rate)];
            int[] notes = { 0, 7, 3, 7, 0, 7, 5, 7 };   // C5 G5 Eb5 G5 ...
            for (int n = 0; n < notes.Length; n++)
                Mallet(buf, n * 0.16f, Note(3 + notes[n]), n % 2 == 0 ? 1f : 0.7f, 0.25f);
            return Finish("marimba", buf);
        }

        /// <summary>Three short double beeps, the kind an office phone makes.</summary>
        private static AudioClip BuildDigital()
        {
            var buf = new float[(int)(2.6f * Rate)];
            for (int i = 0; i < 3; i++)
            {
                Beep(buf, i * 0.32f, 0.09f, 1318.5f, 0.8f, false);
                Beep(buf, i * 0.32f + 0.12f, 0.09f, 1568f, 0.8f, false);
            }
            return Finish("digital", buf);
        }

        /// <summary>Two bell strikes a fifth apart.</summary>
        private static AudioClip BuildChime()
        {
            var buf = new float[(int)(3.6f * Rate)];
            Bell(buf, 0f, Note(15), 1f);       // C6
            Bell(buf, 0.45f, Note(10), 0.9f);  // G5
            return Finish("chime", buf);
        }

        /// <summary>An eight-bit arpeggio up and down.</summary>
        private static AudioClip BuildRetro()
        {
            var buf = new float[(int)(2.4f * Rate)];
            int[] notes = { 3, 7, 10, 15, 10, 7 };   // C5 E5 G5 C6 G5 E5
            for (int n = 0; n < notes.Length; n++)
                Beep(buf, n * 0.09f, 0.08f, Note(notes[n]), 0.6f, true);
            for (int n = 0; n < notes.Length; n++)
                Beep(buf, 0.7f + n * 0.09f, 0.08f, Note(notes[n]), 0.6f, true);
            return Finish("retro", buf);
        }

        /// <summary>
        /// A phone vibrating on a wooden table: one buzz of about a second and the pause after it, cut to loop
        /// seamlessly. Recording "vibration.wav" by jazbavac (freesound.org/s/184441), CC0 1.0, embedded as
        /// Calls/Sounds/vibrate.wav. When the resource cannot be read, the synthesised motor below stands in.
        /// </summary>
        private static AudioClip BuildBuzz()
        {
            AudioClip recorded = LoadWav("Sideload.Calls.vibrate.wav", "vibrate");
            if (recorded != null) return recorded;
            Core.Log?.Warning("the recorded vibration could not be loaded - the synthesised buzz plays instead.");
            return BuildMotorBuzz();
        }

        /// <summary>
        /// Reads a 16-bit PCM WAV (mono or stereo) from the assembly's resources into a clip. Returns null, with a log line, for
        /// anything else.
        /// </summary>
        private static AudioClip LoadWav(string resource, string name)
        {
            try
            {
                using var stream = typeof(Ringtones).Assembly.GetManifestResourceStream(resource);
                if (stream == null) { Core.Log?.Warning($"sound resource '{resource}' is missing."); return null; }
                using var reader = new System.IO.BinaryReader(stream);
                if (new string(reader.ReadChars(4)) != "RIFF") { Core.Log?.Warning($"'{resource}' is not a WAV file."); return null; }
                reader.ReadInt32();
                if (new string(reader.ReadChars(4)) != "WAVE") { Core.Log?.Warning($"'{resource}' is not a WAV file."); return null; }

                int channels = 0, rate = 0, bits = 0;
                while (stream.Position + 8 <= stream.Length)
                {
                    string id = new string(reader.ReadChars(4));
                    int size = reader.ReadInt32();
                    if (id == "fmt ")
                    {
                        short format = reader.ReadInt16();
                        channels = reader.ReadInt16();
                        rate = reader.ReadInt32();
                        reader.ReadInt32();
                        reader.ReadInt16();
                        bits = reader.ReadInt16();
                        stream.Position += size - 16;
                        if (format != 1 || (channels != 1 && channels != 2) || bits != 16)
                        {
                            Core.Log?.Warning($"'{resource}' must be 16-bit PCM, mono or stereo (format {format}, {channels} channel(s), {bits} bit).");
                            return null;
                        }
                    }
                    else if (id == "data")
                    {
                        if (rate == 0) { Core.Log?.Warning($"'{resource}' has its data before its format."); return null; }
                        int count = size / 2;
                        var buf = new float[count];
                        for (int i = 0; i < count; i++) buf[i] = reader.ReadInt16() / 32768f;
                        // Samples are interleaved; a clip counts frames, one sample per channel.
                        AudioClip clip = AudioClip.Create("Sideload.Ringtone." + name, count / channels, channels, rate, false);
                        clip.SetData(buf, 0);
                        Core.Log?.Msg($"sound '{name}' loaded from {resource}: {count / channels / (float)rate:0.00} s at {rate} Hz, {channels} channel(s).");
                        return clip;
                    }
                    else stream.Position += size + (size & 1);
                }
                Core.Log?.Warning($"'{resource}' has no data chunk.");
                return null;
            }
            catch (Exception e)
            {
                Core.Log?.Error($"reading the sound '{resource}' failed: {e.Message}");
                return null;
            }
        }

        /// <summary>The synthesised stand-in: two buzzes of a motor with a rattling edge, then a pause.</summary>
        private static AudioClip BuildMotorBuzz()
        {
            var buf = new float[(int)(2.2f * Rate)];
            Motor(buf, 0f, 0.42f);
            Motor(buf, 0.62f, 0.42f);
            return Finish("vibrate", buf);
        }

        private static void Motor(float[] buf, float start, float length)
        {
            int from = (int)(start * Rate);
            int count = (int)(length * Rate);
            for (int i = 0; i < count && from + i < buf.Length; i++)
            {
                float t = i / (float)Rate;
                float edge = Mathf.Min(1f, Mathf.Min(t, length - t) / 0.025f);
                float freq = 158f + 6f * Mathf.Sin(2f * Mathf.PI * 3f * t);
                float phase = 2f * Mathf.PI * freq * t;
                float body = Mathf.Clamp(Mathf.Sin(phase) * 2.2f, -1f, 1f) * 0.55f + 0.3f * Mathf.Sin(phase * 2f) + 0.12f * Mathf.Sin(phase * 3.01f);
                float flutter = 0.72f + 0.28f * Mathf.Sin(2f * Mathf.PI * 31f * t);
                buf[from + i] += edge * flutter * body;
            }
        }

        /// <summary>A phone melody played on chime tubes: a bright pentatonic phrase that climbs, answers itself one
        /// step lower and settles on a held chord, with a soft echo under every strike.</summary>
        private static AudioClip BuildWindChime()
        {
            var buf = new float[(int)(4.0f * Rate)];
            const float step = 0.15f;
            // Semitones from A4; -100 is a rest. C6 E6 G6 E6 D6 G5 | A5 C6 E6 C6 D6 . | held C6 + E6 + G6
            int[] phrase = { 15, 19, 22, 19, 17, 10, -100, 12, 15, 19, 15, 17, -100, -100 };
            for (int n = 0; n < phrase.Length; n++)
            {
                if (phrase[n] < -50) continue;
                float gain = n % 2 == 0 ? 1f : 0.78f;
                Tube(buf, n * step, Note(phrase[n]), gain);
                Tube(buf, n * step + 0.09f, Note(phrase[n] + 12), gain * 0.18f);
            }
            float end = phrase.Length * step;
            Tube(buf, end, Note(15), 0.8f);
            Tube(buf, end + 0.03f, Note(19), 0.6f);
            Tube(buf, end + 0.06f, Note(22), 0.5f);
            return Finish("windchime", buf);
        }
        /// <summary>A chime tube: the partials of a bar free at both ends (1, 2.76, 5.40, 8.93), a long shimmering
        /// fundamental and quick upper partials, and a slight beat between two close copies of the fundamental.</summary>
        private static void Tube(float[] buf, float start, float freq, float gain)
        {
            float[] ratios = { 1f, 1.003f, 2.76f, 5.40f, 8.93f };
            float[] amps = { 0.6f, 0.4f, 0.35f, 0.15f, 0.06f };
            float[] decays = { 1.3f, 1.3f, 0.6f, 0.25f, 0.1f };
            int from = (int)(start * Rate);
            for (int p = 0; p < ratios.Length; p++)
            {
                int length = (int)(decays[p] * 5f * Rate);
                for (int i = 0; i < length && from + i < buf.Length; i++)
                {
                    float t = i / (float)Rate;
                    float attack = Mathf.Min(1f, t / 0.002f);
                    buf[from + i] += gain * amps[p] * attack * Mathf.Sin(2f * Mathf.PI * freq * ratios[p] * t) * Mathf.Exp(-t / decays[p]);
                }
            }
        }
    }
}
