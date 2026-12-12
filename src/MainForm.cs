using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace KopierCheck
{
    internal sealed class MainForm : Form
    {
        // ---- Schwellen ---------------------------------------------------
        const int SlowThresholdMs = 400;   // ab hier: Programm hat getrödelt
        const int TimeoutMs = 2500;        // ab hier: nichts kopiert
        const int DebounceMs = 250;        // mehrere Updates pro Kopiervorgang zusammenfassen
        const int HoldMs = 900;            // so lange volle Farbe
        const int CtrlAloneWaitMs = 450;   // kurz warten, ob doch noch ein C kommt
        const int BounceMs = 30;           // Taste löst schneller wieder aus als ein Mensch kann
        const int KeepKeysMs = 10000;      // Tasten-Spur: danach aus dem RAM werfen

        const string Legend =
            "So liest du Kopier-Check:\n\n" +
            "Der Ablauf unter der Überschrift zeigt, wo es gehakt hat:\n" +
            "   Tastatur  →  Programm  →  Zwischenablage\n\n" +
            "✓ Grün – Taste kam an, Programm hat sofort kopiert.\n" +
            "! Orange – Taste kam an, aber das Programm hat getrödelt (hing).\n" +
            "✕ Rot – Taste kam an, aber das Programm hat NICHT kopiert\n" +
            "      (nichts markiert, Programm hängt oder ignoriert Strg+C).\n" +
            "✓ Blau – kopiert ohne Tastenkürzel (Maus, Menü, anderes Programm).\n" +
            "~ Lila – knapp daneben: Strg zu früh losgelassen oder nur Strg gedrückt.\n\n" +
            "Leuchtet gar nichts auf, kam Strg+C nie an.\n" +
            "Dann schau in die Tasten-Spur darunter:\n" +
            "   „Strg + C“ = beide gleichzeitig gehalten (richtig)\n" +
            "   „Strg › C“ = nacheinander (Strg zu früh los)\n" +
            "   rot umrandete Taste = hat doppelt ausgelöst (prellt)\n\n" +
            "Die Tasten-Spur liegt nur im Arbeitsspeicher und ist nach 8 s weg.\n" +
            "Nichts wird gespeichert oder verschickt.";

        // ---- UI ----------------------------------------------------------
        readonly float s;
        readonly TableLayoutPanel layout;
        readonly VerdictView verdict;
        readonly KeyStripView strip;
        readonly Label historyHeader;
        readonly ListBox historyList;
        readonly Label notesHeader;
        readonly TextBox notes;
        readonly ContextMenuStrip menu;
        readonly ToolStripMenuItem miTop, miCompact, miTrace, miPreview, miMiss, miSound;
        readonly List<ToolStripMenuItem> fadeItems = new List<ToolStripMenuItem>();
        readonly System.Windows.Forms.Timer tick;
        readonly System.Windows.Forms.Timer saveTimer;
        readonly ToolTip tip;
        readonly Font histBold, histSmall, histMono;
        readonly float[] normalRowHeights;

        // ---- Einstellungen -----------------------------------------------
        int fadeSeconds = 5;
        int normalHeight;

        // ---- Zustand -----------------------------------------------------
        long pendingKeyMs = -1;
        string pendingKeyName;
        string pendingApp;
        CopyEvent failEvent;
        long failKeyMs = -1;
        string failKeyName;
        string failApp;
        long lastClipMs = -100000;
        long lastCopyKeyMs = -100000;
        long ctrlAloneMs = -1;

        Color flashColor = Palette.Note;
        long flashStartMs = -100000;
        bool holdFlash;
        Color currentBg = Color.Empty;
        Color currentBorder = Color.Empty;
        long lastResultMs = -1;

        int cntOk, cntSlow, cntFail, cntMouse, cntMiss;

        // Tasten-Spur – nur im Arbeitsspeicher
        readonly List<KeyHit> presses = new List<KeyHit>();
        readonly Dictionary<uint, KeyHit> openByVk = new Dictionary<uint, KeyHit>();
        readonly Dictionary<uint, long> lastUpByVk = new Dictionary<uint, long>();
        bool stripDirty;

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

            using (var g = Graphics.FromHwnd(IntPtr.Zero)) s = g.DpiX / 96f;

            AutoScaleMode = AutoScaleMode.None;
            Text = "Kopier-Check";
            FormBorderStyle = FormBorderStyle.SizableToolWindow;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = true;
            TopMost = true;
            Font = new Font("Segoe UI", 9f);
            MinimumSize = new Size(S(280), S(150));
            Padding = new Padding(S(4));
            BackColor = Palette.BorderRest;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }

            tip = new ToolTip { AutoPopDelay = 30000, InitialDelay = 500 };
            histBold = new Font("Segoe UI", 9.5f, FontStyle.Bold);
            histSmall = new Font("Segoe UI", 8.5f);
            histMono = new Font("Segoe UI", 8.5f, FontStyle.Bold);

            // ---- Menü -----------------------------------------------------
            menu = new ContextMenuStrip();
            miTop = CheckItem("Immer im Vordergrund", true, (o, e) => { TopMost = miTop.Checked; SaveSettings(); });
            miCompact = CheckItem("Kompakt (Doppelklick auf die Karte)", false, (o, e) => { ApplyCompact(miCompact.Checked, true); SaveSettings(); });
            miTrace = CheckItem("Tasten-Spur anzeigen (nur RAM)", true, (o, e) => { ApplyTrace(); SaveSettings(); });
            miPreview = CheckItem("Textvorschau im Verlauf", false, (o, e) => SaveSettings());
            miMiss = CheckItem("Fehlgriffe melden (lila)", true, (o, e) => SaveSettings());
            miSound = CheckItem("Ton bei Problemen", false, (o, e) => SaveSettings());
            var miFade = new ToolStripMenuItem("Leuchtdauer");
            foreach (int sec in new[] { 2, 5, 10, 20 })
            {
                int captured = sec;
                var it = new ToolStripMenuItem(sec + " Sekunden") { Tag = sec };
                it.Click += (o, e) => { fadeSeconds = captured; UpdateFadeChecks(); SaveSettings(); };
                fadeItems.Add(it);
                miFade.DropDownItems.Add(it);
            }
            menu.Items.Add(miTop);
            menu.Items.Add(miCompact);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(miTrace);
            menu.Items.Add(miPreview);
            menu.Items.Add(miMiss);
            menu.Items.Add(miSound);
            menu.Items.Add(miFade);
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("Verlauf und Zähler leeren", null, (o, e) => ResetAll()));
            menu.Items.Add(new ToolStripMenuItem("Was bedeuten die Farben?", null, (o, e) => ShowLegend()));
            menu.Items.Add(new ToolStripMenuItem("Ordner mit der Notiz öffnen", null, (o, e) => OpenDataDir()));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(new ToolStripMenuItem("Beenden", null, (o, e) => Close()));

            // ---- Layout ---------------------------------------------------
            layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 6,
                Padding = new Padding(0),
                Margin = new Padding(0),
                BackColor = Palette.Note
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            normalRowHeights = new[] { 132 * s, 40 * s, 22 * s, 55f, 22 * s, 45f };
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, normalRowHeights[0]));  // Karte
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, normalRowHeights[1]));  // Tasten-Spur
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, normalRowHeights[2]));  // "Verlauf"
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, normalRowHeights[3]));   // Verlauf
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, normalRowHeights[4]));  // "Notizen"
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, normalRowHeights[5]));   // Notizen

            verdict = new VerdictView(s) { Dock = DockStyle.Fill, Margin = new Padding(0), ContextMenuStrip = menu };
            verdict.SettingsButton.Click += (o, e) => menu.Show(verdict.SettingsButton, new Point(0, verdict.SettingsButton.Height));
            verdict.DoubleClick += (o, e) => { miCompact.Checked = !miCompact.Checked; };
            tip.SetToolTip(verdict, "Rechtsklick oder ⚙ = Einstellungen · Doppelklick = kompakt");
            tip.SetToolTip(verdict.SettingsButton, "Einstellungen und Erklärung");

            strip = new KeyStripView(s)
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                BackColor = Color.FromArgb(250, 240, 175),
                Presses = presses,
                ContextMenuStrip = menu
            };
            tip.SetToolTip(strip, "Was die Tastatur wirklich geschickt hat.\n" +
                                  "„Strg + C“ = gleichzeitig · „Strg › C“ = nacheinander · rot umrandet = doppelt ausgelöst\n" +
                                  "Nur im Arbeitsspeicher, nach 8 Sekunden weg.");

            historyHeader = MakeHeader("Verlauf");
            historyHeader.ContextMenuStrip = menu;
            tip.SetToolTip(historyHeader, Legend);

            historyList = new ListBox
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(S(6), 0, S(6), 0),
                BorderStyle = BorderStyle.None,
                BackColor = Palette.Note,
                IntegralHeight = false,
                SelectionMode = SelectionMode.None,
                DrawMode = DrawMode.OwnerDrawFixed,
                ItemHeight = Math.Min(255, S(56)),
                ContextMenuStrip = menu
            };
            historyList.DrawItem += DrawHistoryItem;

            notesHeader = MakeHeader("Notizen  (wird automatisch gespeichert)");

            notes = new TextBox
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(S(8), 0, S(6), S(4)),
                Multiline = true,
                AcceptsReturn = true,
                AcceptsTab = true,
                WordWrap = true,
                ScrollBars = ScrollBars.Vertical,
                BorderStyle = BorderStyle.None,
                BackColor = Palette.Note,
                Font = new Font("Segoe UI", 11f)
            };
            notes.KeyDown += (o, e) =>
            {
                if (e.Control && e.KeyCode == Keys.A) { notes.SelectAll(); e.SuppressKeyPress = true; }
            };

            layout.Controls.Add(verdict, 0, 0);
            layout.Controls.Add(strip, 0, 1);
            layout.Controls.Add(historyHeader, 0, 2);
            layout.Controls.Add(historyList, 0, 3);
            layout.Controls.Add(notesHeader, 0, 4);
            layout.Controls.Add(notes, 0, 5);
            Controls.Add(layout);

            // Standardgröße/-position: unten rechts
            var wa = Screen.PrimaryScreen.WorkingArea;
            Size = new Size(S(380), S(600));
            Location = new Point(wa.Right - Width - S(24), wa.Bottom - Height - S(24));
            normalHeight = Height;

            LoadSettings();
            LoadNotes();
            UpdateFadeChecks();
            TopMost = miTop.Checked;
            ApplyTrace();
            if (miCompact.Checked) ApplyCompact(true, false);

            saveTimer = new System.Windows.Forms.Timer { Interval = 1000 };
            saveTimer.Tick += (o, e) => { saveTimer.Stop(); SaveNotes(); };
            notes.TextChanged += (o, e) => { if (!loading) { saveTimer.Stop(); saveTimer.Start(); } };

            tick = new System.Windows.Forms.Timer { Interval = 40 };
            tick.Tick += OnTick;

            UpdateColor(Clock.Ms);
            UpdateCounters();
            loading = false;
        }

        int S(float v)
        {
            return (int)Math.Round(v * s);
        }

        ToolStripMenuItem CheckItem(string text, bool initial, EventHandler changed)
        {
            var it = new ToolStripMenuItem(text) { CheckOnClick = true, Checked = initial };
            it.CheckedChanged += (o, e) => { if (!loading) changed(o, e); };
            return it;
        }

        Label MakeHeader(string text)
        {
            return new Label
            {
                Text = text,
                Dock = DockStyle.Fill,
                Margin = new Padding(S(8), 0, S(6), 0),
                Font = new Font("Segoe UI", 8.5f, FontStyle.Bold),
                ForeColor = Palette.SubText,
                TextAlign = ContentAlignment.BottomLeft,
                AutoEllipsis = true
            };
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
            watcher.KeyRaw += (vk, scan, flags, down, t) => Post(() => OnKeyRaw(vk, scan, flags, down, t));
            hookOk = watcher.Start();

            ShowIdle();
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
            presses.Clear();
            base.OnFormClosing(e);
        }

        protected override void OnResizeEnd(EventArgs e)
        {
            base.OnResizeEnd(e);
            if (!miCompact.Checked) normalHeight = Height;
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
        //  Tasten-Spur (nur RAM)
        // ================================================================

        void OnKeyRaw(uint vk, uint scan, uint flags, bool down, long t)
        {
            if (!miTrace.Checked) return;
            if (down)
            {
                var p = new KeyHit
                {
                    Vk = vk,
                    Label = Native.KeyName(vk, scan, flags),
                    DownMs = t,
                    IsCtrl = vk == 0xA2 || vk == 0xA3 || vk == 0x11,
                    IsCopy = vk == 0x43 || vk == 0x58 || vk == 0x2D
                };
                long lastUp;
                if (lastUpByVk.TryGetValue(vk, out lastUp) && t - lastUp < BounceMs) p.Bounce = true;
                presses.Add(p);
                openByVk[vk] = p;
                while (presses.Count > 80) presses.RemoveAt(0);

                if (p.Bounce && (p.IsCtrl || p.IsCopy) && miMiss.Checked)
                {
                    cntMiss++;
                    AddEvent(Kind.Miss, "Taste " + p.Label + " hat doppelt ausgelöst",
                        "nach nur " + (t - lastUp) + " ms – Taste prellt?", BuildTrace(t - 1000, t));
                    UpdateCounters();
                }
            }
            else
            {
                KeyHit p;
                if (openByVk.TryGetValue(vk, out p))
                {
                    p.UpMs = t;
                    openByVk.Remove(vk);
                }
                lastUpByVk[vk] = t;
            }
            stripDirty = true;
        }

        void ApplyTrace()
        {
            strip.TraceOn = miTrace.Checked;
            if (!miTrace.Checked)
            {
                presses.Clear();
                openByVk.Clear();
                lastUpByVk.Clear();
            }
            strip.Invalidate();
        }

        /// <summary>Kurze Tastenfolge rund um ein Ereignis, z. B. "Strg + C" oder "Strg › C".</summary>
        string BuildTrace(long from, long to)
        {
            if (!miTrace.Checked) return null;
            var list = new List<KeyHit>();
            foreach (var p in presses)
                if (p.DownMs >= from && p.DownMs <= to) list.Add(p);
            if (list.Count == 0) return "(keine Taste gesehen)";
            int start = Math.Max(0, list.Count - 6);
            var sb = new StringBuilder();
            for (int i = start; i < list.Count; i++)
            {
                if (i > start) sb.Append(' ').Append(KeyStripView.Separator(list[i - 1], list[i])).Append(' ');
                sb.Append(list[i].Label);
                if (list[i].Bounce) sb.Append("(doppelt)");
            }
            return sb.ToString();
        }

        // ================================================================
        //  Ereignisse
        // ================================================================

        void OnCopyKey(string name, IntPtr hwnd, long t)
        {
            pendingKeyMs = t;
            pendingKeyName = name;
            pendingApp = Native.ProcessNameOf(hwnd);
            failEvent = null;
            failKeyMs = -1;
            lastCopyKeyMs = t;
            ctrlAloneMs = -1;
            ShowVerdict(Kind.Pending, name + " ist angekommen",
                "Warte, ob " + AppName(pendingApp) + " etwas in die Zwischenablage legt …",
                Stage.Ok, Stage.Wait, Stage.Off, "Tastatur", "", true);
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
            CopyEvent ev = null;

            if (pendingKeyMs >= 0)
            {
                long d = Math.Max(0, now - pendingKeyMs);
                string name = pendingKeyName;
                string app = pendingApp;
                string trace = BuildTrace(pendingKeyMs - 1500, pendingKeyMs + 50);
                pendingKeyMs = -1;

                if (d <= SlowThresholdMs)
                {
                    cntOk++;
                    ShowVerdict(Kind.Ok, "Kopiert ✓",
                        name + " kam an und " + AppName(app) + " hat sofort kopiert (" + kind + ").",
                        Stage.Ok, Stage.Ok, Stage.Ok, "Tastatur", d + " ms", false);
                    ev = AddEvent(Kind.Ok, "Kopiert mit " + name, app + " · " + d + " ms · " + kind, trace);
                }
                else
                {
                    cntSlow++;
                    ShowVerdict(Kind.Slow, "Kopiert – aber langsam",
                        name + " kam sofort an, aber " + AppName(app) + " hat " + FormatMs(d) +
                        " gebraucht. Das Programm hat kurz gehangen, nicht die Tastatur.",
                        Stage.Ok, Stage.Warn, Stage.Ok, "Tastatur", FormatMs(d), false);
                    ev = AddEvent(Kind.Slow, "Kopiert, aber " + FormatMs(d) + " gedauert", app + " hing · " + kind, trace);
                }
            }
            else if (failEvent != null && now - failKeyMs < 30000)
            {
                // War schon "nicht kopiert" – kam doch noch: Programm hing richtig
                long d = now - failKeyMs;
                if (cntFail > 0) cntFail--;
                cntSlow++;
                ShowVerdict(Kind.Slow, "Doch noch kopiert – sehr spät",
                    AppName(failApp) + " hat erst nach " + FormatMs(d) + " kopiert. Das Programm hing, die Tastatur war okay.",
                    Stage.Ok, Stage.Warn, Stage.Ok, "Tastatur", FormatMs(d), false);
                failEvent.Kind = Kind.Slow;
                failEvent.Headline = failKeyName + ": erst nach " + FormatMs(d) + " kopiert";
                failEvent.Meta = failApp + " hing richtig · " + kind;
                ev = failEvent;
                failEvent = null;
                historyList.Invalidate();
            }
            else
            {
                cntMouse++;
                ShowVerdict(Kind.Mouse, "Kopiert ohne Tastenkürzel",
                    "Über Maus, Menü oder ein Programm (" + owner + "). Mit Strg+C hatte das nichts zu tun.",
                    Stage.Info, Stage.Ok, Stage.Ok, "Maus / Menü", "", false);
                ev = AddEvent(Kind.Mouse, "Kopiert ohne Strg+C", "von " + owner + " · " + kind, null);
            }

            UpdateCounters();

            if (ev != null && miPreview.Checked && kind == "Text")
            {
                var target = ev;
                Post(() =>
                {
                    string p = ReadTextPreview();
                    if (p != null)
                    {
                        target.Meta += " · " + p;
                        historyList.Invalidate();
                    }
                });
            }
        }

        void OnLateC(long gap, long t)
        {
            ctrlAloneMs = -1; // gehört zum selben Fehlgriff
            if (!miMiss.Checked) return;
            cntMiss++;
            string trace = BuildTrace(t - 1200, t);
            AddEvent(Kind.Miss, "Knapp daneben: Strg zu früh losgelassen", "C kam " + gap + " ms nach Strg", trace);
            if (pendingKeyMs < 0)
            {
                ShowVerdict(Kind.Miss, "Knapp daneben",
                    "Du hast Strg schon " + gap + " ms vor dem C losgelassen. Beide gleichzeitig halten.",
                    Stage.Bad, Stage.Off, Stage.Off, "Tastatur", "", false);
                Beep();
            }
            UpdateCounters();
        }

        void ReportCtrlAlone(long t)
        {
            if (!miMiss.Checked) return;
            cntMiss++;
            AddEvent(Kind.Miss, "Nur Strg gedrückt – C kam nicht an", "Finger daneben oder Taste hakt?", BuildTrace(t - 1000, t));
            // Wurde inzwischen richtig Strg+C gedrückt? Dann nur im Verlauf.
            if (lastCopyKeyMs < t && pendingKeyMs < 0)
            {
                ShowVerdict(Kind.Miss, "Nur Strg – das C kam nicht an",
                    "Die Tastatur hat Strg geschickt, aber kein C. Finger daneben oder C-Taste hakt?",
                    Stage.Bad, Stage.Off, Stage.Off, "Tastatur", "", false);
                Beep();
            }
            UpdateCounters();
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
                    failKeyMs = pendingKeyMs;
                    failKeyName = pendingKeyName;
                    failApp = pendingApp;
                    string trace = BuildTrace(pendingKeyMs - 1500, pendingKeyMs + 50);
                    pendingKeyMs = -1;
                    ShowVerdict(Kind.Fail, "Nicht kopiert!",
                        failKeyName + " kam an, aber " + AppName(failApp) + " hat nichts kopiert. " +
                        "War etwas markiert? Hängt das Programm?",
                        Stage.Ok, Stage.Bad, Stage.Bad, "Tastatur", "nach " + FormatMs(waited) + " nichts", false);
                    failEvent = AddEvent(Kind.Fail, failKeyName + " kam an – nichts kopiert", failApp + " hat nicht reagiert", trace);
                    UpdateCounters();
                    Beep();
                }
                else if (waited > SlowThresholdMs)
                {
                    verdict.DelayText = "wartet seit " + waited + " ms …";
                    verdict.AppStage = Stage.Warn;
                    verdict.Invalidate();
                }
            }

            // Tasten-Spur aufräumen (RAM leeren) und neu zeichnen
            while (presses.Count > 0 && now - presses[0].DownMs > KeepKeysMs && (presses[0].UpMs >= 0 || now - presses[0].DownMs > 60000))
            {
                presses.RemoveAt(0);
                stripDirty = true;
            }
            if (stripDirty || (presses.Count > 0 && now - presses[presses.Count - 1].DownMs < KeyStripView.VisibleMs + 200))
            {
                strip.Invalidate();
                stripDirty = false;
            }

            verdict.SetAgo(lastResultMs < 0 || pendingKeyMs >= 0 ? "" : "vor " + Ago(now - lastResultMs));
            UpdateColor(now);
        }

        // ================================================================
        //  Anzeige
        // ================================================================

        void ShowVerdict(Kind k, string head, string detail, Stage key, Stage app, Stage clip, string keyLabel, string delay, bool hold)
        {
            verdict.Kind = k;
            verdict.Headline = head;
            verdict.Detail = detail;
            verdict.KeyStage = key;
            verdict.AppStage = app;
            verdict.ClipStage = clip;
            verdict.KeyLabel = keyLabel;
            verdict.DelayText = delay;
            verdict.Invalidate();

            flashColor = Palette.For(k);
            flashStartMs = Clock.Ms;
            holdFlash = hold;
            if (k != Kind.Pending) lastResultMs = flashStartMs;
            UpdateColor(flashStartMs);
        }

        void ShowIdle()
        {
            if (!clipboardOk)
            {
                ShowVerdict(Kind.Fail, "Zwischenablage nicht erreichbar",
                    "Windows lässt Kopier-Check die Zwischenablage nicht beobachten.",
                    Stage.Off, Stage.Off, Stage.Bad, "Tastatur", "", false);
                lastResultMs = -1;
                return;
            }
            if (watcher != null && !hookOk)
            {
                ShowVerdict(Kind.Slow, "Tastatur wird nicht beobachtet",
                    "Kopieren wird erkannt, aber nicht, ob Strg+C ankam. Evtl. blockiert ein Virenscanner.",
                    Stage.Bad, Stage.Off, Stage.Off, "Tastatur", "", false);
                lastResultMs = -1;
                return;
            }
            verdict.Kind = Kind.None;
            verdict.Headline = "Bereit";
            verdict.Detail = "Drück irgendwo Strg+C. Bleibt alles ruhig, kam die Taste nicht an – " +
                             "unten siehst du, was die Tastatur wirklich geschickt hat.";
            verdict.KeyStage = verdict.AppStage = verdict.ClipStage = Stage.Off;
            verdict.KeyLabel = "Tastatur";
            verdict.DelayText = "";
            verdict.Invalidate();
            flashColor = Palette.Note;
            holdFlash = false;
            lastResultMs = -1;
        }

        void UpdateColor(long now)
        {
            // t = 0 → volle Farbe, t = 1 → Ruhezustand
            double t;
            if (holdFlash) t = 0;
            else
            {
                long el = now - flashStartMs;
                double fade = fadeSeconds * 1000.0;
                if (el <= HoldMs) t = 0;
                else if (el >= HoldMs + fade) t = 1;
                else t = (el - HoldMs) / fade;
            }

            // Die Karte behält einen leichten Farbton, damit man das letzte Ergebnis noch erkennt.
            Color restCard = verdict.Kind == Kind.None ? Color.FromArgb(255, 251, 215) : Palette.Lerp(flashColor, Color.FromArgb(255, 251, 215), 0.78);
            Color bg = Palette.Lerp(flashColor, restCard, t);
            Color border = Palette.Lerp(verdict.Kind == Kind.None ? Palette.BorderRest : Palette.Strong(flashColor), Palette.BorderRest, t);

            if (bg.ToArgb() != currentBg.ToArgb())
            {
                currentBg = bg;
                verdict.BackColor = bg;
                verdict.SettingsButton.FlatAppearance.MouseOverBackColor = Palette.Lerp(bg, Color.Black, 0.08);
            }
            if (border.ToArgb() != currentBorder.ToArgb())
            {
                currentBorder = border;
                BackColor = border;
            }
        }

        CopyEvent AddEvent(Kind k, string head, string meta, string trace)
        {
            var ev = new CopyEvent { Kind = k, When = DateTime.Now, Headline = head, Meta = meta, Trace = trace };
            historyList.Items.Insert(0, ev);
            while (historyList.Items.Count > 100) historyList.Items.RemoveAt(historyList.Items.Count - 1);
            return ev;
        }

        void UpdateCounters()
        {
            historyHeader.Text = "Verlauf     ✓ " + cntOk + "    ! " + cntSlow + "    ✕ " + cntFail +
                                 "    Maus " + cntMouse + "    ~ " + cntMiss;
        }

        void DrawHistoryItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= historyList.Items.Count) return;
            var ev = historyList.Items[e.Index] as CopyEvent;
            var g = e.Graphics;
            var r = e.Bounds;
            using (var bg = new SolidBrush(Palette.Note)) g.FillRectangle(bg, r);
            if (ev == null) return;

            Color c = Palette.For(ev.Kind);
            Color strong = Palette.Strong(c);
            var card = new Rectangle(r.X, r.Y + S(2), r.Width - 1, r.Height - S(4));
            Color cardBg = Palette.Lerp(c, Color.White, 0.62);
            using (var b = new SolidBrush(cardBg)) g.FillRectangle(b, card);
            using (var b = new SolidBrush(strong)) g.FillRectangle(b, new Rectangle(card.X, card.Y, S(5), card.Height));

            int x = card.X + S(12);
            int w = Math.Max(10, card.Right - x - S(4));
            var flags = TextFormatFlags.Left | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;

            TextRenderer.DrawText(g, Palette.Symbol(ev.Kind) + "  " + ev.Headline, histBold,
                new Rectangle(x, card.Y + S(2), w, S(18)), Palette.Text, cardBg, flags);
            TextRenderer.DrawText(g, ev.When.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + "  ·  " + ev.Meta, histSmall,
                new Rectangle(x, card.Y + S(19), w, S(16)), Palette.SubText, cardBg, flags);
            if (!string.IsNullOrEmpty(ev.Trace))
                TextRenderer.DrawText(g, "⌨  " + ev.Trace, histMono,
                    new Rectangle(x, card.Y + S(35), w, S(16)), Color.FromArgb(70, 70, 110), cardBg, flags);
        }

        void ResetAll()
        {
            cntOk = cntSlow = cntFail = cntMouse = cntMiss = 0;
            historyList.Items.Clear();
            presses.Clear();
            openByVk.Clear();
            lastUpByVk.Clear();
            failEvent = null;
            UpdateCounters();
            ShowIdle();
            strip.Invalidate();
        }

        void ApplyCompact(bool compact, bool resize)
        {
            for (int i = 2; i <= 5; i++)
            {
                RowStyle rs = layout.RowStyles[i];
                if (compact)
                {
                    rs.SizeType = SizeType.Absolute;
                    rs.Height = 0;
                }
                else
                {
                    rs.SizeType = i == 3 || i == 5 ? SizeType.Percent : SizeType.Absolute;
                    rs.Height = normalRowHeights[i];
                }
            }
            historyHeader.Visible = historyList.Visible = notesHeader.Visible = notes.Visible = !compact;

            if (resize)
            {
                if (compact)
                {
                    normalHeight = Height;
                    int chrome = Height - ClientSize.Height + Padding.Vertical;
                    Height = chrome + (int)(normalRowHeights[0] + normalRowHeights[1]) + S(2);
                }
                else
                {
                    Height = Math.Max(normalHeight, S(420));
                }
            }
        }

        void UpdateFadeChecks()
        {
            foreach (var it in fadeItems) it.Checked = (int)it.Tag == fadeSeconds;
        }

        void Beep()
        {
            if (miSound.Checked)
            {
                try { SystemSounds.Exclamation.Play(); } catch { }
            }
        }

        void ShowLegend()
        {
            bool top = TopMost;
            TopMost = false;
            MessageBox.Show(this, Legend, "Kopier-Check – Erklärung", MessageBoxButtons.OK, MessageBoxIcon.Information);
            TopMost = top;
        }

        void OpenDataDir()
        {
            try
            {
                Directory.CreateDirectory(dataDir);
                Process.Start("explorer.exe", "\"" + dataDir + "\"");
            }
            catch
            {
            }
        }

        static string AppName(string proc)
        {
            return string.IsNullOrEmpty(proc) || proc == "?" ? "das Programm" : proc;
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
                    return len + " Zeichen: „" + shortText + "“";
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
        //  Speichern (lokal unter %APPDATA%\KopierCheck) – nur Notiz + Einstellungen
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
            int nh;
            normalHeight = TryInt(d, "hoehe_normal", out nh) ? Math.Max(nh, S(300)) : Height;

            miTop.Checked = Flag(d, "immer_vorne", miTop.Checked);
            miCompact.Checked = Flag(d, "kompakt", miCompact.Checked);
            miTrace.Checked = Flag(d, "tastenspur", miTrace.Checked);
            miPreview.Checked = Flag(d, "textvorschau", miPreview.Checked);
            miMiss.Checked = Flag(d, "fehlgriffe", miMiss.Checked);
            miSound.Checked = Flag(d, "ton", miSound.Checked);
            int f;
            if (TryInt(d, "leuchten_s", out f)) fadeSeconds = Math.Max(1, Math.Min(30, f));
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
                sb.AppendLine("hoehe_normal=" + normalHeight);
                sb.AppendLine("immer_vorne=" + B(miTop.Checked));
                sb.AppendLine("kompakt=" + B(miCompact.Checked));
                sb.AppendLine("tastenspur=" + B(miTrace.Checked));
                sb.AppendLine("textvorschau=" + B(miPreview.Checked));
                sb.AppendLine("fehlgriffe=" + B(miMiss.Checked));
                sb.AppendLine("ton=" + B(miSound.Checked));
                sb.AppendLine("leuchten_s=" + fadeSeconds);
                File.WriteAllText(settingsPath, sb.ToString(), new UTF8Encoding(false));
            }
            catch
            {
            }
        }

        static string B(bool v)
        {
            return v ? "1" : "0";
        }

        static bool Flag(Dictionary<string, string> d, string key, bool fallback)
        {
            string v;
            return d.TryGetValue(key, out v) ? v == "1" : fallback;
        }

        static bool TryInt(Dictionary<string, string> d, string key, out int value)
        {
            value = 0;
            string s;
            return d.TryGetValue(key, out s) && int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);
        }
    }
}
