using System.Windows;
using System.Windows.Media;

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
    public string Id { get; init; } = "amoled";
    public string Name { get; init; } = "AMOLED Pure Black";
    public string Description { get; init; } = "True #000000 OLED black with crisp monochrome contrast";
    public bool IsLight { get; init; }

    public string WindowBg { get; init; } = "#000000";
    public string SidebarBg { get; init; } = "#050506";
    public string Surface0 { get; init; } = "#050506";
    public string Surface1 { get; init; } = "#0B0B0D";
    public string Surface2 { get; init; } = "#121216";
    public string Surface3 { get; init; } = "#1A1A1F";
    public string PopupBg { get; init; } = "#0A0A0E";

    public string BorderHairline { get; init; } = "#1C1C21";
    public string BorderSubtle { get; init; } = "#27272E";
    public string BorderStrong { get; init; } = "#3F3F48";

    public string TextPrimary { get; init; } = "#F1F1F4";
    public string TextStrong { get; init; } = "#FFFFFF";
    public string TextSecondary { get; init; } = "#A1A1AA";
    public string TextMuted { get; init; } = "#878792";
    public string TextPlaceholder { get; init; } = "#6E6E7A";

    public string Accent { get; init; } = "#FFFFFF";
    public string AccentHover { get; init; } = "#E4E4E7";
    public string AccentForeground { get; init; } = "#000000";

    public string NavActiveBg { get; init; } = "#16161C";
    public string NavHoverBg { get; init; } = "#111115";
    public string RowHoverBg { get; init; } = "#101015";
    public string RowSelectedBg { get; init; } = "#1D1D25";
    public string GridHeaderBg { get; init; } = "#0B0B0E";
    public string GridLine { get; init; } = "#15151A";

    public string BtnTop { get; init; } = "#1C1C21";
    public string BtnBottom { get; init; } = "#111114";
    public string BtnHoverTop { get; init; } = "#28282F";
    public string BtnHoverBottom { get; init; } = "#18181D";
    public string ScrollThumb { get; init; } = "#27272F";
}

public sealed class AccentPreset
{
    public string Id { get; init; } = "default";
    public string Name { get; init; } = "Theme Default";
    public string SwatchHex { get; init; } = "#FFFFFF";
    public string? AccentHex { get; init; }
    public string? HoverHex { get; init; }
    public string? ForegroundHex { get; init; }
}

