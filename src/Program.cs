using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;
using System.Windows;

namespace DeepSeekQuotaBar
{
    internal static class Program
    {
        [STAThread]
        private static int Main(string[] args)
        {
            if (args.Length > 0 && args[0] == "--self-test")
                return (DeepSeekClient.SelfTest() && QuotaSchedule.SelfTest() && ThemeDetector.SelfTest()) ? 0 : 1;

            if (args.Length > 0 && args[0] == "--render-preview")
            {
                string output = args.Length > 1 ? args[1] : Path.Combine(Environment.CurrentDirectory, "design", "ui-preview.png");
                double scale = 1.0;
                if (args.Length > 2) Double.TryParse(args[2], NumberStyles.Float, CultureInfo.InvariantCulture, out scale);
                string theme = args.Length > 3 ? args[3] : "light";
                double widthDip = 267.0;
                if (args.Length > 4) Double.TryParse(args[4], NumberStyles.Float, CultureInfo.InvariantCulture, out widthDip);
                return PreviewRenderer.Render(output, scale, theme, widthDip);
            }

            if (args.Length > 0 && args[0] == "--store-token")
            {
                try
                {
                    string token = Console.In.ReadToEnd().Trim();
                    if (token.Length < 16) return 2;
                    Credentials.StorePlatformToken(token);
                    return 0;
                }
                catch { return 3; }
            }

            if (args.Length > 0 && args[0] == "--clear-token")
            {
                try { Credentials.ClearPlatformToken(); return 0; }
                catch { return 3; }
            }

            if (args.Length > 0 && args[0] == "--migrate-token")
            {
                try
                {
                    string token = Credentials.ReadPlatformToken();
                    if (String.IsNullOrWhiteSpace(token)) return 2;
                    Credentials.StorePlatformToken(token);
                    return Credentials.PlatformCacheState().StartsWith("credential-manager", StringComparison.Ordinal) ? 0 : 4;
                }
                catch { return 3; }
            }

            bool created;
            using (Mutex mutex = new Mutex(true, "Local\\SideQuota.Singleton", out created))
            {
                if (!created) return 0;
                try
                {
                    Application app = new Application();
                    app.ShutdownMode = ShutdownMode.OnExplicitShutdown;
                    AppController controller = new AppController(app);
                    controller.Start();
                    return app.Run();
                }
                catch (Exception ex)
                {
                    try
                    {
                        System.IO.File.AppendAllText(System.IO.Path.Combine(Credentials.AppDataDirectory, "fatal.log"),
                            DateTime.Now.ToString("o") + " " + ex.ToString() + Environment.NewLine, Encoding.UTF8);
                    }
                    catch { }
                    return 4;
                }
                finally { try { mutex.ReleaseMutex(); } catch { } }
            }
        }
    }
}
