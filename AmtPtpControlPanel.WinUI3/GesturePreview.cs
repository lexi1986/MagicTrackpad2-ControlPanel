using Microsoft.UI;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Markup;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Shapes;
using Windows.UI;

namespace AmtPtpControlPanel.WinUI3
{
    public enum Gesture
    {
        Idle,
        Point,
        Click,
        Tap,
        TwoFingerTap,
        CornerClick,
        TapDrag,
        Scroll,
        Zoom,
        ThreeSwipeUp,
        ThreeSwipeDown,
        ThreeSwipeSide,
        ThreeTap,
        FourSwipeSide,
        FourTap,
    }

    /// <summary>
    /// An animated drawing of a trackpad with fingers performing a gesture, like the videos
    /// in the macOS trackpad settings. For scrolling and zooming a small screen next to the
    /// pad shows what the content does. Respects "Animation effects" in Windows: with
    /// animations off it shows a still frame.
    /// </summary>
    public sealed class GesturePreview : Grid
    {
        private const double FingerSize = 30;
        private const int MaxFingers = 4;

        private readonly Border _pad;
        private readonly Canvas _fingerLayer;
        private readonly Ellipse[] _fingers = new Ellipse[MaxFingers];
        private readonly CompositeTransform[] _fingerTransforms = new CompositeTransform[MaxFingers];
        private readonly Ellipse _ring;
        private readonly CompositeTransform _ringTransform = new CompositeTransform { CenterX = FingerSize / 2, CenterY = FingerSize / 2 };
        private readonly FrameworkElement _screen;
        private readonly CompositeTransform _contentTransform;
        private Storyboard? _storyboard;
        private Gesture _gesture = Gesture.Idle;
        private bool _naturalScroll = true;
        private bool _darkPad;
        private bool _active;

        public GesturePreview() : this(300) { }

        public GesturePreview(double padWidth)
        {
            PadWidth = padWidth;
            PadHeight = padWidth * 0.7;
            ColumnSpacing = 28;
            HorizontalAlignment = HorizontalAlignment.Center;
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

            _fingerLayer = new Canvas
            {
                Width = PadWidth,
                Height = PadHeight,
                Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, PadWidth, PadHeight) },
            };

            _ring = new Ellipse
            {
                Width = FingerSize,
                Height = FingerSize,
                StrokeThickness = 2,
                Opacity = 0,
                RenderTransform = _ringTransform,
            };
            _fingerLayer.Children.Add(_ring);

            for (int i = 0; i < MaxFingers; i++)
            {
                _fingerTransforms[i] = new CompositeTransform { CenterX = FingerSize / 2, CenterY = FingerSize / 2 };
                _fingers[i] = new Ellipse
                {
                    Width = FingerSize,
                    Height = FingerSize,
                    StrokeThickness = 1.5,
                    Opacity = 0,
                    RenderTransform = _fingerTransforms[i],
                };
                _fingerLayer.Children.Add(_fingers[i]);
            }

            _pad = new Border
            {
                Width = PadWidth,
                Height = PadHeight,
                CornerRadius = new CornerRadius(PadWidth * 0.075),
                BorderThickness = new Thickness(1),
                Child = _fingerLayer,
                Translation = new System.Numerics.Vector3(0, 0, 20),
                Shadow = new ThemeShadow(),
            };
            Children.Add(_pad);

            // The screen is built from XAML so its colors follow the app theme.
            _screen = (FrameworkElement)XamlReader.Load(ScreenXaml);
            _screen.Visibility = Visibility.Collapsed;
            Grid.SetColumn(_screen, 1);
            Children.Add(_screen);
            _contentTransform = (CompositeTransform)((FrameworkElement)_screen.FindName("Content")).RenderTransform;

