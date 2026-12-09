using Microsoft.UI.Xaml;

namespace AmtPtpControlPanel.WinUI3
{
    public partial class App : Application
    {
        private Window? _window;

        public App()
        {
            // When started as the elevated helper, apply the settings and exit before any UI.
            Elevation.RunHelperIfRequested();

            // One Control Panel per session: a second start shows the running one's window.
            if (!SingleInstance.TryStart())
                Environment.Exit(0);

            Autostart.RepairPath();

            InitializeComponent();
            LocalizationManager.Initialize();

            // A tray app that disappears without a trace is worse than one that keeps
            // running after a failed UI action: log it and carry on.
            UnhandledException += (s, e) =>
            {
                LogCrash(e.Exception);
                e.Handled = true;
            };
        }

        private static void LogCrash(Exception? ex)
        {
            try
            {
                string dir = System.IO.Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "AmtPtpControlPanel");
                System.IO.Directory.CreateDirectory(dir);
                System.IO.File.AppendAllText(System.IO.Path.Combine(dir, "errors.log"),
                    $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {ex}{Environment.NewLine}");
            }
            catch
            {
            }
        }

        protected override void OnLaunched(LaunchActivatedEventArgs args)
        {
            var window = new MainWindow();

            // Set the size before activation so the window does not visibly
            // resize shortly after it appears.
            window.AppWindow.Resize(new Windows.Graphics.SizeInt32(1121, 774));

            _window = window;
            SingleInstance.ShowRequested += () => window.DispatcherQueue.TryEnqueue(window.ShowFromTray);

            // Started with Windows: stay in the notification area until the icon is clicked.
            if (Autostart.StartedFromAutostart && window.HasTrayIcon)
                return;

            window.Activate();
        }
    }
}
