#nullable enable

using System;
using System.Collections.Generic;
using Android.Content;
using Android.Graphics;
using Android.OS;
using Color = Android.Graphics.Color;

namespace Orts.Android.Ui;

/// <summary>
/// Full Material 3 Expressive theme engine ported from Riteshp2001/mpvRx (AGPL-3.0-or-later).
/// Provides all 32 exact built-in palettes, AMOLED pure black mode, Android 12+ Dynamic Color,
/// bundled Google Sans Flex variable fonts (rounded UI + expressive display), Liquid Glass tuning,
/// and reduced-motion accessibility preferences.
/// </summary>
public static class MpvThemeEngine
{
    public const string PrefsName = "OpenRailsLauncherPrefs";
    private const string KeyThemeName = "mpvrx_theme_name";
    private const string KeyAmoled = "mpvrx_amoled";
    private const string KeyGlassEnabled = "mpvrx_glass_enabled";
    private const string KeyGlassOpacity = "mpvrx_glass_opacity";
    private const string KeyGlassBorder = "mpvrx_glass_border";
    private const string KeyReduceMotion = "mpvrx_reduce_motion";
    private const string KeyUseRoundedFont = "mpvrx_rounded_font";

    public sealed record ThemeSeed(
        string Name,
        string PrimaryLight,
        string PrimaryDark,
        string SecondaryLight,
        string SecondaryDark,
        string TertiaryLight,
        string TertiaryDark,
        string BackgroundLight,
        string BackgroundDark);

    public sealed class Palette
    {
        public string Name { get; init; } = "Default";
        public bool IsAmoled { get; init; }
        public Color Primary { get; init; }
        public Color OnPrimary { get; init; }
        public Color PrimaryContainer { get; init; }
        public Color OnPrimaryContainer { get; init; }
        public Color Secondary { get; init; }
        public Color OnSecondary { get; init; }
        public Color SecondaryContainer { get; init; }
        public Color OnSecondaryContainer { get; init; }
        public Color Tertiary { get; init; }
        public Color OnTertiary { get; init; }
        public Color TertiaryContainer { get; init; }
        public Color OnTertiaryContainer { get; init; }
        public Color Background { get; init; }
        public Color Surface { get; init; }
        public Color SurfaceContainerLowest { get; init; }
        public Color SurfaceContainerLow { get; init; }
        public Color SurfaceContainer { get; init; }
        public Color SurfaceContainerHigh { get; init; }
        public Color SurfaceContainerHighest { get; init; }
        public Color SurfaceVariant { get; init; }
        public Color OnSurface { get; init; }
        public Color OnSurfaceVariant { get; init; }
        public Color Outline { get; init; }
        public Color OutlineVariant { get; init; }
        public Color Error { get; init; }
        public Color OnError { get; init; }
        public Color ErrorContainer { get; init; }
        public Color OnErrorContainer { get; init; }
        public Color Scrim { get; init; }

        // Semantic rail-sim status accents blended smoothly for dark UI legibility
        public Color Success { get; init; } = Color.ParseColor("#4ADE80");
        public Color Warning { get; init; } = Color.ParseColor("#FBBF24");
        public Color Info { get; init; } = Color.ParseColor("#38BDF8");
        public Color Danger { get; init; } = Color.ParseColor("#FF6B6B");

        public Color PlayerContainer(float opacityLevel = 0.55f) =>
            WithAlpha(SurfaceContainerHigh, PlayerAlpha(0.55f, opacityLevel));

        public Color PlayerGlassContainer(float opacityLevel = 0.55f) =>
            WithAlpha(SurfaceContainerHigh, GlassTintAlpha(0.36f, opacityLevel));

        public Color PlayerSelectedGlass(float opacityLevel = 0.55f) =>
            WithAlpha(Primary, GlassTintAlpha(0.26f, opacityLevel));

        public Color PlayerBorder(float opacityLevel = 0.55f) =>
            WithAlpha(OutlineVariant, PlayerAlpha(0.42f, opacityLevel));
    }

