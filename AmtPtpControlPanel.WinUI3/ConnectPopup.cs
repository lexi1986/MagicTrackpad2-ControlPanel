using System;
using System.IO;
using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;

namespace AmtPtpControlPanel.WinUI3
{
    /// <summary>
    /// A card in the lower right corner, above the notification area, like the one a
    /// Surface accessory shows when it connects: a picture of the trackpad, how it is
    /// connected and its battery level. Clicking it opens the Control Panel. It does
    /// not take the focus and closes by itself after a few seconds.
    /// </summary>
    public sealed class ConnectPopup : Window
    {
        private const int WidthDip = 380;
        private const int HeightDip = 132;
        private const int MarginDip = 12;
        private static readonly TimeSpan ShowTime = TimeSpan.FromSeconds(8);

        private static ConnectPopup? _current;

        private readonly Action _open;
        private readonly DispatcherQueueTimer _closeTimer;
        private readonly Grid _root;
        private readonly Button _closeButton;
        private bool _pointerInside;
        private bool _closing;

        /// <summary>Shows the card for the given status; <paramref name="open"/> runs when it is clicked.</summary>
        public static void Show(TrackpadStatus status, ElementTheme theme, Action open)
        {
            _current?.Close();
            _current = new ConnectPopup(status, theme, open);
            _current.Appear();
        }

        private ConnectPopup(TrackpadStatus status, ElementTheme theme, Action open)
        {
            _open = open;
            Title = "Magic Trackpad 2";
            SystemBackdrop = new DesktopAcrylicBackdrop();

            // No title bar, no taskbar button, no Alt+Tab entry, always on top. The thin
            // border keeps the rounded Windows 11 corners and shadow.
            if (AppWindow.Presenter is OverlappedPresenter presenter)
            {
                presenter.SetBorderAndTitleBar(true, false);
                presenter.IsResizable = false;
                presenter.IsMaximizable = false;
                presenter.IsMinimizable = false;
                presenter.IsAlwaysOnTop = true;
            }
            AppWindow.IsShownInSwitchers = false;

            _closeButton = new Button
            {
                Content = new FontIcon { Glyph = "", FontSize = 10 },
                Width = 28,
                Height = 28,
                Padding = new Thickness(0),
                Background = new SolidColorBrush(Colors.Transparent),
                BorderThickness = new Thickness(0),
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Top,
                Margin = new Thickness(0, 6, 6, 0),
            };
            ToolTipService.SetToolTip(_closeButton, LocalizationManager.GetString("Popup.Close", "Close"));
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_closeButton, LocalizationManager.GetString("Popup.Close", "Close"));
            _closeButton.Click += (s, e) => Dismiss();

            _root = BuildContent(status);
            _root.RequestedTheme = theme;
            _root.Children.Add(_closeButton);
            Grid.SetColumnSpan(_closeButton, 2);
            _root.Tapped += Root_Tapped;
            _root.PointerEntered += (s, e) => { _pointerInside = true; _closeTimer?.Stop(); };
            _root.PointerExited += (s, e) => { _pointerInside = false; RestartCloseTimer(); };
            Content = _root;

            _closeTimer = DispatcherQueue.CreateTimer();
            _closeTimer.Interval = ShowTime;
            _closeTimer.IsRepeating = false;
            _closeTimer.Tick += (s, e) => { if (!_pointerInside) Dismiss(); };

            Closed += (s, e) =>
            {
                _closeTimer.Stop();
                if (ReferenceEquals(_current, this))
                    _current = null;
            };
        }

        private static string T(string key, string fallback) => LocalizationManager.GetString(key, fallback);

        private static Grid BuildContent(TrackpadStatus status)
        {
            Grid root = new Grid
            {
                Padding = new Thickness(20, 16, 20, 16),
                ColumnSpacing = 18,
                Background = new SolidColorBrush(Colors.Transparent),
            };
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Image picture = new Image
            {
                Width = 104,
                Height = 104,
                VerticalAlignment = VerticalAlignment.Center,
            };
            string? png = ExtractPicture();
            if (png != null)
                picture.Source = new BitmapImage(new Uri(png));
            root.Children.Add(picture);

            StackPanel text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };
            Grid.SetColumn(text, 1);

            text.Children.Add(new TextBlock
            {
                Text = "Magic Trackpad 2",
                Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"],
                FontSize = 18,
            });

            text.Children.Add(new TextBlock
            {
                Text = status.Connection == TrackpadConnection.Usb
                    ? T("Status.Usb", "Connected via USB")
                    : T("Status.Bluetooth", "Connected via Bluetooth"),
                Style = (Style)Application.Current.Resources["BodyTextBlockStyle"],
            });

