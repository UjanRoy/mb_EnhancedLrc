using System;
using System.Drawing;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace MusicBeePlugin
{
    // ---------- Lyrics model ----------
    public class LyricWord
    {
        public int Start;
        public int End;
        public string Text;
    }

    public class LyricLine
    {
        public int Start;
        public string Voice;
        public bool Plain;       // normal LRC line (no word timestamps)
        public bool Unsynced;    // plain text lyrics with no timestamps at all
        public List<LyricWord> Words = new List<LyricWord>();
    }

    // ---------- Parser: enhanced LRC + normal LRC + unsynced text ----------
    public static class LrcParser
    {
        static readonly Regex Lead = new Regex(@"^\s*\[(\d+):(\d+)(?:\.(\d+))?\]");
        static readonly Regex Voice = new Regex(@"^\s*(v\d+):\s*", RegexOptions.IgnoreCase);
        static readonly Regex Tag = new Regex(@"<(\d+):(\d+)(?:\.(\d+))?>");
        static readonly Regex Meta = new Regex(@"^\s*\[[A-Za-z]+:.*\]\s*$");
        static readonly Regex WordSplit = new Regex(@"\S+\s*");

        static int ToMs(Match m)
        {
            int min = int.Parse(m.Groups[1].Value);
            int sec = int.Parse(m.Groups[2].Value);
            int ms = 0;
            if (m.Groups[3].Success)
                ms = int.Parse(m.Groups[3].Value.PadRight(3, '0').Substring(0, 3));
            return min * 60000 + sec * 1000 + ms;
        }

        // Returns timed lines (enhanced or normal LRC). Empty list if the text has no timestamps.
        public static List<LyricLine> Parse(IEnumerable<string> rawLines)
        {
            var result = new List<LyricLine>();
            foreach (string r in rawLines)
                result.AddRange(ParseLine(r));

            result = result.OrderBy(l => l.Start).ToList();

            // Normal LRC lines: spread the words across the line's duration
            for (int i = 0; i < result.Count; i++)
            {
                if (!result[i].Plain) continue;
                int next = i + 1 < result.Count ? result[i + 1].Start : result[i].Start + 5000;
                SpreadPlainLine(result[i], next);
            }
            return result;
        }

        // Plain text lyrics with no timestamps (shown static, scrollable)
        public static List<LyricLine> ParseUnsynced(IEnumerable<string> rawLines)
        {
            var result = new List<LyricLine>();
            foreach (string raw in rawLines)
            {
                if (Meta.IsMatch(raw)) continue;
                string t = Tag.Replace(raw, "").TrimEnd();
                var line = new LyricLine { Unsynced = true };
                foreach (Match m in WordSplit.Matches(t.TrimStart()))
                    line.Words.Add(new LyricWord { Text = m.Value });
                result.Add(line);
            }
            while (result.Count > 0 && result[result.Count - 1].Words.Count == 0)
                result.RemoveAt(result.Count - 1);
            return result;
        }

        static List<LyricLine> ParseLine(string raw)
        {
            var output = new List<LyricLine>();
            if (string.IsNullOrWhiteSpace(raw)) return output;

            // one or more leading [mm:ss.xx] stamps
            var starts = new List<int>();
            while (true)
            {
                Match lead = Lead.Match(raw);
                if (!lead.Success) break;
                starts.Add(ToMs(lead));
                raw = raw.Substring(lead.Length);
            }

            string voice = null;
            Match v = Voice.Match(raw);
            if (v.Success)
            {
                voice = v.Groups[1].Value;
                raw = raw.Substring(v.Length);
            }

            // enhanced LRC words: <start>text<end>
            var words = new List<LyricWord>();
            MatchCollection tags = Tag.Matches(raw);
            for (int i = 0; i < tags.Count; i++)
            {
                int textStart = tags[i].Index + tags[i].Length;
                int textEnd = i + 1 < tags.Count ? tags[i + 1].Index : raw.Length;
                string text = raw.Substring(textStart, textEnd - textStart);
                if (text.Length == 0) continue;      // tag was just an end marker

                int start = ToMs(tags[i]);
                int end = i + 1 < tags.Count ? ToMs(tags[i + 1]) : start + 300;
                words.Add(new LyricWord { Start = start, End = end, Text = text });
            }

            if (words.Count > 0)
            {
                if (starts.Count == 0) starts.Add(words[0].Start);
                foreach (int s in starts)
                    output.Add(new LyricLine { Start = s, Voice = voice, Words = words });
                return output;
            }

            // normal LRC line
            string plain = raw.Trim();
            if (starts.Count > 0 && plain.Length > 0)
            {
                foreach (int s in starts)
                {
                    var line = new LyricLine { Start = s, Voice = voice, Plain = true };
                    line.Words.Add(new LyricWord { Start = s, End = s + 1, Text = plain });
                    output.Add(line);
                }
            }
            return output;   // metadata or empty line
        }

        static void SpreadPlainLine(LyricLine line, int nextStart)
        {
            string text = line.Words[0].Text;
            var parts = WordSplit.Matches(text).Cast<Match>().Select(m => m.Value).ToList();
            if (parts.Count == 0) return;

            int totalChars = parts.Sum(p => p.Length);
            int duration = Math.Min(nextStart - line.Start, Math.Max(1500, text.Length * 80));
            if (duration < 1) duration = 1;

            line.Words.Clear();
            int acc = 0;
            foreach (string p in parts)
            {
                int s = line.Start + (int)((long)duration * acc / totalChars);
                acc += p.Length;
                int e = line.Start + (int)((long)duration * acc / totalChars);
                line.Words.Add(new LyricWord { Start = s, End = e, Text = p });
            }
        }
    }

    // ---------- The MusicBee plugin ----------
    public partial class Plugin
    {
        private MusicBeeApiInterface mbApiInterface;
        private PluginInfo about = new PluginInfo();
        private readonly List<LyricsView> views = new List<LyricsView>();
        private string loadedUrl;
        private readonly Color?[] voiceColors = new Color?[2];
        private volatile List<LyricLine> lines = new List<LyricLine>();

        public PluginInfo Initialise(IntPtr apiInterfacePtr)
        {
            mbApiInterface = new MusicBeeApiInterface();
            mbApiInterface.Initialise(apiInterfacePtr);

            about.PluginInfoVersion = PluginInfoVersion;
            about.Name = "Enhanced LRC";
            about.Description = "Lyrics panel with word-by-word (enhanced LRC), normal LRC and plain text support";
            about.Author = "Ujan Roy";
            about.TargetApplication = "";
            about.Type = PluginType.PanelView;
            about.VersionMajor = 1;
            about.VersionMinor = 1;
            about.Revision = 1;
            about.MinInterfaceVersion = MinInterfaceVersion;
            about.MinApiRevision = MinApiRevision;
            about.ReceiveNotifications = ReceiveNotificationFlags.PlayerEvents;
            about.ConfigurationPanelHeight = 0;
            return about;
        }

        public bool Configure(IntPtr panelHandle)
        {
            return false;
        }

        public void SaveSettings() { }

        public void Close(PluginCloseReason reason)
        {
            foreach (LyricsView v in views.ToList())
                v.Dispose();
            views.Clear();
        }

        public void Uninstall() { }

        // MusicBee calls this when the user puts this plugin's panel into the layout.
        public int OnDockablePanelCreated(Control panel)
        {
            // Build the view on the panel's own UI thread, once its handle exists
            if (panel.IsHandleCreated)
            {
                panel.BeginInvoke(new Action(() => AttachView(panel)));
            }
            else
            {
                EventHandler h = null;
                h = (s, e) =>
                {
                    panel.HandleCreated -= h;
                    panel.BeginInvoke(new Action(() => AttachView(panel)));
                };
                panel.HandleCreated += h;
            }
            return -1;
        }

        private void AttachView(Control panel)
        {
            try
            {
                if (panel.IsDisposed) return;

                var v = new LyricsView(
                    () => mbApiInterface.Player_GetPosition(),
                    () => mbApiInterface.Player_GetPlayState() == PlayState.Playing,
                    () => lines,
                    LoadFontSize(),
                    SaveFontSize);
                v.Dock = DockStyle.Fill;
                v.HighlightColor = LoadHighlight();
                v.HighlightChanged = SaveHighlight;
                LoadVoiceColors();
                v.Voice1Color = voiceColors[0];
                v.Voice2Color = voiceColors[1];
                v.VoiceColorChanged = SaveVoiceColor;
                v.SeekRequested = pos => mbApiInterface.Player_SetPosition(pos);
                v.Disposed += (s, e) => views.Remove(v);
                views.Add(v);
                panel.Controls.Add(v);

                LoadLyrics();
            }
            catch { }
        }

        public void ReceiveNotification(string sourceFileUrl, NotificationType type)
        {
            switch (type)
            {
                case NotificationType.PluginStartup:
                case NotificationType.TrackChanged:
                case NotificationType.NowPlayingLyricsReady:
                    LoadLyrics();
                    break;
                case NotificationType.PlayStateChanged:
                    if (mbApiInterface.NowPlaying_GetFileUrl() != loadedUrl) LoadLyrics();
                    break;
            }
        }

        // ---- lyrics loading: .lrc next to the song, then embedded tag, then downloaded lyrics ----
        private void LoadLyrics()
        {
            try
            {
                var texts = new List<string>();

                string audio = mbApiInterface.NowPlaying_GetFileUrl();
                loadedUrl = audio;
                if (!string.IsNullOrEmpty(audio))
                {
                    string lrc = Path.ChangeExtension(audio, ".lrc");
                    if (File.Exists(lrc)) texts.Add(File.ReadAllText(lrc));
                }
                texts.Add(Safe(() => mbApiInterface.NowPlaying_GetLyrics()));
                texts.Add(Safe(() => mbApiInterface.NowPlaying_GetDownloadedLyrics()));

                List<LyricLine> unsynced = null;
                foreach (string t in texts)
                {
                    if (string.IsNullOrWhiteSpace(t)) continue;
                    string[] rows = t.Replace("\r", "").Split('\n');

                    List<LyricLine> synced = LrcParser.Parse(rows);
                    if (synced.Count > 0) { lines = synced; return; }

                    if (unsynced == null) unsynced = LrcParser.ParseUnsynced(rows);
                }
                lines = unsynced ?? new List<LyricLine>();
            }
            catch
            {
                lines = new List<LyricLine>();
            }
        }

        private static string Safe(Func<string> f)
        {
            try { return f(); } catch { return null; }
        }

        // ---- remembers the font size (Ctrl + mouse wheel over the panel) ----
        private string SettingsFile
        {
            get { return Path.Combine(mbApiInterface.Setting_GetPersistentStoragePath(), "mb_EnhancedLrc.txt"); }
        }

        private float LoadFontSize()
        {
            try
            {
                if (File.Exists(SettingsFile))
                    return float.Parse(File.ReadAllText(SettingsFile).Trim(), CultureInfo.InvariantCulture);
            }
            catch { }
            return 13f;
        }

        private void SaveFontSize(float size)
        {
            try { File.WriteAllText(SettingsFile, size.ToString(CultureInfo.InvariantCulture)); }
            catch { }
        }

        private string ColorFile
        {
            get { return Path.Combine(mbApiInterface.Setting_GetPersistentStoragePath(), "mb_EnhancedLrc_color.txt"); }
        }

        private Color? LoadHighlight()
        {
            try
            {
                if (File.Exists(ColorFile))
                    return Color.FromArgb(int.Parse(File.ReadAllText(ColorFile).Trim(), CultureInfo.InvariantCulture));
            }
            catch { }
            return null;
        }

        private void SaveHighlight(Color? c)
        {
            try
            {
                if (c.HasValue)
                    File.WriteAllText(ColorFile, c.Value.ToArgb().ToString(CultureInfo.InvariantCulture));
                else if (File.Exists(ColorFile))
                    File.Delete(ColorFile);
            }
            catch { }
        }
        private string VoiceFile
        {
            get { return Path.Combine(mbApiInterface.Setting_GetPersistentStoragePath(), "mb_EnhancedLrc_voices.txt"); }
        }

        private void LoadVoiceColors()
        {
            try
            {
                if (!File.Exists(VoiceFile)) return;
                string[] parts = File.ReadAllText(VoiceFile).Split(',');
                for (int i = 0; i < 2 && i < parts.Length; i++)
                {
                    int argb;
                    voiceColors[i] = int.TryParse(parts[i].Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out argb)
                        ? Color.FromArgb(argb)
                        : (Color?)null;
                }
            }
            catch { }
        }

        private void SaveVoiceColor(int voice, Color? c)
        {
            voiceColors[voice - 1] = c;
            try
            {
                string a = voiceColors[0].HasValue ? voiceColors[0].Value.ToArgb().ToString(CultureInfo.InvariantCulture) : "";
                string b = voiceColors[1].HasValue ? voiceColors[1].Value.ToArgb().ToString(CultureInfo.InvariantCulture) : "";
                File.WriteAllText(VoiceFile, a + "," + b);
            }
            catch { }
        }
    }
}