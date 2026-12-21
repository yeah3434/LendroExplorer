using System.ComponentModel;
using System.Globalization;
using System.Windows;
using System.Windows.Media;
using LendroExplorer.Core.Settings;
using LendroExplorer.Shell;

namespace LendroExplorer.Themes;

public sealed class ThemeService
{
    private ResourceDictionary? _themeDictionary;
    private ResourceDictionary? _overrideDictionary;
    private AppearanceSettings _current = new();

    public ThemeService()
    {
        SystemParameters.StaticPropertyChanged += OnSystemParameterChanged;
    }

    public event EventHandler? ThemeChanged;

    public static bool AnimationsEnabled { get; private set; } = true;

    public bool IsDark { get; private set; } = true;

    public BackdropKind EffectiveBackdrop { get; private set; } = BackdropKind.Mica;

    public static Uri GetThemeUri(ThemeId theme)
    {
        var name = theme switch
        {
            ThemeId.AmethystLight => "AmethystLight",
            ThemeId.Midnight => "Midnight",
            ThemeId.Mono => "Mono",
            _ => "Nebula"
        };
        return new Uri($"pack://application:,,,/LendroExplorer;component/Themes/{name}.xaml", UriKind.Absolute);
    }

    public static ResourceDictionary LoadTheme(ThemeId theme)
    {
        return new ResourceDictionary { Source = GetThemeUri(theme) };
    }

    public void Apply(AppearanceSettings settings)
    {
        var application = Application.Current;
        if (application is null)
        {
            return;
        }

        var themeChanged = _themeDictionary is null || settings.Theme != _current.Theme;
        _current = Clone(settings);

        var merged = application.Resources.MergedDictionaries;
        if (themeChanged)
        {
            var next = LoadTheme(settings.Theme);
            if (_themeDictionary is not null)
            {
                var index = merged.IndexOf(_themeDictionary);
                if (index >= 0)
                {
                    merged[index] = next;
                }
                else
                {
                    merged.Add(next);
                }
            }
            else
            {
                merged.Add(next);
            }

            _themeDictionary = next;
        }

        IsDark = _themeDictionary!["IsDarkTheme"] is true;
        EffectiveBackdrop = DwmHelper.SupportsBackdrop ? settings.Backdrop : BackdropKind.Solid;

        var overrides = BuildOverrides(settings, _themeDictionary, IsDark, EffectiveBackdrop);
        if (_overrideDictionary is not null)
        {
            merged.Remove(_overrideDictionary);
        }

        merged.Add(overrides);
        _overrideDictionary = overrides;

        AnimationsEnabled = settings.Animations && SystemParameters.ClientAreaAnimation;
        DwmHelper.ApplyMenuTheme(IsDark);

        foreach (Window window in application.Windows)
        {
            ApplyToWindow(window);
        }

        ThemeChanged?.Invoke(this, EventArgs.Empty);
    }

    public void Attach(Window window)
    {
        if (window.IsInitialized && new System.Windows.Interop.WindowInteropHelper(window).Handle != 0)
        {
            ApplyToWindow(window);
            return;
        }

        window.SourceInitialized += (_, _) => ApplyToWindow(window);
    }

    public void ApplyToWindow(Window window)
    {
        DwmHelper.Apply(window, EffectiveBackdrop, IsDark);
    }

    public static ResourceDictionary BuildOverrides(AppearanceSettings settings, ResourceDictionary theme, bool isDark, BackdropKind backdrop)
    {
        var overrides = new ResourceDictionary();

        var radius = Math.Clamp(settings.CornerRadius, 0, 20);
        overrides["RadiusControl"] = new CornerRadius(radius);
        overrides["RadiusPanel"] = new CornerRadius(Math.Round(radius * 1.5));
        overrides["RadiusSmall"] = new CornerRadius(Math.Round(radius / 2d));
        overrides["RadiusTabTop"] = new CornerRadius(radius, radius, 0, 0);

        var (row, sidebarRow) = settings.Density switch
        {
            DensityLevel.Compact => (26d, 28d),
            DensityLevel.Comfortable => (38d, 36d),
            _ => (32d, 32d)
        };
        overrides["RowHeight"] = row;
        overrides["SidebarRowHeight"] = sidebarRow;

        var scale = Math.Clamp(settings.FontScale, 0.8, 1.5);
        overrides["FontSizeCaption"] = Math.Round(12 * scale, 1);
        overrides["FontSizeBody"] = Math.Round(13 * scale, 1);
        overrides["FontSizeBodyLarge"] = Math.Round(14 * scale, 1);
        overrides["FontSizeTitle"] = Math.Round(20 * scale, 1);
        overrides["FontSizeDisplay"] = Math.Round(28 * scale, 1);

        var useTint = backdrop != BackdropKind.Solid;
        var background = (Brush)theme[useTint ? "AppGradientTintBrush" : "AppGradientBrush"];
        overrides["WindowBackgroundBrush"] = background;

        if (TryParseColor(settings.AccentColor, out var accent))
        {
            ApplyAccent(overrides, accent, isDark);
        }

        return overrides;
    }

