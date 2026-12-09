using System;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace AmtPtpControlPanel.WinUI3
{
    public sealed partial class MainWindow : Window
    {
        // How often the connection and battery level are checked for the tray icon.
        private static readonly TimeSpan StatusInterval = TimeSpan.FromMinutes(5);
        private const uint LowBatteryLevel = 20;
        private const uint LowBatteryResetLevel = 30;

        private bool _updatingLanguageCombo;
        private bool _updatingLiveViewOptions;
        private bool _updatingThemeCombo;
        // True while the UI is filled from stored settings, so that is not taken for a change.
        private bool _loadingUi;
        private bool _loaded;

        private TrayIcon? _tray;
        // Set when the app really exits, so closing the window is not turned into hiding it.
        private bool _exiting;
        private string _currentPage = "overview";

        private TrackpadStatus? _status;
        private bool _lowBatteryWarned;
        private bool _refreshingStatus;
        private bool _refreshPending;
        private readonly DispatcherQueueTimer _statusTimer;
        // Windows sends a burst of device-change messages when a device connects; wait
        // until it is quiet before checking.
        private readonly DispatcherQueueTimer _deviceChangeTimer;
        // Right after connecting Windows (and the driver) do not know the battery level
        // yet: look again every few seconds for a while instead of waiting minutes.
        private readonly DispatcherQueueTimer _batteryRetryTimer;
        private DateTime _batteryRetryUntil = DateTime.MinValue;
        private static readonly TimeSpan BatteryRetryWindow = TimeSpan.FromSeconds(60);

        // Windows touchpad settings (instant, no elevation).
        private TouchpadParameters? _touchpad;

        // Finding a trackpad that is not paired yet.
        private readonly TrackpadFinder? _finder;
        private bool _finderDismissed;
        private bool _checkingPaired;

        // The Bluetooth link of the paired trackpad, for a quick "not connected".
        private readonly TrackpadLink? _link;
        private Action<string>? _diagLog;
        private readonly DispatcherQueueTimer _settingChangeTimer;
        private readonly DispatcherQueueTimer _speedTimer;

        // Driver settings (Apply, with elevation): what the driver has now.
        private TrackpadSettings? _appliedDriver;
        private bool _syncNeeded;

        // Only when the icon is really there: a window hidden without an icon cannot be found.
        public bool HasTrayIcon => _tray?.IsAdded == true;

        public MainWindow()
        {
            InitializeComponent();

            ApplyTheme(ThemeSettings.Theme);
            SystemBackdrop = new MicaBackdrop();
            Title = LocalizationManager.GetString("Main", "Magic Trackpad 2 Control Panel");

            // Extend the Mica backdrop into the title bar.
            ExtendsContentIntoTitleBar = true;
            SetTitleBar(AppTitleBar);

            if (AppWindowTitleBar.IsCustomizationSupported())
            {
                AppWindowTitleBar titleBar = AppWindow.TitleBar;
                titleBar.BackgroundColor = Colors.Transparent;
                titleBar.ButtonBackgroundColor = Colors.Transparent;
                titleBar.ButtonInactiveBackgroundColor = Colors.Transparent;
            }

            // Use the Magic Trackpad icon for the window (Alt+Tab, Task View,
            // taskbar) instead of the default generated WinUI icon. The .ico is
            // embedded so it also works in single-file deployments.
            // A silver trackpad, drawn separately for each size so it stays crisp in the
            // notification area at 16 px as well as in Alt+Tab.
            string? iconPath = ExtractIcon("AmtPtpControlPanel.WinUI3.Trackpad.ico");
            if (iconPath != null)
            {
                AppWindow.SetIcon(iconPath);
                // Windows picks the frame that fits the display scale.
                TitleIcon.Source = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(new Uri(iconPath));
            }

            _deviceChangeTimer = CreateTimer(TimeSpan.FromSeconds(2), async () => await RefreshStatusAsync());
            _batteryRetryTimer = CreateTimer(TimeSpan.FromSeconds(3), async () => await RefreshStatusAsync());

            try
            {
                _finder = new TrackpadFinder(DispatcherQueue);
                _finder.Found += Finder_Found;
            }
            catch
            {
                _finder = null;
            }

            try
            {
                _link = new TrackpadLink(DispatcherQueue);
                // Check right away: this is the quick signal, no need to wait for quiet.
                _link.Changed += async () => await RefreshStatusAsync();
            }
            catch
            {
                _link = null;
            }
            _settingChangeTimer = CreateTimer(TimeSpan.FromMilliseconds(400), LoadTouchpad);
            _speedTimer = CreateTimer(TimeSpan.FromMilliseconds(250), WriteTouchpadFromUi);

            // Notification area icon: minimizing or closing the window hides it there, and
            // the icon's menu exits the app. Without an icon the window behaves as before,
            // so it can never end up hidden with no way back.
            if (iconPath != null)
            {
                try
                {
                    _tray = new TrayIcon(WinRT.Interop.WindowNative.GetWindowHandle(this), iconPath, Title);
                    _tray.OpenRequested += ShowFromTray;
                    _tray.ExitRequested += ExitApp;
                    _tray.DevicesChanged += () => Restart(_deviceChangeTimer);
                    // Touchpad settings changed in Windows Settings (or by us): show them.
                    _tray.SettingsChanged += () => Restart(_settingChangeTimer);
                }
                catch
                {
                    _tray = null;
                }
            }

            AppWindow.Closing += AppWindow_Closing;
            AppWindow.Changed += AppWindow_Changed;

            RootGrid.Loaded += MainWindow_Loaded;
            RootGrid.ActualThemeChanged += (s, e) => UpdateTitleBarButtonColors();
            Closed += (s, e) =>
            {
                // A tracking speed that was still waiting to be written.
                if (_speedTimer.IsRunning)
                {
                    _speedTimer.Stop();
                    WriteTouchpadFromUi();
                }
                _statusTimer?.Stop();
                _deviceChangeTimer.Stop();
                _batteryRetryTimer.Stop();
                _settingChangeTimer.Stop();
                _finder?.Dispose();
                _link?.Dispose();
                StopPreviews();
                LiveView.Shutdown();
                _tray?.Dispose();
                _tray = null;
            };

            // Keep the tray tooltip and low-battery warning up to date, also while the
            // window is hidden (started with Windows).
            _statusTimer = DispatcherQueue.CreateTimer();
            _statusTimer.Interval = StatusInterval;
            _statusTimer.Tick += async (s, e) => await RefreshStatusAsync();
            _statusTimer.Start();

            LoadTouchpad();
            UpdateTrayTexts();
            DispatcherQueue.TryEnqueue(async () => await RefreshStatusAsync());
            DispatcherQueue.TryEnqueue(HandleDeveloperSwitches);
        }

        /// <summary>Writes an embedded .ico to the temp folder (Windows loads icons from a file).</summary>
        private static string? ExtractIcon(string resource)
        {
            try
            {
                using Stream? stream = typeof(MainWindow).Assembly.GetManifestResourceStream(resource);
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
                // The icon is cosmetic; keep the default if anything fails.
                return null;
            }
        }

        private DispatcherQueueTimer CreateTimer(TimeSpan interval, Action tick)
        {
            DispatcherQueueTimer timer = DispatcherQueue.CreateTimer();
            timer.Interval = interval;
            timer.IsRepeating = false;
            timer.Tick += (s, e) => tick();
            return timer;
        }

        private static void Restart(DispatcherQueueTimer timer)
        {
            timer.Stop();
            timer.Start();
        }

        // ================================================================ window and tray

        private void AppWindow_Closing(AppWindow sender, AppWindowClosingEventArgs args)
        {
            // The close button (and Alt+F4) hides the window to the notification area.
            // Without an icon in the tray (yet) there would be no way back: close normally.
            if (_exiting || !HasTrayIcon)
                return;

            args.Cancel = true;
            HideToTray();
        }

        private void AppWindow_Changed(AppWindow sender, AppWindowChangedEventArgs args)
        {
            // Minimizing hides the window to the notification area instead of the taskbar.
            if (_exiting || !HasTrayIcon || !sender.IsVisible)
                return;

            if (sender.Presenter is OverlappedPresenter presenter && presenter.State == OverlappedPresenterState.Minimized)
                HideToTray();
        }

        private void HideToTray()
        {
            AppWindow.Hide();

            // Nothing is visible while hidden: stop the animations and reading the trackpad.
            StopPreviews();
            if (_currentPage == "live")
                LiveView.Stop();
        }

        public void ShowFromTray()
        {
            if (_exiting)
                return;

            IntPtr hwnd = WinRT.Interop.WindowNative.GetWindowHandle(this);

            AppWindow.Show();
            if (AppWindow.Presenter is OverlappedPresenter presenter && presenter.State == OverlappedPresenterState.Minimized)
                presenter.Restore();
            Activate();
            TrayIcon.BringToFront(hwnd);

            if (_loaded)
                StartPagePreview(_currentPage);
            if (_currentPage == "live")
                LiveView.Start(hwnd);
            else if (_currentPage == "overview")
                _ = RefreshStatusAsync();
        }

        private void ExitApp()
        {
            _exiting = true;
            _tray?.Dispose();
            _tray = null;
            Close();
            Application.Current.Exit();
        }

        private void UpdateTrayTexts()
        {
            if (_tray == null)
                return;

            _tray.Tooltip = GetTrayTooltip();
            _tray.StatusText = GetStatusLine();
            _tray.OpenText = T("Tray.Open", "Open");
            _tray.ExitText = T("Tray.Exit", "Exit");

            // Quick settings in the menu, like a menu bar extra on a Mac.
            TouchpadParameters? p = _touchpad;
            _tray.Toggles = p == null
                ? Array.Empty<TrayToggle>()
                : new[]
                {
                    new TrayToggle(T("TapToClick", "Tap to click"), p.TapEnabled, true,
                        () => TapToClick.IsOn = !TapToClick.IsOn),
                    new TrayToggle(T("NaturalScroll", "Natural scrolling"), !p.ScrollDirectionReversed, p.PanEnabled,
                        () => NaturalScroll.IsOn = !NaturalScroll.IsOn),
                };
        }

        private string GetTrayTooltip()
        {
            const string name = "Magic Trackpad 2";
            if (_status == null)
                return name;
            if (_status.Connection == TrackpadConnection.None)
                return $"{name} - {T("Status.NotConnected", "Not connected")}";
            if (_status.Battery is uint level)
                return $"{name} - {level}%";
            return name;
        }

        // "Connected via Bluetooth - 78%" for the top of the tray menu.
        private string? GetStatusLine()
        {
            if (_status == null)
                return null;

            string connection = _status.Connection switch
            {
                TrackpadConnection.Usb => T("Status.Usb", "Connected via USB"),
                TrackpadConnection.Bluetooth => T("Status.Bluetooth", "Connected via Bluetooth"),
                _ => T("Status.NotConnected", "Not connected"),
            };
            return _status.Battery is uint level ? $"{connection} - {level}%" : connection;
        }

        // ================================================================ theme

        private void ApplyTheme(int theme)
        {
            RootGrid.RequestedTheme = theme switch
            {
                1 => ElementTheme.Light,
                2 => ElementTheme.Dark,
                _ => ElementTheme.Default,
            };
        }

        private void ThemeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_updatingThemeCombo || ThemeCombo.SelectedIndex < 0)
                return;

            ThemeSettings.Theme = ThemeCombo.SelectedIndex;
            ApplyTheme(ThemeCombo.SelectedIndex);
        }

        private void UpdateTitleBarButtonColors()
        {
            if (!AppWindowTitleBar.IsCustomizationSupported())
                return;

            AppWindowTitleBar titleBar = AppWindow.TitleBar;
            bool dark = RootGrid.ActualTheme == ElementTheme.Dark;
            Windows.UI.Color foreground = dark ? Colors.White : Colors.Black;

            titleBar.ButtonForegroundColor = foreground;
            titleBar.ButtonHoverForegroundColor = foreground;
            titleBar.ButtonPressedForegroundColor = foreground;
            titleBar.ButtonInactiveForegroundColor = Colors.Gray;
        }

        // ================================================================ startup

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            UpdateTitleBarButtonColors();
            ApplyLocalization();
            PopulateLanguageCombo();
            LoadLiveViewOptions();

            _updatingThemeCombo = true;
            ThemeCombo.SelectedIndex = ThemeSettings.Theme;
            _updatingThemeCombo = false;

            StartWithWindows.IsOn = Autostart.IsEnabled;
            // Starting hidden only works with a tray icon to bring the window back.
            StartWithWindowsCard.IsEnabled = _tray != null || StartWithWindows.IsOn;

            ApplyShieldIcon.Visibility = Elevation.IsElevated ? Visibility.Collapsed : Visibility.Visible;

            // Installing or updating the driver empties the USB driver's settings, so it
            // falls back to its defaults while Bluetooth keeps the user's settings. Copy
            // anything missing across and let the drivers pick it up. Without elevation the
            // keys cannot be written here: the UI already shows the merged values, and
            // pressing Apply writes them to both drivers.
            if (Elevation.IsElevated)
            {
                if (SettingsService.SyncMissingValues())
                {
                    UsbDevice.ReloadSettings();
                    BtDevice.SendIoctl(BtDevice.IOCTL_RELOAD_SETTINGS);
                }
            }
            else if (SettingsService.NeedsSync())
            {
                _syncNeeded = true;
                ShowAdminInfo("Admin.SyncNeeded",
                    "After a driver update, the USB and Bluetooth settings differ. Press Apply to use the settings shown here for both.");
            }

            LoadSettings();
            LoadTouchpad();
            WirePreviews();
            // Wiring sets the default gesture; the chosen secondary click decides.
            UpdateSecondaryPreviewGesture();

            _loaded = true;
            UpdateDirty();

            NavView.SelectedItem = NavOverview;
            await RefreshStatusAsync();
        }

        // ================================================================ navigation

        private void NavView_SelectionChanged(NavigationView sender, NavigationViewSelectionChangedEventArgs args)
        {
            if (args.SelectedItem is NavigationViewItem item && item.Tag is string tag)
                ShowPage(tag);
        }

        private void GoToPage_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement element && element.Tag is string tag)
            {
                NavView.SelectedItem = tag switch
                {
                    "point" => NavPoint,
                    "scroll" => NavScroll,
                    "gestures" => NavGestures,
                    "live" => NavLive,
                    "general" => NavGeneral,
                    _ => NavOverview,
                };
            }
        }

        private StackPanel PageFor(string tag) => tag switch
        {
            "point" => PagePoint,
            "scroll" => PageScroll,
            "gestures" => PageGestures,
            "live" => PageLive,
            "general" => PageGeneral,
            _ => PageOverview,
        };

        private void ShowPage(string tag)
        {
            string previous = _currentPage;
            _currentPage = tag;

            foreach (StackPanel page in new[] { PageOverview, PagePoint, PageScroll, PageGestures, PageLive, PageGeneral })
                page.Visibility = Visibility.Collapsed;

            StackPanel shown = PageFor(tag);
            shown.Visibility = Visibility.Visible;
            PageScroller.ChangeView(null, 0, null, true);
            AnimateIn(shown);

            StopPreviews();
            StartPagePreview(tag);

            if (tag == "live")
                LiveView.Start(WinRT.Interop.WindowNative.GetWindowHandle(this));
            else if (previous == "live")
                LiveView.Stop();

            if (tag == "overview")
                _ = RefreshStatusAsync();
        }

        // A short fade and rise, like a page change in Windows Settings.
        private static void AnimateIn(UIElement page)
        {
            if (!new Windows.UI.ViewManagement.UISettings().AnimationsEnabled)
                return;

            TranslateTransform move = page.RenderTransform as TranslateTransform ?? new TranslateTransform();
            page.RenderTransform = move;

            Storyboard sb = new Storyboard();
            DoubleAnimation fade = new DoubleAnimation
            {
                From = 0,
                To = 1,
                Duration = TimeSpan.FromMilliseconds(220),
            };
            Storyboard.SetTarget(fade, page);
            Storyboard.SetTargetProperty(fade, "Opacity");
            DoubleAnimation rise = new DoubleAnimation
            {
                From = 14,
                To = 0,
                Duration = TimeSpan.FromMilliseconds(320),
                EasingFunction = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 6 },
            };
            Storyboard.SetTarget(rise, move);
            Storyboard.SetTargetProperty(rise, "Y");
            sb.Children.Add(fade);
            sb.Children.Add(rise);
            sb.Begin();
        }

        // ================================================================ gesture previews

        private void WirePreviews()
        {
            Wire(PointPreview, PointCaption,
                (TrackingSpeedCard, Gesture.Point), (ClickModeCard, Gesture.Click), (ClickStrengthCard, Gesture.Click),
                (SilentClickingCard, Gesture.Click), (TapToClickCard, Gesture.Tap), (SecondaryClickCard, Gesture.TwoFingerTap),
                (TapDragCard, Gesture.TapDrag), (StopModeCard, Gesture.Point), (ThresholdCard, Gesture.Point),
                (PalmRejectionCard, Gesture.Point), (IgnoreNearFingersCard, Gesture.Point), (IgnoreButtonFingerCard, Gesture.TapDrag));
            Wire(ScrollPreview, ScrollCaption,
                (NaturalScrollCard, Gesture.Scroll), (PanCard, Gesture.Scroll), (ZoomCard, Gesture.Zoom));
            Wire(GesturesPreview, GesturesCaption,
                (GestureTaskViewCard, Gesture.ThreeSwipeUp), (GestureDesktopCard, Gesture.ThreeSwipeDown),
                (GestureSwitchAppsCard, Gesture.ThreeSwipeSide), (GestureSearchCard, Gesture.ThreeTap),
                (GestureDesktopsCard, Gesture.FourSwipeSide), (GestureNotificationsCard, Gesture.FourTap));

            ShowGesture(PointPreview, PointCaption, Gesture.Point);
            ShowGesture(ScrollPreview, ScrollCaption, Gesture.Scroll);
            ShowGesture(GesturesPreview, GesturesCaption, Gesture.ThreeSwipeUp);
            HeroPreview.Gesture = Gesture.Idle;
            UpdatePadColors();
        }

        // Like the macOS trackpad settings: pointing at (or tabbing to) a row shows its gesture.
        private void Wire(GesturePreview preview, TextBlock caption, params (SettingsCard Card, Gesture Gesture)[] rows)
        {
            foreach ((SettingsCard card, Gesture gesture) in rows)
            {
                card.Gesture = gesture;
                // card.Gesture, not the captured one: secondary click switches between two
                // fingers and the corner.
                card.PointerEntered += (s, e) => ShowGesture(preview, caption, card.Gesture ?? gesture);
                card.GotFocus += (s, e) => ShowGesture(preview, caption, card.Gesture ?? gesture);
            }
        }

        private void ShowGesture(GesturePreview preview, TextBlock caption, Gesture gesture)
        {
            preview.NaturalScroll = NaturalScroll.IsOn;
            preview.Gesture = gesture;
            caption.Text = CaptionFor(gesture);
        }

        private string CaptionFor(Gesture gesture) => gesture switch
        {
            Gesture.Point => T("Caption.Point", "Move one finger across the trackpad"),
            Gesture.Click => T("Caption.Click", "Press down until you feel a click"),
            Gesture.Tap => T("Caption.Tap", "Tap with one finger"),
            Gesture.TwoFingerTap => SecondaryClickCombo.SelectedIndex == 1
                ? T("Caption.Corner", "Click in the bottom right corner")
                : T("Caption.TwoFingerTap", "Click or tap with two fingers"),
            Gesture.CornerClick => T("Caption.Corner", "Click in the bottom right corner"),
            Gesture.TapDrag => T("Caption.TapDrag", "Tap twice, then drag"),
            Gesture.Scroll => NaturalScroll.IsOn
                ? T("Caption.ScrollNatural", "Content moves with your fingers")
                : T("Caption.ScrollReversed", "Content moves against your fingers"),
            Gesture.Zoom => T("Caption.Zoom", "Spread two fingers to zoom in, pinch to zoom out"),
            Gesture.ThreeSwipeUp => T("Gesture.TaskView.How", "Swipe up with three fingers"),
            Gesture.ThreeSwipeDown => T("Gesture.Desktop.How", "Swipe down with three fingers"),
            Gesture.ThreeSwipeSide => T("Gesture.SwitchApps.How", "Swipe left or right with three fingers"),
            Gesture.ThreeTap => T("Gesture.Search.How", "Tap with three fingers"),
            Gesture.FourSwipeSide => T("Gesture.Desktops.How", "Swipe left or right with four fingers"),
            Gesture.FourTap => T("Gesture.Notifications.How", "Tap with four fingers"),
            _ => string.Empty,
        };

        private GesturePreview? PreviewFor(string tag) => tag switch
        {
            "overview" => HeroPreview,
            "point" => PointPreview,
            "scroll" => ScrollPreview,
            "gestures" => GesturesPreview,
            _ => null,
        };

        private void StartPagePreview(string tag) => PreviewFor(tag)?.Start();

        private void StopPreviews()
        {
            HeroPreview.Stop();
            PointPreview.Stop();
            ScrollPreview.Stop();
            GesturesPreview.Stop();
        }

        // The drawn trackpads follow the color chosen for the live view.
        private void UpdatePadColors()
        {
            bool dark = LiveViewSettings.DarkPad;
            HeroPreview.DarkPad = PointPreview.DarkPad = ScrollPreview.DarkPad = GesturesPreview.DarkPad = dark;
        }

        // The secondary-click preview follows the chosen option (corner or two fingers).
        private void UpdateSecondaryPreviewGesture()
        {
            Gesture gesture = SecondaryClickCombo.SelectedIndex == 1 ? Gesture.CornerClick : Gesture.TwoFingerTap;
            SecondaryClickCard.Gesture = gesture;
        }

        // ================================================================ Windows touchpad settings

        /// <summary>Fills the instant settings from Windows (also after a change in Windows Settings).</summary>
        private void LoadTouchpad()
        {
            _touchpad = WindowsTouchpad.Read();
            TouchpadParameters? p = _touchpad;

            _loadingUi = true;
            try
            {
                bool available = p != null;
                foreach (SettingsCard card in new[] { TrackingSpeedCard, TapToClickCard, SecondaryClickCard, TapDragCard,
                             NaturalScrollCard, PanCard, ZoomCard, KeepActiveCard, SensitivityCard })
                {
                    card.IsEnabled = available;
                }
                QuickTap.IsEnabled = QuickNatural.IsEnabled = QuickZoom.IsEnabled = available;

                if (p == null)
                    return;

                // Not while a slider move still waits to be written: the reload after an
                // earlier write would put the slider back and that old value would be saved.
                if (!_speedTimer.IsRunning)
                    TrackingSpeedSlider.Value = Math.Clamp(p.CursorSpeed, 1, 20);
                TapToClick.IsOn = p.TapEnabled;
                TapDrag.IsOn = p.TapAndDragEnabled;
                SecondaryClickCombo.SelectedIndex = (p.TwoFingerTapEnabled, p.RightClickZoneEnabled) switch
                {
                    (true, false) => 0,
                    (false, true) => 1,
                    (true, true) => 2,
                    _ => 3,
                };
                NaturalScroll.IsOn = !p.ScrollDirectionReversed;
                PanToggle.IsOn = p.PanEnabled;
                ZoomToggle.IsOn = p.ZoomEnabled;
                KeepActiveWithMouse.IsOn = p.AllowActiveWhenMousePresent;
                SensitivityCombo.SelectedIndex = Math.Clamp(p.SensitivityLevel, 0, 4);

                // Natural scrolling only means something while two-finger scrolling is on.
                NaturalScrollCard.IsEnabled = p.PanEnabled;
            }
            finally
            {
                _loadingUi = false;
            }

            UpdateQuickTiles();
            UpdateSecondaryPreviewGesture();
            ScrollPreview.NaturalScroll = NaturalScroll.IsOn;
            if (ScrollPreview.Gesture == Gesture.Scroll)
                ScrollCaption.Text = CaptionFor(Gesture.Scroll);
            UpdateTrayTexts();
        }

        /// <summary>Writes every instant setting from the UI to Windows; it takes effect right away.</summary>
        private void WriteTouchpadFromUi()
        {
            if (_loadingUi || _touchpad == null)
                return;

            // Only what the user changed here, compared with what was last read from Windows.
            // Writing every field from the screen would undo a change made meanwhile in
            // Windows Settings that this window has not picked up yet.
            TouchpadParameters shown = _touchpad;
            int secondary = SecondaryClickCombo.SelectedIndex;
            int speed = (int)Math.Round(TrackingSpeedSlider.Value);
            bool twoFinger = secondary is 0 or 2;
            bool corner = secondary is 1 or 2;
            TouchpadParameters? written = WindowsTouchpad.Update(p =>
            {
                if (speed != Math.Clamp(shown.CursorSpeed, 1, 20)) p.CursorSpeed = speed;
                if (TapToClick.IsOn != shown.TapEnabled) p.TapEnabled = TapToClick.IsOn;
                if (TapDrag.IsOn != shown.TapAndDragEnabled) p.TapAndDragEnabled = TapDrag.IsOn;
                if (secondary >= 0 && twoFinger != shown.TwoFingerTapEnabled) p.TwoFingerTapEnabled = twoFinger;
                if (secondary >= 0 && corner != shown.RightClickZoneEnabled) p.RightClickZoneEnabled = corner;
                if (NaturalScroll.IsOn != !shown.ScrollDirectionReversed) p.ScrollDirectionReversed = !NaturalScroll.IsOn;
                if (PanToggle.IsOn != shown.PanEnabled) p.PanEnabled = PanToggle.IsOn;
                if (ZoomToggle.IsOn != shown.ZoomEnabled) p.ZoomEnabled = ZoomToggle.IsOn;
                if (KeepActiveWithMouse.IsOn != shown.AllowActiveWhenMousePresent) p.AllowActiveWhenMousePresent = KeepActiveWithMouse.IsOn;
                if (SensitivityCombo.SelectedIndex >= 0 && SensitivityCombo.SelectedIndex != Math.Clamp(shown.SensitivityLevel, 0, 4))
                    p.SensitivityLevel = SensitivityCombo.SelectedIndex;
            });

            // Show what Windows has now; after a failure that puts the switch back.
            LoadTouchpad();
            _ = written;
        }

        private void WindowsSetting_Toggled(object sender, RoutedEventArgs e)
        {
            if (_loadingUi)
                return;

            WriteTouchpadFromUi();

            if (ReferenceEquals(sender, NaturalScroll))
                ShowGesture(ScrollPreview, ScrollCaption, Gesture.Scroll);
        }

        private void SecondaryClickCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateSecondaryPreviewGesture();
            if (_loadingUi)
                return;

            WriteTouchpadFromUi();
            ShowGesture(PointPreview, PointCaption, SecondaryClickCard.Gesture ?? Gesture.TwoFingerTap);
        }

        private void SensitivityCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_loadingUi)
                WriteTouchpadFromUi();
        }

        private void TrackingSpeedSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            // Write once the slider comes to rest, not on every step of a drag.
            // Setting Minimum in XAML already raises this, before the window is set up.
            if (!_loadingUi && _loaded)
                Restart(_speedTimer);
        }

        private void QuickTile_Click(object sender, RoutedEventArgs e)
        {
            // The tiles drive the same switches as the pages, which write the setting.
            if (ReferenceEquals(sender, QuickTap))
                TapToClick.IsOn = QuickTap.IsChecked == true;
            else if (ReferenceEquals(sender, QuickNatural))
                NaturalScroll.IsOn = QuickNatural.IsChecked == true;
            else if (ReferenceEquals(sender, QuickZoom))
                ZoomToggle.IsOn = QuickZoom.IsChecked == true;

            UpdateQuickTiles();
        }

        private void UpdateQuickTiles()
        {
            string on = T("Toggle.On", "On");
            string off = T("Toggle.Off", "Off");

            QuickTap.IsChecked = TapToClick.IsOn;
            QuickNatural.IsChecked = NaturalScroll.IsOn;
            QuickZoom.IsChecked = ZoomToggle.IsOn;
            QuickTapState.Text = TapToClick.IsOn ? on : off;
            QuickNaturalState.Text = NaturalScroll.IsOn ? on : off;
            QuickZoomState.Text = ZoomToggle.IsOn ? on : off;
            QuickNatural.IsEnabled = _touchpad != null && PanToggle.IsOn;
        }

        // ================================================================ status and battery

        private async void RefreshButton_Click(object sender, RoutedEventArgs e)
        {
            await RefreshStatusAsync(showAdminHint: true);
        }

        private async Task RefreshStatusAsync(bool showAdminHint = false)
        {
            if (_refreshingStatus)
            {
                // Check again when the running check is done, so a connect is not missed.
                _refreshPending = true;
                return;
            }
            _refreshingStatus = true;
            RefreshButton.IsEnabled = false;

            try
            {
                TrackpadStatus status = await DeviceStatus.GetAsync();
                _diagLog?.Invoke($"status (HID) {status.Connection}, link {_link?.IsConnected?.ToString() ?? "?"}");

                // Windows keeps the HID devices for a while after the trackpad is switched
                // off; the Bluetooth link says sooner that it is gone.
                if (status.Connection == TrackpadConnection.Bluetooth && _link?.IsConnected == false)
                    status = new TrackpadStatus { Connection = TrackpadConnection.None, Time = status.Time };

                // Follows the paired trackpad from then on (does nothing once it does).
                if (_link != null)
                    _ = _link.AttachAsync();

                _status = status;
                ScheduleBatteryRetry(status);

                UpdateStatusUi(status);
                UpdateTrayTexts();
                CheckLowBattery(status);
                CheckFirstConnect(status);
                _ = UpdateFinderAsync(status);

                if (showAdminHint && status.BluetoothNeedsAdmin && !Elevation.IsElevated)
                {
                    // The Bluetooth driver is installed, but its control device is admin-only.
                    ShowAdminInfo("Admin.BatteryBluetooth",
                        "The Bluetooth battery level can only be read as administrator. Windows also shows it under Settings > Bluetooth & devices.",
                        tag: "battery");
                }
                else if (showAdminHint && status.UsbNeedsAdmin && !Elevation.IsElevated)
                {
                    ShowAdminInfo("Admin.BatteryUsb",
                        "The battery level over USB can only be read as administrator, unless 'Driver access without administrator rights' is on (General).",
                        tag: "battery");
                }
            }
            catch
            {
                // Status is informational; keep the last known state.
            }
            finally
            {
                RefreshButton.IsEnabled = true;
                _refreshingStatus = false;
            }

            if (_refreshPending)
            {
                _refreshPending = false;
                await RefreshStatusAsync();
            }
        }

        private void ScheduleBatteryRetry(TrackpadStatus status)
        {
            if (status.Connection == TrackpadConnection.None || status.Battery != null)
            {
                _batteryRetryUntil = DateTime.MinValue;
                _batteryRetryTimer.Stop();
                return;
            }

            if (_batteryRetryUntil == DateTime.MinValue)
                _batteryRetryUntil = DateTime.UtcNow + BatteryRetryWindow;
            if (DateTime.UtcNow < _batteryRetryUntil)
                Restart(_batteryRetryTimer);
        }

        private void UpdateStatusUi(TrackpadStatus status)
        {
            StatusText.Text = status.Connection switch
            {
                TrackpadConnection.Usb => T("Status.Usb", "Connected via USB"),
                TrackpadConnection.Bluetooth => T("Status.Bluetooth", "Connected via Bluetooth"),
                _ => T("Status.NotConnected", "Not connected"),
            };

            bool connected = status.Connection != TrackpadConnection.None;
            StatusDotNone.Visibility = !connected ? Visibility.Visible : Visibility.Collapsed;
            StatusDotOk.Visibility = connected && status.DriverActive ? Visibility.Visible : Visibility.Collapsed;
            StatusDotWarn.Visibility = connected && !status.DriverActive ? Visibility.Visible : Visibility.Collapsed;

            DriverText.Visibility = connected ? Visibility.Visible : Visibility.Collapsed;
            DriverText.Text = status.DriverActive
                ? T("Status.DriverActive", "Driver active")
                : T("Status.DriverMissing", "Driver not active");

            if (status.Battery is uint level)
            {
                BatteryProgressBar.Value = level;
                BatteryPercentText.Text = $"{level}%";
                BatteryProgressBar.Visibility = Visibility.Visible;

                BatteryIcon.Glyph = BatteryGlyph(status);
            }
            else
            {
                BatteryProgressBar.Value = 0;
                BatteryProgressBar.Visibility = Visibility.Collapsed;
                BatteryPercentText.Text = T("Status.BatteryUnknown", "Battery level unknown");
                BatteryIcon.Glyph = "";
            }

            // The time follows the app language (22:17 in Dutch), not the Windows format.
            string time = string.Format(T("Status.Updated", "Updated at {0}"), status.Time.ToString("t", AppCulture));
            BatteryStatusText.Text = status.BatterySource != null ? $"{time} ({status.BatterySource})" : time;
        }

        /// <summary>Battery icon in steps of 10%, the charging variant over USB.</summary>
        internal static string BatteryGlyph(TrackpadStatus status)
        {
            if (status.Battery is not uint level)
                return "";

            int bucket = Math.Clamp((int)Math.Round(level / 10.0, MidpointRounding.AwayFromZero), 0, 10);
            int glyphCode = status.BatterySource == "USB" ? 0xF5FD + bucket : 0xF5F2 + bucket;
            return ((char)glyphCode).ToString();
        }

        private static CultureInfo AppCulture
        {
            get
            {
                try { return CultureInfo.GetCultureInfo(LocalizationManager.CurrentLanguage); }
                catch (CultureNotFoundException) { return CultureInfo.CurrentCulture; }
            }
        }

        // Shows the connect card the first time the trackpad is found on this PC.
        private void CheckFirstConnect(TrackpadStatus status)
        {
            if (status.Connection == TrackpadConnection.None || _exiting)
                return;
            if (LiveViewSettings.Read("ConnectPopupShown", 0) != 0)
                return;

            LiveViewSettings.Write("ConnectPopupShown", 1);
            ShowConnectPopup(status);
        }

        // The window may never have been shown (started with Windows), so the cards take
        // the theme from the setting rather than from the window.
        private static ElementTheme CardTheme => ThemeSettings.Theme switch
        {
            1 => ElementTheme.Light,
            2 => ElementTheme.Dark,
            _ => Application.Current.RequestedTheme == ApplicationTheme.Dark ? ElementTheme.Dark : ElementTheme.Light,
        };

        private void ShowConnectPopup(TrackpadStatus status)
        {
            try
            {
                ConnectPopup.ShowConnected(status, CardTheme, () =>
                {
                    ShowFromTray();
                    NavView.SelectedItem = NavOverview;
                });
            }
            catch
            {
                // The card is a courtesy; the tray icon still shows the status.
            }
        }

        // ---------------------------------------------------------------- finding a new trackpad

        /// <summary>
        /// Searches for an unpaired trackpad only while none is paired, and not again in
        /// this session once the user closed the "found" card.
        /// </summary>
        private async Task UpdateFinderAsync(TrackpadStatus status)
        {
            if (_finder == null)
                return;

            if (status.Connection != TrackpadConnection.None || _finderDismissed || _exiting)
            {
                _finder.Stop();
                return;
            }

            if (_finder.IsRunning || _checkingPaired)
                return;

            _checkingPaired = true;
            try
            {
                if (!await TrackpadFinder.IsTrackpadPairedAsync() && !_finderDismissed && !_exiting)
                    _finder.Start();
            }
            finally
            {
                _checkingPaired = false;
            }
        }

        private void Finder_Found(string id, string name)
        {
            ShowFoundPopup(name, () => TrackpadFinder.PairAsync(id));
        }

        private void ShowFoundPopup(string name, Func<Task<bool>> pair)
        {
            try
            {
                ConnectPopup.ShowFound(name, CardTheme, pair,
                    pairFailed: () =>
                    {
                        // Windows takes over (it can show a pairing code); a second card
                        // for the same trackpad would only get in the way.
                        _finderDismissed = true;
                        _finder?.Stop();
                        OpenAddDevice();
                    },
                    dismissed: () =>
                    {
                        // "Not now": leave it to the user (Windows Settings) for this session.
                        _finderDismissed = true;
                        _finder?.Stop();
                    });
            }
            catch
            {
            }
        }

        // The Windows "Add a device" dialog, which can show a pairing code if needed.
        private static void OpenAddDevice()
        {
            foreach (string uri in new[] { "ms-settings-connectabledevices:devicediscovery", "ms-settings:bluetooth" })
            {
                try
                {
                    Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
                    return;
                }
                catch
                {
                }
            }
        }

        // Developer switches to see the cards without a trackpad:
        //   --preview-connect-popup   the "connected" card
        //   --preview-found-popup     the "found" card; Pair succeeds after 2 s
        //   --scan-log                log the search for a new trackpad to %TEMP%\amtptp-scan.txt
        private void HandleDeveloperSwitches()
        {
            string[] args = Environment.GetCommandLineArgs();
            bool Has(string a) => args.Skip(1).Contains(a, StringComparer.OrdinalIgnoreCase);

            if (Has("--preview-connect-popup"))
                ShowConnectPopup(PreviewStatus());

            if (Has("--preview-found-popup"))
            {
                ShowFoundPopup("Magic Trackpad", async () =>
                {
                    await Task.Delay(2000);
                    // As if Windows then reports the trackpad as connected.
                    StartOnce(DispatcherQueue.CreateTimer(), TimeSpan.FromSeconds(2), () => ShowConnectPopup(PreviewStatus()));
                    return true;
                });
            }

            if (Has("--scan-log"))
            {
                string log = Path.Combine(Path.GetTempPath(), "amtptp-scan.txt");
                if (_finder != null)
                    _finder.LogPath = log;
                _diagLog = line =>
                {
                    try { File.AppendAllText(log, $"{DateTime.Now:HH:mm:ss.f} {line}{Environment.NewLine}"); }
                    catch { }
                };
                if (_link != null)
                    _link.Log = _diagLog;
            }
        }

        private static void StartOnce(DispatcherQueueTimer timer, TimeSpan delay, Action action)
        {
            timer.Interval = delay;
            timer.IsRepeating = false;
            timer.Tick += (s, e) => action();
            timer.Start();
        }

        private static TrackpadStatus PreviewStatus() => new TrackpadStatus
        {
            Connection = TrackpadConnection.Bluetooth,
            DriverActive = true,
            Battery = 78,
            BatterySource = "Bluetooth",
            Time = DateTime.Now,
        };

        // One warning per discharge: again only after the level went back up (charged).
        private void CheckLowBattery(TrackpadStatus status)
        {
            if (status.Connection == TrackpadConnection.Usb ||
                (status.Battery is uint charged && charged >= LowBatteryResetLevel))
            {
                _lowBatteryWarned = false;
                return;
            }

            if (_lowBatteryWarned || status.Connection != TrackpadConnection.Bluetooth || status.Battery is not uint level)
                return;

            if (level <= LowBatteryLevel)
            {
                _lowBatteryWarned = true;
                _tray?.ShowNotification(
                    T("Tray.LowBatteryTitle", "Magic Trackpad battery low"),
                    string.Format(T("Tray.LowBatteryText", "{0}% left. Charge it soon."), level));
            }
        }

        // ================================================================ language

        private void PopulateLanguageCombo()
        {
            _updatingLanguageCombo = true;

            LanguageComboBox.Items.Clear();
            foreach (string code in LocalizationManager.AvailableLanguages)
            {
                LanguageComboBox.Items.Add(new ComboBoxItem
                {
                    Content = code == "nl" ? "Nederlands" : "English",
                    Tag = code
                });
            }

            foreach (ComboBoxItem item in LanguageComboBox.Items)
            {
                if (string.Equals(item.Tag as string, LocalizationManager.CurrentLanguage, StringComparison.OrdinalIgnoreCase))
                {
                    LanguageComboBox.SelectedItem = item;
                    break;
                }
            }

            _updatingLanguageCombo = false;
        }

        private void LanguageComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_updatingLanguageCombo)
                return;

            if (LanguageComboBox.SelectedItem is ComboBoxItem item && item.Tag is string code)
            {
                LocalizationManager.SetLanguage(code);
                ApplyLocalization();
                if (_status != null)
                    UpdateStatusUi(_status);
            }
        }

        private static string T(string key, string fallback) =>
            LocalizationManager.GetString(key, fallback);

        private static void Card(SettingsCard card, string header, string description = "")
        {
            card.Header = header;
            card.Description = description;
        }

        private void ApplyLocalization()
        {
            _loadingUi = true;
            try
            {
                ApplyLocalizationCore();
            }
            finally
            {
                _loadingUi = false;
            }

            UpdateQuickTiles();
            UpdateTrayTexts();
            if (AdminInfoBar.IsOpen && _adminInfoText is (string key, string fallback))
                AdminInfoBar.Message = T(key, fallback);
            if (_loaded)
            {
                ShowGesture(PointPreview, PointCaption, PointPreview.Gesture);
                ShowGesture(ScrollPreview, ScrollCaption, ScrollPreview.Gesture);
                ShowGesture(GesturesPreview, GesturesCaption, GesturesPreview.Gesture);
            }
        }

        private void ApplyLocalizationCore()
        {
            Title = T("Main", "Magic Trackpad 2 Control Panel");
            TitleText.Text = Title;

            // Navigation and page titles
            NavOverview.Content = OverviewTitle.Text = T("Nav.Overview", "Overview");
            NavPoint.Content = PointTitle.Text = GoPointTitle.Text = T("Nav.Point", "Point & Click");
            NavScroll.Content = ScrollTitle.Text = GoScrollTitle.Text = T("Nav.Scroll", "Scroll & Zoom");
            NavGestures.Content = GesturesTitle.Text = GoGesturesTitle.Text = T("Nav.Gestures", "More Gestures");
            NavLive.Content = LiveViewTitle.Text = GoLiveTitle.Text = T("Section.LiveView", "Live view");
            NavGeneral.Content = GeneralTitle.Text = T("Nav.General", "General");

            // Overview
            RefreshButtonText.Text = T("Status.Refresh", "Refresh");
            QuickTitle.Text = T("Overview.Quick", "Quick settings");
            QuickTapText.Text = T("TapToClick", "Tap to click");
            QuickNaturalText.Text = T("NaturalScroll", "Natural scrolling");
            QuickZoomText.Text = T("Quick.Zoom", "Pinch to zoom");
            ShortcutsTitle.Text = T("Overview.Shortcuts", "Go to");
            GoPointDesc.Text = T("Overview.PointDesc", "Tracking speed, clicking, tapping and secondary click");
            GoScrollDesc.Text = T("Overview.ScrollDesc", "Natural scrolling and pinch to zoom");
            GoGesturesDesc.Text = T("Overview.GesturesDesc", "Swipe and tap with three or four fingers");
            GoLiveDesc.Text = T("Overview.LiveDesc", "See what the trackpad registers");

            // Point & Click
            PointingTitle.Text = T("Point.Pointing", "Pointing");
            Card(TrackingSpeedCard, T("TrackingSpeed", "Tracking speed"), T("TrackingSpeed.Desc", "How fast the pointer moves"));
            SlowLabel.Text = T("Slow", "Slow");
            FastLabel.Text = T("Fast", "Fast");
            ClickingTitle.Text = T("Nav.Clicking", "Clicking");
            Card(ClickModeCard, T("ClickMode", "Click behavior"), T("ClickMode.Desc", "How the Force Touch button responds"));
            ClickModeMacOS.Content = T("ClickMode.MacOS", "Like macOS");
            ClickModeMax.Content = T("ClickMode.Max", "Maximum (very clicky and loud)");
            ClickModeOff.Content = T("ClickMode.Off", "Off (button and haptics disabled)");
            Card(ClickStrengthCard, T("Section.ClickStrength", "Click strength"), T("ClickStrength.Desc", "Only with click behavior like macOS"));
            LightLabel.Text = T("ctlLightLabel", "Light");
            MediumLabel.Text = T("ctlMediumLabel", "Medium");
            FirmLabel.Text = T("ctlFirmLabel", "Firm");
            Card(SilentClickingCard, T("ctlSilentClicking", "Silent clicking"), T("Silent.Desc", "Click without the click sound"));
            Card(TapToClickCard, T("TapToClick", "Tap to click"), T("TapToClick.Desc", "Tap with one finger"));
            Card(SecondaryClickCard, T("SecondaryClick", "Secondary click"), T("SecondaryClick.Desc", "Right-click, for example for a shortcut menu"));
            SecondaryTwoFingers.Content = T("Secondary.TwoFingers", "Click or tap with two fingers");
            SecondaryCorner.Content = T("Secondary.Corner", "Click in bottom right corner");
            SecondaryBoth.Content = T("Secondary.Both", "Both");
            SecondaryOff.Content = T("Toggle.Off", "Off");
            Card(TapDragCard, T("TapDrag", "Tap twice to drag"), T("TapDrag.Desc", "Tap twice and drag to select or move"));
            PrecisionTitle.Text = T("Precision", "Precision");
            PrecisionNote.Text = T("Precision.Note", "Settings with a shield are stored in the trackpad driver. They take effect after you press Apply, which asks Windows for permission.");
            Card(StopModeCard, T("StopMode", "Stop the pointer"), T("StopMode.Desc", "Keeps the pointer from jumping as you lift your finger"));
            StopModeNothing.Content = T("ctlStopDoNothing", "Do nothing");
            StopModePressure.Content = T("StopMode.Pressure", "When the pressure is low");
            StopModeSize.Content = T("StopMode.Size", "When the touch area is small");
            ThresholdCard.Header = T("Threshold", "Threshold");
            UpdateStopModeDependents();
            Card(PalmRejectionCard, T("ctlPalmRejection", "Palm Rejection"), T("Palm.Desc", "Ignore touches from the palm of your hand"));
            Card(IgnoreNearFingersCard, T("NearFingers", "Ignore hovering fingers"), T("ctlIgnoreNearFingers", "Ignore input from fingers not touching the trackpad surface"));
            Card(IgnoreButtonFingerCard, T("ButtonFinger", "Ignore the clicking finger"), T("ButtonFinger.Desc", "Useful for dragging, if you click with your thumb and move the pointer with your index finger"));

            // Scroll & Zoom
            ScrollNote.Text = T("Scroll.Note", "These settings take effect right away and apply to all touchpads on this PC.");
            Card(NaturalScrollCard, T("NaturalScroll", "Natural scrolling"), T("NaturalScroll.Desc", "Content follows the movement of your fingers"));
            Card(PanCard, T("Pan", "Scroll with two fingers"), T("Pan.Desc", "Drag two fingers to scroll"));
            Card(ZoomCard, T("Zoom", "Zoom in or out"), T("Zoom.Desc", "Pinch or spread two fingers"));

            // More Gestures
            GesturesNote.Text = T("Gestures.Note", "These are the standard Windows gestures; they work with the Magic Trackpad too. You change them in Windows Settings.");
            Card(GestureTaskViewCard, T("Gesture.TaskView", "Task View"), T("Gesture.TaskView.Desc", "Like Mission Control: all open windows"));
            GestureTaskViewHow.Text = T("Gesture.TaskView.How", "Swipe up with three fingers");
            Card(GestureDesktopCard, T("Gesture.Desktop", "Show desktop"), T("Gesture.Desktop.Desc", "Moves all windows aside"));
            GestureDesktopHow.Text = T("Gesture.Desktop.How", "Swipe down with three fingers");
            Card(GestureSwitchAppsCard, T("Gesture.SwitchApps", "Switch between apps"), T("Gesture.SwitchApps.Desc", "Like Command-Tab on a Mac"));
            GestureSwitchAppsHow.Text = T("Gesture.SwitchApps.How", "Swipe left or right with three fingers");
            Card(GestureSearchCard, T("Gesture.Search", "Search"), T("Gesture.Search.Desc", "Like Spotlight"));
            GestureSearchHow.Text = T("Gesture.Search.How", "Tap with three fingers");
            Card(GestureDesktopsCard, T("Gesture.Desktops", "Switch desktops"), T("Gesture.Desktops.Desc", "Like swiping between Spaces on a Mac"));
            GestureDesktopsHow.Text = T("Gesture.Desktops.How", "Swipe left or right with four fingers");
            Card(GestureNotificationsCard, T("Gesture.Notifications", "Notification center"), T("Gesture.Notifications.Desc", "Like Notification Center on a Mac"));
            GestureNotificationsHow.Text = T("Gesture.Notifications.How", "Tap with four fingers");
            GesturesWindowsTitle.Text = T("Gestures.Windows", "Change gestures in Windows");
            GesturesWindowsDesc.Text = T("Gestures.Windows.Desc", "Three- and four-finger gestures are set in Windows Settings");

            // Live view
            Card(PadColorCard, T("LiveView.PadColor", "Trackpad color"), T("PadColor.Desc", "Also for the drawings in this app"));
            PadColorWhite.Content = T("LiveView.PadWhite", "White");
            PadColorBlack.Content = T("LiveView.PadBlack", "Black");
            Card(ShowHoverCard, T("LiveView.ShowHover", "Show fingers hovering over the surface"));
            Card(ShowDetailsCard, T("LiveView.ShowDetails", "Show touch details"));
            LiveViewStopWarning.Text = string.Format(
                T("LiveView.StopWarning", "Fingers may look stuck as they lift, because \"{0}\" is not set to \"{1}\"."),
                T("StopMode", "Stop the pointer"),
                T("ctlStopDoNothing", "Do nothing"));
            LiveView.ApplyLocalization();

            // General
            AppSectionTitle.Text = T("General.App", "App");
            Card(StartWithWindowsCard, T("StartWithWindows", "Start with Windows"), T("StartWithWindows.Desc", "Starts hidden in the notification area"));
            Card(LanguageCard, T("ctlLanguage", "UI language"));
            Card(ThemeCard, T("Theme", "App theme"), T("Theme.Desc", "Colors of this window"));
            ThemeSystem.Content = T("Theme.System", "Use system setting");
            ThemeLight.Content = T("Theme.Light", "Light");
            ThemeDark.Content = T("Theme.Dark", "Dark");
            TouchpadSectionTitle.Text = T("General.Touchpad", "Touchpad");
            Card(KeepActiveCard, T("KeepActive", "Use the touchpad when a mouse is connected"), T("KeepActive.Desc", "Applies to all touchpads on this PC"));
            Card(SensitivityCard, T("Sensitivity", "Sensitivity after typing"), T("Sensitivity.Desc", "Lower ignores touches longer after you type, against accidental clicks"));
            Sensitivity0.Content = T("Sensitivity.0", "Most sensitive");
            Sensitivity1.Content = T("Sensitivity.1", "High");
            Sensitivity2.Content = T("Sensitivity.2", "Medium");
            Sensitivity3.Content = T("Sensitivity.3", "Low");
            Sensitivity4.Content = T("Sensitivity.4", "Least sensitive");
            AdvancedSectionTitle.Text = T("General.Advanced", "Advanced");
            Card(InvertMovementCard, T("Invert", "Invert movement"), T("ctlInvertMovement", "Invert up/down and left/right (for upside-down use)"));
            Card(AllowNonAdminAccessCard, T("AllowNonAdmin", "Driver access without administrator rights"), T("AllowNonAdmin.Desc", "Lets apps without administrator rights communicate with the drivers"));
            WindowsSectionTitle.Text = "Windows";
            TouchpadSettingsTitle.Text = T("ctlTouchpadSettings", "Windows Touchpad Settings");
            TouchpadSettingsDesc.Text = T("Overview.WindowsDesc", "Gestures, scrolling and sensitivity");
            string version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "";
            AboutText.Text = $"{T("Main", "Magic Trackpad 2 Control Panel")} · {string.Format(T("About.Version", "Version {0}"), version)}";

            // When the instant settings are not available (before Windows 11 24H2), say why.
            if (_touchpad == null)
            {
                string unavailable = T("Unavailable", "Requires Windows 11 version 24H2 or later");
                foreach (SettingsCard card in new[] { TrackingSpeedCard, TapToClickCard, SecondaryClickCard, TapDragCard,
                             NaturalScrollCard, PanCard, ZoomCard, KeepActiveCard, SensitivityCard })
                {
                    card.Description = unavailable;
                }
            }

            // A combo box shows a copy of the selected item's text, so it keeps the old
            // language until the selection is set again.
            RefreshComboSelection(ClickModeCombo);
            RefreshComboSelection(StopModeCombo);
            RefreshComboSelection(SecondaryClickCombo);
            RefreshComboSelection(SensitivityCombo);
            _updatingLiveViewOptions = true;
            RefreshComboSelection(PadColorComboBox);
            _updatingLiveViewOptions = false;
            _updatingThemeCombo = true;
            RefreshComboSelection(ThemeCombo);
            _updatingThemeCombo = false;

            // Toggle labels follow the app language, not the Windows language.
            string on = T("Toggle.On", "On");
            string off = T("Toggle.Off", "Off");
            foreach (ToggleSwitch toggle in new[] { SilentClicking, TapToClick, TapDrag, PalmRejection, IgnoreNearFingers,
                         IgnoreButtonFinger, NaturalScroll, PanToggle, ZoomToggle, InvertMovement, ShowHoverToggle,
                         ShowDetailsToggle, StartWithWindows, KeepActiveWithMouse, AllowNonAdminAccess })
            {
                toggle.OnContent = on;
                toggle.OffContent = off;
            }

            // Apply bar
            FooterHint.Text = T("Footer.Dirty", "You changed driver settings that are not applied yet.");
            RevertButton.Content = T("Footer.Revert", "Revert");
            ApplyButtonText.Text = T("ctlApply", "Apply");
            RestartElevatedButton.Content = T("Admin.Restart", "Restart as administrator");
        }

        private static void RefreshComboSelection(ComboBox combo)
        {
            int index = combo.SelectedIndex;
            if (index < 0)
                return;
            combo.SelectedIndex = -1;
            combo.SelectedIndex = index;
        }

        // ================================================================ driver settings

        private void LoadSettings()
        {
            TrackpadSettings s = SettingsService.Load();

            _loadingUi = true;
            try
            {
                if (s.ButtonDisabled != 0)
                {
                    ClickModeCombo.SelectedIndex = 2;
                }
                else if (s.FeedbackClick == 0xffffff && s.FeedbackRelease == 0xffffff)
                {
                    ClickModeCombo.SelectedIndex = 1;
                }
                else
                {
                    ClickModeCombo.SelectedIndex = 0;

                    SilentClicking.IsOn = (s.FeedbackClick & 0xffff00) == 0 && (s.FeedbackRelease & 0xffff00) == 0;

                    if ((s.FeedbackClick & 0x0000ff) == 0x15 && (s.FeedbackRelease & 0x0000ff) == 0x10)
                        FeedbackSlider.Value = 0;
                    else if ((s.FeedbackClick & 0x0000ff) == 0x1e && (s.FeedbackRelease & 0x0000ff) == 0x18)
                        FeedbackSlider.Value = 2;
                    else
                        FeedbackSlider.Value = 1;
                }
                UpdateClickModeDependents();

                if (s.StopPressure == -1 && s.StopSize == -1)
                {
                    StopModeCombo.SelectedIndex = 0;
                }
                else if (s.StopPressure != -1)
                {
                    StopModeCombo.SelectedIndex = 1;
                    StopPressureValue.Value = s.StopPressure;
                }
                else
                {
                    StopModeCombo.SelectedIndex = 2;
                    StopSizeValue.Value = s.StopSize;
                }
                UpdateStopModeDependents();

                IgnoreButtonFinger.IsOn = s.IgnoreButtonFinger != 0;
                IgnoreNearFingers.IsOn = s.IgnoreNearFingers != 0;
                PalmRejection.IsOn = s.PalmRejection != 0;
                InvertMovement.IsOn = s.InvertMovement != 0;
                AllowNonAdminAccess.IsOn = s.AllowNonAdminAccess != 0;
            }
            finally
            {
                _loadingUi = false;
            }

            // What the driver has now: the Apply bar shows when the UI differs from it.
            _appliedDriver = BuildDriverSettings();
            UpdateLiveViewStopWarning(s.StopPressure != -1 || s.StopSize != -1);
        }

        /// <summary>The driver settings as the UI shows them, or null if a number is invalid.</summary>
        private TrackpadSettings? BuildDriverSettings()
        {
            TrackpadSettings s = new TrackpadSettings();

            switch (ClickModeCombo.SelectedIndex)
            {
                case 2:
                    s.ButtonDisabled = 1;
                    s.FeedbackClick = 0;
                    s.FeedbackRelease = 0;
                    break;

                case 1:
                    s.ButtonDisabled = 0;
                    s.FeedbackClick = 0xffffff;
                    s.FeedbackRelease = 0xffffff;
                    break;

                default:
                    s.ButtonDisabled = 0;

                    int strength = (int)Math.Round(FeedbackSlider.Value);
                    s.FeedbackClick = strength == 0 ? 0x040415 : strength == 1 ? 0x060617 : 0x08081e;
                    s.FeedbackRelease = strength == 0 ? 0x000010 : strength == 1 ? 0x000014 : 0x020218;

                    if (SilentClicking.IsOn)
                    {
                        s.FeedbackClick &= 0x0000ff;
                        s.FeedbackRelease &= 0x0000ff;
                    }
                    break;
            }

            switch (StopModeCombo.SelectedIndex)
            {
                case 1:
                    s.StopSize = -1;
                    if (!TryReadInt(StopPressureValue, out s.StopPressure) || s.StopPressure < 0)
                        return null;
                    break;

                case 2:
                    s.StopPressure = -1;
                    if (!TryReadInt(StopSizeValue, out s.StopSize) || s.StopSize < 0)
                        return null;
                    break;

                default:
                    s.StopPressure = -1;
                    s.StopSize = -1;
                    break;
            }

            s.IgnoreButtonFinger = IgnoreButtonFinger.IsOn ? 1 : 0;
            s.IgnoreNearFingers = IgnoreNearFingers.IsOn ? 1 : 0;
            s.PalmRejection = PalmRejection.IsOn ? 1 : 0;
            s.InvertMovement = InvertMovement.IsOn ? 1 : 0;
            s.AllowNonAdminAccess = AllowNonAdminAccess.IsOn ? 1 : 0;
            return s;
        }

        private static bool SameSettings(TrackpadSettings? a, TrackpadSettings? b) =>
            a != null && b != null && a.GetValues().SequenceEqual(b.GetValues());

        /// <summary>Shows the Apply bar while the driver settings in the UI differ from the driver's.</summary>
        private void UpdateDirty()
        {
            if (_loadingUi || !_loaded)
                return;

            bool dirty = _syncNeeded || !SameSettings(BuildDriverSettings(), _appliedDriver);
            FooterBar.Visibility = dirty ? Visibility.Visible : Visibility.Collapsed;
        }

        private void DriverSetting_Changed(object sender, RoutedEventArgs e) => UpdateDirty();

        private void NumberBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args) => UpdateDirty();

        private void ClickModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateClickModeDependents();
            UpdateDirty();
        }

        // Click strength and silent clicking only exist for the macOS click behavior.
        private void UpdateClickModeDependents()
        {
            bool macOS = ClickModeCombo.SelectedIndex == 0;
            ClickStrengthCard.IsEnabled = macOS;
            SilentClickingCard.IsEnabled = macOS;
        }

        private void StopModeCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdateStopModeDependents();
            UpdateDirty();
        }

        private void UpdateStopModeDependents()
        {
            int mode = StopModeCombo.SelectedIndex;
            ThresholdCard.Visibility = mode > 0 ? Visibility.Visible : Visibility.Collapsed;
            StopPressureValue.Visibility = mode == 1 ? Visibility.Visible : Visibility.Collapsed;
            StopSizeValue.Visibility = mode == 2 ? Visibility.Visible : Visibility.Collapsed;
            ThresholdCard.Description = mode == 1
                ? T("StopPressure.Desc", "0 means no pressure; 0 is a good value")
                : T("StopSize.Desc", "7 is a good value");
        }

        private void RevertButton_Click(object sender, RoutedEventArgs e)
        {
            LoadSettings();
            UpdateDirty();
        }

        private async void ApplyButton_Click(object sender, RoutedEventArgs e)
        {
            ApplyButton.IsEnabled = false;
            RevertButton.IsEnabled = false;
            try
            {
                if (await SaveSettingsAsync())
                {
                    // The elevated helper already asked both drivers to reload.
                    if (Elevation.IsElevated)
                    {
                        UsbDevice.ReloadSettings();
                        BtDevice.SendIoctl(BtDevice.IOCTL_RELOAD_SETTINGS);
                    }

                    _appliedDriver = BuildDriverSettings();
                    _syncNeeded = false;
                    UpdateLiveViewStopWarning(StopModeCombo.SelectedIndex != 0);

                    if (AdminInfoBar.IsOpen && AdminInfoBar.Tag as string == "sync")
                        AdminInfoBar.IsOpen = false;

                    UpdateDirty();
                }
            }
            finally
            {
                ApplyButton.IsEnabled = true;
                RevertButton.IsEnabled = true;
            }
        }

        private async Task<bool> SaveSettingsAsync()
        {
            TrackpadSettings? s = BuildDriverSettings();
            if (s == null)
            {
                await ShowErrorAsync(
                    T("Message.Error", "Error"),
                    StopModeCombo.SelectedIndex == 1
                        ? T("Message.PressureInvalid", "Pressure must be greater than or equal to 0.")
                        : T("Message.SizeInvalid", "Size must be greater than or equal to 0."));
                return false;
            }

            if (!Elevation.IsElevated)
            {
                switch (await Elevation.ApplySettingsElevatedAsync(s))
                {
                    case ElevatedApplyResult.Ok:
                        return true;
                    case ElevatedApplyResult.Cancelled:
                        // The user declined the UAC prompt: nothing was written, nothing to report.
                        return false;
                    default:
                        await ShowErrorAsync(
                            T("Message.Error", "Error"),
                            T("Message.ElevatedApplyFailed", "The settings could not be saved."));
                        return false;
                }
            }

            try
            {
                SettingsService.Save(s);
                return true;
            }
            catch (Exception ex)
            {
                await ShowErrorAsync(
                    T("Message.Error", "Error"),
                    string.Format(T("Message.RegistryWriteError", "Error writing to the registry: {0}"), ex.Message));
                return false;
            }
        }

        // ================================================================ live view and app options

        private void LoadLiveViewOptions()
        {
            _updatingLiveViewOptions = true;

            PadColorComboBox.SelectedItem = LiveViewSettings.DarkPad ? PadColorBlack : PadColorWhite;
            ShowHoverToggle.IsOn = LiveViewSettings.ShowHover;
            ShowDetailsToggle.IsOn = LiveViewSettings.ShowDetails;

            LiveView.DarkPad = LiveViewSettings.DarkPad;
            LiveView.ShowHover = LiveViewSettings.ShowHover;
            LiveView.ShowDetails = LiveViewSettings.ShowDetails;

            _updatingLiveViewOptions = false;
        }

        // With a pointer stop selected, the driver holds a finger's reported position
        // still while it lifts, so the live view shows it stuck in place for a moment.
        private void UpdateLiveViewStopWarning(bool pointerStopEnabled)
        {
            LiveViewStopWarning.Visibility = pointerStopEnabled ? Visibility.Visible : Visibility.Collapsed;
        }

        private void PadColorComboBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_updatingLiveViewOptions)
                return;

            bool dark = ReferenceEquals(PadColorComboBox.SelectedItem, PadColorBlack);
            LiveView.DarkPad = dark;
            LiveViewSettings.DarkPad = dark;
            UpdatePadColors();
        }

        private void LiveViewOption_Toggled(object sender, RoutedEventArgs e)
        {
            if (_updatingLiveViewOptions)
                return;

            LiveView.ShowHover = ShowHoverToggle.IsOn;
            LiveView.ShowDetails = ShowDetailsToggle.IsOn;
            LiveViewSettings.ShowHover = ShowHoverToggle.IsOn;
            LiveViewSettings.ShowDetails = ShowDetailsToggle.IsOn;
        }

        private void StartWithWindows_Toggled(object sender, RoutedEventArgs e)
        {
            bool enabled = StartWithWindows.IsOn;
            if (enabled == Autostart.IsEnabled)
                return;

            if (!Autostart.SetEnabled(enabled))
                StartWithWindows.IsOn = !enabled;
        }

        private void TouchpadSettingsButton_Click(object sender, RoutedEventArgs e)
        {
            try
            {
                Process.Start(new ProcessStartInfo("ms-settings:devices-touchpad")
                {
                    UseShellExecute = true
                });
            }
            catch
            {
                // Opening Windows Settings is best-effort only.
            }
        }

        // ================================================================ messages

        // Key and fallback of the message shown, so a language switch can translate it.
        private (string Key, string Fallback)? _adminInfoText;

        private void ShowAdminInfo(string key, string fallback, string tag = "sync")
        {
            // The sync message asks for an action, so a battery hint must not replace it.
            if (tag != "sync" && AdminInfoBar.IsOpen && AdminInfoBar.Tag as string == "sync")
                return;

            _adminInfoText = (key, fallback);
            AdminInfoBar.Message = T(key, fallback);
            AdminInfoBar.Tag = tag;
            // Restarting elevated only helps with things the helper cannot do (the battery).
            RestartElevatedButton.Visibility = tag == "battery" ? Visibility.Visible : Visibility.Collapsed;
            AdminInfoBar.IsOpen = true;
        }

        private void RestartElevatedButton_Click(object sender, RoutedEventArgs e)
        {
            // Hand the single instance over first, or the elevated process would only
            // ask this one to show its window and exit.
            SingleInstance.Release();
            if (Elevation.RestartElevated())
            {
                ExitApp();
            }
            else if (!SingleInstance.TryStart())
            {
                // Something else took the instance in the meantime; leave it to that one.
                ExitApp();
            }
        }

        private static bool TryReadInt(NumberBox box, out int value)
        {
            value = 0;

            double v = box.Value;
            if (double.IsNaN(v))
                return false;

            value = (int)Math.Round(v);
            return true;
        }

        private async Task ShowErrorAsync(string title, string message)
        {
            ContentDialog dialog = new ContentDialog
            {
                XamlRoot = RootGrid.XamlRoot,
                Title = title,
                Content = message,
                CloseButtonText = "OK",
                DefaultButton = ContentDialogButton.Close,
                // A dialog is a popup outside RootGrid; give it the app theme too.
                RequestedTheme = RootGrid.ActualTheme,
            };

            await dialog.ShowAsync();
        }
    }
}
