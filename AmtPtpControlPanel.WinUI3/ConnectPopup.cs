using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;

namespace AmtPtpControlPanel.WinUI3
{
    /// <summary>
    /// A card in the lower right corner, above the notification area, like the ones a
    /// Surface accessory shows: "found, pair it?" for a new trackpad, and "connected"
    /// with its battery level the first time it connects. It does not take the focus
    /// and closes by itself after a while.
    /// </summary>
    public sealed class ConnectPopup : Window
    {
        private const int WidthDip = 380;
        private const int MarginDip = 12;

        private static ConnectPopup? _current;

        private readonly DispatcherQueueTimer _closeTimer;
        private readonly int _heightDip;
        private readonly Grid _root;
        private readonly Button _closeButton;
        private readonly Action? _tapped;
        private Action? _dismissed;
        private bool _pointerInside;
        private bool _closing;
        // Set once the window is closed, also when a newer card closed it: timers and the
        // pair continuation must not touch it after that.
        private bool _closed;
        private DispatcherQueueTimer? _animation;

        // ---------------------------------------------------------------- the two cards

        /// <summary>The trackpad is connected: picture, connection and battery. Clicking runs <paramref name="open"/>.</summary>
        public static void ShowConnected(TrackpadStatus status, ElementTheme theme, Action open)
        {
            StackPanel text = TextPanel();
            text.Children.Add(Heading("Magic Trackpad 2"));
            text.Children.Add(Body(status.Connection == TrackpadConnection.Usb
                ? T("Status.Usb", "Connected via USB")
                : T("Status.Bluetooth", "Connected via Bluetooth")));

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

            text.Children.Add(Caption(T("Popup.Hint", "Click to set it up")));

            Present(new ConnectPopup(text, theme, 132, TimeSpan.FromSeconds(8), open, null));
        }

        /// <summary>
        /// A trackpad that is not paired yet was found. "Pair" runs <paramref name="pair"/>;
        /// if that fails, <paramref name="pairFailed"/> runs (open the Windows dialog).
        /// Closing the card without pairing runs <paramref name="dismissed"/>.
        /// </summary>
        public static void ShowFound(string name, ElementTheme theme, Func<Task<bool>> pair, Action pairFailed, Action dismissed)
        {
            StackPanel text = TextPanel();
            text.Children.Add(Heading("Magic Trackpad 2"));
            TextBlock status = Body(T("Found.Text", "Found, ready to pair"));
            status.TextWrapping = TextWrapping.NoWrap;
            status.TextTrimming = TextTrimming.CharacterEllipsis;
            text.Children.Add(status);

            // A name given on a Mac ("Lesley's Trackpad") says which trackpad it is.
            if (!name.StartsWith("Magic Trackpad", StringComparison.OrdinalIgnoreCase))
            {
                TextBlock own = Caption(name);
                own.Margin = new Thickness(0);
                own.TextTrimming = TextTrimming.CharacterEllipsis;
                text.Children.Add(own);
            }

            ProgressRing ring = new ProgressRing { Width = 16, Height = 16, IsActive = false, Visibility = Visibility.Collapsed };
            TextBlock pairText = new TextBlock { Text = T("Found.Pair", "Pair") };
            StackPanel pairContent = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            pairContent.Children.Add(ring);
            pairContent.Children.Add(pairText);
            Button pairButton = new Button
            {
                Content = pairContent,
                Style = (Style)Application.Current.Resources["AccentButtonStyle"],
                MinWidth = 120,
                Margin = new Thickness(0, 10, 0, 0),
            };
            // The content is a panel, so the button does not get a name by itself.
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(pairButton, pairText.Text);
            text.Children.Add(pairButton);

            ConnectPopup card = new ConnectPopup(text, theme, 150, TimeSpan.FromSeconds(45), null, dismissed);
            pairButton.Click += async (s, e) =>
            {
                // While pairing the card stays put.
                card._dismissed = null;
                card._closeTimer.Stop();
                card._closeButton.IsEnabled = false;
                pairButton.IsEnabled = false;
                ring.IsActive = true;
                ring.Visibility = Visibility.Visible;
                pairText.Text = T("Found.Pairing", "Pairing...");

                bool ok = await pair();
                if (card._closed)
                {
                    // A newer card (the connected one) took its place while pairing.
                    if (!ok)
                        pairFailed();
                    return;
                }
                if (ok)
                {
                    // The connected card follows as soon as Windows reports the trackpad.
                    status.Text = T("Found.Paired", "Paired, connecting...");
                    pairButton.Visibility = Visibility.Collapsed;
                    card._closeButton.IsEnabled = true;
                    card.RestartCloseTimer(TimeSpan.FromSeconds(6));
                }
                else
                {
                    card.Dismiss();
                    pairFailed();
                }
            };

            Present(card);
        }

        private static void Present(ConnectPopup card)
        {
            ConnectPopup? old = _current;
            _current = card;
            if (old != null)
            {
                old._dismissed = null;
                old.Close();
            }
            card.Appear();
        }

        private static string T(string key, string fallback) => LocalizationManager.GetString(key, fallback);

        private static StackPanel TextPanel() => new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 2 };

