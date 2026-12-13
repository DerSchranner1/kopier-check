using System;
using System.Drawing;
using System.Drawing.Drawing2D;

namespace KopierCheck
{
    internal enum Kind { None, Pending, Ok, Slow, Fail, Mouse, Miss, Paste }

    internal enum Stage { Off, Ok, Warn, Bad, Wait, Info }

    /// <summary>Ein Eintrag im Verlauf (nur im Arbeitsspeicher).</summary>
    internal sealed class CopyEvent
    {
        public Kind Kind;
        public DateTime When;
        public string Headline;
        public string Meta;
        public string Trace;

        public override string ToString()
        {
            return Headline;
        }
    }

    /// <summary>Ein Tastendruck für die Tasten-Spur (nur im Arbeitsspeicher, wird nach Sekunden verworfen).</summary>
    internal sealed class KeyHit
    {
        public uint Vk;
        public string Label;
        public long DownMs;
        public long UpMs = -1;
        public bool Bounce;
        public bool IsCtrl;
        public bool IsCopy;
    }

    internal static class Palette
    {
        public static readonly Color Note = Color.FromArgb(255, 246, 168);
        public static readonly Color BorderRest = Color.FromArgb(228, 208, 110);
        public static readonly Color Text = Color.FromArgb(40, 38, 30);
        public static readonly Color SubText = Color.FromArgb(105, 95, 60);

        public static readonly Color Pending = Color.FromArgb(255, 222, 89);
        public static readonly Color Ok = Color.FromArgb(110, 226, 122);
        public static readonly Color Slow = Color.FromArgb(255, 165, 60);
        public static readonly Color Fail = Color.FromArgb(255, 95, 95);
        public static readonly Color Mouse = Color.FromArgb(135, 192, 255);
        public static readonly Color Miss = Color.FromArgb(200, 160, 255);
        public static readonly Color Paste = Color.FromArgb(105, 212, 205);
        public static readonly Color Off = Color.FromArgb(214, 206, 160);
        public static readonly Color FrameRest = Color.FromArgb(226, 210, 120);

        public static Color For(Kind k)
        {
            switch (k)
            {
                case Kind.Pending: return Pending;
                case Kind.Ok: return Ok;
                case Kind.Slow: return Slow;
                case Kind.Fail: return Fail;
                case Kind.Mouse: return Mouse;
                case Kind.Miss: return Miss;
                case Kind.Paste: return Paste;
                default: return Note;
            }
        }

        public static string Symbol(Kind k)
        {
            switch (k)
            {
                case Kind.Pending: return "…";
                case Kind.Ok: return "✓";
                case Kind.Slow: return "!";
                case Kind.Fail: return "✕";
                case Kind.Mouse: return "✓";
                case Kind.Miss: return "~";
                case Kind.Paste: return "↓";
                default: return "?";
            }
        }

        public static Color StageColor(Stage st)
        {
            switch (st)
            {
                case Stage.Ok: return Strong(Ok);
                case Stage.Warn: return Strong(Slow);
                case Stage.Bad: return Strong(Fail);
                case Stage.Wait: return Strong(Pending);
                case Stage.Info: return Strong(Mouse);
                default: return Off;
            }
        }

        public static Color Strong(Color c)
        {
            return Lerp(c, Color.FromArgb(35, 35, 35), 0.32);
        }

        public static Color Lerp(Color a, Color b, double t)
        {
            if (t < 0) t = 0;
            if (t > 1) t = 1;
            return Color.FromArgb(
                (int)Math.Round(a.R + (b.R - a.R) * t),
                (int)Math.Round(a.G + (b.G - a.G) * t),
                (int)Math.Round(a.B + (b.B - a.B) * t));
        }

        public static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            float d = radius * 2;
            var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }
    }
}