    // All 32 built-in palettes copied verbatim from Riteshp2001/mpvRx/ui/theme/AppTheme.kt
    public static readonly IReadOnlyList<ThemeSeed> Themes = new List<ThemeSeed>
    {
        new("Default", "#794F81", "#E8B5EF", "#6A596C", "#D6C0D6", "#82524D", "#F5B7B0", "#F7F5F8", "#161217"),
        new("Dynamic", "#6750A4", "#D0BCFF", "#625B71", "#CCC2DC", "#7D5260", "#EFB8C8", "#FFFBFF", "#1C1B1F"),
        new("Lavender", "#7C5AB8", "#CFBCFF", "#635B70", "#CBC3DA", "#7E525A", "#F2B8C1", "#FCF8FF", "#16121A"),
        new("Midnight", "#0D47A1", "#90CAF9", "#455A64", "#B0BEC5", "#1565C0", "#64B5F6", "#F5F9FF", "#0D1117"),
        new("TokyoNight", "#3D5A80", "#7D9BC1", "#6B5B95", "#A89DC9", "#4A6B5C", "#8AB4A3", "#F0F1F5", "#1A1B26"),
        new("Catppuccin", "#4C6B9A", "#9BA8CF", "#B76B8F", "#D4A5B8", "#B8763E", "#8AB8A8", "#EFF1F5", "#1E1E2E"),
        new("Aurora", "#0B3FA0", "#5B93FF", "#5C6B8C", "#9FAEC9", "#3648A6", "#97A8FF", "#F3F6FF", "#04070F"),
        new("Dracula", "#6272A4", "#BD93F9", "#44475A", "#FF79C6", "#50FA7B", "#8BE9FD", "#F8F8F2", "#282A36"),
        new("Nord", "#5E81AC", "#88C0D0", "#4C566A", "#D8DEE9", "#B48EAD", "#D8A9C4", "#ECEFF4", "#2E3440"),
        new("RosePine", "#907AA9", "#C4A7E7", "#B4637A", "#EBBCBA", "#7A9A8A", "#9CCFD8", "#FAF4ED", "#232136"),
        new("Kanagawa", "#5A7785", "#7E9CD8", "#8A7A6E", "#DCA561", "#6A8E7F", "#98BB6C", "#F2ECBC", "#1F1F28"),
        new("Gruvbox", "#9D5B3F", "#D89B6A", "#7A7556", "#B0AE8A", "#4A7B7C", "#8AAFA8", "#FBF1C7", "#282828"),
        new("Cloudflare", "#F6821F", "#FFB77C", "#6B5E4C", "#D6C5AC", "#855316", "#FABD71", "#FFFBF7", "#1A1612"),
        new("CottonCandy", "#E993C1", "#FFB1D5", "#70A2C2", "#9ED0EF", "#9C68AC", "#DEB0E9", "#FFF8FA", "#1A1418"),
        new("Doom", "#BB2929", "#FF6B6B", "#6B5353", "#D6BABA", "#8C4A4A", "#FFB4AB", "#FFF8F7", "#1A1010"),
        new("GreenApple", "#2E7D32", "#81C784", "#4A6349", "#B0CFB1", "#3D7B5F", "#8FD5B7", "#F6FFF6", "#0F1A0F"),
        new("Mocha", "#795548", "#BCAAA4", "#5D4037", "#A1887F", "#6D4C41", "#D7CCC8", "#FFF9F5", "#1A1512"),
        new("Strawberry", "#D81B60", "#F48FB1", "#6B4958", "#D6B0C1", "#C2185B", "#F8BBD9", "#FFF5F8", "#1A1015"),
        new("Tidal", "#00796B", "#80CBC4", "#4A635E", "#B0CFC9", "#00897B", "#4DB6AC", "#F2FFFD", "#0F1A18"),
        new("TakoGreen", "#66BB6A", "#A5D6A7", "#546E7A", "#90A4AE", "#43A047", "#81C784", "#F5FFF5", "#121A12"),
        new("YinYang", "#424242", "#BDBDBD", "#616161", "#E0E0E0", "#757575", "#EEEEEE", "#FAFAFA", "#121212"),
        new("Yotsuba", "#FF8A65", "#FFAB91", "#6D5D5B", "#D6C4C2", "#FF7043", "#FFCCBC", "#FFF8F5", "#1A1412"),
        new("Sapphire", "#1E88E5", "#64B5F6", "#5C6BC0", "#9FA8DA", "#0288D1", "#4FC3F7", "#F3F8FF", "#0D1620"),
        new("Sunset", "#E65100", "#FF9E80", "#EF6C00", "#FFCC80", "#F4511E", "#FF8A65", "#FFF5F0", "#1A120D"),
        new("Ocean", "#006064", "#4DD0E1", "#00838F", "#80DEEA", "#0097A7", "#26C6DA", "#F0FFFF", "#0A1A1C"),
        new("Forest", "#1B5E20", "#66BB6A", "#33691E", "#9CCC65", "#2E7D32", "#A5D6A7", "#F1F8E9", "#0D1A0D"),
        new("RoseGold", "#B76E79", "#E8A9B0", "#AD8075", "#DDBFB8", "#D4A5A5", "#F5D5D5", "#FFF5F5", "#1A1315"),
        new("Violet", "#6A1B9A", "#CE93D8", "#7B1FA2", "#E1BEE7", "#8E24AA", "#BA68C8", "#FCF5FF", "#150D1A"),
        new("Amber", "#FF8F00", "#FFCA28", "#FFA000", "#FFD54F", "#FFB300", "#FFE082", "#FFFBF0", "#1A1508"),
        new("Coral", "#FF5252", "#FF8A80", "#FF6E40", "#FFAB91", "#FF7043", "#FFCCBC", "#FFF5F5", "#1A1010"),
        new("Slate", "#455A64", "#90A4AE", "#546E7A", "#B0BEC5", "#607D8B", "#CFD8DC", "#F5F7F8", "#151A1C"),
        new("Monochrome", "#212121", "#E0E0E0", "#424242", "#BDBDBD", "#616161", "#9E9E9E", "#FFFFFF", "#0A0A0A"),
    };