/// <summary>
/// Live hot-swappable Theme, Accent, Density, Corner, Border Contrast & Font Scale engine.
/// Updates Application.Current.Resources DynamicResources instantaneously with zero restart.
/// </summary>
public static class ThemeManager
{
    public static readonly IReadOnlyList<ThemePalette> Themes = new List<ThemePalette>
    {
        new()
        {
            Id = "amoled",
            Name = "AMOLED Pure Black",
            Description = "True #000000 OLED dark",
            WindowBg = "#000000", SidebarBg = "#050506",
            Surface0 = "#050506", Surface1 = "#0B0B0D", Surface2 = "#121216", Surface3 = "#1A1A1F", PopupBg = "#0A0A0E",
            BorderHairline = "#1E1E24", BorderSubtle = "#2B2B33", BorderStrong = "#454552",
            TextPrimary = "#F3F3F6", TextStrong = "#FFFFFF", TextSecondary = "#B8B8C2", TextMuted = "#9E9EAA", TextPlaceholder = "#868694",
            Accent = "#FFFFFF", AccentHover = "#E4E4E7", AccentForeground = "#000000",
            NavActiveBg = "#16161C", NavHoverBg = "#111115", RowHoverBg = "#101015", RowSelectedBg = "#1D1D25",
            GridHeaderBg = "#0B0B0E", GridLine = "#16161C",
            BtnTop = "#1C1C21", BtnBottom = "#111114", BtnHoverTop = "#28282F", BtnHoverBottom = "#18181D", ScrollThumb = "#2E2E38"
        },
        new()
        {
            Id = "midnight",
            Name = "Midnight Slate",
            Description = "Deep charcoal navy",
            WindowBg = "#0B0E14", SidebarBg = "#0F131B",
            Surface0 = "#0E1219", Surface1 = "#141923", Surface2 = "#1B2230", Surface3 = "#232B3C", PopupBg = "#121722",
            BorderHairline = "#212A3A", BorderSubtle = "#2F3A4F", BorderStrong = "#4A5A78",
            TextPrimary = "#EDF2F7", TextStrong = "#FFFFFF", TextSecondary = "#B0BCD0", TextMuted = "#94A3B8", TextPlaceholder = "#7C8BA1",
            Accent = "#60A5FA", AccentHover = "#93C5FD", AccentForeground = "#07101E",
            NavActiveBg = "#1A2232", NavHoverBg = "#151B27", RowHoverBg = "#141B26", RowSelectedBg = "#1F2A3E",
            GridHeaderBg = "#121720", GridLine = "#1A2130",
            BtnTop = "#1F2738", BtnBottom = "#161C29", BtnHoverTop = "#2A354C", BtnHoverBottom = "#1E2638", ScrollThumb = "#33415A"
        },
        new()
        {
            Id = "tokyo",
            Name = "Tokyo Night",
            Description = "Indigo storm & periwinkle",
            WindowBg = "#13141C", SidebarBg = "#161722",
            Surface0 = "#151621", Surface1 = "#1B1D2B", Surface2 = "#232638", Surface3 = "#2C3047", PopupBg = "#181A26",
            BorderHairline = "#272B40", BorderSubtle = "#363C57", BorderStrong = "#525B82",
            TextPrimary = "#D5DDFC", TextStrong = "#F2F5FF", TextSecondary = "#B0BBE0", TextMuted = "#949FC4", TextPlaceholder = "#7B85AB",
            Accent = "#7AA2F7", AccentHover = "#9AB8FA", AccentForeground = "#0F1220",
            NavActiveBg = "#24283B", NavHoverBg = "#1E2132", RowHoverBg = "#1E2030", RowSelectedBg = "#2A304A",
            GridHeaderBg = "#191B28", GridLine = "#222538",
            BtnTop = "#282C42", BtnBottom = "#1E2133", BtnHoverTop = "#333954", BtnHoverBottom = "#262A40", ScrollThumb = "#3D4566"
        },
        new()
        {
            Id = "catppuccin",
            Name = "Catppuccin Mocha",
            Description = "Velvet espresso & mauve",
            WindowBg = "#11111B", SidebarBg = "#151521",
            Surface0 = "#141420", Surface1 = "#1B1B2A", Surface2 = "#242436", Surface3 = "#2F2F45", PopupBg = "#181825",
            BorderHairline = "#29293D", BorderSubtle = "#393954", BorderStrong = "#57577A",
            TextPrimary = "#DCE2F9", TextStrong = "#F7F8FF", TextSecondary = "#B8C0DC", TextMuted = "#9CA4C2", TextPlaceholder = "#838AA8",
            Accent = "#CBA6F7", AccentHover = "#DEC4FA", AccentForeground = "#11111B",
            NavActiveBg = "#252538", NavHoverBg = "#1E1E2E", RowHoverBg = "#1F1F30", RowSelectedBg = "#2E2B45",
            GridHeaderBg = "#181826", GridLine = "#232334",
            BtnTop = "#2A2A3E", BtnBottom = "#1F1F30", BtnHoverTop = "#363650", BtnHoverBottom = "#29293D", ScrollThumb = "#444463"
        },
        new()
        {
            Id = "nord",
            Name = "Nord Polar",
            Description = "Arctic slate & frost cyan",
            WindowBg = "#1D212A", SidebarBg = "#222731",
            Surface0 = "#212630", Surface1 = "#282E3A", Surface2 = "#303746", Surface3 = "#3A4254", PopupBg = "#252B36",
            BorderHairline = "#343D4E", BorderSubtle = "#434E63", BorderStrong = "#5D6B85",
            TextPrimary = "#ECEFF4", TextStrong = "#FFFFFF", TextSecondary = "#C7D0DE", TextMuted = "#A8B4C7", TextPlaceholder = "#8C99AD",
            Accent = "#88C0D0", AccentHover = "#A3D1DE", AccentForeground = "#1B222C",
            NavActiveBg = "#313847", NavHoverBg = "#2A303D", RowHoverBg = "#2B313F", RowSelectedBg = "#384254",
            GridHeaderBg = "#252B36", GridLine = "#2F3645",
            BtnTop = "#353D4D", BtnBottom = "#2A313E", BtnHoverTop = "#424B5E", BtnHoverBottom = "#343C4C", ScrollThumb = "#4E5A70"
        },
        new()
        {
            Id = "dracula",
            Name = "Dracula Velvet",
            Description = "Twilight obsidian & violet",
            WindowBg = "#16171F", SidebarBg = "#1B1C26",
            Surface0 = "#1A1B24", Surface1 = "#21222E", Surface2 = "#2A2C3B", Surface3 = "#34374A", PopupBg = "#1E1F2A",
            BorderHairline = "#2E3042", BorderSubtle = "#3E4159", BorderStrong = "#5C6180",
            TextPrimary = "#F4F4FA", TextStrong = "#FFFFFF", TextSecondary = "#C0C3D8", TextMuted = "#A0A4BD", TextPlaceholder = "#8488A3",
            Accent = "#BD93F9", AccentHover = "#D2B4FC", AccentForeground = "#16171F",
            NavActiveBg = "#2C2E40", NavHoverBg = "#242636", RowHoverBg = "#252736", RowSelectedBg = "#35374F",
            GridHeaderBg = "#1E202B", GridLine = "#282A38",
            BtnTop = "#2F3144", BtnBottom = "#242636", BtnHoverTop = "#3C3F57", BtnHoverBottom = "#2E3044", ScrollThumb = "#4B4F66"
        },
        new()
        {
            Id = "carbon-amber",
            Name = "Carbon Amber",
            Description = "Matte carbon & amber gold",
            WindowBg = "#090908", SidebarBg = "#0E0D0C",
            Surface0 = "#0D0C0B", Surface1 = "#141311", Surface2 = "#1D1B18", Surface3 = "#26231F", PopupBg = "#12110F",
            BorderHairline = "#262420", BorderSubtle = "#36322C", BorderStrong = "#544D43",
            TextPrimary = "#F5F1EC", TextStrong = "#FFFFFF", TextSecondary = "#C4BDB3", TextMuted = "#A8A095", TextPlaceholder = "#8C857B",
            Accent = "#F59E0B", AccentHover = "#FBBF24", AccentForeground = "#140E02",
            NavActiveBg = "#211D16", NavHoverBg = "#191713", RowHoverBg = "#181613", RowSelectedBg = "#292319",
            GridHeaderBg = "#12110F", GridLine = "#1F1D19",
            BtnTop = "#24211D", BtnBottom = "#181613", BtnHoverTop = "#302C26", BtnHoverBottom = "#211E1A", ScrollThumb = "#423C33"
        },
        new()
        {
            Id = "daylight",
            Name = "Crisp Daylight",
            Description = "High-contrast light mode",
            IsLight = true,
            WindowBg = "#F3F4F6", SidebarBg = "#FAFAFB",
            Surface0 = "#F6F7F9", Surface1 = "#FFFFFF", Surface2 = "#EEF0F4", Surface3 = "#E4E7EE", PopupBg = "#FFFFFF",
            BorderHairline = "#DFE3EC", BorderSubtle = "#CBD0DC", BorderStrong = "#8D95A5",
            TextPrimary = "#14171F", TextStrong = "#090B10", TextSecondary = "#3F4756", TextMuted = "#555E6E", TextPlaceholder = "#6B7280",
            Accent = "#111318", AccentHover = "#272B36", AccentForeground = "#FFFFFF",
            NavActiveBg = "#EAECEF", NavHoverBg = "#F0F2F5", RowHoverBg = "#F3F5F8", RowSelectedBg = "#E4E8F0",
            GridHeaderBg = "#F7F8FA", GridLine = "#ECEEF2",
            BtnTop = "#FFFFFF", BtnBottom = "#F3F4F6", BtnHoverTop = "#F9FAFB", BtnHoverBottom = "#E9ECF1", ScrollThumb = "#B8BFC9"
        }
    };

