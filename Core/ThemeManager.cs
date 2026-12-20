using System.Windows;
using System.Windows.Media;
using Microsoft.Win32;

namespace Peel.Core;

public enum UiDensity
{
    Compact = 0,
    Comfortable = 1,
    Spacious = 2
}

public enum CornerStyle
{
    Sharp = 0,
    Rounded = 1,
    Soft = 2
}

public enum BorderContrast
{
    Subtle = 0,
    Standard = 1,
    High = 2
}

public sealed class ThemePalette
{
    public string Id { get; init; } = "fluent-dark";
    public string Name { get; init; } = "Fluent Dark";
    public string Description { get; init; } = "Calm layered Fluent charcoal";
    public bool IsLight { get; init; }

    public string WindowBg { get; init; } = "#202020";
    public string SidebarBg { get; init; } = "#202020";
    public string ContentCanvas { get; init; } = "#191919";
    public string Surface0 { get; init; } = "#1D1D1D";
    public string Surface1 { get; init; } = "#262626";
    public string Surface2 { get; init; } = "#2E2E2E";
    public string Surface3 { get; init; } = "#373737";
    public string PopupBg { get; init; } = "#2C2C2C";

    public string BorderHairline { get; init; } = "#2E2E2E";
    public string BorderSubtle { get; init; } = "#3A3A3A";
    public string BorderStrong { get; init; } = "#525252";

    public string TextPrimary { get; init; } = "#EDEDED";
    public string TextStrong { get; init; } = "#F6F6F6";
    public string TextSecondary { get; init; } = "#B5B5B5";
    public string TextMuted { get; init; } = "#969696";
    public string TextPlaceholder { get; init; } = "#7E7E7E";

    public string Accent { get; init; } = "#60CDFF";
    public string AccentHover { get; init; } = "#7AD6FF";
    public string AccentForeground { get; init; } = "#0B1218";

    public string NavActiveBg { get; init; } = "#2D2D2D";
    public string NavHoverBg { get; init; } = "#282828";
    public string RowHoverBg { get; init; } = "#252525";
    public string RowSelectedBg { get; init; } = "#2D343B";
    public string GridHeaderBg { get; init; } = "#1F1F1F";
    public string GridLine { get; init; } = "#242424";

    public string BtnTop { get; init; } = "#323232";
    public string BtnBottom { get; init; } = "#2B2B2B";
    public string BtnHoverTop { get; init; } = "#3B3B3B";
    public string BtnHoverBottom { get; init; } = "#343434";
    public string ScrollThumb { get; init; } = "#454545";
}

public sealed class AccentPreset
{
    public string Id { get; init; } = "default";
    public string Name { get; init; } = "Default";
    public string SwatchHex { get; init; } = "#60CDFF";
    public string? AccentHex { get; init; }
    public string? HoverHex { get; init; }
    public string? ForegroundHex { get; init; }
}

public sealed class FontPreset
{
    public string Id { get; init; } = "calsans";
    public string Name { get; init; } = "Cal Sans UI";
    public string FamilyUri { get; init; } = "pack://application:,,,/Assets/Fonts/#Cal Sans Text UI";
}

/// <summary>
/// Live hot-swappable Theme, Windows Accent, UI Font, Density, Corner, Border Contrast & Font Scale engine.
/// Updates Application.Current.Resources DynamicResources instantaneously with zero restart.
/// </summary>
public static class ThemeManager
{
    public static bool IsCurrentThemeDark { get; private set; } = true;

