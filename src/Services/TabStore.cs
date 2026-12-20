using System.Collections.ObjectModel;
using System.Windows;
using System.Windows.Threading;

namespace DotNetFM;

public sealed class TabStore : IDisposable
{
    private TabStateRecord _state;
    private readonly NavigationService _navigation;
    private readonly IFileProvider _fileProvider;
    private readonly IDirectoryWatcher _directoryWatcher;
    private readonly BulkObservableCollection<FolderItem> _folders;
    private readonly ItemLoadScheduler _loader;
    private CancellationTokenSource? _loadCts;
    private int _loadVersion;
    private readonly Action _directoryChangedHandler;
    private readonly Dictionary<string, double> _scrollOffsets = new();

    public TabStateRecord State => _state;

    public ReadOnlyObservableCollection<FolderItem> Folders { get; }

    public event Action<TabStateRecord>? StateChanged;

    public TabStore(string userProfilePath, IFileProvider fileProvider, IIconProvider? iconProvider, IDirectoryWatcher directoryWatcher)
    {
        _fileProvider = fileProvider;
        _navigation = new NavigationService(userProfilePath, fileProvider, iconProvider);
        _directoryWatcher = directoryWatcher;
        _folders = new BulkObservableCollection<FolderItem>();
        _loader = new ItemLoadScheduler(fileProvider);
        Folders = new ReadOnlyObservableCollection<FolderItem>(_folders);
        _state = new TabStateRecord();

        _navigation.DirectoryLoaded += OnNavigationDirectoryLoaded;
        _navigation.TitleChanged   += title  => Dispatch(new TabAction.TitleUpdated(title));
        _navigation.StatusChanged  += text   => Dispatch(new TabAction.StatusTextUpdated(text));
        _navigation.NavStateChanged += ()    => Dispatch(new TabAction.NavStateUpdated(
            _navigation.CanGoBack, _navigation.CanGoForward, _navigation.CanGoUp));

        _directoryChangedHandler = () => Dispatch(new TabAction.DirectoryFileChangeDetected());
        _directoryWatcher.DirectoryChanged += _directoryChangedHandler;
    }

    public void Dispatch(TabAction action)
    {
        switch (action)
        {
            case TabAction.NavigateTo a:
                if (!_navigation.NavigateTo(a.Path, a.PushToHistory))
                {
                    _state = TabReducer.Reduce(_state, new TabAction.StatusTextUpdated("Path not found"));
                    StateChanged?.Invoke(_state);
                    return;
                }
                break;

            case TabAction.GoBack:
                _navigation.GoBack();
                break;

            case TabAction.GoForward:
                _navigation.GoForward();
                break;

            case TabAction.GoUp:
                _navigation.GoUp();
                break;

            case TabAction.DirectoryLoaded a:
                ApplyDirectoryLoaded(a);
                return;

            case TabAction.BeginRefresh:
                if (_state.LoadStatus is TabLoadStatus.Loading or TabLoadStatus.Refreshing) return;
                if (string.IsNullOrEmpty(_state.ActivePath)) return;
                _navigation.NavigateTo(_state.ActivePath, pushToHistory: false);
                break;

            case TabAction.DirectoryFileChangeDetected:
                if (_state.LoadStatus != TabLoadStatus.Idle) return;
                if (string.IsNullOrEmpty(_state.ActivePath)) return;
                if (AnyItemEditing()) return;
                _navigation.NavigateTo(_state.ActivePath, pushToHistory: false);
                break;

            case TabAction.SetIconSize a:
                _state = TabReducer.Reduce(_state, action);
                StateChanged?.Invoke(_state);

                // Keep the icons that are on screen; they are swapped for the new size as they load.
                // The view re-reports what is on screen after the resize, which reloads them lazily.
                _loader.Reset(a.Size);
                foreach (var item in _folders)
                    item.ResetThumbnail();
                return;

            case TabAction.SetSort:
                _state = TabReducer.Reduce(_state, action);
                StateChanged?.Invoke(_state);

                if (!string.IsNullOrEmpty(_state.ActivePath) &&
                    !_fileProvider.IsVirtualRoot(_state.ActivePath))
                {
                    _state = TabReducer.Reduce(_state, new TabAction.BeginRefresh());
                    StateChanged?.Invoke(_state);
                    _navigation.NavigateTo(_state.ActivePath, pushToHistory: false);
                }
                return;

            default:
                break;
        }

        _state = TabReducer.Reduce(_state, action);
        StateChanged?.Invoke(_state);
    }

    private bool AnyItemEditing()
    {
        foreach (var item in _folders)
        {
            if (item.IsEditing) return true;
        }
        return false;
    }

    private async void OnNavigationDirectoryLoaded(string path)
    {
        // The previous listing stays on screen (icons included) until the new one is ready.
        _loadCts?.Cancel();
        var cts = _loadCts = new CancellationTokenSource();
        int version = ++_loadVersion;

        List<FolderItem> items;
        try
        {
            items = await _navigation.LoadDirectoryItemsAsync(
                path, _state.SortKey, _state.SortAscending, _state.IconSize, cts.Token);
        }
        catch
        {
            if (version == _loadVersion)
                Dispatch(new TabAction.StatusTextUpdated("Error loading directory"));
            return;
        }

        if (version != _loadVersion) return;

        Dispatch(new TabAction.DirectoryLoaded(path, items));
    }

    private void ApplyDirectoryLoaded(TabAction.DirectoryLoaded a)
    {
        var previous = _folders.ToList();
        _folders.ReplaceAll(a.Items);
        foreach (var old in previous)
            old.Dispose();

        _state = TabReducer.Reduce(_state, a);

        _directoryWatcher.Stop();
        if (!_fileProvider.IsVirtualRoot(a.Path))
            _directoryWatcher.Watch(a.Path);

        StateChanged?.Invoke(_state);

        _loader.Reset(_state.IconSize);
    }

    /// <summary>Called by the view with the items currently on screen; only these get their icons loaded.</summary>
    public void RequestVisible(IReadOnlyList<FolderItem> visible) => _loader.Request(visible);

    public void SaveScrollOffset(string path, double offset)
    {
        _scrollOffsets[path] = offset;
    }

    public double GetScrollOffset(string path)
    {
        return _scrollOffsets.TryGetValue(path, out var offset) ? offset : 0;
    }

    public void StopWatching()
    {
        _directoryWatcher.Stop();
    }

    public void Dispose()
    {
        _loadCts?.Cancel();
        _loadCts = null;
        _loader.Dispose();

        _directoryWatcher.DirectoryChanged -= _directoryChangedHandler;
        _directoryWatcher.Dispose();

        foreach (var item in _folders)
            item.Dispose();
        _folders.Clear();
    }
}