            ApplyColors();
            Unloaded += (s, e) => _storyboard?.Stop();
        }

        public double PadWidth { get; }
        public double PadHeight { get; }

        public Gesture Gesture
        {
            get => _gesture;
            set
            {
                if (_gesture == value)
                    return;
                _gesture = value;
                Rebuild();
            }
        }

        /// <summary>For <see cref="Gesture.Scroll"/>: true if the content follows the fingers (macOS natural scrolling).</summary>
        public bool NaturalScroll
        {
            get => _naturalScroll;
            set
            {
                if (_naturalScroll == value)
                    return;
                _naturalScroll = value;
                if (_gesture == Gesture.Scroll)
                    Rebuild();
            }
        }

        public bool DarkPad
        {
            get => _darkPad;
            set
            {
                _darkPad = value;
                ApplyColors();
            }
        }

        /// <summary>Starts the animation (call when the preview becomes visible).</summary>
        public void Start()
        {
            _active = true;
            Rebuild();
        }

        /// <summary>Stops the animation (call when the preview is hidden), so it costs nothing.</summary>
        public void Stop()
        {
            _active = false;
            _storyboard?.Stop();
        }

        private void ApplyColors()
        {
            Color top = _darkPad ? Color.FromArgb(255, 0x4A, 0x4A, 0x4D) : Color.FromArgb(255, 0xF8, 0xF8, 0xF9);
            Color bottom = _darkPad ? Color.FromArgb(255, 0x1F, 0x1F, 0x21) : Color.FromArgb(255, 0xD9, 0xDA, 0xDD);
            LinearGradientBrush brush = new LinearGradientBrush
            {
                StartPoint = new Windows.Foundation.Point(0, 0),
                EndPoint = new Windows.Foundation.Point(1, 1),
            };
            brush.GradientStops.Add(new GradientStop { Color = top, Offset = 0 });
            brush.GradientStops.Add(new GradientStop { Color = bottom, Offset = 1 });
            _pad.Background = brush;
            _pad.BorderBrush = new SolidColorBrush(_darkPad ? Color.FromArgb(255, 0x5A, 0x5A, 0x5E) : Color.FromArgb(255, 0xC4, 0xC5, 0xC9));

            // Fingertips: a soft grey dot with a light rim, like the macOS illustrations.
            SolidColorBrush fill = new SolidColorBrush(_darkPad ? Color.FromArgb(0x99, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x5C, 0x20, 0x20, 0x24));
            SolidColorBrush rim = new SolidColorBrush(_darkPad ? Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0xB0, 0xFF, 0xFF, 0xFF));
            foreach (Ellipse finger in _fingers)
            {
                finger.Fill = fill;
                finger.Stroke = rim;
            }
            _ring.Stroke = new SolidColorBrush(_darkPad ? Color.FromArgb(0xCC, 0xFF, 0xFF, 0xFF) : Color.FromArgb(0x80, 0x20, 0x20, 0x24));
        }

        // ------------------------------------------------------------------ animation

        private readonly record struct Key(double T, double X, double Y, double Opacity, double Scale = 1);

        private void Rebuild()
        {
            _storyboard?.Stop();
            _storyboard = null;

            foreach (Ellipse finger in _fingers)
                finger.Opacity = 0;
            _ring.Opacity = 0;
            _contentTransform.TranslateY = 0;
            _contentTransform.ScaleX = _contentTransform.ScaleY = 1;
            _screen.Visibility = _gesture is Gesture.Scroll or Gesture.Zoom ? Visibility.Visible : Visibility.Collapsed;

            if (!_active)
                return;

            Storyboard sb = new Storyboard { RepeatBehavior = RepeatBehavior.Forever };
            double d = Describe(sb);
            sb.Duration = new Duration(TimeSpan.FromSeconds(d));
            _storyboard = sb;
            sb.Begin();

            // "Animation effects" off in Windows: show one representative still frame.
            if (!new Windows.UI.ViewManagement.UISettings().AnimationsEnabled)
            {
                sb.Seek(TimeSpan.FromSeconds(d * 0.4));
                sb.Pause();
            }
        }

        /// <summary>Adds the tracks for the current gesture to the storyboard; returns its length in seconds.</summary>
        private double Describe(Storyboard sb)
        {
            switch (_gesture)
            {
                case Gesture.Point:
                    Finger(sb, 0, 2.4, new Key(0, .28, .66, 0), new Key(.3, .28, .66, 1), new Key(1.7, .68, .36, 1), new Key(2.0, .68, .36, 0));
                    return 2.4;

                case Gesture.Click:
                    return Press(sb, new[] { (.5, .56) }, ring: true);

                case Gesture.CornerClick:
                    return Press(sb, new[] { (.84, .82) }, ring: true);

                case Gesture.Tap:
                    return TapAt(sb, new[] { (.5, .55) });

                case Gesture.TwoFingerTap:
                    return TapAt(sb, new[] { (.43, .55), (.57, .55) });

                case Gesture.ThreeTap:
                    return TapAt(sb, new[] { (.37, .56), (.5, .52), (.63, .56) });

                case Gesture.FourTap:
                    return TapAt(sb, new[] { (.32, .58), (.44, .53), (.56, .52), (.68, .56) });

                case Gesture.TapDrag:
                    Finger(sb, 0, 2.8,
                        new Key(0, .3, .64, 0, 1.25), new Key(.15, .3, .64, .95),
                        new Key(.3, .3, .64, .15, 1.15), new Key(.45, .3, .64, .95, .88),
                        new Key(.7, .3, .64, .95, .88), new Key(1.9, .7, .36, .95, .88),
                        new Key(2.1, .7, .36, .95, 1), new Key(2.4, .7, .36, 0));
                    Ring(sb, 2.8, .3, .64, .45);
                    return 2.8;

                case Gesture.Scroll:
                {
                    Swipe(sb, new[] { (.44, .72), (.58, .72) }, 0, -.42, 2.6);
                    double distance = _naturalScroll ? -48 : 48;
                    Track(sb, _contentTransform, "TranslateY", 2.6, (0, 0), (.3, 0), (1.5, distance), (2.0, distance), (2.4, 0));
                    return 2.6;
                }

                case Gesture.Zoom:
                    Finger(sb, 0, 2.8, new Key(0, .45, .54, 0), new Key(.3, .45, .54, 1), new Key(1.5, .25, .36, 1), new Key(1.8, .25, .36, 0));
                    Finger(sb, 1, 2.8, new Key(0, .56, .5, 0), new Key(.3, .56, .5, 1), new Key(1.5, .76, .68, 1), new Key(1.8, .76, .68, 0));
                    Track(sb, _contentTransform, "ScaleX", 2.8, (0, 1), (.3, 1), (1.5, 1.45), (2.1, 1.45), (2.5, 1));
                    Track(sb, _contentTransform, "ScaleY", 2.8, (0, 1), (.3, 1), (1.5, 1.45), (2.1, 1.45), (2.5, 1));
                    return 2.8;

                case Gesture.ThreeSwipeUp:
                    return Swipe(sb, new[] { (.37, .76), (.5, .72), (.63, .76) }, 0, -.44, 2.4);

                case Gesture.ThreeSwipeDown:
                    return Swipe(sb, new[] { (.37, .3), (.5, .26), (.63, .3) }, 0, .44, 2.4);

                case Gesture.ThreeSwipeSide:
                    return Swipe(sb, new[] { (.56, .56), (.68, .52), (.8, .56) }, -.4, 0, 2.4);

                case Gesture.FourSwipeSide:
                    return Swipe(sb, new[] { (.5, .6), (.6, .54), (.7, .53), (.8, .57) }, -.36, 0, 2.4);

                default: // Idle: a calm, slow pointer movement for the overview.
                    Finger(sb, 0, 5.0,
                        new Key(0, .3, .62, 0), new Key(.6, .3, .62, .9), new Key(2.0, .62, .38, .9),
                        new Key(3.4, .5, .68, .9), new Key(4.0, .5, .68, 0));
                    return 5.0;
            }
        }

        private double Press(Storyboard sb, (double X, double Y)[] at, bool ring)
        {
            const double d = 2.0;
            for (int i = 0; i < at.Length; i++)
            {
                (double x, double y) = at[i];
                Finger(sb, i, d, new Key(0, x, y, 0), new Key(.3, x, y, 1), new Key(.75, x, y, 1),
                    new Key(.88, x, y, 1, .8), new Key(1.1, x, y, 1), new Key(1.5, x, y, 0));
            }
            if (ring)
                Ring(sb, d, at[0].X, at[0].Y, .85);
            return d;
        }

        private double TapAt(Storyboard sb, (double X, double Y)[] at)
        {
            const double d = 1.9;
            for (int i = 0; i < at.Length; i++)
            {
                (double x, double y) = at[i];
                Finger(sb, i, d, new Key(0, x, y, 0, 1.3), new Key(.22, x, y, .95, .95), new Key(.4, x, y, .95, .9), new Key(.62, x, y, 0, 1.2));
            }
            double cx = at.Average(p => p.X), cy = at.Average(p => p.Y);
            Ring(sb, d, cx, cy, .32);
            return d;
        }

        private double Swipe(Storyboard sb, (double X, double Y)[] from, double dx, double dy, double d)
        {
            for (int i = 0; i < from.Length; i++)
            {
                (double x, double y) = from[i];
                Finger(sb, i, d, new Key(0, x, y, 0), new Key(.3, x, y, 1), new Key(1.5, x + dx, y + dy, 1), new Key(1.8, x + dx, y + dy, 0));
            }
            return d;
        }

        private void Finger(Storyboard sb, int index, double d, params Key[] keys)
        {
            Ellipse finger = _fingers[index];
            CompositeTransform t = _fingerTransforms[index];
            Track(sb, t, "TranslateX", d, keys.Select(k => (k.T, k.X * PadWidth - FingerSize / 2)).ToArray());
            Track(sb, t, "TranslateY", d, keys.Select(k => (k.T, k.Y * PadHeight - FingerSize / 2)).ToArray());
            Track(sb, t, "ScaleX", d, keys.Select(k => (k.T, k.Scale)).ToArray());
            Track(sb, t, "ScaleY", d, keys.Select(k => (k.T, k.Scale)).ToArray());
            Track(sb, finger, "Opacity", d, keys.Select(k => (k.T, k.Opacity)).ToArray());
        }

        // A ripple that grows and fades where a click or tap lands.
        private void Ring(Storyboard sb, double d, double x, double y, double at)
        {
            _ringTransform.TranslateX = x * PadWidth - FingerSize / 2;
            _ringTransform.TranslateY = y * PadHeight - FingerSize / 2;
            Track(sb, _ring, "Opacity", d, (0, 0), (at, 0), (at + .05, .8), (at + .6, 0));
            Track(sb, _ringTransform, "ScaleX", d, (0, .7), (at, .7), (at + .6, 2.2));
            Track(sb, _ringTransform, "ScaleY", d, (0, .7), (at, .7), (at + .6, 2.2));
        }

        private static void Track(Storyboard sb, DependencyObject target, string property, double d, params (double T, double V)[] keys)
        {
            DoubleAnimationUsingKeyFrames anim = new DoubleAnimationUsingKeyFrames();
            foreach ((double t, double v) in keys)
            {
                anim.KeyFrames.Add(new EasingDoubleKeyFrame
                {
                    KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromSeconds(t)),
                    Value = v,
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut },
                });
            }
            // Hold the last value until the loop ends, so every track has the same length.
            anim.KeyFrames.Add(new DiscreteDoubleKeyFrame
            {
                KeyTime = KeyTime.FromTimeSpan(TimeSpan.FromSeconds(d)),
                Value = keys[^1].V,
            });
            Storyboard.SetTarget(anim, target);
            Storyboard.SetTargetProperty(anim, property);
            sb.Children.Add(anim);
        }

        private const string ScreenXaml = @"