    public static readonly IReadOnlyList<ThemePalette> Themes = new List<ThemePalette>
    {
        new()
        {
            Id = "fluent-dark",
            Name = "Fluent Dark",
            Description = "Calm layered Fluent charcoal",
            WindowBg = "#202020", SidebarBg = "#202020", ContentCanvas = "#191919",
            Surface0 = "#1D1D1D", Surface1 = "#262626", Surface2 = "#2E2E2E", Surface3 = "#373737", PopupBg = "#2C2C2C",
            BorderHairline = "#2E2E2E", BorderSubtle = "#3B3B3B", BorderStrong = "#545454",
            TextPrimary = "#EDEDED", TextStrong = "#F7F7F7", TextSecondary = "#B8B8B8", TextMuted = "#999999", TextPlaceholder = "#828282",
            Accent = "#60CDFF", AccentHover = "#7BD7FF", AccentForeground = "#081219",
            NavActiveBg = "#2D2D2D", NavHoverBg = "#282828", RowHoverBg = "#252525", RowSelectedBg = "#2D353C",
            GridHeaderBg = "#1F1F1F", GridLine = "#252525",
            BtnTop = "#323232", BtnBottom = "#2B2B2B", BtnHoverTop = "#3C3C3C", BtnHoverBottom = "#343434", ScrollThumb = "#474747"
        },
        new()
        {
            Id = "fluent-light",
            Name = "Fluent Light",
            Description = "Soft alabaster & clear blue",
            IsLight = true,
            WindowBg = "#F3F3F3", SidebarBg = "#F3F3F3", ContentCanvas = "#FAFAFA",
            Surface0 = "#F6F6F6", Surface1 = "#FFFFFF", Surface2 = "#EFEFEF", Surface3 = "#E5E5E5", PopupBg = "#FCFCFC",
            BorderHairline = "#E4E4E4", BorderSubtle = "#D1D1D1", BorderStrong = "#9E9E9E",
            TextPrimary = "#1A1A1A", TextStrong = "#0D0D0D", TextSecondary = "#4E4E4E", TextMuted = "#636363", TextPlaceholder = "#757575",
            Accent = "#005FB8", AccentHover = "#006FD6", AccentForeground = "#FFFFFF",
            NavActiveBg = "#E8E8E8", NavHoverBg = "#ECECEC", RowHoverBg = "#F1F1F1", RowSelectedBg = "#E4EFFA",
            GridHeaderBg = "#F6F6F6", GridLine = "#EAEAEA",
            BtnTop = "#FFFFFF", BtnBottom = "#F7F7F7", BtnHoverTop = "#F9F9F9", BtnHoverBottom = "#EFEFEF", ScrollThumb = "#C0C0C0"
        },
        new()
        {
            Id = "amoled",
            Name = "OLED Pure Black",
            Description = "True #000000 OLED dark",
            WindowBg = "#000000", SidebarBg = "#000000", ContentCanvas = "#000000",
            Surface0 = "#070708", Surface1 = "#0E0E11", Surface2 = "#17171B", Surface3 = "#212127", PopupBg = "#0D0D10",
            BorderHairline = "#1E1E24", BorderSubtle = "#2C2C35", BorderStrong = "#484856",
            TextPrimary = "#F3F3F6", TextStrong = "#FFFFFF", TextSecondary = "#B8B8C2", TextMuted = "#9E9EAA", TextPlaceholder = "#868694",
            Accent = "#FFFFFF", AccentHover = "#E4E4E7", AccentForeground = "#000000",
            NavActiveBg = "#17171D", NavHoverBg = "#111116", RowHoverBg = "#121217", RowSelectedBg = "#1E1E26",
            GridHeaderBg = "#0B0B0E", GridLine = "#16161C",
            BtnTop = "#1C1C22", BtnBottom = "#131317", BtnHoverTop = "#282830", BtnHoverBottom = "#1B1B21", ScrollThumb = "#30303A"
        },
        new()
        {
            Id = "charcoal",
            Name = "Charcoal Amber",
            Description = "Neutral charcoal & warm amber",
            WindowBg = "#1B1C1F", SidebarBg = "#1B1C1F", ContentCanvas = "#151619",
            Surface0 = "#191A1E", Surface1 = "#232428", Surface2 = "#2B2D32", Surface3 = "#34363C", PopupBg = "#27282D",
            BorderHairline = "#2C2E33", BorderSubtle = "#3A3C42", BorderStrong = "#545760",
            TextPrimary = "#F0EFEA", TextStrong = "#FAF9F5", TextSecondary = "#BEBDB8", TextMuted = "#9C9B96", TextPlaceholder = "#82817C",
            Accent = "#F0A64A", AccentHover = "#F5B869", AccentForeground = "#171107",
            NavActiveBg = "#292A2F", NavHoverBg = "#24252A", RowHoverBg = "#212226", RowSelectedBg = "#312B22",
            GridHeaderBg = "#1D1E22", GridLine = "#24252A",
            BtnTop = "#2E3036", BtnBottom = "#27292E", BtnHoverTop = "#383A41", BtnHoverBottom = "#303238", ScrollThumb = "#474A52"
        },
        new()
        {
            Id = "ink",
            Name = "Cobalt Ink",
            Description = "Blue-black ink & cobalt",
            WindowBg = "#12151C", SidebarBg = "#12151C", ContentCanvas = "#0E1117",
            Surface0 = "#131720", Surface1 = "#1A1F29", Surface2 = "#222937", Surface3 = "#2B3345", PopupBg = "#1E2430",
            BorderHairline = "#232A38", BorderSubtle = "#313B4F", BorderStrong = "#4A5875",
            TextPrimary = "#EBF0FA", TextStrong = "#F8FAFF", TextSecondary = "#B2BDD4", TextMuted = "#93A0BA", TextPlaceholder = "#7B87A1",
            Accent = "#6E9BFF", AccentHover = "#8CB0FF", AccentForeground = "#081020",
            NavActiveBg = "#202736", NavHoverBg = "#1A202C", RowHoverBg = "#181E2A", RowSelectedBg = "#222D42",
            GridHeaderBg = "#151A23", GridLine = "#1E2533",
            BtnTop = "#252D3C", BtnBottom = "#1E2532", BtnHoverTop = "#2F394D", BtnHoverBottom = "#262F40", ScrollThumb = "#3D4963"
        },
        new()
        {
            Id = "deep-tide",
            Name = "Deep Tide",
            Description = "Deep sea blue & teal",
            WindowBg = "#0E1A24", SidebarBg = "#0E1A24", ContentCanvas = "#0A141C",
            Surface0 = "#0F1C27", Surface1 = "#152633", Surface2 = "#1C3242", Surface3 = "#243E52", PopupBg = "#172A38",
            BorderHairline = "#1E3342", BorderSubtle = "#2B4659", BorderStrong = "#426680",
            TextPrimary = "#E8F4F8", TextStrong = "#F5FCFF", TextSecondary = "#AEC8D6", TextMuted = "#8FAEC0", TextPlaceholder = "#7594A6",
            Accent = "#3DD6C6", AccentHover = "#63E2D5", AccentForeground = "#05191A",
            NavActiveBg = "#192E3D", NavHoverBg = "#142532", RowHoverBg = "#132430", RowSelectedBg = "#193542",
            GridHeaderBg = "#11202B", GridLine = "#1A2E3D",
            BtnTop = "#1E3647", BtnBottom = "#172B3A", BtnHoverTop = "#27455A", BtnHoverBottom = "#1E384A", ScrollThumb = "#36566E"
        },
        new()
        {
            Id = "catppuccin",
            Name = "Catppuccin Mocha",
            Description = "Velvet espresso & mauve",
            WindowBg = "#181825", SidebarBg = "#181825", ContentCanvas = "#11111B",
            Surface0 = "#161622", Surface1 = "#1E1E2E", Surface2 = "#27273A", Surface3 = "#313247", PopupBg = "#222233",
            BorderHairline = "#29293D", BorderSubtle = "#393954", BorderStrong = "#57577A",
            TextPrimary = "#DCE2F9", TextStrong = "#F7F8FF", TextSecondary = "#B8C0DC", TextMuted = "#9CA4C2", TextPlaceholder = "#838AA8",
            Accent = "#CBA6F7", AccentHover = "#DEC4FA", AccentForeground = "#11111B",
            NavActiveBg = "#26263A", NavHoverBg = "#202030", RowHoverBg = "#1F1F30", RowSelectedBg = "#2E2B45",
            GridHeaderBg = "#191927", GridLine = "#232334",
            BtnTop = "#2B2B40", BtnBottom = "#222234", BtnHoverTop = "#363650", BtnHoverBottom = "#2B2B40", ScrollThumb = "#444463"
        },
        new()
        {
            Id = "nord",
            Name = "Nord Polar",
            Description = "Arctic slate & frost cyan",
            WindowBg = "#222731", SidebarBg = "#222731", ContentCanvas = "#1C2029",
            Surface0 = "#212630", Surface1 = "#29303D", Surface2 = "#313948", Surface3 = "#3B4456", PopupBg = "#2B3240",
            BorderHairline = "#343D4E", BorderSubtle = "#434E63", BorderStrong = "#5D6B85",
            TextPrimary = "#ECEFF4", TextStrong = "#FFFFFF", TextSecondary = "#C7D0DE", TextMuted = "#A8B4C7", TextPlaceholder = "#8C99AD",
            Accent = "#88C0D0", AccentHover = "#A3D1DE", AccentForeground = "#172029",
            NavActiveBg = "#313948", NavHoverBg = "#2A313E", RowHoverBg = "#2A303E", RowSelectedBg = "#354254",
            GridHeaderBg = "#242A35", GridLine = "#2E3544",
            BtnTop = "#353E4F", BtnBottom = "#2D3544", BtnHoverTop = "#414B5F", BtnHoverBottom = "#374052", ScrollThumb = "#4E5A70"
        }
    };

