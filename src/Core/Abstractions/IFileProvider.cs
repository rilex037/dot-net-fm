namespace DotNetFM;

public interface IFileProvider
{
    Task<FileResult> GetItemsAsync(string path, int offset, int count, string sortKey, bool sortAscending, CancellationToken cancellationToken = default);

    string GetDisplayTitle(string path);

    string GetDisplayPath(string path);

    string? GetParentPath(string path);

    bool IsVirtualRoot(string path);

    bool PathExists(string path);

    string? GetFreeSpaceInfo(string path);

    /// <summary>
    /// Fills in the slow per-folder detail text (e.g. "12 items") after the listing is already on screen.
    /// Providers that compute it eagerly can keep the default.
    /// </summary>
    Task<string?> GetFolderSummaryAsync(string path, CancellationToken cancellationToken = default)
        => Task.FromResult<string?>(null);
}
