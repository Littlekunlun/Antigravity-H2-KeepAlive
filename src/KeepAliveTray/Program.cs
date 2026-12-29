using System;
using System.Windows.Forms;

namespace KeepAliveTray
{
    public static class Program
    {
        [STAThread]
        public static int Main(string[] args)
        {
            Application.EnableVisualStyles();
            try
            {
                LaunchOptions opts = LaunchOptions.Parse(args);
                using (var controller = new MainController(opts))
                {
                    return controller.Run();
                }
            }
            catch (Exception ex)
            {
                if (args != null)
                {
                    foreach (string a in args)
                    {
                        if (string.Equals(a, "--self-test-ui", StringComparison.OrdinalIgnoreCase))
                        {
                            Console.Error.WriteLine(ex.ToString());
                            return 1;
                        }
                    }
                }
                MessageBox.Show(
                    "启动保活控制台失败：\n" + ex.Message,
                    "Antigravity HTTP/2 保活控制台",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return 1;
            }
        }
    }
}