    public static readonly IReadOnlyList<AccentPreset> Accents = new List<AccentPreset>
    {
        new() { Id = "default", Name = "Theme",   SwatchHex = "#60CDFF" },
        new() { Id = "system",  Name = "Windows", SwatchHex = "#60CDFF" },
        new() { Id = "sky",     Name = "Sky",     SwatchHex = "#60CDFF", AccentHex = "#60CDFF", HoverHex = "#7BD7FF", ForegroundHex = "#081219" },
        new() { Id = "mono",    Name = "Mono",    SwatchHex = "#F4F4F5", AccentHex = "#FFFFFF", HoverHex = "#E4E4E7", ForegroundHex = "#000000" },
        new() { Id = "violet",  Name = "Violet",  SwatchHex = "#A78BFA", AccentHex = "#A78BFA", HoverHex = "#C4B5FD", ForegroundHex = "#120A24" },
        new() { Id = "emerald", Name = "Emerald", SwatchHex = "#34D399", AccentHex = "#34D399", HoverHex = "#6EE7B7", ForegroundHex = "#041A12" },
        new() { Id = "amber",   Name = "Amber",   SwatchHex = "#F0A64A", AccentHex = "#F0A64A", HoverHex = "#F5BC70", ForegroundHex = "#1A1103" },
        new() { Id = "rose",    Name = "Rose",    SwatchHex = "#FB7185", AccentHex = "#FB7185", HoverHex = "#FDA4AF", ForegroundHex = "#24060D" }
    };

