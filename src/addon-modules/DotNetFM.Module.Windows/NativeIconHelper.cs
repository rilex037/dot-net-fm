using System;
using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;

namespace DotNetFM;

public static class NativeIconHelper
{
    private static readonly SemaphoreSlim ThumbnailGate = new(4, 4);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
    private static extern void SHCreateItemFromParsingName(
        string pszPath, IntPtr pbc, ref Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out object ppv);

    [ComImport]
    [Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig]
        int GetImage(SIZE size, SIIGBF flags, out IntPtr phbm);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE { public int cx, cy; }

    [Flags]
    private enum SIIGBF
    {
        ResizeToFit   = 0x00,
        BiggerSizeOk  = 0x01,
        IconOnly      = 0x04,
        ThumbnailOnly = 0x08,
    }

    [DllImport("gdi32.dll")] private static extern bool DeleteObject(IntPtr hObject);
    [DllImport("user32.dll")] private static extern bool DestroyIcon(IntPtr hIcon);

    private static Guid IID_IShellItemImageFactory = new("BCC18B79-BA16-442F-80C4-8A59C30C463B");

    [DllImport("shell32.dll", CharSet = CharSet.Auto)]
    private static extern IntPtr SHGetFileInfo(string pszPath, uint dwFileAttributes,
        ref SHFILEINFO psfi, uint cbSizeFileInfo, uint uFlags);

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct SHFILEINFO
    {
        public IntPtr hIcon;
        public int    iIcon;
        public uint   dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]  public string szTypeName;
    }

    private const uint SHGFI_ICON      = 0x0100;
    private const uint SHGFI_LARGEICON = 0x0000;

    private const uint SHGFI_USEFILEATTRIBUTES = 0x0010;
    private const uint FILE_ATTRIBUTE_DIRECTORY = 0x0010;
    private const uint FILE_ATTRIBUTE_NORMAL    = 0x0080;

    private static readonly ConcurrentDictionary<string, BitmapSource?> TypeIconCache = new(StringComparer.OrdinalIgnoreCase);

    // Types whose icon lives inside each individual file, so one icon per extension would be wrong.
    private static readonly HashSet<string> PerFileIconExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".exe", ".lnk", ".ico", ".url", ".scr", ".cur", ".ani", ".appref-ms", ".msc", ".cpl", ".pif",
    };

    public static BitmapSource? GetIconForFile(string filePath)
        => FetchIconViaShgfi(filePath);

    /// <summary>
    /// Type icon from the extension alone (SHGFI_USEFILEATTRIBUTES: the file is never touched), cached.
    /// First call per extension costs a shell lookup, every later call is a dictionary hit.
    /// </summary>
    public static BitmapSource? GetCachedTypeIcon(string path, bool isFolder)
    {
        if (string.IsNullOrEmpty(path) || path.StartsWith("::", StringComparison.Ordinal))
            return null;

        string key, probe;
        uint attrs;

        if (isFolder)
        {
            if (IsDriveRoot(path)) return null;
            key = "<dir>";
            probe = "folder";
            attrs = FILE_ATTRIBUTE_DIRECTORY;
        }
        else
        {
            string ext = System.IO.Path.GetExtension(path);
            if (PerFileIconExtensions.Contains(ext)) return null;
            key = ext;
            probe = "file" + ext;
            attrs = FILE_ATTRIBUTE_NORMAL;
        }

        if (TypeIconCache.TryGetValue(key, out var cached))
            return cached;

        BitmapSource? icon = null;
        var shfi = new SHFILEINFO();
        if (SHGetFileInfo(probe, attrs, ref shfi, (uint)Marshal.SizeOf(shfi),
                SHGFI_ICON | SHGFI_LARGEICON | SHGFI_USEFILEATTRIBUTES) != IntPtr.Zero
            && shfi.hIcon != IntPtr.Zero)
        {
            icon = IconToBitmapSource(shfi.hIcon);
        }

        TypeIconCache[key] = icon;
        return icon;
    }

    private static bool IsDriveRoot(string path)
        => path.Length is >= 2 and <= 3 && path[1] == ':';

    public static async Task<BitmapSource?> GetThumbnailAsync(string filePath, int requestedSize, CancellationToken cancellationToken = default)
    {
        await ThumbnailGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            cancellationToken.ThrowIfCancellationRequested();
            return await Task.Run(
                () => FetchFromImageFactory(filePath, requestedSize, SIIGBF.BiggerSizeOk | SIIGBF.ResizeToFit),
                cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            ThumbnailGate.Release();
        }
    }

    private static BitmapSource? FetchFromImageFactory(string path, int size, SIIGBF flags)
    {
        try
        {
            SHCreateItemFromParsingName(path, IntPtr.Zero, ref IID_IShellItemImageFactory, out var obj);
            if (obj is IShellItemImageFactory factory)
            {
                try
                {
                    int hr = factory.GetImage(new SIZE { cx = size, cy = size }, flags, out var hBitmap);
                    if (hr == 0 && hBitmap != IntPtr.Zero)
                    {
                        var bs = HBitmapToBitmapSource(hBitmap);
                        if (bs != null) return bs;
                    }
                }
                finally
                {
                    Marshal.ReleaseComObject(factory);
                }
            }
        }
        catch { }

        return FetchIconViaShgfi(path);
    }

    private static BitmapSource? FetchIconViaShgfi(string path)
    {
        var shfi = new SHFILEINFO();
        return SHGetFileInfo(path, 0, ref shfi, (uint)Marshal.SizeOf(shfi),
                   SHGFI_ICON | SHGFI_LARGEICON) != IntPtr.Zero
            && shfi.hIcon != IntPtr.Zero
            ? IconToBitmapSource(shfi.hIcon)
            : null;
    }

    private static BitmapSource? HBitmapToBitmapSource(IntPtr hBitmap)
    {
        try
        {
            var bs = Imaging.CreateBitmapSourceFromHBitmap(
                hBitmap, IntPtr.Zero, Int32Rect.Empty,
                BitmapSizeOptions.FromEmptyOptions());
            bs.Freeze();
            return bs;
        }
        catch { return null; }
        finally { DeleteObject(hBitmap); }
    }

    private static BitmapSource? IconToBitmapSource(IntPtr hIcon)
    {
        try
        {
            var bs = Imaging.CreateBitmapSourceFromHIcon(
                hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            bs.Freeze();
            return bs;
        }
        catch { return null; }
        finally { DestroyIcon(hIcon); }
    }
}