    public static readonly IReadOnlyList<AccentPreset> Accents = new List<AccentPreset>
    {
        new() { Id = "default", Name = "Default", SwatchHex = "#FFFFFF" },
        new() { Id = "mono",    Name = "Mono",    SwatchHex = "#F4F4F5", AccentHex = "#FFFFFF", HoverHex = "#E4E4E7", ForegroundHex = "#000000" },
        new() { Id = "blue",    Name = "Blue",    SwatchHex = "#3B82F6", AccentHex = "#3B82F6", HoverHex = "#60A5FA", ForegroundHex = "#FFFFFF" },
        new() { Id = "violet",  Name = "Violet",  SwatchHex = "#A855F7", AccentHex = "#A855F7", HoverHex = "#C084FC", ForegroundHex = "#FFFFFF" },
        new() { Id = "emerald", Name = "Emerald", SwatchHex = "#10B981", AccentHex = "#10B981", HoverHex = "#34D399", ForegroundHex = "#031A12" },
        new() { Id = "amber",   Name = "Amber",   SwatchHex = "#F59E0B", AccentHex = "#F59E0B", HoverHex = "#FBBF24", ForegroundHex = "#140E02" },
        new() { Id = "rose",    Name = "Rose",    SwatchHex = "#F43F5E", AccentHex = "#F43F5E", HoverHex = "#FB7185", ForegroundHex = "#FFFFFF" },
        new() { Id = "cyan",    Name = "Cyan",    SwatchHex = "#06B6D4", AccentHex = "#06B6D4", HoverHex = "#22D3EE", ForegroundHex = "#041A20" }
    };

