using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Daikon.Capture;

namespace Daikon;

/// <summary>Picture helpers. Everything returned is frozen, so it can cross threads.</summary>
public static class Images
{
    /// <summary>Longest side of a stored picture. Sharp when opened, without keeping huge originals.</summary>
    public const int StoredSize = 2000;

    private static readonly HashSet<string> PictureExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".jfif", ".gif", ".bmp", ".webp", ".tif", ".tiff", ".heic", ".avif", ".ico",
    };

    public static bool IsPicture(string path) => PictureExtensions.Contains(Path.GetExtension(path));

    public static BitmapSource Load(string path) => Decode(File.ReadAllBytes(path));

    public static BitmapSource Decode(byte[] data)
    {
        using var stream = new MemoryStream(data);
        var frame = BitmapFrame.Create(stream, BitmapCreateOptions.None, BitmapCacheOption.OnLoad);
        frame.Freeze();
        return frame;
    }

    /// <summary>Small version for lists; decodes straight to the wanted height.</summary>
    public static BitmapSource LoadThumbnail(string path, int height)
    {
        var image = new BitmapImage();
        image.BeginInit();
        image.CacheOption = BitmapCacheOption.OnLoad;
        image.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
        image.DecodePixelHeight = height;
        image.UriSource = new Uri(path);
        image.EndInit();
        image.Freeze();
        return image;
    }

    public static BitmapSource FitWithin(BitmapSource source, int width, int height)
    {
        var scale = Math.Min((double)width / source.PixelWidth, (double)height / source.PixelHeight);
        if (scale >= 1)
        {
            return source;
        }

        var scaled = new CachedBitmap(
            new TransformedBitmap(source, new ScaleTransform(scale, scale)),
            BitmapCreateOptions.None,
            BitmapCacheOption.OnLoad);
        scaled.Freeze();
        return scaled;
    }

    public static byte[] ToPng(BitmapSource source)
    {
        // Rebuild the frame: it drops metadata such as a photo's location, and embedded thumbnails.
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(source, null, null, null));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        return stream.ToArray();
    }

    /// <summary>The preview Explorer would show for a file or folder: a thumbnail, or else its icon.</summary>
    public static BitmapSource? ShellThumbnail(string path, int size)
    {
        var id = typeof(Native.IShellItemImageFactory).GUID;
        if (Native.SHCreateItemFromParsingName(path, IntPtr.Zero, id, out var factory) != 0)
        {
            return null;
        }

        var bitmap = IntPtr.Zero;
        try
        {
            const int biggerSizeOk = 0x1;
            if (factory.GetImage(new Native.SIZE { Width = size, Height = size }, biggerSizeOk, out bitmap) != 0)
            {
                return null;
            }

            return FromShellBitmap(bitmap);
        }
        finally
        {
            if (bitmap != IntPtr.Zero)
            {
                Native.DeleteObject(bitmap);
            }

            Marshal.ReleaseComObject(factory);
        }
    }

    /// <summary>Copies the pixels by hand, because the framework's converter loses transparency.</summary>
    private static BitmapSource FromShellBitmap(IntPtr handle)
    {
        var size = Marshal.SizeOf<Native.DIBSECTION>();
        if (Native.GetObject(handle, size, out var info) != size
            || info.Bitmap.BitsPixel != 32 || info.Bitmap.Bits == IntPtr.Zero)
        {
            var plain = Imaging.CreateBitmapSourceFromHBitmap(
                handle, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            plain.Freeze();
            return plain;
        }

        var (stride, height) = (info.Bitmap.WidthBytes, info.Bitmap.Height);
        var pixels = new byte[stride * height];
        var bottomUp = info.HeaderHeight > 0;
        for (var y = 0; y < height; y++)
        {
            var row = bottomUp ? height - 1 - y : y;
            Marshal.Copy(info.Bitmap.Bits + (row * stride), pixels, y * stride, stride);
        }

        var hasAlpha = false;
        for (var i = 3; i < pixels.Length && !hasAlpha; i += 4)
        {
            hasAlpha = pixels[i] != 0;
        }

        var image = BitmapSource.Create(
            info.Bitmap.Width, height, 96, 96, hasAlpha ? PixelFormats.Pbgra32 : PixelFormats.Bgr32, null, pixels, stride);
        image.Freeze();
        return image;
    }
}
