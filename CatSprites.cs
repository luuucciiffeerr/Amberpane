using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Amberpane;

/// <summary>
/// Loads the pixel cat's sheet and hands out frames.
///
/// The art lives in <c>assets/cat/*.txt</c> and is built into <c>assets/cat/cat.png</c> by
/// <c>tools/sprites/build-sprites.ps1</c>; the PNG is embedded as a WPF resource so it
/// survives a single-file publish (a file on disk next to the exe would not).
///
/// Scaling is an integer multiple of the source pixels, chosen from the DPI, so a pixel is
/// always a square block of real pixels instead of a blurred one - the difference between
/// a cat and a smudge at 125 %.
/// </summary>
public static class CatSprites
{
    public const int FrameSize = 24;
    private const string SheetUri = "pack://application:,,,/assets/cat/cat.png";

    private static BitmapSource? _sheet;
    private static readonly Dictionary<string, BitmapSource[]> _cache = new();

    /// <summary>Whole pixels per art pixel: 1 at 100 %, 2 at 125 % and 150 %, and so on.</summary>
    public static int ScaleFor(double dpiScale, int userScale = 1)
    {
        if (dpiScale <= 0) dpiScale = 1;
        if (userScale < 1) userScale = 1;
        if (userScale > 4) userScale = 4;
        int device = Math.Max(1, (int)Math.Ceiling(dpiScale));
        return device * userScale;
    }

    /// <summary>The frames of one state, in order. Walk is drawn left-facing and mirrored.</summary>
    public static BitmapSource[] Frames(CatState state)
    {
        string key = state.ToString();
        if (_cache.TryGetValue(key, out var hit)) return hit;

        var sheet = Load();
        int count = CatAnimation.Frames(state);
        // The sheet lays states out in rows (sit, walk, sleep) and frames in columns.
        int row = state switch { CatState.Sit => 0, CatState.Walk => 1, _ => 2 };
        var frames = new BitmapSource[count];
        for (int i = 0; i < count; i++)
        {
            var crop = new CroppedBitmap(sheet, new Int32Rect(
                1 + i * (FrameSize + 1), 1 + row * (FrameSize + 1), FrameSize, FrameSize));
            crop.Freeze();
            frames[i] = crop;
        }
        _cache[key] = frames;
        return frames;
    }

    private static BitmapSource Load()
    {
        if (_sheet is not null) return _sheet;
        var image = new BitmapImage();
        image.BeginInit();
        image.UriSource = new Uri(SheetUri, UriKind.Absolute);
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.EndInit();
        image.Freeze();
        _sheet = image;
        return _sheet;
    }
}
