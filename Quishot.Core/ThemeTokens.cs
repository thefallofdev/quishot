namespace Quishot;

// Single source of truth for Quishot's xenap Black design language across
// Windows (WPF) and macOS / preview (Avalonia).
internal static class ThemeTokens
{
    // Surfaces (true black with quiet stepped elevations)
    internal const string Bg = "#000000";
    internal const string SurfaceSunk = "#050506";
    internal const string GroupSurface = "#040405";
    internal const string Track = "#0A0A0C";
    internal const string Field = "#0C0C0E";
    internal const string Raised = "#111113";
    internal const string SelectedTile = "#141418";
    internal const string HoverFill = "#17171A";
    internal const string Active = "#24242A";

    // Lines & translucent washes (#AARRGGBB for WPF and Avalonia)
    internal const string Edge = "#1C1C1F";
    internal const string FloatLine = "#40FFFFFF";
    internal const string SelectedTileBorder = "#38FFFFFF";
    internal const string GhostBorder = "#2EFFFFFF";
    internal const string HoverWash = "#12FFFFFF";
    internal const string PressedWash = "#22000000";
    internal const string MenuSelected = "#1CFFFFFF";
    internal const string MeterTrack = "#1FFFFFFF";
    internal const string RuleSubtle = "#14FFFFFF";

    // Text & icons
    internal const string Text = "#EEEEF1";
    internal const string TextStrong = "#F3F3F5";
    internal const string Muted = "#A5A5AE";
    internal const string Section = "#898992";
    internal const string Icon = "#B8BFCC";
    internal const string ScopeIdle = "#9E9EA8";
    internal const string ScopeBack = "#6B6B75";
    internal const string ReturnOnIce = "#5A5E69";

    // Primary monochrome accent & switches
    internal const string Ice = "#DEDEE4";
    internal const string IceHover = "#ECECF0";
    internal const string OnIce = "#11151C";
    internal const string SwitchOff = "#3D3D45";
    internal const string SwitchKnobOn = "#0B0B0D";
    internal const string SwitchKnobOff = "#EEEEF1";

    // Semantic colors only (never decorative)
    internal const string Amber = "#EFBE79";
    internal const string Green = "#41B692";
    internal const string Red = "#FF777A";
    internal const string Working = "#6AA6FF";
    internal const string ErrorSurface = "#1F1113";
    internal const string ErrorBorder = "#45FF777A";

    // Selection overlay & pinned screenshots
    internal const string ScrimRegion = "#75000000";
    internal const string ScrimWindow = "#85000000";
    internal const string WindowFill = "#0DFFFFFF";
    internal const string WindowEdge = "#A5000000";
    internal const string HudBg = "#F2000000";
    internal const string PinCloseBg = "#E6000000";

    // Radii
    internal const double RadiusPanel = 14;
    internal const double RadiusCompact = 12;
    internal const double RadiusGroup = 11;
    internal const double RadiusSegment = 10;
    internal const double RadiusTile = 9;
    internal const double RadiusControl = 8;
    internal const double RadiusRow = 7;

    // Motion (Glide, milliseconds)
    internal const int PressMs = 100;
    internal const int ColorMs = 125;
    internal const int SwitchMs = 150;
    internal const int ReleaseMs = 160;
    internal const int PanelMs = 180;
    internal const double PressScale = 0.97;
}
