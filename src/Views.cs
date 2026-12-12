using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace KopierCheck
{
    /// <summary>
    /// Große Ergebnis-Karte: Symbol, Klartext-Überschrift, Erklärung und der Ablauf
    /// Tastatur → Programm → Zwischenablage, damit man sieht, WO es gehakt hat.
    /// </summary>
    internal sealed class VerdictView : Control
    {
        readonly float s;
        readonly Font headFont;
        readonly Font detailFont;
        readonly Font smallFont;
        readonly Font smallBold;
        readonly Font symbolFont;

        public Kind Kind = Kind.None;
        public string Headline = "Bereit";
        public string Detail = "";
        public Stage KeyStage = Stage.Off;
        public Stage AppStage = Stage.Off;
        public Stage ClipStage = Stage.Off;
        public string KeyLabel = "Tastatur";
        public string AppLabel = "Programm";
        public string DelayText = "";
        string ago = "";

        public readonly Button SettingsButton;

        public VerdictView(float scale)
        {
            s = scale;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            headFont = new Font("Segoe UI", 13f, FontStyle.Bold);
            detailFont = new Font("Segoe UI", 9.5f);
            smallFont = new Font("Segoe UI", 8f);
            smallBold = new Font("Segoe UI", 8.5f, FontStyle.Bold);
            symbolFont = new Font("Segoe UI Symbol", 18f, FontStyle.Bold);

            SettingsButton = new Button
            {
                Text = "⚙",
                Font = new Font("Segoe UI Symbol", 11f),
                FlatStyle = FlatStyle.Flat,
                Size = new Size(S(28), S(28)),
                TabStop = false,
                Cursor = Cursors.Hand,
                BackColor = Color.Transparent,
                ForeColor = Palette.Text
            };
            SettingsButton.FlatAppearance.BorderSize = 0;
            SettingsButton.FlatAppearance.MouseOverBackColor = Color.FromArgb(235, 225, 170);
            SettingsButton.FlatAppearance.MouseDownBackColor = Color.FromArgb(215, 205, 150);
            Controls.Add(SettingsButton);
        }

        int S(float v)
        {
            return (int)Math.Round(v * s);
        }

        public void SetAgo(string a)
        {
            if (a != ago)
            {
                ago = a;
                Invalidate();
            }
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            SettingsButton.Location = new Point(Width - SettingsButton.Width - S(4), S(4));
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;

            int pad = S(12);
            int d = S(48);
            Color main = Kind == Kind.None ? Palette.Off : Palette.Strong(Palette.For(Kind));

            // Symbol
            var circle = new Rectangle(pad, pad, d, d);
            using (var b = new SolidBrush(main)) g.FillEllipse(b, circle);
            TextRenderer.DrawText(g, Palette.Symbol(Kind), symbolFont, circle, Color.White, main,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding | TextFormatFlags.SingleLine);

            int x = circle.Right + S(10);
            int right = SettingsButton.Left - S(2);

            // "vor 12 s"
            Size agoSize = string.IsNullOrEmpty(ago) ? Size.Empty : TextRenderer.MeasureText(ago, smallFont);
            if (agoSize.Width > 0)
                TextRenderer.DrawText(g, ago, smallFont, new Point(right - agoSize.Width, pad - S(2)), Palette.SubText, BackColor);

            var headRect = new Rectangle(x, pad - S(4), Math.Max(10, right - x - agoSize.Width - S(4)), S(28));
            TextRenderer.DrawText(g, Headline, headFont, headRect, Palette.Text, BackColor,
                TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            var detRect = new Rectangle(x, headRect.Bottom, Math.Max(10, Width - x - pad), S(40));
            TextRenderer.DrawText(g, Detail, detailFont, detRect, Color.FromArgb(60, 55, 35), BackColor,
                TextFormatFlags.Left | TextFormatFlags.Top | TextFormatFlags.WordBreak |
                TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);

            // Ablauf: Tastatur → Programm → Zwischenablage
            int py = S(90);
            int nd = S(16);
            int left = pad + S(36);
            int rightX = Width - pad - S(40);
            int[] xs = { left, (left + rightX) / 2, rightX };
            Stage[] st = { KeyStage, AppStage, ClipStage };
            string[] labels = { KeyLabel, AppLabel, "Zwischenablage" };

            for (int i = 0; i < 2; i++)
            {
                Color c = st[i + 1] == Stage.Off ? Palette.Off : Palette.StageColor(st[i + 1]);
                using (var pen = new Pen(c, Math.Max(2f, 3f * s)))
                {
                    if (st[i + 1] == Stage.Off) pen.DashStyle = DashStyle.Dot;
                    g.DrawLine(pen, xs[i] + nd / 2 + S(3), py + nd / 2, xs[i + 1] - nd / 2 - S(3), py + nd / 2);
                }
            }

            for (int i = 0; i < 3; i++)
            {
                var r = new Rectangle(xs[i] - nd / 2, py, nd, nd);
                Color c = Palette.StageColor(st[i]);
                using (var b = new SolidBrush(st[i] == Stage.Off ? BackColor : c)) g.FillEllipse(b, r);
                using (var pen = new Pen(st[i] == Stage.Off ? Palette.Off : Palette.Strong(c), Math.Max(1.5f, 2f * s)))
                    g.DrawEllipse(pen, r);

                string mark = StageMark(st[i]);
                if (mark.Length > 0)
                    TextRenderer.DrawText(g, mark, smallBold, r, Color.White, c,
                        TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);

                var lr = new Rectangle(xs[i] - S(48), r.Bottom + S(2), S(96), S(16));
                TextRenderer.DrawText(g, labels[i], smallFont, lr,
                    st[i] == Stage.Off ? Palette.SubText : Palette.Text, BackColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.Top | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }

            if (!string.IsNullOrEmpty(DelayText))
            {
                var dr = new Rectangle(xs[1] - S(90), py - S(17), S(180), S(15));
                TextRenderer.DrawText(g, DelayText, smallBold, dr, Palette.Text, BackColor,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.Bottom | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix);
            }
        }

        static string StageMark(Stage st)
        {
            switch (st)
            {
                case Stage.Ok: return "✓";
                case Stage.Info: return "✓";
                case Stage.Bad: return "✕";
                case Stage.Warn: return "!";
                case Stage.Wait: return "…";
                default: return "";
            }
        }
    }

    /// <summary>
    /// Zeigt die zuletzt gedrückten Tasten als kleine Tastenkappen.
    /// Nur im Arbeitsspeicher, verblasst und verschwindet nach wenigen Sekunden.
    /// "+" = gleichzeitig gehalten, "›" = nacheinander.
    /// </summary>
    internal sealed class KeyStripView : Control
    {
        public const int VisibleMs = 8000;
        const int FadeStartMs = 5000;

        readonly float s;
        readonly Font capFont;
        readonly Font hintFont;
        public List<KeyHit> Presses;
        public bool TraceOn = true;

        public KeyStripView(float scale)
        {
            s = scale;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            capFont = new Font("Segoe UI", 9f, FontStyle.Bold);
            hintFont = new Font("Segoe UI", 8.5f, FontStyle.Italic);
        }

        int S(float v)
        {
            return (int)Math.Round(v * s);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(BackColor);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;

            int pad = S(10);
            var hintRect = new Rectangle(pad, 0, Width - 2 * pad, Height);
            var hintFlags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine |
                            TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;

            if (!TraceOn)
            {
                TextRenderer.DrawText(g, "⌨ Tasten-Spur ist aus (⚙ oben rechts)", hintFont, hintRect, Palette.SubText, BackColor, hintFlags);
                return;
            }

            long now = Clock.Ms;
            var vis = new List<KeyHit>();
            if (Presses != null)
                foreach (var p in Presses)
                    if (now - p.DownMs <= VisibleMs) vis.Add(p);

            if (vis.Count == 0)
            {
                TextRenderer.DrawText(g, "⌨ Hier siehst du, was die Tastatur schickt (nur im RAM, 8 s)",
                    hintFont, hintRect, Palette.SubText, BackColor, hintFlags);
                return;
            }

            int h = S(24);
            int y = (Height - h) / 2;
            float x = Width - pad;
            using (var sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
            {
                for (int i = vis.Count - 1; i >= 0; i--)
                {
                    var p = vis[i];
                    float w = Math.Max(S(24), g.MeasureString(p.Label, capFont).Width + S(10));
                    if (x - w < pad) break;
                    x -= w;

                    long age = now - p.DownMs;
                    int alpha = age <= FadeStartMs ? 255 : (int)(255 * (1.0 - (age - FadeStartMs) / (double)(VisibleMs - FadeStartMs)));
                    alpha = Math.Max(30, Math.Min(255, alpha));

                    Color fill = p.IsCtrl ? Color.FromArgb(200, 222, 255)
                               : p.IsCopy ? Color.FromArgb(190, 240, 196)
                               : Color.FromArgb(255, 255, 250);
                    bool pressed = p.UpMs < 0;
                    if (pressed) fill = Palette.Lerp(fill, Color.FromArgb(110, 110, 110), 0.3);
                    Color border = p.Bounce ? Color.FromArgb(220, 40, 40) : Color.FromArgb(160, 148, 100);

                    var r = new RectangleF(x, y, w, h);
                    using (var path = Palette.RoundRect(r, S(5)))
                    using (var b = new SolidBrush(Color.FromArgb(alpha, fill)))
                    using (var pen = new Pen(Color.FromArgb(alpha, border), p.Bounce ? 2.5f * s : 1.2f * s))
                    {
                        g.FillPath(b, path);
                        g.DrawPath(pen, path);
                    }
                    using (var tb = new SolidBrush(Color.FromArgb(alpha, pressed ? Color.White : Palette.Text)))
                        g.DrawString(p.Label, capFont, tb, r, sf);

                    if (i > 0)
                    {
                        var prev = vis[i - 1];
                        string sep = Separator(prev, p);
                        float sw = S(14);
                        x -= sw;
                        if (x < pad) break;
                        using (var sb = new SolidBrush(Color.FromArgb(alpha, sep == "+" ? Palette.Text : Palette.SubText)))
                            g.DrawString(sep, capFont, sb, new RectangleF(x, y, sw, h), sf);
                    }
                }
            }
        }

        /// <summary>"+" wenn die vorige Taste noch gehalten war, sonst "›" (oder Lücke bei langer Pause).</summary>
        public static string Separator(KeyHit prev, KeyHit cur)
        {
            if (prev.UpMs < 0 || prev.UpMs > cur.DownMs) return "+";
            return cur.DownMs - prev.UpMs > 1000 ? "·" : "›";
        }
    }
}
