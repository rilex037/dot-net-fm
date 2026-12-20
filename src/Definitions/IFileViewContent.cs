using System.Windows.Controls;
using System.Windows.Input;

namespace DotNetFM;

public interface IFileViewContent
{
    ItemsControl ItemsControl { get; }

    ScrollViewer? ScrollViewer { get; }

    event Action<MouseWheelEventArgs>? MouseWheelPreview;

    /// <summary>Scrolls so the item is visible, creating its container if the list is virtualized.</summary>
    void ScrollIntoView(FolderItem item);

    /// <summary>Items that currently have a visual (on screen plus a small cache). Everything else is virtualized away.</summary>
    IReadOnlyList<FolderItem> GetRealizedItems();

    /// <summary>Raised (debounced) with the items that are on screen first, then the cached ones around them.</summary>
    event Action<IReadOnlyList<FolderItem>>? VisibleItemsChanged;
}
