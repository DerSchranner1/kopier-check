using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace KopierCheck
{
    /// <summary>Win32-Aufrufe. Alles rein lokal – kein Netzwerk.</summary>
    internal static class Native
    {
        public const int WM_CLIPBOARDUPDATE = 0x031D;
        public const int WH_KEYBOARD_LL = 13;
        public const int WM_KEYDOWN = 0x0100;
        public const int WM_KEYUP = 0x0101;
        public const int WM_SYSKEYDOWN = 0x0104;
        public const int WM_SYSKEYUP = 0x0105;

        public const uint CF_BITMAP = 2;
        public const uint CF_DIB = 8;
        public const uint CF_UNICODETEXT = 13;
        public const uint CF_HDROP = 15;
        public const uint CF_DIBV5 = 17;

        [StructLayout(LayoutKind.Sequential)]
        public struct KBDLLHOOKSTRUCT
        {
            public uint vkCode;
            public uint scanCode;
            public uint flags;
            public uint time;
            public IntPtr dwExtraInfo;
        }

        public delegate IntPtr LowLevelKeyboardProc(int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool AddClipboardFormatListener(IntPtr hwnd);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool RemoveClipboardFormatListener(IntPtr hwnd);

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr SetWindowsHookEx(int idHook, LowLevelKeyboardProc lpfn, IntPtr hMod, uint dwThreadId);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool UnhookWindowsHookEx(IntPtr hhk);

        [DllImport("user32.dll")]
        public static extern IntPtr CallNextHookEx(IntPtr hhk, int nCode, IntPtr wParam, IntPtr lParam);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        public static extern IntPtr GetModuleHandle(string lpModuleName);

        [DllImport("user32.dll")]
        public static extern short GetAsyncKeyState(int vKey);

        [DllImport("user32.dll")]
        public static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        public static extern IntPtr GetClipboardOwner();

        [DllImport("user32.dll")]
        public static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool IsClipboardFormatAvailable(uint format);

        [DllImport("user32.dll")]
        public static extern int CountClipboardFormats();

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool OpenClipboard(IntPtr hWndNewOwner);

        [DllImport("user32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool CloseClipboard();

        [DllImport("user32.dll", SetLastError = true)]
        public static extern IntPtr GetClipboardData(uint uFormat);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern IntPtr GlobalLock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool GlobalUnlock(IntPtr hMem);

        [DllImport("kernel32.dll", SetLastError = true)]
        public static extern UIntPtr GlobalSize(IntPtr hMem);

        [DllImport("user32.dll")]
        [return: MarshalAs(UnmanagedType.Bool)]
        public static extern bool SetProcessDPIAware();

        [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        public static extern uint RegisterClipboardFormat(string lpszFormat);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        public static extern int GetKeyNameText(int lParam, StringBuilder lpString, int cchSize);

        /// <summary>Lesbarer Tastenname, z. B. "Strg", "C", "Ü", "F5".</summary>
        public static string KeyName(uint vk, uint scanCode, uint flags)
        {
            switch (vk)
            {
                case 0xA2: case 0xA3: case 0x11: return "Strg";
                case 0xA0: case 0xA1: case 0x10: return "⇧";
                case 0xA4: case 0x12: return "Alt";
                case 0xA5: return "AltGr";
                case 0x5B: case 0x5C: return "Win";
                case 0x0D: return "Enter";
                case 0x09: return "Tab";
                case 0x20: return "Leer";
                case 0x1B: return "Esc";
                case 0x08: return "⌫";
                case 0x2E: return "Entf";
                case 0x2D: return "Einfg";
                case 0x25: return "←";
                case 0x26: return "↑";
                case 0x27: return "→";
                case 0x28: return "↓";
                case 0x14: return "Feststell";
            }
            if ((vk >= 0x30 && vk <= 0x39) || (vk >= 0x41 && vk <= 0x5A)) return ((char)vk).ToString();
            if (vk >= 0x70 && vk <= 0x87) return "F" + (vk - 0x6F);
            try
            {
                var sb = new StringBuilder(32);
                int lp = (int)((scanCode & 0xFF) << 16) | (int)((flags & 1) << 24);
                if (GetKeyNameText(lp, sb, sb.Capacity) > 0)
                {
                    string n = sb.ToString();
                    return n.Length > 7 ? n.Substring(0, 7) : n;
                }
            }
            catch
            {
            }
            return "#" + vk.ToString("X2");
        }

        public static bool KeyIsDown(int vk)
        {
            return (GetAsyncKeyState(vk) & 0x8000) != 0;
        }

        /// <summary>Prozessname zu einem Fenster, z. B. "chrome". "?" wenn unbekannt.</summary>
        public static string ProcessNameOf(IntPtr hwnd)
        {
            if (hwnd == IntPtr.Zero) return "?";
            uint pid;
            GetWindowThreadProcessId(hwnd, out pid);
            if (pid == 0) return "?";
            try
            {
                using (var p = Process.GetProcessById((int)pid))
                    return p.ProcessName;
            }
            catch
            {
                return "?";
            }
        }
    }

    /// <summary>Monotone Millisekunden seit Programmstart (hochauflösend, threadsicher).</summary>
    internal static class Clock
    {
        static readonly long Start = Stopwatch.GetTimestamp();

        public static long Ms
        {
            get { return (Stopwatch.GetTimestamp() - Start) * 1000L / Stopwatch.Frequency; }
        }
    }
}
