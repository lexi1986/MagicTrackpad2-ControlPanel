using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace AmtPtpControlPanel.WinUI3
{
    /// <summary>
    /// One row in the style of the Windows 11 Settings app: an icon, a header with an
    /// optional description, and the control (toggle, combo box, ...) on the right.
    /// Its template is the implicit style in App.xaml.
    /// </summary>
    public sealed class SettingsCard : ContentControl
    {
        public static readonly DependencyProperty HeaderProperty = DependencyProperty.Register(
            nameof(Header), typeof(string), typeof(SettingsCard),
            new PropertyMetadata(string.Empty, (d, e) => ((SettingsCard)d).UpdateAutomation()));

        public static readonly DependencyProperty DescriptionProperty = DependencyProperty.Register(
            nameof(Description), typeof(string), typeof(SettingsCard),
            new PropertyMetadata(string.Empty, (d, e) =>
            {
                ((SettingsCard)d).UpdateDescription();
                ((SettingsCard)d).UpdateAutomation();
            }));

        public static readonly DependencyProperty GlyphProperty = DependencyProperty.Register(
            nameof(Glyph), typeof(string), typeof(SettingsCard), new PropertyMetadata(string.Empty));

        public static readonly DependencyProperty RequiresApplyProperty = DependencyProperty.Register(
            nameof(RequiresApply), typeof(bool), typeof(SettingsCard),
            new PropertyMetadata(false, (d, e) => ((SettingsCard)d).UpdateShield()));

        /// <summary>
        /// The setting is stored in the trackpad driver: it takes effect after Apply, which
        /// asks Windows for permission. Shows a small shield next to the header.
        /// </summary>
        public bool RequiresApply
        {
            get => (bool)GetValue(RequiresApplyProperty);
            set => SetValue(RequiresApplyProperty, value);
        }

        /// <summary>The gesture the preview at the top of the page shows for this row, if any.</summary>
        public Gesture? Gesture { get; set; }

        private FrameworkElement? _shield;
        private TextBlock? _description;
        private FrameworkElement? _textPanel;
        private FrameworkElement? _icon;

        public SettingsCard()
        {
            IsEnabledChanged += (s, e) => UpdateEnabled();
        }

        public string Header
        {
            get => (string)GetValue(HeaderProperty);
            set => SetValue(HeaderProperty, value);
        }

        public string Description
        {
            get => (string)GetValue(DescriptionProperty);
            set => SetValue(DescriptionProperty, value);
        }

        /// <summary>A Segoe Fluent Icons glyph, for example "".</summary>
        public string Glyph
        {
            get => (string)GetValue(GlyphProperty);
            set => SetValue(GlyphProperty, value);
        }

        protected override void OnApplyTemplate()
        {
            base.OnApplyTemplate();
            _description = GetTemplateChild("DescriptionText") as TextBlock;
            _textPanel = GetTemplateChild("TextPanel") as FrameworkElement;
            _icon = GetTemplateChild("IconHost") as FrameworkElement;
            _shield = GetTemplateChild("ApplyShield") as FrameworkElement;
            UpdateShield();
            UpdateDescription();
            UpdateEnabled();
            UpdateAutomation();
        }

        protected override void OnContentChanged(object oldContent, object newContent)
        {
            base.OnContentChanged(oldContent, newContent);
            UpdateAutomation();
        }

        // The header is text in the template, not a label of the toggle or combo box, so
        // a screen reader would only say "On". Name the control after the row instead.
        private void UpdateAutomation()
        {
            if (Content is DependencyObject control)
            {
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(control, Header ?? string.Empty);
                Microsoft.UI.Xaml.Automation.AutomationProperties.SetHelpText(control, Description ?? string.Empty);
            }
        }

        private void UpdateShield()
        {
            if (_shield != null)
                _shield.Visibility = RequiresApply ? Visibility.Visible : Visibility.Collapsed;
        }

        private void UpdateDescription()
        {
            if (_description != null)
                _description.Visibility = string.IsNullOrEmpty(Description) ? Visibility.Collapsed : Visibility.Visible;
        }

        // Text is not a Control, so it does not grey out by itself like the toggle does.
        private void UpdateEnabled()
        {
            double opacity = IsEnabled ? 1.0 : 0.45;
            if (_textPanel != null)
                _textPanel.Opacity = opacity;
            if (_icon != null)
                _icon.Opacity = opacity;
        }
    }
}