    public static readonly IReadOnlyList<FontPreset> Fonts = new List<FontPreset>
    {
        new() { Id = "calsans", Name = "Cal Sans UI", FamilyUri = "pack://application:,,,/Assets/Fonts/#Cal Sans Text UI" },
        new() { Id = "inter",   Name = "Inter",       FamilyUri = "pack://application:,,,/Assets/Fonts/#Inter" },
        new() { Id = "segoe",   Name = "Segoe UI",    FamilyUri = "Segoe UI Variable Text, Segoe UI Variable, Segoe UI" }
    };

    public static ThemePalette GetTheme(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return Themes[0];
        // Graceful migration aliases from earlier versions
        string mapped = id.ToLowerInvariant() switch
        {
            "daylight" => "fluent-light",
            "midnight" => "ink",
            "tokyo" => "ink",
            "dracula" => "catppuccin",
            "carbon-amber" => "charcoal",
            _ => id
        };
        return Themes.FirstOrDefault(t => t.Id.Equals(mapped, StringComparison.OrdinalIgnoreCase)) ?? Themes[0];
    }

    public static AccentPreset GetAccent(string? id)
    {
        if (string.IsNullOrWhiteSpace(id)) return Accents[0];
        string mapped = id.ToLowerInvariant() switch
        {
            "blue" => "sky",
            "cyan" => "sky",
            _ => id
        };
        return Accents.FirstOrDefault(a => a.Id.Equals(mapped, StringComparison.OrdinalIgnoreCase)) ?? Accents[0];
    }

