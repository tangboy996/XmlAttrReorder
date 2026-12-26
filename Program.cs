using System;
using System.Windows.Forms;

namespace XmlAttrReorder
{
    internal static class Program
    {
        [STAThread]
        private static void Main(string[] args)
        {
            // 隐藏的自检入口：--selftest [输出文件]，便于验证引擎行为
            if (args != null && args.Length > 0 && string.Equals(args[0], "--selftest", StringComparison.OrdinalIgnoreCase))
            {
                SelfTest.Run(args.Length > 1 ? args[1] : null);
                return;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new MainForm());
        }
    }
}