<Border xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation' xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'
        Width='190' Height='136' VerticalAlignment='Center'
        Background='{ThemeResource SolidBackgroundFillColorBaseBrush}'
        BorderBrush='{ThemeResource CardStrokeColorDefaultBrush}' BorderThickness='1' CornerRadius='8'>
  <Grid>
    <Grid.RowDefinitions><RowDefinition Height='18' /><RowDefinition Height='*' /></Grid.RowDefinitions>
    <Border Background='{ThemeResource SubtleFillColorSecondaryBrush}' CornerRadius='8,8,0,0'>
      <StackPanel Orientation='Horizontal' Spacing='4' Margin='8,0,0,0' VerticalAlignment='Center'>
        <Ellipse Width='6' Height='6' Fill='#FF5F57' /><Ellipse Width='6' Height='6' Fill='#FEBC2E' /><Ellipse Width='6' Height='6' Fill='#28C840' />
      </StackPanel>
    </Border>
    <Grid Grid.Row='1'>
      <Grid.Clip><RectangleGeometry Rect='0,0,188,116' /></Grid.Clip>
      <StackPanel x:Name='Content' Margin='12,10,12,0' Spacing='6' RenderTransformOrigin='0.5,0.3'>
        <StackPanel.RenderTransform><CompositeTransform /></StackPanel.RenderTransform>
        <Border Height='30' CornerRadius='3' Background='{ThemeResource AccentFillColorDefaultBrush}' Opacity='0.75' />
        <Border Height='5' Width='150' HorizontalAlignment='Left' CornerRadius='2' Background='{ThemeResource TextFillColorTertiaryBrush}' />
        <Border Height='5' Width='130' HorizontalAlignment='Left' CornerRadius='2' Background='{ThemeResource TextFillColorTertiaryBrush}' />
        <Border Height='5' Width='145' HorizontalAlignment='Left' CornerRadius='2' Background='{ThemeResource TextFillColorTertiaryBrush}' />
        <Border Height='5' Width='90' HorizontalAlignment='Left' CornerRadius='2' Background='{ThemeResource TextFillColorTertiaryBrush}' />
        <Border Height='22' CornerRadius='3' Background='{ThemeResource SystemFillColorSuccessBrush}' Opacity='0.55' />
        <Border Height='5' Width='150' HorizontalAlignment='Left' CornerRadius='2' Background='{ThemeResource TextFillColorTertiaryBrush}' />
        <Border Height='5' Width='120' HorizontalAlignment='Left' CornerRadius='2' Background='{ThemeResource TextFillColorTertiaryBrush}' />
        <Border Height='5' Width='140' HorizontalAlignment='Left' CornerRadius='2' Background='{ThemeResource TextFillColorTertiaryBrush}' />
        <Border Height='5' Width='100' HorizontalAlignment='Left' CornerRadius='2' Background='{ThemeResource TextFillColorTertiaryBrush}' />
        <Border Height='5' Width='150' HorizontalAlignment='Left' CornerRadius='2' Background='{ThemeResource TextFillColorTertiaryBrush}' />
      </StackPanel>
    </Grid>
  </Grid>
</Border>";
    }
}