    public static FontPreset GetFont(string? id) =>
        Fonts.FirstOrDefault(f => f.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) ?? Fonts[0];

    /// <summary>
    /// Reads Windows' current Fluent accent shade (Light2 on dark themes, Dark1 on light themes) from the registry.
    /// </summary>
    public static Color ReadWindowsSystemAccent(bool isLight)
    {
        try
        {
            using var key = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Explorer\Accent");
            if (key?.GetValue("AccentPalette") is byte[] pal && pal.Length >= 32)
            {
                // AccentPalette stores 8 RGBA colors: [0]=Light3, [1]=Light2, [2]=Light1, [3]=Base, [4]=Dark1, [5]=Dark2
                int idx = isLight ? 4 : 1;
                int off = idx * 4;
                return Color.FromRgb(pal[off], pal[off + 1], pal[off + 2]);
            }
        }
        catch { }

        try
        {
            using var dwm = Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\DWM");
            if (dwm?.GetValue("AccentColor") is int abgr)
            {
                byte r = (byte)(abgr & 0xFF);
                byte g = (byte)((abgr >> 8) & 0xFF);
                byte b = (byte)((abgr >> 16) & 0xFF);
                return Color.FromRgb(r, g, b);
            }
        }
        catch { }

        return ParseColor(isLight ? "#005FB8" : "#60CDFF");
    }

    public static string GetWindowsAccentHex(bool isLight)
    {
        var c = ReadWindowsSystemAccent(isLight);
        return $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    }

