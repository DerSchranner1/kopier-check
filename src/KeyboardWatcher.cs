using System;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace KopierCheck
{
    /// <summary>
    /// Schaut nur auf Kopier-Kürzel (Strg+C, Strg+X, Strg+Einfg) und auf "knapp daneben".
    /// Es wird nichts gespeichert und nichts gesendet – andere Tasten werden sofort ignoriert.
    /// Läuft in einem eigenen Thread, damit ein hängendes Fenster den Hook nicht ausbremst.
    /// </summary>
    internal sealed class KeyboardWatcher
    {
        const int VK_SHIFT = 0x10;
        const int VK_CONTROL = 0x11;
        const int VK_MENU = 0x12; // Alt (AltGr = Strg+Alt)
        const uint VK_C = 0x43;
        const uint VK_X = 0x58;
        const uint VK_V = 0x56;
        const uint VK_INSERT = 0x2D;
        const uint VK_LCONTROL = 0xA2;
        const uint VK_RCONTROL = 0xA3;

        /// <summary>Kopier-Kürzel erkannt: Name, Vordergrundfenster, Zeitpunkt (Clock.Ms).</summary>
        public event Action<string, IntPtr, long> CopyKey;

        /// <summary>Einfüge-Kürzel erkannt (Strg+V, Umschalt+Einfg): Name, Vordergrundfenster, Zeitpunkt.</summary>
        public event Action<string, IntPtr, long> PasteKey;

        /// <summary>C oder V ohne Strg kurz nach dem Loslassen von Strg: Buchstabe, Abstand in ms, Zeitpunkt.</summary>
        public event Action<string, long, long> LateKey;

        /// <summary>Strg kurz alleine getippt (ohne andere Taste): Zeitpunkt.</summary>
        public event Action<long> CtrlAlone;

        /// <summary>Jede Taste runter/hoch (ohne Wiederholungen) – nur für die flüchtige Tasten-Spur.</summary>
        public event Action<uint, uint, uint, bool, long> KeyRaw;

        Native.LowLevelKeyboardProc proc; // Referenz halten, sonst räumt der GC den Delegate weg
        IntPtr hook = IntPtr.Zero;
        readonly bool[] held = new bool[256];
        readonly long[] lastUp = new long[256];
        bool ctrlDown;
        bool ctrlAlone;
        long ctrlDownMs;
        long lastCtrlUpMs = -100000;

        public bool Start()
        {
            bool ok = false;
            var ready = new ManualResetEvent(false); // bewusst nicht disposen (Thread setzt es evtl. später)
            var t = new Thread(() =>
            {
                proc = HookProc;
                hook = Native.SetWindowsHookEx(Native.WH_KEYBOARD_LL, proc, Native.GetModuleHandle(null), 0);
                ok = hook != IntPtr.Zero;
                ready.Set();
                if (ok) Application.Run(); // Nachrichtenschleife für den Hook
            });
            t.IsBackground = true;
            t.Name = "KeyboardWatcher";
            t.SetApartmentState(ApartmentState.STA);
            t.Start();
            ready.WaitOne(3000);
            return ok;
        }

        IntPtr HookProc(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                try
                {
                    int msg = wParam.ToInt32();
                    var k = (Native.KBDLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.KBDLLHOOKSTRUCT));
                    Handle(msg, k.vkCode, k.scanCode, k.flags);
                }
                catch
                {
                    // niemals die Tastatur blockieren
                }
            }
            return Native.CallNextHookEx(hook, nCode, wParam, lParam);
        }

        void Handle(int msg, uint vk, uint scan, uint flags)
        {
            if (vk > 255) return;
            bool down = msg == Native.WM_KEYDOWN || msg == Native.WM_SYSKEYDOWN;
            bool up = msg == Native.WM_KEYUP || msg == Native.WM_SYSKEYUP;
            long now = Clock.Ms;

            bool repeat = false;
            bool bounce = false;
            if (down)
            {
                repeat = held[vk];
                held[vk] = true;
                bounce = !repeat && lastUp[vk] > 0 && now - lastUp[vk] < 30;
            }
            else if (up)
            {
                held[vk] = false;
                lastUp[vk] = now;
            }
            if (!repeat && (down || up))
            {
                var raw = KeyRaw;
                if (raw != null) raw(vk, scan, flags, down, now);
            }

            bool isCtrl = vk == VK_CONTROL || vk == VK_LCONTROL || vk == VK_RCONTROL;
            if (isCtrl)
            {
                if (down && !ctrlDown)
                {
                    ctrlDown = true;
                    ctrlAlone = true;
                    ctrlDownMs = now;
                }
                else if (up)
                {
                    if (ctrlDown && ctrlAlone && now - ctrlDownMs < 600 && !Native.KeyIsDown(VK_MENU))
                    {
                        var h = CtrlAlone;
                        if (h != null) h(now);
                    }
                    ctrlDown = false;
                    ctrlAlone = false;
                    lastCtrlUpMs = now;
                }
                return;
            }

            if (down)
            {
                ctrlAlone = false;
                if (repeat) return; // Tastenwiederholung beim Gedrückthalten

                bool ctrl = Native.KeyIsDown(VK_CONTROL);
                if (!ctrl) ctrlDown = false;
                bool alt = Native.KeyIsDown(VK_MENU);
                bool shift = Native.KeyIsDown(VK_SHIFT);

                if (bounce) return; // prellende Taste nicht doppelt zählen
                if (ctrl && !alt)
                {
                    string name = null;
                    if (vk == VK_C) name = "Strg+C";
                    else if (vk == VK_X) name = "Strg+X";
                    else if (vk == VK_INSERT && !shift) name = "Strg+Einfg";
                    if (name != null)
                    {
                        var h = CopyKey;
                        if (h != null) h(name, Native.GetForegroundWindow(), now);
                    }
                    else if (vk == VK_V)
                    {
                        var h = PasteKey;
                        if (h != null) h("Strg+V", Native.GetForegroundWindow(), now);
                    }
                }
                else if (!ctrl && !alt && shift && vk == VK_INSERT)
                {
                    var h = PasteKey;
                    if (h != null) h("Umschalt+Einfg", Native.GetForegroundWindow(), now);
                }
                else if (!ctrl && !alt && (vk == VK_C || vk == VK_V) && now - lastCtrlUpMs < 400)
                {
                    var h = LateKey;
                    if (h != null) h(vk == VK_C ? "C" : "V", now - lastCtrlUpMs, now);
                }
            }
        }
    }
}
