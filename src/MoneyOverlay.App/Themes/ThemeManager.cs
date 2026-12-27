using System.Windows;
using System.Windows.Media;

namespace MoneyOverlay.App.Themes;

/// <summary>
/// Manages BaseStyles and the active Fluent glassmorphism theme ResourceDictionary.
/// Ensures all Freezable resources (brushes) are frozen for low-overhead rendering.
/// </summary>
public static class ThemeManager
{
    public const string DefaultThemeName = "Obsidian";

    private static readonly string[] SupportedThemeList =
    [
        "Obsidian",
        "Oled",
        "Cyber",
        "Emerald",
        "Ghost"
    ];

    private static readonly Uri BaseStylesUri =
        new("pack://application:,,,/MoneyOverlay;component/Themes/BaseStyles.xaml", UriKind.Absolute);

    private static ResourceDictionary? _activeBaseDictionary;
    private static ResourceDictionary? _activeThemeDictionary;

    public static IReadOnlyList<string> SupportedThemes => SupportedThemeList;
    public static string CurrentThemeName { get; private set; } = DefaultThemeName;

    public static event Action<string>? ThemeChanged;

    /// <summary>
    /// Ensures BaseStyles.xaml is loaded into Application.Current.Resources once.
    /// </summary>
    public static void EnsureBaseStylesLoaded(ResourceDictionary? target = null)
    {
        var resources = target ?? Application.Current?.Resources;
        if (resources is null) return;

        if (_activeBaseDictionary is not null && resources.MergedDictionaries.Contains(_activeBaseDictionary))
            return;

        var existing = resources.MergedDictionaries
            .FirstOrDefault(d => d.Source?.OriginalString.EndsWith("/Themes/BaseStyles.xaml", StringComparison.OrdinalIgnoreCase) == true);

        if (existing is not null)
        {
            _activeBaseDictionary = existing;
            FreezeFreezables(existing);
            return;
        }

        var dict = new ResourceDictionary { Source = BaseStylesUri };
        FreezeFreezables(dict);
        resources.MergedDictionaries.Insert(0, dict);
        _activeBaseDictionary = dict;
    }

    /// <summary>
    /// Applies one of the 5 supported themes (Obsidian, Oled, Cyber, Emerald, Ghost) by name.
    /// Safe to call repeatedly at runtime; replaces only the theme ResourceDictionary.
    /// </summary>
    public static void ApplyTheme(string? themeName, ResourceDictionary? target = null)
    {
        string normalized = NormalizeThemeName(themeName);
        var resources = target ?? Application.Current?.Resources;
        if (resources is null)
        {
            CurrentThemeName = normalized;
            return;
        }

        EnsureBaseStylesLoaded(resources);

        var uri = new Uri($"pack://application:,,,/MoneyOverlay;component/Themes/{normalized}.xaml", UriKind.Absolute);
        var nextDict = new ResourceDictionary { Source = uri };
        FreezeFreezables(nextDict);

        if (_activeThemeDictionary is not null)
            resources.MergedDictionaries.Remove(_activeThemeDictionary);

        // Remove any lingering theme dictionary declared in XAML.
        var stale = resources.MergedDictionaries
            .Where(d => d.Source is not null &&
                        SupportedThemeList.Any(name =>
                            d.Source.OriginalString.EndsWith($"/Themes/{name}.xaml", StringComparison.OrdinalIgnoreCase)))
            .ToList();
        foreach (var s in stale)
            resources.MergedDictionaries.Remove(s);

        resources.MergedDictionaries.Add(nextDict);
        _activeThemeDictionary = nextDict;
        CurrentThemeName = normalized;
        ThemeChanged?.Invoke(normalized);
    }

    /// <summary>
    /// Applies a theme from any enum value (such as MoneyOverlay.Core.Config.OverlayTheme).
    /// </summary>
    public static void ApplyTheme<TEnum>(TEnum themeEnum, ResourceDictionary? target = null)
        where TEnum : struct, Enum
    {
        ApplyTheme(themeEnum.ToString(), target);
    }

    public static string NormalizeThemeName(string? themeName)
    {
        if (string.IsNullOrWhiteSpace(themeName))
            return DefaultThemeName;

        var match = SupportedThemeList.FirstOrDefault(
            t => string.Equals(t, themeName.Trim(), StringComparison.OrdinalIgnoreCase));

        return match ?? DefaultThemeName;
    }

    private static void FreezeFreezables(ResourceDictionary dictionary)
    {
        foreach (var key in dictionary.Keys)
        {
            if (dictionary[key] is Freezable freezable && freezable.CanFreeze && !freezable.IsFrozen)
            {
                freezable.Freeze();
            }
        }
    }
}