            if (status.Battery is uint level)
            {
                StackPanel battery = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 4, 0, 0) };
                battery.Children.Add(new FontIcon { Glyph = MainWindow.BatteryGlyph(status), FontSize = 16 });
                battery.Children.Add(new TextBlock
                {
                    Text = $"{level}%",
                    Style = (Style)Application.Current.Resources["BodyStrongTextBlockStyle"],
                    VerticalAlignment = VerticalAlignment.Center,
                });
                text.Children.Add(battery);
            }

            TextBlock hint = new TextBlock
            {
                Text = T("Popup.Hint", "Click to set it up"),
                Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
                Margin = new Thickness(0, 6, 0, 0),
                // A brush from the app resources would follow the Windows theme, not the app's.
                Opacity = 0.72,
            };
            text.Children.Add(hint);

            root.Children.Add(text);
            return root;
        }

        private static string? ExtractPicture()
        {
            try
            {
                const string resource = "AmtPtpControlPanel.WinUI3.Trackpad.png";
                using Stream? stream = typeof(ConnectPopup).Assembly.GetManifestResourceStream(resource);
                if (stream == null)
                    return null;
                string path = Path.Combine(Path.GetTempPath(), resource);
                using (FileStream file = File.Create(path))
                {
                    stream.CopyTo(file);
                }
                return path;
            }
            catch
            {
                return null;
            }
        }

        private void Root_Tapped(object sender, TappedRoutedEventArgs e)
        {
            // The close button only closes.
            for (DependencyObject? d = e.OriginalSource as DependencyObject; d != null; d = VisualTreeHelper.GetParent(d))
            {
                if (ReferenceEquals(d, _closeButton))
                    return;
            }

            Dismiss();
            _open();
        }

        // ---------------------------------------------------------------- showing and hiding

        private RectInt Target()
        {
            IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            double scale = GetDpiForWindow(hwnd) / 96.0;
            Windows.Graphics.RectInt32 work = DisplayArea.Primary.WorkArea;

            int w = (int)Math.Round(WidthDip * scale);
            int h = (int)Math.Round(HeightDip * scale);
            int m = (int)Math.Round(MarginDip * scale);
            return new RectInt(work.X + work.Width - w - m, work.Y + work.Height - h - m, w, h, (int)Math.Round(24 * scale));
        }

        private readonly record struct RectInt(int X, int Y, int W, int H, int Slide);

        private void Appear()
        {
            RectInt t = Target();
            AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(t.X, t.Y + t.Slide, t.W, t.H));
            _root.Opacity = 0;

            // Show without taking the focus away from what the user is doing.
            AppWindow.Show(false);

            // DPI can differ from the guess before the window was shown; place it again.
            t = Target();
            Animate(t.Y + t.Slide, t.Y, 0, 1, TimeSpan.FromMilliseconds(320), null);
            RestartCloseTimer();
        }

        private void Dismiss()
        {
            if (_closing)
                return;
            _closing = true;
            _closeTimer.Stop();

            RectInt t = Target();
            Animate(t.Y, t.Y + t.Slide / 2, 1, 0, TimeSpan.FromMilliseconds(180), Close);
        }

        private void RestartCloseTimer()
        {
            if (_closing)
                return;
            _closeTimer.Stop();
            _closeTimer.Start();
        }

        /// <summary>Slides the window and fades the content with an ease-out curve.</summary>
        private void Animate(int fromY, int toY, double fromOpacity, double toOpacity, TimeSpan duration, Action? done)
        {
            bool animations = new Windows.UI.ViewManagement.UISettings().AnimationsEnabled;
            RectInt t = Target();
            if (!animations)
            {
                AppWindow.Move(new Windows.Graphics.PointInt32(t.X, toY));
                _root.Opacity = toOpacity;
                done?.Invoke();
                return;
            }

            DateTime start = DateTime.UtcNow;
            DispatcherQueueTimer timer = DispatcherQueue.CreateTimer();
            timer.Interval = TimeSpan.FromMilliseconds(10);
            timer.Tick += (s, e) =>
            {
                double p = Math.Min(1, (DateTime.UtcNow - start).TotalMilliseconds / duration.TotalMilliseconds);
                double eased = 1 - Math.Pow(1 - p, 3);
                AppWindow.Move(new Windows.Graphics.PointInt32(t.X, (int)Math.Round(fromY + (toY - fromY) * eased)));
                _root.Opacity = fromOpacity + (toOpacity - fromOpacity) * eased;
                if (p >= 1)
                {
                    timer.Stop();
                    done?.Invoke();
                }
            };
            timer.Start();
        }

        [DllImport("user32.dll")]
        private static extern uint GetDpiForWindow(IntPtr hwnd);
    }
}