        private static TextBlock Heading(string text) => new TextBlock
        {
            Text = text,
            Style = (Style)Application.Current.Resources["SubtitleTextBlockStyle"],
            FontSize = 18,
            Margin = new Thickness(0, 0, 28, 0),
            TextWrapping = TextWrapping.NoWrap,
            TextTrimming = TextTrimming.CharacterEllipsis,
        };

        private static TextBlock Body(string text) => new TextBlock
        {
            Text = text,
            Style = (Style)Application.Current.Resources["BodyTextBlockStyle"],
        };

        private static TextBlock Caption(string text) => new TextBlock
        {
            Text = text,
            Style = (Style)Application.Current.Resources["CaptionTextBlockStyle"],
            Margin = new Thickness(0, 6, 0, 0),
            // A brush from the app resources would follow the Windows theme, not the app's.
            Opacity = 0.72,
        };

        // ---------------------------------------------------------------- window

        private ConnectPopup(StackPanel text, ElementTheme theme, int heightDip, TimeSpan showTime, Action? tapped, Action? dismissed)
        {
            _heightDip = heightDip;
            _tapped = tapped;
            _dismissed = dismissed;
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

            _root = new Grid
            {
                Padding = new Thickness(20, 16, 20, 16),
                ColumnSpacing = 18,
                Background = new SolidColorBrush(Colors.Transparent),
                RequestedTheme = theme,
            };
            _root.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            _root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            Image picture = new Image { Width = 104, Height = 104, VerticalAlignment = VerticalAlignment.Center };
            string? png = ExtractPicture();
            if (png != null)
                picture.Source = new BitmapImage(new Uri(png));
            _root.Children.Add(picture);

            Grid.SetColumn(text, 1);
            _root.Children.Add(text);

            string close = T("Popup.Close", "Close");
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
                Margin = new Thickness(0, -10, -14, 0),
            };
            ToolTipService.SetToolTip(_closeButton, close);
            Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(_closeButton, close);
            _closeButton.Click += (s, e) => Dismiss();
            Grid.SetColumn(_closeButton, 1);
            _root.Children.Add(_closeButton);

            if (tapped != null)
                _root.Tapped += Root_Tapped;
            _root.PointerEntered += (s, e) => { _pointerInside = true; _closeTimer?.Stop(); };
            _root.PointerExited += (s, e) => { _pointerInside = false; RestartCloseTimer(); };
            Content = _root;

            _closeTimer = DispatcherQueue.CreateTimer();
            _closeTimer.Interval = showTime;
            _closeTimer.IsRepeating = false;
            _closeTimer.Tick += (s, e) => { if (!_pointerInside && !_closed) Dismiss(); };

            Closed += (s, e) =>
            {
                _closed = true;
                _closing = true;
                _closeTimer.Stop();
                _animation?.Stop();
                _animation = null;
                if (ReferenceEquals(_current, this))
                    _current = null;
                Action? dismissedAction = _dismissed;
                _dismissed = null;
                dismissedAction?.Invoke();
            };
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
            _tapped?.Invoke();
        }

        // ---------------------------------------------------------------- showing and hiding

        private readonly record struct Placement(int X, int Y, int W, int H, int Slide);

        private Placement Target()
        {
            IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);
            double scale = GetDpiForWindow(hwnd) / 96.0;
            Windows.Graphics.RectInt32 work = DisplayArea.Primary.WorkArea;

            int w = (int)Math.Round(WidthDip * scale);
            int h = (int)Math.Round(_heightDip * scale);
            int m = (int)Math.Round(MarginDip * scale);
            return new Placement(work.X + work.Width - w - m, work.Y + work.Height - h - m, w, h, (int)Math.Round(24 * scale));
        }

        private void Appear()
        {
            Placement t = Target();
            AppWindow.MoveAndResize(new Windows.Graphics.RectInt32(t.X, t.Y + t.Slide, t.W, t.H));
            _root.Opacity = 0;

            // Show without taking the focus away from what the user is doing.
            AppWindow.Show(false);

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

            Placement t = Target();
            Animate(t.Y, t.Y + t.Slide / 2, 1, 0, TimeSpan.FromMilliseconds(180), () => { if (!_closed) Close(); });
        }

        private void RestartCloseTimer(TimeSpan? interval = null)
        {
            if (_closing)
                return;
            _closeTimer.Stop();
            if (interval is TimeSpan i)
                _closeTimer.Interval = i;
            _closeTimer.Start();
        }

        /// <summary>Slides the window and fades the content with an ease-out curve.</summary>
        private void Animate(int fromY, int toY, double fromOpacity, double toOpacity, TimeSpan duration, Action? done)
        {
            Placement t = Target();
            if (!new Windows.UI.ViewManagement.UISettings().AnimationsEnabled)
            {
                AppWindow.Move(new Windows.Graphics.PointInt32(t.X, toY));
                _root.Opacity = toOpacity;
                done?.Invoke();
                return;
            }

            DateTime start = DateTime.UtcNow;
            _animation?.Stop();
            DispatcherQueueTimer timer = DispatcherQueue.CreateTimer();
            _animation = timer;
            timer.Interval = TimeSpan.FromMilliseconds(10);
            timer.Tick += (s, e) =>
            {
                if (_closed)
                {
                    timer.Stop();
                    return;
                }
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
