using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace KopierCheck
{
    internal sealed class MainForm : Form
    {
        // ---- Farben ------------------------------------------------------
        static readonly Color NoteColor = Color.FromArgb(255, 246, 168);    // Notizzettel-Gelb
        static readonly Color PendingColor = Color.FromArgb(255, 222, 89);  // Taste erkannt, warte …
        static readonly Color OkColor = Color.FromArgb(110, 226, 122);      // kopiert
        static readonly Color SlowColor = Color.FromArgb(255, 165, 60);     // kopiert, aber langsam
        static readonly Color FailColor = Color.FromArgb(255, 95, 95);      // Taste kam an, nix kopiert
        static readonly Color MouseColor = Color.FromArgb(135, 192, 255);   // kopiert ohne Tastenkürzel
        static readonly Color MissColor = Color.FromArgb(200, 160, 255);    // knapp daneben

        // ---- Schwellen ---------------------------------------------------
        const int SlowThresholdMs = 400;   // ab hier gilt "langsam / hing"
        const int TimeoutMs = 2500;        // ab hier gilt "nichts kopiert"
        const int DebounceMs = 250;        // manche Programme schreiben mehrfach pro Kopiervorgang
        const int HoldMs = 700;            // so lange volle Farbe, danach ausblenden
        const int CtrlAloneWaitMs = 450;   // kurz warten, ob doch noch ein C kommt

        const string Legend =
            "Grün  = Strg+C kam an und es wurde kopiert\n" +
            "Orange = kopiert, aber das Programm hat getrödelt (hing)\n" +
            "Rot   = Strg+C kam an, aber das Programm hat NICHT kopiert\n" +
            "Blau  = kopiert ohne Tastenkürzel (Maus, Menü, anderes Programm)\n" +
            "Lila  = knapp daneben (Strg und C nicht gleichzeitig)\n" +
            "Gar kein Aufleuchten = der Tastendruck kam nie an (Tastatur/Finger)";

        // ---- UI ----------------------------------------------------------
        readonly TableLayoutPanel layout;
        readonly FlowLayoutPanel footer;
        readonly Label statusLabel;
        readonly Label statsLabel;
        readonly ListBox logList;
        readonly TextBox notes;
        readonly CheckBox chkTopMost;
        readonly CheckBox chkPreview;
        readonly CheckBox chkMiss;
        readonly NumericUpDown numFade;
        readonly System.Windows.Forms.Timer tick;
        readonly System.Windows.Forms.Timer saveTimer;
        readonly ToolTip tip;

        // ---- Zustand -----------------------------------------------------
        long pendingKeyMs = -1;
        string pendingKeyName;
        string pendingApp;
        long lateKeyMs = -1;
        string lateKeyName;
        long lastClipMs = -100000;
        long lastCopyKeyMs = -100000;
        long ctrlAloneMs = -1;

        Color flashColor = NoteColor;
        long flashStartMs = -100000;
        bool holdFlash;
        Color currentColor = Color.Empty;

        string lastResult;
        long lastResultMs = -1;

        int cntOk, cntSlow, cntFail, cntMouse, cntMiss;

        KeyboardWatcher watcher;
        bool hookOk;
        bool clipboardOk;
        bool loading;

        readonly string dataDir;
        readonly string notesPath;
        readonly string settingsPath;

        public MainForm()
        {
            loading = true;
            dataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "KopierCheck");
            notesPath = Path.Combine(dataDir, "notiz.txt");
            settingsPath = Path.Combine(dataDir, "einstellungen.ini");

            float s;
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) s = g.DpiX / 96f;

            AutoScaleMode = AutoScaleMode.None;
            Text = "Kopier-Check";
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = true;
            TopMost = true;
            Font = new Font("Segoe UI", 9f);
            MinimumSize = new Size((int)(240 * s), (int)(240 * s));
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            tip = new ToolTip { AutoPopDelay = 20000, InitialDelay = 400 };

            layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 5,
                Padding = new Padding((int)(8 * s), (int)(4 * s), (int)(8 * s), (int)(4 * s)),
                Margin = new Padding(0)
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44 * s));  // Status
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 20 * s));  // Zähler
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 92 * s));  // Protokoll
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));     // Notizen
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58 * s));  // Optionen

            statusLabel = new Label
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                Font = new Font("Segoe UI", 11.5f, FontStyle.Bold),
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                Text = "Bereit – drück irgendwo Strg+C"
            };
            tip.SetToolTip(statusLabel, Legend);

            statsLabel = new Label
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                Font = new Font("Segoe UI", 8.5f),
                ForeColor = Color.FromArgb(95, 85, 40),
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true
            };
            tip.SetToolTip(statsLabel, Legend);

            logList = new ListBox
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, (int)(2 * s), 0, (int)(4 * s)),
                BorderStyle = BorderStyle.None,
                Font = new Font("Consolas", 8.5f),
                IntegralHeight = false,
                SelectionMode = SelectionMode.None,
                HorizontalScrollbar = true
            };

            notes = new TextBox
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                Multiline = true,
                AcceptsReturn = true,
                AcceptsTab = true,
                WordWrap = true,
                ScrollBars = ScrollBars.Vertical,
                BorderStyle = BorderStyle.None,
                Font = new Font("Segoe UI", 11f)
            };
            notes.KeyDown += (o, e) =>
            {
                if (e.Control && e.KeyCode == Keys.A) { notes.SelectAll(); e.SuppressKeyPress = true; }
            };
            tip.SetToolTip(notes, "Notizen – werden automatisch lokal gespeichert");

            footer = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                WrapContents = true,
                FlowDirection = FlowDirection.LeftToRight
            };
            chkTopMost = new CheckBox { Text = "Immer vorne", AutoSize = true, Checked = true, Margin = new Padding(0, 2, 8, 0) };
            chkPreview = new CheckBox { Text = "Textvorschau", AutoSize = true, Checked = false, Margin = new Padding(0, 2, 8, 0) };
            chkMiss = new CheckBox { Text = "Fehlgriffe", AutoSize = true, Checked = true, Margin = new Padding(0, 2, 8, 0) };
            tip.SetToolTip(chkPreview, "Zeigt die ersten Zeichen des kopierten Texts im Protokoll (nur hier im Fenster).");
            tip.SetToolTip(chkMiss, "Lila melden, wenn Strg und C nicht gleichzeitig gedrückt waren.\n" +
                                    "Kann bei Strg+Mausklick auch mal falsch anschlagen.");
            var lblFade = new Label { Text = "Leuchten (s):", AutoSize = true, Margin = new Padding(0, (int)(6 * s), 2, 0) };
            numFade = new NumericUpDown
            {
                Minimum = 1,
                Maximum = 30,
                Value = 5,
                Width = (int)(44 * s),
                Margin = new Padding(0, (int)(3 * s), 8, 0)
            };
            var btnReset = new Button
            {
                Text = "Zähler 0",
                AutoSize = true,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(0, (int)(2 * s), 0, 0)
            };
            btnReset.FlatAppearance.BorderColor = Color.FromArgb(180, 160, 80);
            btnReset.Click += (o, e) => ResetCounters();
            footer.Controls.Add(chkTopMost);
            footer.Controls.Add(chkPreview);
            footer.Controls.Add(chkMiss);
            footer.Controls.Add(lblFade);
            footer.Controls.Add(numFade);
            footer.Controls.Add(btnReset);

            layout.Controls.Add(statusLabel, 0, 0);
            layout.Controls.Add(statsLabel, 0, 1);
            layout.Controls.Add(logList, 0, 2);
            layout.Controls.Add(notes, 0, 3);
            layout.Controls.Add(footer, 0, 4);
            Controls.Add(layout);

            // Standardgröße/-position: unten rechts
            var wa = Screen.PrimaryScreen.WorkingArea;
            Size = new Size((int)(340 * s), (int)(460 * s));
            Location = new Point(wa.Right - Width - (int)(24 * s), wa.Bottom - Height - (int)(24 * s));

            LoadSettings();
            LoadNotes();

            chkTopMost.CheckedChanged += (o, e) => { TopMost = chkTopMost.Checked; SaveSettings(); };
            chkPreview.CheckedChanged += (o, e) => SaveSettings();
            chkMiss.CheckedChanged += (o, e) => SaveSettings();
            numFade.ValueChanged += (o, e) => SaveSettings();

            saveTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            saveTimer.Tick += (o, e) => { saveTimer.Stop(); SaveNotes(); };
            notes.TextChanged += (o, e) => { if (!loading) { saveTimer.Stop(); saveTimer.Start(); } };

            tick = new System.Windows.Forms.Timer { Interval = 40 };
            tick.Tick += OnTick;

            ApplyColor(NoteColor);
            UpdateStats();
            loading = false;
        }

        // ================================================================
        //  Start / Ende
        // ================================================================

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            watcher = new KeyboardWatcher();
            watcher.CopyKey += (name, hwnd, t) => Post(() => OnCopyKey(name, hwnd, t));
            watcher.LateC += (gap, t) => Post(() => OnLateC(gap, t));
            watcher.CtrlAlone += t => Post(() => { if (pendingKeyMs < 0) ctrlAloneMs = t; });
            hookOk = watcher.Start();

            if (!clipboardOk)
                statusLabel.Text = "⚠ Zwischenablage kann nicht überwacht werden";
            else if (!hookOk)
                statusLabel.Text = "⚠ Tastatur-Überwachung nicht verfügbar";

            tick.Start();
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            clipboardOk = Native.AddClipboardFormatListener(Handle);
        }

        protected override void OnHandleDestroyed(EventArgs e)
        {
            Native.RemoveClipboardFormatListener(Handle);
            base.OnHandleDestroyed(e);
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            tick.Stop();
            saveTimer.Stop();
            SaveNotes();
            SaveSettings();
            base.OnFormClosing(e);
        }

        protected override void OnResizeEnd(EventArgs e)
        {
            base.OnResizeEnd(e);
            SaveSettings();
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_CLIPBOARDUPDATE)
            {
                OnClipboardUpdate();
                m.Result = IntPtr.Zero;
                return;
            }
            base.WndProc(ref m);
        }

        void Post(Action a)
        {
            try
            {
                if (IsHandleCreated && !IsDisposed) BeginInvoke(a);
            }
            catch
            {
                // Fenster wird gerade geschlossen
            }
        }

        // ================================================================
        //  Ereignisse
        // ================================================================

        void OnCopyKey(string name, IntPtr hwnd, long t)
        {
            pendingKeyMs = t;
            pendingKeyName = name;
            pendingApp = Native.ProcessNameOf(hwnd);
            lateKeyMs = -1;
            lastCopyKeyMs = t;
            Flash(PendingColor, "… " + name + " erkannt – warte auf Zwischenablage", true);
        }

        void OnClipboardUpdate()
        {
            long now = Clock.Ms;
            if (now - lastClipMs < DebounceMs)
            {
                lastClipMs = now; // gehört noch zum selben Kopiervorgang
                return;
            }
            lastClipMs = now;

            string owner = Native.ProcessNameOf(Native.GetClipboardOwner());
            string kind = ClipKind();

            if (pendingKeyMs >= 0)
            {
                long d = Math.Max(0, now - pendingKeyMs);
                string name = pendingKeyName;
                string app = pendingApp;
                pendingKeyMs = -1;

                if (d <= SlowThresholdMs)
                {
                    cntOk++;
                    Flash(OkColor, "✓ Kopiert – " + d + " ms nach " + name, false);
                    SetResult("✓ " + d + " ms");
                    AddLog("✓ " + name + " in " + app + " → " + d + " ms · " + kind);
                }
                else
                {
                    cntSlow++;
                    Flash(SlowColor, "⚠ Kopiert, aber langsam: " + d + " ms", false);
                    SetResult("⚠ langsam " + d + " ms");
                    AddLog("⚠ " + name + " in " + app + " → erst nach " + d + " ms · " + kind);
                }
            }
            else if (lateKeyMs >= 0 && now - lateKeyMs < 30000)
            {
                // War schon als "nichts kopiert" gemeldet – kam doch noch: Programm hing
                long d = now - lateKeyMs;
                lateKeyMs = -1;
                if (cntFail > 0) cntFail--;
                cntSlow++;
                Flash(SlowColor, "⚠ Doch noch kopiert – " + FormatMs(d) + " nach " + lateKeyName, false);
                SetResult("⚠ hing " + FormatMs(d));
                AddLog("⚠ " + lateKeyName + " → kam doch noch nach " + FormatMs(d) + " (Programm hing) · " + kind);
            }
            else
            {
                cntMouse++;
                Flash(MouseColor, "● Kopiert ohne Tastenkürzel", false);
                SetResult("● ohne Taste");
                AddLog("● ohne Taste – von " + owner + " · " + kind);
            }

            UpdateStats();

            if (chkPreview.Checked && kind == "Text")
                Post(AppendPreview); // erst Farbe zeigen, dann Inhalt lesen
        }

        void OnLateC(long gap, long t)
        {
            ctrlAloneMs = -1; // gehört zum selben Fehlgriff
            if (!chkMiss.Checked) return;
            cntMiss++;
            AddLog("~ C kam " + gap + " ms NACH dem Loslassen von Strg");
            if (pendingKeyMs < 0)
            {
                Flash(MissColor, "~ Knapp daneben: Strg zu früh losgelassen", false);
                SetResult("~ daneben");
            }
            UpdateStats();
        }

        void ReportCtrlAlone(long t)
        {
            if (!chkMiss.Checked) return;
            cntMiss++;
            AddLog("~ Nur Strg getippt – kein C angekommen");
            // Wurde danach schon richtig Strg+C gedrückt? Dann nur protokollieren.
            if (lastCopyKeyMs < t && pendingKeyMs < 0)
            {
                Flash(MissColor, "~ Nur Strg – das C kam nicht an", false);
                SetResult("~ daneben");
            }
            UpdateStats();
        }

        void OnTick(object sender, EventArgs e)
        {
            long now = Clock.Ms;

            if (ctrlAloneMs >= 0 && now - ctrlAloneMs > CtrlAloneWaitMs)
            {
                long t = ctrlAloneMs;
                ctrlAloneMs = -1;
                ReportCtrlAlone(t);
            }

            if (pendingKeyMs >= 0)
            {
                long waited = now - pendingKeyMs;
                if (waited > TimeoutMs)
                {
                    cntFail++;
                    lateKeyMs = pendingKeyMs;
                    lateKeyName = pendingKeyName;
                    AddLog("✗ " + pendingKeyName + " in " + pendingApp + " → nichts kopiert");
                    pendingKeyMs = -1;
                    Flash(FailColor, "✗ " + lateKeyName + " kam an – aber NICHT kopiert", false);
                    SetResult("✗ nicht kopiert");
                    UpdateStats();
                }
                else if (waited > SlowThresholdMs)
                {
                    SetStatus("… " + pendingKeyName + " erkannt – warte seit " + waited + " ms");
                }
            }

            UpdateColor(now);
        }

        // ================================================================
        //  Anzeige
        // ================================================================

        void Flash(Color c, string text, bool hold)
        {
            flashColor = c;
            flashStartMs = Clock.Ms;
            holdFlash = hold;
            SetStatus(text);
            UpdateColor(flashStartMs);
        }

        void SetResult(string r)
        {
            lastResult = r;
            lastResultMs = Clock.Ms;
        }

        void SetStatus(string text)
        {
            if (statusLabel.Text != text) statusLabel.Text = text;
        }

        void UpdateColor(long now)
        {
            Color target;
            if (holdFlash)
            {
                target = flashColor;
            }
            else
            {
                long el = now - flashStartMs;
                double fade = (double)numFade.Value * 1000.0;
                if (el <= HoldMs) target = flashColor;
                else if (el >= HoldMs + fade)
                {
                    target = NoteColor;
                    if (pendingKeyMs < 0) SetStatus(IdleText(now));
                }
                else target = Lerp(flashColor, NoteColor, (el - HoldMs) / fade);
            }
            if (target.ToArgb() != currentColor.ToArgb()) ApplyColor(target);
        }

        string IdleText(long now)
        {
            if (!clipboardOk) return "⚠ Zwischenablage kann nicht überwacht werden";
            if (!hookOk) return "⚠ Tastatur-Überwachung nicht verfügbar";
            if (lastResult == null) return "Bereit – drück irgendwo Strg+C";
            return "Bereit · zuletzt " + lastResult + " (vor " + Ago(now - lastResultMs) + ")";
        }

        void ApplyColor(Color c)
        {
            currentColor = c;
            BackColor = c;
            layout.BackColor = c;
            footer.BackColor = c;
            logList.BackColor = c;
            notes.BackColor = c;
        }

        void UpdateStats()
        {
            statsLabel.Text = "✓ " + cntOk + "   ⚠ langsam " + cntSlow + "   ✗ " + cntFail +
                              "   ● ohne Taste " + cntMouse + "   ~ daneben " + cntMiss;
        }

        void ResetCounters()
        {
            cntOk = cntSlow = cntFail = cntMouse = cntMiss = 0;
            lastResult = null;
            logList.Items.Clear();
            UpdateStats();
            SetStatus(IdleText(Clock.Ms));
        }

        void AddLog(string text)
        {
            logList.Items.Insert(0, DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "  " + text);
            while (logList.Items.Count > 60) logList.Items.RemoveAt(logList.Items.Count - 1);
        }

        static Color Lerp(Color a, Color b, double t)
        {
            if (t < 0) t = 0;
            if (t > 1) t = 1;
            return Color.FromArgb(
                (int)Math.Round(a.R + (b.R - a.R) * t),
                (int)Math.Round(a.G + (b.G - a.G) * t),
                (int)Math.Round(a.B + (b.B - a.B) * t));
        }

        static string Ago(long ms)
        {
            long sec = ms / 1000;
            if (sec < 60) return sec + " s";
            if (sec < 3600) return (sec / 60) + " min";
            return (sec / 3600) + " h";
        }

        static string FormatMs(long ms)
        {
            if (ms < 1000) return ms + " ms";
            return (ms / 1000.0).ToString("0.0", CultureInfo.GetCultureInfo("de-DE")) + " s";
        }

        // ================================================================
        //  Zwischenablage (nur lesen, nur lokal)
        // ================================================================

        /// <summary>Art des Inhalts – ohne den Inhalt selbst anzufassen.</summary>
        static string ClipKind()
        {
            try
            {
                if (Native.IsClipboardFormatAvailable(Native.CF_HDROP)) return "Dateien";
                if (Native.IsClipboardFormatAvailable(Native.CF_UNICODETEXT)) return "Text";
                if (Native.IsClipboardFormatAvailable(Native.CF_DIB) ||
                    Native.IsClipboardFormatAvailable(Native.CF_DIBV5) ||
                    Native.IsClipboardFormatAvailable(Native.CF_BITMAP)) return "Bild";
                return Native.CountClipboardFormats() == 0 ? "leer" : "anderes Format";
            }
            catch
            {
                return "?";
            }
        }

        void AppendPreview()
        {
            string p = ReadTextPreview();
            if (p == null || logList.Items.Count == 0) return;
            logList.Items[0] = logList.Items[0] + " " + p;
        }

        string ReadTextPreview()
        {
            if (!Native.IsClipboardFormatAvailable(Native.CF_UNICODETEXT)) return null;

            bool opened = false;
            for (int i = 0; i < 3 && !opened; i++)
            {
                opened = Native.OpenClipboard(Handle);
                if (!opened) Thread.Sleep(20);
            }
            if (!opened) return "(gerade gesperrt)";

            try
            {
                IntPtr h = Native.GetClipboardData(Native.CF_UNICODETEXT);
                if (h == IntPtr.Zero) return null;
                IntPtr ptr = Native.GlobalLock(h);
                if (ptr == IntPtr.Zero) return null;
                try
                {
                    ulong bytes = Native.GlobalSize(h).ToUInt64();
                    int chars = (int)Math.Min(bytes / 2, 1000000UL);
                    string t = Marshal.PtrToStringUni(ptr, chars);
                    int z = t.IndexOf('\0');
                    if (z >= 0) t = t.Substring(0, z);
                    int len = t.Length;
                    var sb = new StringBuilder();
                    foreach (char ch in t)
                    {
                        if (sb.Length >= 40) break;
                        sb.Append(char.IsControl(ch) ? ' ' : ch);
                    }
                    string shortText = sb.ToString();
                    if (len > 40) shortText += "…";
                    return "(" + len + " Z.) „" + shortText + "“";
                }
                finally
                {
                    Native.GlobalUnlock(h);
                }
            }
            catch
            {
                return null;
            }
            finally
            {
                Native.CloseClipboard();
            }
        }

        // ================================================================
        //  Speichern (lokal unter %APPDATA%\KopierCheck)
        // ================================================================

        void LoadNotes()
        {
            try
            {
                if (File.Exists(notesPath)) notes.Text = File.ReadAllText(notesPath, Encoding.UTF8);
            }
            catch
            {
            }
        }

        void SaveNotes()
        {
            try
            {
                Directory.CreateDirectory(dataDir);
                string tmp = notesPath + ".tmp";
                File.WriteAllText(tmp, notes.Text, new UTF8Encoding(false));
                if (File.Exists(notesPath)) File.Replace(tmp, notesPath, null);
                else File.Move(tmp, notesPath);
            }
            catch
            {
            }
        }

        void LoadSettings()
        {
            var d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                if (File.Exists(settingsPath))
                {
                    foreach (string line in File.ReadAllLines(settingsPath, Encoding.UTF8))
                    {
                        int i = line.IndexOf('=');
                        if (i > 0) d[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
                    }
                }
            }
            catch
            {
            }

            int x, y, w, h;
            if (TryInt(d, "x", out x) && TryInt(d, "y", out y) && TryInt(d, "breite", out w) && TryInt(d, "hoehe", out h))
            {
                var r = new Rectangle(x, y, Math.Max(w, MinimumSize.Width), Math.Max(h, MinimumSize.Height));
                foreach (var sc in Screen.AllScreens)
                {
                    if (sc.WorkingArea.IntersectsWith(r)) { Bounds = r; break; }
                }
            }

            string v;
            if (d.TryGetValue("immer_vorne", out v)) chkTopMost.Checked = v == "1";
            if (d.TryGetValue("textvorschau", out v)) chkPreview.Checked = v == "1";
            if (d.TryGetValue("fehlgriffe", out v)) chkMiss.Checked = v == "1";
            int f;
            if (TryInt(d, "leuchten_s", out f)) numFade.Value = Math.Max(1, Math.Min(30, f));
            TopMost = chkTopMost.Checked;
        }

        void SaveSettings()
        {
            if (loading) return;
            try
            {
                Directory.CreateDirectory(dataDir);
                Rectangle r = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
                var sb = new StringBuilder();
                sb.AppendLine("x=" + r.X);
                sb.AppendLine("y=" + r.Y);
                sb.AppendLine("breite=" + r.Width);
                sb.AppendLine("hoehe=" + r.Height);
                sb.AppendLine("immer_vorne=" + (chkTopMost.Checked ? "1" : "0"));
                sb.AppendLine("textvorschau=" + (chkPreview.Checked ? "1" : "0"));
                sb.AppendLine("fehlgriffe=" + (chkMiss.Checked ? "1" : "0"));
                sb.AppendLine("leuchten_s=" + (int)numFade.Value);
                File.WriteAllText(settingsPath, sb.ToString(), new UTF8Encoding(false));
            }
            catch
            {
            }
        }

        static bool TryInt(Dictionary<string, string> d, string key, out int value)
        {
            value = 0;
            string s;
            return d.TryGetValue(key, out s) && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }
    }
}