    public static event Action? ThemeChanged;

    public static string ThemeName { get; private set; } = "Default";
    public static bool AmoledMode { get; private set; } = false;
    public static bool GlassEnabled { get; private set; } = true;
    public static int GlassOpacityPercent { get; private set; } = 68; // 20..100
    public static bool GlassBorderEnabled { get; private set; } = true;
    public static bool ReduceMotion { get; private set; } = false;
    public static bool UseRoundedFont { get; private set; } = true;

    public static Palette Current { get; private set; } = BuildPalette(Themes[0], false, null);

    private static Typeface? _bodyRegular;
    private static Typeface? _bodyMedium;
    private static Typeface? _bodySemiBold;
    private static Typeface? _bodyBold;
    private static Typeface? _displayBold;
    private static Typeface? _displayBlack;
    private static bool _fontsLoaded;

    public static void Init(Context ctx)
    {
        var prefs = ctx.GetSharedPreferences(PrefsName, FileCreationMode.Private);
        if (prefs != null)
        {
            ThemeName = prefs.GetString(KeyThemeName, "Default") ?? "Default";
            AmoledMode = prefs.GetBoolean(KeyAmoled, false);
            GlassEnabled = prefs.GetBoolean(KeyGlassEnabled, true);
            GlassOpacityPercent = Math.Clamp(prefs.GetInt(KeyGlassOpacity, 68), 20, 100);
            GlassBorderEnabled = prefs.GetBoolean(KeyGlassBorder, true);
            ReduceMotion = prefs.GetBoolean(KeyReduceMotion, false);
            UseRoundedFont = prefs.GetBoolean(KeyUseRoundedFont, true);
        }

        EnsureFonts(ctx);
        Current = BuildPalette(FindSeed(ThemeName), AmoledMode, ctx);
    }

    public static void SetTheme(Context ctx, string themeName, bool notify = true)
    {
        ThemeName = FindSeed(themeName).Name;
        Current = BuildPalette(FindSeed(ThemeName), AmoledMode, ctx);
        SavePrefs(ctx);
        if (notify) ThemeChanged?.Invoke();
    }

    public static void SetAmoled(Context ctx, bool enabled, bool notify = true)
    {
        AmoledMode = enabled;
        Current = BuildPalette(FindSeed(ThemeName), AmoledMode, ctx);
        SavePrefs(ctx);
        if (notify) ThemeChanged?.Invoke();
    }

    public static void SetGlass(Context ctx, bool enabled, int opacityPercent, bool borderEnabled, bool notify = true)
    {
        GlassEnabled = enabled;
        GlassOpacityPercent = Math.Clamp(opacityPercent, 20, 100);
        GlassBorderEnabled = borderEnabled;
        SavePrefs(ctx);
        if (notify) ThemeChanged?.Invoke();
    }

