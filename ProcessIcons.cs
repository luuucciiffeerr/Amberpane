using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Amberpane;

/// <summary>
/// Exe icons for the process tables. Extraction costs a few ms, so each path is
/// resolved once and the frozen bitmap is reused by every row that shares it.
/// </summary>
internal static class ProcessIcons
{
    private static readonly Dictionary<string, ImageSource?> Cache = new(StringComparer.OrdinalIgnoreCase);

    public static ImageSource? For(string? exePath)
    {
        if (string.IsNullOrWhiteSpace(exePath)) return null;
        if (Cache.TryGetValue(exePath, out var cached)) return cached;

        ImageSource? image = null;
        try
        {
            using var icon = System.Drawing.Icon.ExtractAssociatedIcon(exePath);
            if (icon != null)
            {
                var bmp = Imaging.CreateBitmapSourceFromHIcon(
                    icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                bmp.Freeze();
                image = bmp;
            }
        }
        catch { }

        Cache[exePath] = image;
        return image;
    }
}
