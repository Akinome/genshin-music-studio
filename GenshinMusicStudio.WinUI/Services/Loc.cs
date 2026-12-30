using GenshinMusicStudio.Core.Localization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace GenshinMusicStudio_WinUI.Services;

/// <summary>
/// Attached localization properties for XAML. Each property gets its own registration
/// so a control can combine Text + ToolTip + Placeholder. Subscriptions are removed on
/// Unloaded and re-attached on Loaded, which also covers NavigationCacheMode pages.
/// </summary>
public sealed class Loc : DependencyObject
{
    private Loc() { }

    public static readonly DependencyProperty TextProperty =
        DependencyProperty.RegisterAttached("Text", typeof(string), typeof(Loc), new PropertyMetadata(null, OnAnyChanged));
    public static readonly DependencyProperty ContentProperty =
        DependencyProperty.RegisterAttached("Content", typeof(string), typeof(Loc), new PropertyMetadata(null, OnAnyChanged));
    public static readonly DependencyProperty PlaceholderProperty =
        DependencyProperty.RegisterAttached("Placeholder", typeof(string), typeof(Loc), new PropertyMetadata(null, OnAnyChanged));
    public static readonly DependencyProperty ToolTipProperty =
        DependencyProperty.RegisterAttached("ToolTip", typeof(string), typeof(Loc), new PropertyMetadata(null, OnAnyChanged));
    public static readonly DependencyProperty TitleProperty =
        DependencyProperty.RegisterAttached("Title", typeof(string), typeof(Loc), new PropertyMetadata(null, OnAnyChanged));
    public static readonly DependencyProperty MessageProperty =
        DependencyProperty.RegisterAttached("Message", typeof(string), typeof(Loc), new PropertyMetadata(null, OnAnyChanged));
    public static readonly DependencyProperty AutoNameProperty =
        DependencyProperty.RegisterAttached("AutoName", typeof(string), typeof(Loc), new PropertyMetadata(null, OnAnyChanged));
    public static readonly DependencyProperty AutoHelpProperty =
        DependencyProperty.RegisterAttached("AutoHelp", typeof(string), typeof(Loc), new PropertyMetadata(null, OnAnyChanged));

    private static readonly DependencyProperty BagProperty =
        DependencyProperty.RegisterAttached("Bag", typeof(Dictionary<DependencyProperty, Registration>), typeof(Loc), new PropertyMetadata(null));

    public static string? GetText(DependencyObject d) => (string?)d.GetValue(TextProperty);
    public static void SetText(DependencyObject d, string? value) => d.SetValue(TextProperty, value);

    public static string? GetContent(DependencyObject d) => (string?)d.GetValue(ContentProperty);
    public static void SetContent(DependencyObject d, string? value) => d.SetValue(ContentProperty, value);

    public static string? GetPlaceholder(DependencyObject d) => (string?)d.GetValue(PlaceholderProperty);
    public static void SetPlaceholder(DependencyObject d, string? value) => d.SetValue(PlaceholderProperty, value);

    public static string? GetToolTip(DependencyObject d) => (string?)d.GetValue(ToolTipProperty);
    public static void SetToolTip(DependencyObject d, string? value) => d.SetValue(ToolTipProperty, value);

    public static string? GetTitle(DependencyObject d) => (string?)d.GetValue(TitleProperty);
    public static void SetTitle(DependencyObject d, string? value) => d.SetValue(TitleProperty, value);

    public static string? GetMessage(DependencyObject d) => (string?)d.GetValue(MessageProperty);
    public static void SetMessage(DependencyObject d, string? value) => d.SetValue(MessageProperty, value);

    public static string? GetAutoName(DependencyObject d) => (string?)d.GetValue(AutoNameProperty);
    public static void SetAutoName(DependencyObject d, string? value) => d.SetValue(AutoNameProperty, value);

    public static string? GetAutoHelp(DependencyObject d) => (string?)d.GetValue(AutoHelpProperty);
    public static void SetAutoHelp(DependencyObject d, string? value) => d.SetValue(AutoHelpProperty, value);

    private sealed class Registration
    {
        public DependencyObject Target = null!;
        public DependencyProperty Property = null!;
        public bool Attached;

        public string? RawKey => Property switch
        {
            _ when Property == TextProperty => GetText(Target),
            _ when Property == ContentProperty => GetContent(Target),
            _ when Property == PlaceholderProperty => GetPlaceholder(Target),
            _ when Property == ToolTipProperty => GetToolTip(Target),
            _ when Property == TitleProperty => GetTitle(Target),
            _ when Property == MessageProperty => GetMessage(Target),
            _ when Property == AutoNameProperty => GetAutoName(Target),
            _ when Property == AutoHelpProperty => GetAutoHelp(Target),
            _ => null,
        };

        public void Apply()
        {
            var raw = RawKey;
            if (string.IsNullOrEmpty(raw)) return;
            var value = LocalizationService.T(raw);
            var target = Target;

            if (Property == TextProperty)
            {
                if (target is TextBlock tb) tb.Text = value;
                else if (target is TextBox txt) txt.Text = value;
            }
            else if (Property == ContentProperty && target is ContentControl cc)
            {
                cc.Content = value;
            }
            else if (Property == PlaceholderProperty && target is TextBox box)
            {
                box.PlaceholderText = value;
            }
            else if (Property == ToolTipProperty)
            {
                ToolTipService.SetToolTip(target, value);
            }
            else if (Property == TitleProperty && target is InfoBar bar)
            {
                bar.Title = value;
            }
            else if (Property == MessageProperty && target is InfoBar msgBar)
            {
                msgBar.Message = value;
            }
            else if (Property == AutoNameProperty)
            {
                AutomationProperties.SetName(target, value);
            }
            else if (Property == AutoHelpProperty)
            {
                AutomationProperties.SetHelpText(target, value);
            }
        }

        public void Attach()
        {
            if (Attached) return;
            Attached = true;
            LocalizationService.LanguageChanged += OnLanguageChanged;
        }

        public void Detach()
        {
            if (!Attached) return;
            Attached = false;
            LocalizationService.LanguageChanged -= OnLanguageChanged;
        }

        private void OnLanguageChanged(string language) => Apply();
    }

    private static void OnAnyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var prop = e.Property;
        if (prop is null) return;
        var bag = (Dictionary<DependencyProperty, Registration>?)d.GetValue(BagProperty);
        if (bag is null)
        {
            bag = new Dictionary<DependencyProperty, Registration>();
            d.SetValue(BagProperty, bag);
            if (d is FrameworkElement fe)
            {
                fe.Loaded += OnLoaded;
                fe.Unloaded += OnUnloaded;
            }
        }

        if (!bag.TryGetValue(prop, out var reg))
        {
            reg = new Registration { Target = d, Property = prop };
            bag[prop] = reg;
        }
        reg.Apply();
        reg.Attach();
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is not DependencyObject d || d.GetValue(BagProperty) is not Dictionary<DependencyProperty, Registration> bag) return;
        foreach (var reg in bag.Values)
        {
            reg.Apply();
            reg.Attach();
        }
    }

    private static void OnUnloaded(object sender, RoutedEventArgs e)
    {
        if (sender is not DependencyObject d || d.GetValue(BagProperty) is not Dictionary<DependencyProperty, Registration> bag) return;
        foreach (var reg in bag.Values)
        {
            reg.Detach();
        }
    }
}