    public static void SetReduceMotion(Context ctx, bool reduce, bool notify = true)
    {
        ReduceMotion = reduce;
        SavePrefs(ctx);
        if (notify) ThemeChanged?.Invoke();
    }

    public static void SetRoundedFont(Context ctx, bool useRounded, bool notify = true)
    {
        UseRoundedFont = useRounded;
        SavePrefs(ctx);
        if (notify) ThemeChanged?.Invoke();
    }

    private static void SavePrefs(Context ctx)
    {
        var ed = ctx.GetSharedPreferences(PrefsName, FileCreationMode.Private)?.Edit();
        if (ed == null) return;
        ed.PutString(KeyThemeName, ThemeName);
        ed.PutBoolean(KeyAmoled, AmoledMode);
        ed.PutBoolean(KeyGlassEnabled, GlassEnabled);
        ed.PutInt(KeyGlassOpacity, GlassOpacityPercent);
        ed.PutBoolean(KeyGlassBorder, GlassBorderEnabled);
        ed.PutBoolean(KeyReduceMotion, ReduceMotion);
        ed.PutBoolean(KeyUseRoundedFont, UseRoundedFont);
        ed.Apply();
    }

    public static ThemeSeed FindSeed(string name)
    {
        foreach (var s in Themes)
            if (string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase))
                return s;
        return Themes[0];
    }

    public static Palette BuildPalette(ThemeSeed seed, bool amoled, Context? ctx)
    {
        Color pLight = Color.ParseColor(seed.PrimaryLight);
        Color pDark = Color.ParseColor(seed.PrimaryDark);
        Color sLight = Color.ParseColor(seed.SecondaryLight);
        Color sDark = Color.ParseColor(seed.SecondaryDark);
        Color tLight = Color.ParseColor(seed.TertiaryLight);
        Color tDark = Color.ParseColor(seed.TertiaryDark);
        Color bgDark = Color.ParseColor(seed.BackgroundDark);

        // Android 12+ Material You Dynamic Color extraction when "Dynamic" theme is active
        if (ctx != null &&
            string.Equals(seed.Name, "Dynamic", StringComparison.OrdinalIgnoreCase) &&
            OperatingSystem.IsAndroidVersionAtLeast(31))
        {
            try
            {
                pDark = GetSystemColorByName(ctx, "system_accent1_200", pDark);
                pLight = GetSystemColorByName(ctx, "system_accent1_700", pLight);
                sDark = GetSystemColorByName(ctx, "system_accent2_200", sDark);
                sLight = GetSystemColorByName(ctx, "system_accent2_700", sLight);
                tDark = GetSystemColorByName(ctx, "system_accent3_200", tDark);
                tLight = GetSystemColorByName(ctx, "system_accent3_700", tLight);
                bgDark = GetSystemColorByName(ctx, "system_neutral1_900", bgDark);
            }
            catch { }
        }

        Color primaryContainer = Darken(pLight, 0.22f);
        Color secondaryContainer = Darken(sLight, 0.22f);
        Color tertiaryContainer = Darken(tLight, 0.22f);
        Color bg = amoled ? Color.Black : bgDark;
        Color lowest = amoled ? Color.Black : Darken(bgDark, 0.22f);
        Color low = amoled ? Color.ParseColor("#0B0B0D") : CompositeOver(WithAlpha(pDark, 0.06f), bgDark);
        Color cont = amoled ? Color.ParseColor("#121215") : CompositeOver(WithAlpha(pDark, 0.085f), bgDark);
        Color high = amoled ? Color.ParseColor("#1A1A1F") : CompositeOver(WithAlpha(pDark, 0.125f), bgDark);
        Color highest = amoled ? Color.ParseColor("#23232A") : CompositeOver(WithAlpha(pDark, 0.17f), bgDark);
        Color surfaceVar = amoled ? Color.ParseColor("#1F1F24") : CompositeOver(WithAlpha(pDark, 0.18f), Color.ParseColor("#2A2A2A"));
        Color onBg = Color.ParseColor("#ECE7EE");
        Color onVar = Color.ParseColor("#CBC4D0");
        Color outline = CompositeOver(WithAlpha(sDark, 0.50f), Color.ParseColor("#938F99"));
        Color outlineVar = CompositeOver(WithAlpha(pDark, 0.24f), amoled ? Color.ParseColor("#36363E") : Color.ParseColor("#49454F"));

        return new Palette
        {
            Name = seed.Name,
            IsAmoled = amoled,
            Primary = pDark,
            OnPrimary = AccessibleContentColor(pDark),
            PrimaryContainer = primaryContainer,
            OnPrimaryContainer = AccessibleContentColor(primaryContainer),
            Secondary = sDark,
            OnSecondary = AccessibleContentColor(sDark),
            SecondaryContainer = secondaryContainer,
            OnSecondaryContainer = AccessibleContentColor(secondaryContainer),
            Tertiary = tDark,
            OnTertiary = AccessibleContentColor(tDark),
            TertiaryContainer = tertiaryContainer,
            OnTertiaryContainer = AccessibleContentColor(tertiaryContainer),
            Background = bg,
            Surface = bg,
            SurfaceContainerLowest = lowest,
            SurfaceContainerLow = low,
            SurfaceContainer = cont,
            SurfaceContainerHigh = high,
            SurfaceContainerHighest = highest,
            SurfaceVariant = surfaceVar,
            OnSurface = onBg,
            OnSurfaceVariant = onVar,
            Outline = outline,
            OutlineVariant = outlineVar,
            Error = Color.ParseColor("#FFB4AB"),
            OnError = Color.ParseColor("#690005"),
            ErrorContainer = Color.ParseColor("#93000A"),
            OnErrorContainer = Color.ParseColor("#FFDAD6"),
            Scrim = Color.Black,
        };
    }

    private static Color GetSystemColorByName(Context ctx, string resName, Color fallback)
    {
        try
        {
            int resId = ctx.Resources?.GetIdentifier(resName, "color", "android") ?? 0;
            if (resId != 0 && OperatingSystem.IsAndroidVersionAtLeast(23))
                return new Color(ctx.GetColor(resId));
        }
        catch { }
        return fallback;
    }

    // =======================================================================
    // Fonts (Google Sans Flex variable font from mpvRx: gflex_variable.ttf)
    // =======================================================================

    public static void EnsureFonts(Context ctx)
    {
        if (_fontsLoaded) return;
        _fontsLoaded = true;
        try
        {
            if (OperatingSystem.IsAndroidVersionAtLeast(26))
            {
                _bodyRegular = LoadVarFont(ctx, "'wght' 400, 'ROND' 100");
                _bodyMedium = LoadVarFont(ctx, "'wght' 500, 'ROND' 100");
                _bodySemiBold = LoadVarFont(ctx, "'wght' 600, 'ROND' 100");
                _bodyBold = LoadVarFont(ctx, "'wght' 700, 'ROND' 100");
                _displayBold = LoadVarFont(ctx, "'wght' 700, 'wdth' 110, 'slnt' -3, 'GRAD' 75, 'ROND' 100");
                _displayBlack = LoadVarFont(ctx, "'wght' 850, 'wdth' 112, 'slnt' -2, 'GRAD' 95, 'ROND' 100");
            }
            else
            {
                var baseTf = Typeface.CreateFromAsset(ctx.Assets, "Fonts/gflex_variable.ttf");
                _bodyRegular = baseTf;
                _bodyMedium = Typeface.Create(baseTf, TypefaceStyle.Normal);
                _bodySemiBold = Typeface.Create(baseTf, TypefaceStyle.Bold);
                _bodyBold = Typeface.Create(baseTf, TypefaceStyle.Bold);
                _displayBold = Typeface.Create(baseTf, TypefaceStyle.Bold);
                _displayBlack = Typeface.Create(baseTf, TypefaceStyle.Bold);
            }
        }
        catch
        {
            _bodyRegular = Typeface.SansSerif;
            _bodyMedium = Typeface.SansSerif;
            _bodySemiBold = Typeface.Create(Typeface.SansSerif, TypefaceStyle.Bold);
            _bodyBold = Typeface.Create(Typeface.SansSerif, TypefaceStyle.Bold);
            _displayBold = Typeface.Create(Typeface.SansSerif, TypefaceStyle.Bold);
            _displayBlack = Typeface.Create(Typeface.SansSerif, TypefaceStyle.Bold);
        }
    }

    private static Typeface LoadVarFont(Context ctx, string variationSettings)
    {
        var builder = new Typeface.Builder(ctx.Assets!, "Fonts/gflex_variable.ttf");
        builder.SetFontVariationSettings(variationSettings);
        return builder.Build() ?? Typeface.SansSerif!;
    }

    public static Typeface BodyRegular => UseRoundedFont ? (_bodyRegular ?? Typeface.SansSerif!) : Typeface.SansSerif!;
    public static Typeface BodyMedium => UseRoundedFont ? (_bodyMedium ?? Typeface.SansSerif!) : Typeface.SansSerif!;
    public static Typeface BodySemiBold => UseRoundedFont ? (_bodySemiBold ?? Typeface.DefaultBold!) : Typeface.DefaultBold!;
    public static Typeface BodyBold => UseRoundedFont ? (_bodyBold ?? Typeface.DefaultBold!) : Typeface.DefaultBold!;
    public static Typeface DisplayBold => UseRoundedFont ? (_displayBold ?? Typeface.DefaultBold!) : Typeface.DefaultBold!;
    public static Typeface DisplayBlack => UseRoundedFont ? (_displayBlack ?? Typeface.DefaultBold!) : Typeface.DefaultBold!;

    // =======================================================================
    // Color helpers (mirroring mpvRx AppTheme.kt & PlayerButtonAlpha math)
    // =======================================================================

    public static float PlayerAlpha(float designed, float level)
    {
        const float def = 0.55f;
        float a = Math.Clamp(designed, 0f, 1f);
        if (a <= 0f) return 0f;
        float l = Math.Clamp(level, 0f, 1f);
        return l >= def ? a + (1f - a) * ((l - def) / (1f - def)) : a * (l / def);
    }

    public static float GlassTintAlpha(float designed, float level) =>
        PlayerAlpha(designed, Math.Max(level, 0.55f));

    public static Color WithAlpha(Color c, float alpha01) =>
        Color.Argb(Math.Clamp((int)Math.Round(alpha01 * 255f), 0, 255), c.R, c.G, c.B);

    public static Color CompositeOver(Color fg, Color bg)
    {
        float a = fg.A / 255f;
        float inv = 1f - a;
        int r = (int)Math.Round(fg.R * a + bg.R * inv);
        int g = (int)Math.Round(fg.G * a + bg.G * inv);
        int b = (int)Math.Round(fg.B * a + bg.B * inv);
        return Color.Rgb(Math.Clamp(r, 0, 255), Math.Clamp(g, 0, 255), Math.Clamp(b, 0, 255));
    }

    public static Color Lerp(Color a, Color b, float t)
    {
        t = Math.Clamp(t, 0f, 1f);
        return Color.Argb(
            (int)Math.Round(a.A + (b.A - a.A) * t),
            (int)Math.Round(a.R + (b.R - a.R) * t),
            (int)Math.Round(a.G + (b.G - a.G) * t),
            (int)Math.Round(a.B + (b.B - a.B) * t));
    }

    public static Color Darken(Color c, float fraction)
    {
        float factor = Math.Clamp(1f - fraction, 0f, 1f);
        return Color.Argb(c.A, (int)(c.R * factor), (int)(c.G * factor), (int)(c.B * factor));
    }

    public static Color Lighten(Color c, float fraction)
    {
        float f = Math.Clamp(fraction, 0f, 1f);
        return Color.Argb(
            c.A,
            (int)(c.R + (255 - c.R) * f),
            (int)(c.G + (255 - c.G) * f),
            (int)(c.B + (255 - c.B) * f));
    }

    public static double Luminance(Color c)
    {
        static double Lin(int v)
        {
            double s = v / 255.0;
            return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
        }
        return 0.2126 * Lin(c.R) + 0.7152 * Lin(c.G) + 0.0722 * Lin(c.B);
    }

    public static Color AccessibleContentColor(Color bg) =>
        Luminance(bg) > 0.36 ? Color.ParseColor("#1B141D") : Color.ParseColor("#FAF6FB");

    public static int Dp(Context ctx, float dp)
    {
        float density = ctx.Resources?.DisplayMetrics?.Density ?? 2f;
        return (int)Math.Ceiling(dp * density);
    }

    public static float DpF(Context ctx, float dp)
    {
        float density = ctx.Resources?.DisplayMetrics?.Density ?? 2f;
        return dp * density;
    }
}
