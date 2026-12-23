using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace Daikon.Capture;

/// <summary>
/// A copy of one monitor, taken before the context menu opens and covers the picture. It stays in memory,
/// and is dropped as soon as the click turns out not to be on a picture.
/// </summary>
internal sealed class ScreenFrame : IDisposable
{
    private const uint CopySource = 0x00CC0020;
    private readonly Native.RECT _bounds;
    private IntPtr _bitmap;

    private ScreenFrame(IntPtr bitmap, Native.RECT bounds)
    {
        _bitmap = bitmap;
        _bounds = bounds;
    }

    public static ScreenFrame? Take(Native.RECT bounds)
    {
        var bitmap = Copy(IntPtr.Zero, bounds.Left, bounds.Top, bounds.Width, bounds.Height);
        return bitmap == IntPtr.Zero ? null : new ScreenFrame(bitmap, bounds);
    }

    public BitmapSource? Crop(Native.RECT area)
    {
        area = area.Intersect(_bounds);
        if (_bitmap == IntPtr.Zero || area.Width <= 0 || area.Height <= 0)
        {
            return null;
        }

        var part = Copy(_bitmap, area.Left - _bounds.Left, area.Top - _bounds.Top, area.Width, area.Height);
        if (part == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var image = Imaging.CreateBitmapSourceFromHBitmap(
                part, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            image.Freeze();
            return image;
        }
        finally
        {
            Native.DeleteObject(part);
        }
    }

    public void Dispose()
    {
        if (_bitmap != IntPtr.Zero)
        {
            Native.DeleteObject(_bitmap);
            _bitmap = IntPtr.Zero;
        }
    }

    /// <summary>Copies an area of a bitmap, or of the screen when the bitmap is zero.</summary>
    private static IntPtr Copy(IntPtr from, int x, int y, int width, int height)
    {
        var screen = Native.GetDC(IntPtr.Zero);
        var target = Native.CreateCompatibleDC(screen);
        var source = from == IntPtr.Zero ? screen : Native.CreateCompatibleDC(screen);
        var result = Native.CreateCompatibleBitmap(screen, width, height);
        var oldTarget = Native.SelectObject(target, result);
        var oldSource = from == IntPtr.Zero ? IntPtr.Zero : Native.SelectObject(source, from);
        try
        {
            if (Native.BitBlt(target, 0, 0, width, height, source, x, y, CopySource))
            {
                return result;
            }

            Native.SelectObject(target, oldTarget);
            Native.DeleteObject(result);
            return IntPtr.Zero;
        }
        finally
        {
            Native.SelectObject(target, oldTarget);
            Native.DeleteDC(target);
            if (from != IntPtr.Zero)
            {
                Native.SelectObject(source, oldSource);
                Native.DeleteDC(source);
            }

            _ = Native.ReleaseDC(IntPtr.Zero, screen);
        }
    }
}
