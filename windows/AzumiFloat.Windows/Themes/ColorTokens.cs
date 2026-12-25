using System.Windows;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;

namespace AzumiFloat.Windows;

internal static class ColorTokens
{
    public const string BgPrimary = "#17191C";
    public const string BgSecondary = "#22252A";
    public const string BgHover = "#2A2E35";
    public const string Border = "#30343B";
    public const string TextPrimary = "#E1E4EA";
    public const string TextSecondary = "#9298A3";
    public const string PriorityHigh = "#D47A79";
    public const string PriorityMedium = "#C6A66C";
    public const string PriorityLow = "#727D8B";
    public const string SyncOnline = "#6DA982";
    public const string SyncPending = "#C6A66C";
    public const string SyncOffline = "#727D8B";
}

public static class BrushHelper
{
    private static readonly Dictionary<string, SolidColorBrush> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static SolidColorBrush Get(string hex)
    {
        if (Cache.TryGetValue(hex, out var brush)) return brush;
        try
        {
            var color = (Color)ColorConverter.ConvertFromString(hex);
            brush = new SolidColorBrush(color);
            brush.Freeze();
            Cache[hex] = brush;
            return brush;
        }
        catch
        {
            var fallback = new SolidColorBrush(Color.FromRgb(0x72, 0x7D, 0x8B));
            fallback.Freeze();
            return fallback;
        }
    }
}
