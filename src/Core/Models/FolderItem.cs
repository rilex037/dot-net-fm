using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows.Media.Imaging;

namespace DotNetFM;

public sealed class FolderItem : INotifyPropertyChanged, IDisposable
{
    private string _name = "";
    private string _itemCount = "";
    private string _fullPath = "";
    private BitmapSource? _nativeIcon;
    private bool _isFolder = true;
    private bool _isEditing;
    private string _editName = "";
    private bool _isSelected;
    private DateTime _sortDate;
    private long _sortSize;
    private string _sortType = "";

    private volatile bool _disposed;

    public IIconProvider? IconProvider { get; set; }

    public string Name
    {
        get => _name;
        set { _name = value; OnPropertyChanged(); }
    }

    public string ItemCount
    {
        get => _itemCount;
        set { _itemCount = value; OnPropertyChanged(); }
    }

    public string FullPath
    {
        get => _fullPath;
        set { _fullPath = value; OnPropertyChanged(); }
    }

    public BitmapSource? NativeIcon
    {
        get => _nativeIcon;
        set { _nativeIcon = value; OnPropertyChanged(); }
    }

    public bool IsFolder
    {
        get => _isFolder;
        set { _isFolder = value; OnPropertyChanged(); }
    }

    public bool IsEditing
    {
        get => _isEditing;
        set { _isEditing = value; OnPropertyChanged(); }
    }

    public string EditName
    {
        get => _editName;
        set { _editName = value; OnPropertyChanged(); }
    }

    public bool IsSelected
    {
        get => _isSelected;
        set { _isSelected = value; OnPropertyChanged(); }
    }

    public DateTime SortDate
    {
        get => _sortDate;
        set { _sortDate = value; }
    }

    public long SortSize
    {
        get => _sortSize;
        set { _sortSize = value; }
    }

    public string SortType
    {
        get => _sortType;
        set { _sortType = value; }
    }

    /// <summary>Set once the real icon has been requested, so scrolling back and forth never re-requests it.</summary>
    public bool IconRequested { get; set; }

    /// <summary>True while <see cref="ItemCount"/> is a placeholder that still has to be filled in lazily.</summary>
    public bool ItemCountPending { get; set; }

    /// <summary>True when the lazy loader still has something to fetch for this item.</summary>
    public bool NeedsLoad => !_disposed && (!IconRequested || ItemCountPending);

    /// <summary>Forgets the loaded icon so it is fetched again (e.g. new icon size). The old image stays visible meanwhile.</summary>
    public void ResetThumbnail() => IconRequested = false;

    /// <summary>
    /// Loads the real thumbnail/icon. Never blocks the caller's thread, never clears the current icon,
    /// and swallows shell failures: a broken file must not break the loader.
    /// </summary>
    public async Task LoadIconAsync(CancellationToken token = default, int requestedSize = 256)
    {
        if (_disposed || token.IsCancellationRequested || IconProvider == null) return;

        try
        {
            var icon = await IconProvider.GetThumbnailAsync(FullPath, requestedSize, token).ConfigureAwait(false);

            if (token.IsCancellationRequested || _disposed || icon == null) return;

            NativeIcon = icon;
        }
        catch (OperationCanceledException) { }
        catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _nativeIcon = null;
        OnPropertyChanged(nameof(NativeIcon));
    }

    public event PropertyChangedEventHandler? PropertyChanged;

    private void OnPropertyChanged([CallerMemberName] string? name = null)
        => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
