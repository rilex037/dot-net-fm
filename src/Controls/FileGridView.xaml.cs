using System;
using System.Collections;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;

namespace DotNetFM;

public partial class FileGridView : UserControl, IFileViewContent
{
    public static readonly DependencyProperty FoldersProperty =
        DependencyProperty.Register(nameof(Folders), typeof(IEnumerable), typeof(FileGridView));

    public static readonly DependencyProperty IconSizeProperty =
        DependencyProperty.Register(nameof(IconSize), typeof(int), typeof(FileGridView),
            new PropertyMetadata(AppStore.ReadInt("tab.iconsize", 64), OnIconSizeChanged));

    public static readonly DependencyProperty InteractionServiceProperty =
        DependencyProperty.Register(nameof(InteractionService), typeof(FileInteractionService), typeof(FileGridView));

    private static void OnIconSizeChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        var view = (FileGridView)d;
        view.ApplyItemMetrics((int)e.NewValue);
        view.ScheduleVisibleReport();
    }

    private void ApplyItemMetrics(int iconSize)
    {
        bool large = iconSize >= 128;
        var basePadding = Application.Current.TryFindResource("SpacingItemPadding") is Thickness t
            ? t
            : new Thickness(6, 8, 6, 6);

        double nameSize = Application.Current.TryFindResource("FontFileNameSize") as double? ?? 12;
        var family = Application.Current.TryFindResource("AppFont") as FontFamily ?? FontFamily;
        Resources["NameBlockHeight"] = Math.Ceiling(nameSize * family.LineSpacing) * 2;

        Resources["ItemMargin"] = new Thickness(large ? 2 : 4);
        Resources["ItemPadding"] = large
            ? new Thickness(2, basePadding.Top, 2, basePadding.Bottom)
            : basePadding;
    }

    public IEnumerable? Folders
    {
        get => (IEnumerable?)GetValue(FoldersProperty);
        set => SetValue(FoldersProperty, value);
    }

    public int IconSize
    {
        get => (int)GetValue(IconSizeProperty);
        set => SetValue(IconSizeProperty, value);
    }

    public FileInteractionService? InteractionService
    {
        get => (FileInteractionService?)GetValue(InteractionServiceProperty);
        set => SetValue(InteractionServiceProperty, value);
    }

    public ItemsControl ItemsControl => FolderItemsControl;

    private ScrollViewer? _scroll;
    public ScrollViewer? ScrollViewer => _scroll ??= FindScrollViewer();

    private ScrollViewer? FindScrollViewer()
    {
        FolderItemsControl.ApplyTemplate();
        return FolderItemsControl.Template?.FindName("FileScrollViewer", FolderItemsControl) as ScrollViewer;
    }

    private VirtualizingPanel? _itemsHost;
    private VirtualizingPanel? ItemsHost
        => _itemsHost ??= VisualTreeUtility.FindDescendant<VirtualizingPanel>(FolderItemsControl);

    public event Action<MouseWheelEventArgs>? MouseWheelPreview;

    public event Action<IReadOnlyList<FolderItem>>? VisibleItemsChanged;

    private readonly FastWheelScroll _wheelScroll = new();
    private readonly DispatcherTimer _visibleTimer = new() { Interval = TimeSpan.FromMilliseconds(60) };
    private int _visibleRetries;

    public FileGridView()
    {
        InitializeComponent();
        ApplyItemMetrics(IconSize);

        _visibleTimer.Tick += (_, _) =>
        {
            _visibleTimer.Stop();
            ReportVisibleItems();
        };
        if (ScrollViewer is { } scroll)
            scroll.ScrollChanged += (_, _) => ScheduleVisibleReport();
        FolderItemsControl.ItemContainerGenerator.StatusChanged += (_, _) =>
        {
            if (FolderItemsControl.ItemContainerGenerator.Status == GeneratorStatus.ContainersGenerated)
                ScheduleVisibleReport();
        };
    }

    private void ScheduleVisibleReport()
    {
        _visibleTimer.Stop();
        _visibleTimer.Start();
    }

    public IReadOnlyList<FolderItem> GetRealizedItems()
    {
        var result = new List<FolderItem>();
        if (ItemsHost is not { } host) return result;

        int count = VisualTreeHelper.GetChildrenCount(host);
        for (int i = 0; i < count; i++)
        {
            if (VisualTreeHelper.GetChild(host, i) is FrameworkElement { DataContext: FolderItem item })
                result.Add(item);
        }
        return result;
    }

    public void ScrollIntoView(FolderItem item)
    {
        int index = FolderItemsControl.Items.IndexOf(item);
        if (index >= 0)
            ItemsHost?.BringIndexIntoViewPublic(index);
    }

    // Reports the items that currently have a visual: those on screen first, then the cached ones around
    // them. The list is virtualized, so this is only ever a few dozen items, however big the folder is.
    private void ReportVisibleItems()
    {
        if (VisibleItemsChanged == null || ScrollViewer is not { } scroll) return;
        if (FolderItemsControl.Items.Count == 0 || ItemsHost is not { } host) return;

        double viewport = scroll.ViewportHeight;
        if (viewport <= 0)
        {
            RetryVisibleReport();
            return;
        }

        var onScreen = new List<FolderItem>();
        var cached = new List<FolderItem>();

        int count = VisualTreeHelper.GetChildrenCount(host);
        for (int i = 0; i < count; i++)
        {
            if (VisualTreeHelper.GetChild(host, i) is not FrameworkElement { DataContext: FolderItem item } container)
                continue;

            if (container.ActualHeight <= 0)
            {
                RetryVisibleReport();
                return;
            }

            double top = container.TranslatePoint(new Point(0, 0), scroll).Y;
            double bottom = top + container.ActualHeight;

            if (bottom > 0 && top < viewport)
                onScreen.Add(item);
            else
                cached.Add(item);
        }

        _visibleRetries = 0;
        onScreen.AddRange(cached);
        if (onScreen.Count > 0)
            VisibleItemsChanged?.Invoke(onScreen);
    }

    private void RetryVisibleReport()
    {
        if (_visibleRetries++ < 5)
            ScheduleVisibleReport();
    }

    private void RenameBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (sender is TextBox textBox && textBox.DataContext is FolderItem item && InteractionService != null)
        {
            if (e.Key is Key.Enter or Key.Escape)
            {
                InteractionService.HandleRenameKey(item, textBox.Text, e.Key);
                e.Handled = true;
            }
        }
    }

    private void RenameBox_LostFocus(object sender, RoutedEventArgs e)
    {
        if (sender is TextBox textBox && textBox.DataContext is FolderItem item && item.IsEditing && InteractionService != null)
        {
            InteractionService.FinalizeRename(item, textBox.Text);
        }
    }

    private void FileScrollViewer_PreviewMouseWheel(object sender, MouseWheelEventArgs e)
    {
        MouseWheelPreview?.Invoke(e);

        if (!e.Handled)
        {
            if (ScrollViewer is { } scroll)
                _wheelScroll.Apply(scroll, e);
            e.Handled = true;
        }
    }
}
