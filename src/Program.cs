using System;
using System.Threading;
using System.Windows.Forms;

namespace KopierCheck
{
    internal static class Program
    {
        [STAThread]
        static void Main()
        {
            bool created;
            using (var mutex = new Mutex(true, "KopierCheck_EinzigeInstanz", out created))
            {
                if (!created) return; // läuft schon

                try { Native.SetProcessDPIAware(); } catch { }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new MainForm());
                GC.KeepAlive(mutex);
            }
        }
    }
}