    public static bool TryParseColor(string? text, out Color color)
    {
        color = default;
        if (string.IsNullOrWhiteSpace(text) || !ConfigMigrator.IsHexColor(text))
        {
            return false;
        }

        var hex = text.TrimStart('#');
        if (!uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
        {
            return false;
        }

        color = hex.Length == 8
            ? Color.FromArgb((byte)(value >> 24), (byte)(value >> 16), (byte)(value >> 8), (byte)value)
            : Color.FromRgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);
        return true;
    }

    public static string ToHex(Color color)
    {
        return string.Create(CultureInfo.InvariantCulture, $"#{color.R:X2}{color.G:X2}{color.B:X2}");
    }

    private static void ApplyAccent(ResourceDictionary overrides, Color accent, bool isDark)
    {
        accent.A = 255;
        var strong = Mix(accent, Colors.Black, 0.28);
        var light = Mix(accent, Colors.White, 0.22);
        var display = isDark ? light : strong;
        var selectionAlpha = (byte)(isDark ? 0x59 : 0x38);

        overrides["AccentColor"] = display;
        overrides["AccentBrush"] = Freeze(new SolidColorBrush(display));
        overrides["AccentStrongBrush"] = Freeze(new SolidColorBrush(strong));
        overrides["AccentGradientBrush"] = Freeze(Gradient(strong, accent, 255));
        overrides["SelectionBrush"] = Freeze(Gradient(strong, accent, selectionAlpha));
        overrides["SelectionBorderBrush"] = Freeze(new SolidColorBrush(display));
        overrides["HighlightBrush"] = Freeze(new SolidColorBrush(Color.FromArgb(0x66, accent.R, accent.G, accent.B)));
        overrides["OnAccentBrush"] = Freeze(new SolidColorBrush(RelativeLuminance(accent) > 0.55 ? Color.FromRgb(0x14, 0x0B, 0x24) : Colors.White));
    }

    private static LinearGradientBrush Gradient(Color from, Color to, byte alpha)
    {
        from.A = alpha;
        to.A = alpha;
        return new LinearGradientBrush(from, to, new Point(0, 0), new Point(1, 1));
    }

    private static Color Mix(Color color, Color with, double amount)
    {
        byte Blend(byte a, byte b) => (byte)Math.Round(a + (b - a) * amount);
        return Color.FromRgb(Blend(color.R, with.R), Blend(color.G, with.G), Blend(color.B, with.B));
    }

    private static double RelativeLuminance(Color color)
    {
        static double Channel(byte value)
        {
            var c = value / 255d;
            return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
        }

        return 0.2126 * Channel(color.R) + 0.7152 * Channel(color.G) + 0.0722 * Channel(color.B);
    }

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    private static AppearanceSettings Clone(AppearanceSettings settings)
    {
        return new AppearanceSettings
        {
            Theme = settings.Theme,
            AccentColor = settings.AccentColor,
            Backdrop = settings.Backdrop,
            CornerRadius = settings.CornerRadius,
            Density = settings.Density,
            FontScale = settings.FontScale,
            Animations = settings.Animations
        };
    }

    private void OnSystemParameterChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(SystemParameters.ClientAreaAnimation))
        {
            AnimationsEnabled = _current.Animations && SystemParameters.ClientAreaAnimation;
        }
    }
}
