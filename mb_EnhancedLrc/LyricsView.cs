using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Windows.Forms;

namespace MusicBeePlugin
{
    // Add via: Add > Class > LyricsView.cs  (plain class, no designer)
    public class LyricsView : Control
    {
        class Piece { public LyricWord Word; public string Text; public float X; public float W; }
        class Row { public List<Piece> Pieces = new List<Piece>(); public float Width; }
        class LineLayout { public LyricLine Line; public List<Row> Rows = new List<Row>(); public float Top; public float Height; }

        const float Pad = 14f;
        const float LineGap = 12f;

        readonly Func<int> getPosition;
        readonly Func<bool> isPlaying;
        readonly Func<List<LyricLine>> getLines;
        readonly Action<float> fontSizeChanged;

        readonly Timer timer = new Timer { Interval = 16 };
        readonly Stopwatch clock = Stopwatch.StartNew();
        readonly StringFormat fmt;

        float fontSize;
        Font font;

        // layout cache
        List<LyricLine> layoutSource;
        int layoutWidth;
        float layoutFontSize;
        List<LineLayout> layout = new List<LineLayout>();
        float totalHeight;
        float lineHeight = 20f;

        // playback position (interpolated)
        int lastRawPos = -1;
        long lastRawTick;
        int posMs;
        bool playingNow;

        // scrolling
        float scrollY;
        float scrollTarget;
        float manualScroll;
        public Color? HighlightColor;
        public Action<Color?> HighlightChanged;
        public Action<int> SeekRequested;
        public Color? Voice1Color;
        public Color? Voice2Color;
        public Action<int, Color?> VoiceColorChanged;
        bool multiVoice;
        float browseOffset;
        long lastWheelTick;
        bool snapNext = true;
        long lastPaintTick;

        public LyricsView(Func<int> getPosition, Func<bool> isPlaying, Func<List<LyricLine>> getLines,
                          float fontSize, Action<float> fontSizeChanged)
        {
            this.getPosition = getPosition;
            this.isPlaying = isPlaying;
            this.getLines = getLines;
            this.fontSize = fontSize;
            this.fontSizeChanged = fontSizeChanged;

            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);

            fmt = new StringFormat(StringFormat.GenericTypographic);
            fmt.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;

            timer.Tick += OnTick;
            