    public static ThemePalette GetTheme(string? id) =>
        Themes.FirstOrDefault(t => t.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) ?? Themes[0];

    public static AccentPreset GetAccent(string? id) =>
        Accents.FirstOrDefault(a => a.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) ?? Accents[0];

    public static void Apply(AppSettings settings)
    {
        var app = Application.Current;
        if (app == null) return;

        var t = GetTheme(settings.ThemeId);
        var acc = GetAccent(settings.AccentId);

        string accentHex = acc.AccentHex ?? t.Accent;
        string accentHoverHex = acc.HoverHex ?? t.AccentHover;
        string accentFgHex = acc.ForegroundHex ?? t.AccentForeground;

        // Keep Monochrome accent legible on Light theme!
        if (t.IsLight && acc.Id == "mono")
        {
            accentHex = "#111318";
            accentHoverHex = "#272B36";
            accentFgHex = "#FFFFFF";
        }

        Color hairline = ParseColor(t.BorderHairline);
        Color subtle = ParseColor(t.BorderSubtle);
        Color strong = ParseColor(t.BorderStrong);

        if (settings.BorderContrast == BorderContrast.High)
        {
            hairline = ShiftContrast(hairline, t.IsLight ? -28 : 28);
            subtle = ShiftContrast(subtle, t.IsLight ? -32 : 34);
            strong = ShiftContrast(strong, t.IsLight ? -36 : 42);
        }
        else if (settings.BorderContrast == BorderContrast.Subtle)
        {
            hairline = ShiftContrast(hairline, t.IsLight ? 10 : -8);
            subtle = ShiftContrast(subtle, t.IsLight ? 10 : -8);
        }

        var res = app.Resources;
        SetBrush(res, "AmoledBlackBrush", t.WindowBg);
        SetBrush(res, "SidebarBgBrush", t.SidebarBg);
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

        SetBrush(res, "AccentBrush", accentHex);
        SetBrush(res, "AccentHoverBrush", accentHoverHex);
        SetBrush(res, "AccentForegroundBrush", accentFgHex);

        SetBrush(res, "NavActiveBgBrush", t.NavActiveBg);
        SetBrush(res, "NavHoverBgBrush", t.NavHoverBg);
        SetBrush(res, "RowHoverBgBrush", t.RowHoverBg);
        SetBrush(res, "RowSelectedBgBrush", t.RowSelectedBg);
        SetBrush(res, "GridHeaderBgBrush", t.GridHeaderBg);
        SetBrush(res, "GridLineBrush", t.GridLine);
        SetBrush(res, "ScrollThumbBrush", t.ScrollThumb);

        var richBtn = new LinearGradientBrush(ParseColor(t.BtnTop), ParseColor(t.BtnBottom), 90);
        richBtn.Freeze();
        res["RichBtnBg"] = richBtn;

        var richHover = new LinearGradientBrush(ParseColor(t.BtnHoverTop), ParseColor(t.BtnHoverBottom), 90);
        richHover.Freeze();
        res["RichBtnHoverBg"] = richHover;

        var primaryBtn = new LinearGradientBrush(ParseColor(accentHex), ShiftContrast(ParseColor(accentHex), t.IsLight ? 12 : -14), 90);
        primaryBtn.Freeze();
        res["WhiteBtnBg"] = primaryBtn;

        // Density metrics
        double rowHeight = settings.UiDensity switch
        {
            UiDensity.Compact => 32.0,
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

        // Corner radii
        var (cardR, ctrlR, smallR) = settings.CornerStyle switch
        {
            CornerStyle.Sharp => (4.0, 3.0, 2.0),
            CornerStyle.Soft => (16.0, 12.0, 8.0),
            _ => (12.0, 8.0, 6.0)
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
