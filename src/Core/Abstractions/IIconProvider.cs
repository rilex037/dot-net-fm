using System.Windows.Media.Imaging;

namespace DotNetFM;

public interface IIconProvider
{
    Task<BitmapSource?> GetThumbnailAsync(string path, int requestedSize, CancellationToken cancellationToken = default);

    BitmapSource? GetIconForFile(string filePath);

    /// <summary>
    /// Instant, no-disk-access icon for a file/folder type (cached per extension). Returns null when the
    /// type has per-file icons (exe, lnk, ...) or the path is not a real file system path; those get
    /// their icon from <see cref="GetThumbnailAsync"/>. Safe to call from any thread.
    /// </summary>
    BitmapSource? GetCachedTypeIcon(string path, bool isFolder);
}