    public static void Apply(AppSettings settings)
    {
        var app = Application.Current;
        if (app == null) return;

        var t = GetTheme(settings.ThemeId);
        var acc = GetAccent(settings.AccentId);
        var font = GetFont(settings.UiFontId);
        IsCurrentThemeDark = !t.IsLight;

        Color accentColor;
        Color accentHoverColor;
        Color accentFgColor;

        if (acc.Id == "system")
        {
            accentColor = ReadWindowsSystemAccent(t.IsLight);
            accentHoverColor = ShiftContrast(accentColor, t.IsLight ? 16 : 22);
            accentFgColor = ComputeContrastingForeground(accentColor);
        }
        else if (t.IsLight && acc.Id == "mono")
        {
            accentColor = ParseColor("#141414");
            accentHoverColor = ParseColor("#2B2B2B");
            accentFgColor = ParseColor("#FFFFFF");
        }
        else if (t.IsLight && acc.Id == "sky")
        {
            accentColor = ParseColor("#005FB8");
            accentHoverColor = ParseColor("#006FD6");
            accentFgColor = ParseColor("#FFFFFF");
        }
        else
        {
            accentColor = ParseColor(acc.AccentHex ?? t.Accent);
            accentHoverColor = ParseColor(acc.HoverHex ?? t.AccentHover);
            accentFgColor = ParseColor(acc.ForegroundHex ?? t.AccentForeground);
        }

        Color hairline = ParseColor(t.BorderHairline);
        Color subtle = ParseColor(t.BorderSubtle);
        Color strong = ParseColor(t.BorderStrong);

        if (settings.BorderContrast == BorderContrast.High)
        {
            hairline = ShiftContrast(hairline, t.IsLight ? -26 : 26);
            subtle = ShiftContrast(subtle, t.IsLight ? -30 : 32);
            strong = ShiftContrast(strong, t.IsLight ? -34 : 38);
        }
        else if (settings.BorderContrast == BorderContrast.Subtle)
        {
            hairline = ShiftContrast(hairline, t.IsLight ? 10 : -8);
            subtle = ShiftContrast(subtle, t.IsLight ? 10 : -8);
        }

        var res = app.Resources;
        res["FontSans"] = new FontFamily(font.FamilyUri);

        SetBrush(res, "AmoledBlackBrush", t.WindowBg);
        SetBrush(res, "SidebarBgBrush", t.SidebarBg);
        SetBrush(res, "ContentCanvasBrush", t.ContentCanvas);
        SetBrush(res, "Surface0Brush", t.Surface0);
        SetBrush(res, "Surface1Brush", t.Surface1);
        SetBrush(res, "Surface2Brush", t.Surface2);
        SetBrush(res, "Surface3Brush", t.Surface3);
        SetBrush(res, "PopupBgBrush", t.PopupBg);

        res["BorderHairlineBrush"] = FrozenBrush(hairline);
        res["BorderSubtleBrush"] = FrozenBrush(subtle);
        res["BorderStrongBrush"] = FrozenBrush(strong);

        SetBrush(res, "PureWhiteBrush", t.TextStrong);
        SetBrush(res, "TextPrimaryBrush", t.TextPrimary);
        SetBrush(res, "TextSecondaryBrush", t.TextSecondary);
        SetBrush(res, "TextMutedBrush", t.TextMuted);
        SetBrush(res, "TextPlaceholderBrush", t.TextPlaceholder);

        res["AccentBrush"] = FrozenBrush(accentColor);
        res["AccentHoverBrush"] = FrozenBrush(accentHoverColor);
        res["AccentForegroundBrush"] = FrozenBrush(accentFgColor);

        SetBrush(res, "NavActiveBgBrush", t.NavActiveBg);
        SetBrush(res, "NavHoverBgBrush", t.NavHoverBg);
        SetBrush(res, "RowHoverBgBrush", t.RowHoverBg);
        SetBrush(res, "RowSelectedBgBrush", t.RowSelectedBg);
        SetBrush(res, "GridHeaderBgBrush", t.GridHeaderBg);
        SetBrush(res, "GridLineBrush", t.GridLine);
        SetBrush(res, "ScrollThumbBrush", t.ScrollThumb);

        // Theme-aware semantic & icon tokens (calibrated for both Dark & Light WCAG AA parity)
        if (t.IsLight)
        {
            SetBrush(res, "StatusOkBrush", "#15803D");
            SetBrush(res, "StatusWarnBrush", "#B45309");
            SetBrush(res, "StatusDangerBrush", "#C42B1C");

            SetBrush(res, "WarningBgBrush", "#FFF7E6");
            SetBrush(res, "WarningBorderBrush", "#E5B95C");
            SetBrush(res, "WarningTextBrush", "#9A5B00");

            SetBrush(res, "DangerBgBrush", "#FEF2F2");
            SetBrush(res, "DangerBorderBrush", "#F2B5B5");
            SetBrush(res, "DangerTextBrush", "#B91C1C");

            SetBrush(res, "SuccessBgBrush", "#ECFDF5");
            SetBrush(res, "SuccessBorderBrush", "#86EFAC");
            SetBrush(res, "SuccessTextBrush", "#15803D");

            SetBrush(res, "FolderFillBrush", "#FCE7B2");
            SetBrush(res, "FolderStrokeBrush", "#B87A14");
            res["ArchiveIconStrokeBrush"] = FrozenBrush(accentColor);
            SetBrush(res, "ScrimBgBrush", "#D8F3F3F3");
        }
        else
        {
            SetBrush(res, "StatusOkBrush", "#22C55E");
            SetBrush(res, "StatusWarnBrush", "#F59E0B");
            SetBrush(res, "StatusDangerBrush", "#EF4444");

            SetBrush(res, "WarningBgBrush", "#291E0B");
            SetBrush(res, "WarningBorderBrush", "#6B4B16");
            SetBrush(res, "WarningTextBrush", "#F5B841");

            SetBrush(res, "DangerBgBrush", "#2B1113");
            SetBrush(res, "DangerBorderBrush", "#6E252B");
            SetBrush(res, "DangerTextBrush", "#FCA5A5");

            SetBrush(res, "SuccessBgBrush", "#0E2618");
            SetBrush(res, "SuccessBorderBrush", "#1F633C");
            SetBrush(res, "SuccessTextBrush", "#4ADE80");

            SetBrush(res, "FolderFillBrush", "#3A2D15");
            SetBrush(res, "FolderStrokeBrush", "#EBB64B");
            res["ArchiveIconStrokeBrush"] = FrozenBrush(accentColor);
            SetBrush(res, "ScrimBgBrush", "#D4141414");
        }

        var richBtn = new LinearGradientBrush(ParseColor(t.BtnTop), ParseColor(t.BtnBottom), 90);
        richBtn.Freeze();
        res["RichBtnBg"] = richBtn;

        var richHover = new LinearGradientBrush(ParseColor(t.BtnHoverTop), ParseColor(t.BtnHoverBottom), 90);
        richHover.Freeze();
        res["RichBtnHoverBg"] = richHover;

        var primaryBtn = new LinearGradientBrush(accentColor, ShiftContrast(accentColor, t.IsLight ? 10 : -12), 90);
        primaryBtn.Freeze();
        res["WhiteBtnBg"] = primaryBtn;

        // Density metrics
        double rowHeight = settings.UiDensity switch
        {
            UiDensity.Compact => 33.0,
            UiDensity.Spacious => 44.0,
            _ => 38.0
        };
        Thickness cardPad = settings.UiDensity switch
        {
            UiDensity.Compact => new Thickness(14),
            UiDensity.Spacious => new Thickness(22),
            _ => new Thickness(18)
        };
        res["AppRowHeight"] = rowHeight;
        res["AppCardPadding"] = cardPad;

        // Corner radii (SwiftUI-soft defaults)
        var (cardR, ctrlR, smallR) = settings.CornerStyle switch
        {
            CornerStyle.Sharp => (4.0, 3.0, 2.0),
            CornerStyle.Soft => (16.0, 11.0, 8.0),
            _ => (11.0, 8.0, 6.0)
        };
        res["CardCornerRadius"] = new CornerRadius(cardR);
        res["ControlCornerRadius"] = new CornerRadius(ctrlR);
        res["SmallCornerRadius"] = new CornerRadius(smallR);

        // Font scale (90 / 100 / 110 / 120)
        double scale = Math.Clamp(settings.FontScalePercent, 90, 120) / 100.0;
        res["UiFontSize"] = Math.Round(13.0 * scale, 1);
        res["UiFontSmall"] = Math.Round(12.0 * scale, 1);
        res["UiFontMono"] = Math.Round(12.0 * scale, 1);

        // Sync DWM dark/light frame across all open windows
        foreach (Window win in app.Windows)
        {
            try { DwmHelper.ApplyDarkRoundedWindow(win, isDark: !t.IsLight); } catch { }
        }
    }