            var menu = new ContextMenuStrip();
            menu.Items.Add("Highlight color...", null, (s, e) => PickColor());
            menu.Items.Add("Highlight color (hex)...", null, (s, e) => PickHex());
            menu.Items.Add("Voice 1 color (hex)...", null, (s, e) => PickVoiceHex(1));
            menu.Items.Add("Voice 2 color (hex)...", null, (s, e) => PickVoiceHex(2));
            menu.Items.Add("Reset voice colors", null, (s, e) => { SetVoiceColor(1, null); SetVoiceColor(2, null); });
            menu.Items.Add("Reset highlight color", null, (s, e) => SetHighlight(null));
            ContextMenuStrip = menu;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                timer.Dispose();
                fmt.Dispose();
                if (font != null) font.Dispose();
            }
            base.Dispose(disposing);
        }
        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            timer.Start();
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            timer.Stop();
            base.OnHandleDestroyed(e);
        }

        // ---------- timing ----------
        void OnTick(object sender, EventArgs e)
        {
            try
            {
                if (!Visible || !IsHandleCreated) return;

                int before = posMs;
                UpdatePosition();

                bool newLines = !ReferenceEquals(getLines(), layoutSource);
                if (playingNow || posMs != before || newLines || browseOffset != 0f || Math.Abs(scrollTarget - scrollY) > 0.5f)
                    Invalidate();
            }
            catch { }
        }

        void UpdatePosition()
        {
            int raw = getPosition();
            if (raw != lastRawPos)
            {
                lastRawPos = raw;
                lastRawTick = clock.ElapsedMilliseconds;
            }

            playingNow = isPlaying();
            if (playingNow)
            {
                // MusicBee's position updates coarsely, so interpolate between updates
                long extra = Math.Min(clock.ElapsedMilliseconds - lastRawTick, 500);
                posMs = raw + (int)extra;
            }
            else
            {
                posMs = raw;
            }
        }
        void PickColor()
        {
            using (var dlg = new ColorDialog())
            {
                dlg.FullOpen = true;
                dlg.Color = HighlightColor ?? Color.FromArgb(255, 214, 64);
                if (dlg.ShowDialog(FindForm()) == DialogResult.OK)
                    SetHighlight(dlg.Color);
            }
        }
        Color? AskHex(string title, Color current)
        {
            string startText = string.Format("#{0:X2}{1:X2}{2:X2}", current.R, current.G, current.B);

            using (var dlg = new Form())
            using (var label = new Label())
            using (var box = new TextBox())
            using (var ok = new Button())
            using (var cancel = new Button())
            {
                dlg.Text = title;
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.MinimizeBox = false;
                dlg.MaximizeBox = false;
                dlg.ShowInTaskbar = false;
                dlg.ClientSize = new Size(260, 105);

                label.Text = "Hex code (e.g. #FF66AA):";
                label.SetBounds(12, 12, 236, 18);

                box.Text = startText;
                box.SetBounds(12, 34, 236, 24);

                ok.Text = "OK";
                ok.DialogResult = DialogResult.OK;
                ok.SetBounds(92, 68, 75, 26);

                cancel.Text = "Cancel";
                cancel.DialogResult = DialogResult.Cancel;
                cancel.SetBounds(173, 68, 75, 26);

                dlg.Controls.AddRange(new Control[] { label, box, ok, cancel });
                dlg.AcceptButton = ok;
                dlg.CancelButton = cancel;

                if (dlg.ShowDialog(FindForm()) != DialogResult.OK) return null;

                string hex = box.Text.Trim();
                if (!hex.StartsWith("#")) hex = "#" + hex;
                try
                {
                    return ColorTranslator.FromHtml(hex);
                }
                catch
                {
                    MessageBox.Show("That isn't a valid hex color. Use something like #FF66AA.", title);
                    return null;
                }
            }
        }

        void PickHex()
        {
            Color? c = AskHex("Highlight color", HighlightColor ?? Color.FromArgb(255, 214, 64));
            if (c.HasValue) SetHighlight(c);
        }

        void PickVoiceHex(int voice)
        {
            Color start = voice == 1
                ? (Voice1Color ?? HighlightColor ?? Color.FromArgb(255, 214, 64))
                : (Voice2Color ?? Color.FromArgb(110, 200, 255));
            Color? c = AskHex("Voice " + voice + " color", start);
            if (c.HasValue) SetVoiceColor(voice, c);
        }

        void SetVoiceColor(int voice, Color? c)
        {
            if (voice == 1) Voice1Color = c; else Voice2Color = c;
            if (VoiceColorChanged != null) VoiceColorChanged(voice, c);
            Invalidate();
        }

        static int Side(LyricLine l)
        {
            // 0 = centered (no voice), 1 = left (v1, v3...), 2 = right (v2, v4...)
            if (string.IsNullOrEmpty(l.Voice) || l.Voice.Length < 2) return 0;
            int n;
            if (!int.TryParse(l.Voice.Substring(1), out n)) return 0;
            return n % 2 == 1 ? 1 : 2;
        }
        void SetHighlight(Color? c)
        {
            HighlightColor = c;
            if (HighlightChanged != null) HighlightChanged(c);
            Invalidate();
        }

        int HitTest(Point p)
        {
            if (layoutSource == null || layoutSource.Count == 0 || layoutSource[0].Unsynced) return -1;
            for (int i = 0; i < layout.Count; i++)
            {
                if (layout[i].Rows.Count == 0) continue;
                float y = layout[i].Top - scrollY;
                if (p.Y >= y - LineGap / 2f && p.Y <= y + layout[i].Height + LineGap / 2f) return i;
            }
            return -1;
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            Cursor = HitTest(e.Location) >= 0 ? Cursors.Hand : Cursors.Default;
        }

        protected override void OnMouseClick(MouseEventArgs e)
        {
            base.OnMouseClick(e);
            if (e.Button != MouseButtons.Left || SeekRequested == null) return;

            int i = HitTest(e.Location);
            if (i < 0) return;

            browseOffset = 0f;                       // glide back to the clicked line
            SeekRequested(layout[i].Line.Start);
            Invalidate();
        }

        // ---------- input ----------
        protected override void OnMouseEnter(EventArgs e)
        {
            base.OnMouseEnter(e);
            // needed so the mouse wheel reaches this control
            Form owner = FindForm();
            if (owner != null && owner == Form.ActiveForm && !Focused) Focus();
        }

        protected override void OnMouseWheel(MouseEventArgs e)
        {
            if ((ModifierKeys & Keys.Control) == Keys.Control)
            {
                fontSize = Math.Max(8f, Math.Min(32f, fontSize + (e.Delta > 0 ? 1 : -1)));
                if (fontSizeChanged != null) fontSizeChanged(fontSize);
                Invalidate();
            }
            else if (layoutSource != null && layoutSource.Count > 0)
            {
                float step = -e.Delta / 120f * lineHeight * 3f;
                if (layoutSource[0].Unsynced)
                {
                    manualScroll += step;
                }
                else
                {
                    browseOffset += step;
                    lastWheelTick = clock.ElapsedMilliseconds;
                }
                Invalidate();
            }
            base.OnMouseWheel(e);
        }

        // ---------- layout ----------
        static bool CanBreak(string prev, string next)
        {
            bool prevSpace = prev.Length > 0 && char.IsWhiteSpace(prev[prev.Length - 1]);
            bool nextSpace = next.Length > 0 && char.IsWhiteSpace(next[0]);
            return prevSpace || nextSpace;
        }

        float Measure(Graphics g, string text)
        {
            if (text.Length == 0) return 0f;
            return g.MeasureString(text, font, PointF.Empty, fmt).Width;
        }

        void FinishRow(Graphics g, Row row)
        {
            Piece last = row.Pieces[row.Pieces.Count - 1];
            last.Text = last.Text.TrimEnd();
            last.W = Measure(g, last.Text);
            row.Width = last.X + last.W;
        }

        LineLayout BuildLine(Graphics g, LyricLine line, float maxW)
        {
            var ll = new LineLayout { Line = line };
            List<LyricWord> words = line.Words;
            var row = new Row();
            float curW = 0f;
            int i = 0;

            while (i < words.Count)
            {
                // a token = words that can't be split apart (syllables of one word)
                int j = i + 1;
                while (j < words.Count && !CanBreak(words[j - 1].Text, words[j].Text)) j++;

                float fit = 0f;
                for (int k = i; k < j; k++)
                    fit += Measure(g, k == j - 1 ? words[k].Text.TrimEnd() : words[k].Text);

                if (row.Pieces.Count > 0 && curW + fit > maxW)
                {
                    FinishRow(g, row);
                    ll.Rows.Add(row);
                    row = new Row();
                    curW = 0f;
                }

                for (int k = i; k < j; k++)
                {
                    string t = words[k].Text;
                    if (row.Pieces.Count == 0) t = t.TrimStart();
                    if (t.Length == 0) continue;
                    float w = Measure(g, t);
                    row.Pieces.Add(new Piece { Word = words[k], Text = t, X = curW, W = w });
                    curW += w;
                }
                i = j;
            }

            if (row.Pieces.Count > 0)
            {
                FinishRow(g, row);
                ll.Rows.Add(row);
            }

            ll.Height = ll.Rows.Count == 0 ? lineHeight * 0.5f : ll.Rows.Count * lineHeight;
            return ll;
        }

        void EnsureLayout(Graphics g, List<LyricLine> lines)
        {
            int w = ClientSize.Width;
            if (ReferenceEquals(lines, layoutSource) && w == layoutWidth && fontSize == layoutFontSize && font != null)
                return;

            layoutSource = lines;
            layoutWidth = w;
            layoutFontSize = fontSize;
            multiVoice = lines.Where(l => !string.IsNullOrEmpty(l.Voice)).Select(l => l.Voice.ToLowerInvariant()).Distinct().Count() >= 2;
            snapNext = true;

            if (font != null) font.Dispose();
            font = new Font("Segoe UI", fontSize, FontStyle.Bold, GraphicsUnit.Point);
            lineHeight = font.GetHeight(g);

            float maxW = Math.Max(40f, w - 2f * Pad);
            layout = new List<LineLayout>();
            float y = 0f;
            foreach (LyricLine line in lines)
            {
                LineLayout ll = BuildLine(g, line, maxW);
                ll.Top = y;
                y += ll.Height + LineGap;
                layout.Add(ll);
            }
            totalHeight = y;
        }
        // a line is lit if it is the newest started line, or an earlier one that is still being sung
        bool IsActiveLine(LyricLine l, bool isCur)
        {
            if (isCur) return true;
            if (l.Unsynced || l.Start > posMs) return false;

            int end = l.Start;
            foreach (LyricWord w in l.Words)
                if (w.End > end) end = w.End;

            return posMs <= end + 300;   // small grace period after its last word
        }
        static int FindCurrent(List<LyricLine> lines, int ms)
        {
            int idx = -1;
            for (int i = 0; i < lines.Count; i++)
            {
                if (lines[i].Start <= ms) idx = i;
                else break;
            }
            return idx;
        }

        // ---------- painting ----------
        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;

            Color back = Parent != null ? Parent.BackColor : Color.FromArgb(24, 24, 28);
            if (back.ToArgb() == SystemColors.Control.ToArgb()) back = Color.FromArgb(24, 24, 28);
            g.Clear(back);

            if (ClientSize.Width < 40 || ClientSize.Height < 20) return;

            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;

            bool dark = (0.299 * back.R + 0.587 * back.G + 0.114 * back.B) < 128;
            Color dimCol = dark ? Color.FromArgb(90, 255, 255, 255) : Color.FromArgb(110, 0, 0, 0);
            Color nearCol = dark ? Color.FromArgb(190, 255, 255, 255) : Color.FromArgb(190, 0, 0, 0);
            Color hiCol = HighlightColor.HasValue ? Color.FromArgb(255, HighlightColor.Value) : (dark ? Color.FromArgb(255, 255, 214, 64) : Color.FromArgb(255, 0, 102, 204));
            Color v1Col = Voice1Color.HasValue ? Color.FromArgb(255, Voice1Color.Value) : hiCol;
            Color v2Col = Voice2Color.HasValue ? Color.FromArgb(255, Voice2Color.Value) : (dark ? Color.FromArgb(255, 110, 200, 255) : Color.FromArgb(255, 200, 40, 90));

            List <LyricLine> lines = getLines();
            if (lines == null || lines.Count == 0)
            {
                using (var f = new Font("Segoe UI", Math.Max(8f, fontSize * 0.8f), FontStyle.Regular, GraphicsUnit.Point))
                using (var b = new SolidBrush(dimCol))
                using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                {
                    g.DrawString("No lyrics", f, b, new RectangleF(0, 0, ClientSize.Width, ClientSize.Height), sf);
                }
                layoutSource = lines;
                return;
            }

            EnsureLayout(g, lines);
            bool unsynced = lines[0].Unsynced;

            // ---- scrolling ----
            long now = clock.ElapsedMilliseconds;
            float dt = Math.Min(now - lastPaintTick, 100);
            lastPaintTick = now;

            int cur = unsynced ? -1 : FindCurrent(lines, posMs);
            float target;
            if (unsynced)
            {
                float max = Math.Max(0f, totalHeight - ClientSize.Height + Pad);
                manualScroll = Math.Max(0f, Math.Min(max, manualScroll));
                target = manualScroll;
            }
            else
            {
                int curIdx = Math.Max(cur, 0);
                int firstIdx = curIdx;
                for (int k = 0; k < curIdx; k++)
                {
                    if (IsActiveLine(layout[k].Line, false)) { firstIdx = k; break; }
                }

                float blockTop = layout[firstIdx].Top;
                float blockBottom = layout[curIdx].Top + layout[curIdx].Height;
                if (blockBottom - blockTop > ClientSize.Height * 0.7f)
                    blockTop = layout[curIdx].Top;     // too tall to show together, follow the newest line

                if (browseOffset != 0f && now - lastWheelTick > 3000) browseOffset = 0f;
                target = (blockTop + blockBottom) / 2f - ClientSize.Height * 0.4f + browseOffset;
            }
            scrollTarget = target;

            if (snapNext || Math.Abs(target - scrollY) > ClientSize.Height * 3f)
            {
                scrollY = target;
                snapNext = false;
            }
            else
            {
                scrollY += (target - scrollY) * (1f - (float)Math.Exp(-dt / 120.0));
            }

            // ---- draw ----
            using (var dimBrush = new SolidBrush(dimCol))
            using (var nearBrush = new SolidBrush(nearCol))
            using (var hiBrush = new SolidBrush(hiCol))
            using (var v1Brush = new SolidBrush(v1Col))
            using (var v2Brush = new SolidBrush(v2Col))
            {
                for (int li = 0; li < layout.Count; li++)
                {
                    LineLayout ll = layout[li];
                    float y = ll.Top - scrollY;
                    if (y + ll.Height < -lineHeight || y > ClientSize.Height) continue;

                    bool isCur = li == cur;
                    bool lit = !unsynced && IsActiveLine(ll.Line, isCur);
                    int side = multiVoice ? Side(ll.Line) : 0;
                    Brush litBrush = side == 1 ? (Brush)v1Brush : side == 2 ? (Brush)v2Brush : (Brush)hiBrush;
                    Brush baseBrush = (unsynced || lit) ? nearBrush : dimBrush;

                    for (int r = 0; r < ll.Rows.Count; r++)
                    {
                        Row row = ll.Rows[r];
                        float rx = side == 1 ? Pad : side == 2 ? ClientSize.Width - Pad - row.Width : (ClientSize.Width - row.Width) / 2f;
                        float ry = y + r * lineHeight;

                        foreach (Piece p in row.Pieces)
                        {
                            float px = rx + p.X;
                            g.DrawString(p.Text, font, baseBrush, px, ry, fmt);

                            if (!lit) continue;

                            float prog = 0f;
                            LyricWord w = p.Word;
                            if (posMs >= w.End) prog = 1f;
                            else if (posMs > w.Start) prog = (posMs - w.Start) / (float)Math.Max(w.End - w.Start, 1);
                            if (ll.Line.Plain) prog = 1f;

                            if (prog > 0f)
                            {
                                g.SetClip(new RectangleF(px, ry - 2f, p.W * prog, lineHeight + 4f));
                                g.DrawString(p.Text, font, litBrush, px, ry, fmt);
                                g.ResetClip();
                            }
                        }
                    }
                }
            }
        }
    }
}