    public static double ContrastRatio(string hexA, string hexB)
    {
        static double RelativeLuminance(Color c)
        {
            static double Chan(byte b)
            {
                double s = b / 255.0;
                return s <= 0.03928 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Chan(c.R) + 0.7152 * Chan(c.G) + 0.0722 * Chan(c.B);
        }

        double l1 = RelativeLuminance(ParseColor(hexA));
        double l2 = RelativeLuminance(ParseColor(hexB));
        double hi = Math.Max(l1, l2);
        double lo = Math.Min(l1, l2);
        return (hi + 0.05) / (lo + 0.05);
    }

    private static Color ComputeContrastingForeground(Color bg)
    {
        // Relative luminance per WCAG 2.1
        double lum = (0.2126 * bg.R + 0.7152 * bg.G + 0.0722 * bg.B) / 255.0;
        return lum > 0.52 ? Color.FromRgb(10, 14, 18) : Color.FromRgb(255, 255, 255);
    }

    private static void SetBrush(ResourceDictionary res, string key, string hex) =>
        res[key] = FrozenBrush(ParseColor(hex));

    private static SolidColorBrush FrozenBrush(Color c)
    {
        var b = new SolidColorBrush(c);
        b.Freeze();
        return b;
    }

    private static Color ParseColor(string hex) => (Color)ColorConverter.ConvertFromString(hex);

    private static Color ShiftContrast(Color c, int delta)
    {
        byte Clamp(int v) => (byte)Math.Clamp(v, 0, 255);
        return Color.FromArgb(c.A, Clamp(c.R + delta), Clamp(c.G + delta), Clamp(c.B + delta));
    }
}
