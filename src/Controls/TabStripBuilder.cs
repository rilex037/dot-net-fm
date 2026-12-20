using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using SharpVectors.Converters;

namespace DotNetFM;

public sealed class TabStripBuilder
{
    private readonly IModule _module;
    private readonly TabManager _tabs;
    private readonly Dictionary<Guid, Action<TabStateRecord>> _titleHandlers = new();
    private Guid? _lastActiveId;
    private Panel? _panel;

    public TabStripBuilder(IModule module, TabManager tabs)
    {
        _module = module;
        _tabs = tabs;
    }

    public void Rebuild(Panel panel)
    {
        UnsubscribeAll();
        _panel = panel;
        panel.Children.Clear();

        var overflow = panel as TabOverflowPanel;
        if (overflow != null)
            overflow.MinTabWidth = ComputeMinTabWidth();

        UIElement? activeElement = null;
        Guid? activeId = _tabs.ActiveTab?.State.TabId;

        for (int i = 0; i < _tabs.Tabs.Count; i++)
        {
            var store = _tabs.Tabs[i];
            var tabId = store.State.TabId;
            bool isActive = activeId == tabId;

            if (i > 0)
                panel.Children.Add(BuildSeparator());

            var tab = BuildTab(store, tabId, isActive);
            if (isActive)
                activeElement = tab;
            panel.Children.Add(tab);
        }

        if (overflow != null)
        {
            overflow.ActiveChild = activeElement;
            if (activeElement != null && activeId != _lastActiveId)
                overflow.RevealActive();
        }

        _lastActiveId = activeId;
    }

    private static double ComputeMinTabWidth()
    {
        var padding = (Thickness)Application.Current.FindResource("SpacingTabItemPadding");
        double titleMin = (double)Application.Current.FindResource("SizeTabTitleMinWidth");
        double closeButton = (double)Application.Current.FindResource("SizeTabCloseButtonSize") + 6;
        const double titleRightMargin = 8;

        return Math.Ceiling(padding.Left + padding.Right + titleMin + titleRightMargin + closeButton);
    }

    private static UIElement BuildSeparator()
    {
        var separator = new Border
        {
            Width = 1,
            Background = (Brush)Application.Current.FindResource("SeparatorBrush"),
            VerticalAlignment = VerticalAlignment.Stretch,
            Margin = new Thickness(0, 7, 0, 7),
        };
        TabOverflowPanel.SetIsSeparator(separator, true);
        return separator;
    }

    private UIElement BuildTab(TabStore store, Guid tabId, bool isActive)
    {
        var titleBlock = new TextBlock
        {
            Text = _module.FileProvider.GetDisplayTitle(store.State.ActivePath),
            VerticalAlignment = VerticalAlignment.Center,
            FontSize = (double)Application.Current.FindResource("FontTabTitleSize"),
            Foreground = (Brush)Application.Current.FindResource(isActive ? "TextPrimaryBrush" : "TextSecondaryBrush"),
            MinWidth = (double)Application.Current.FindResource("SizeTabTitleMinWidth"),
            MaxWidth = (double)Application.Current.FindResource("SizeTabTitleMaxWidth"),
            TextTrimming = TextTrimming.None,
            TextWrapping = TextWrapping.NoWrap,
        };

        // Overlong titles are cut off at the cell edge (no "..." suffix); the cell clips the text.
        var titleHost = new Border
        {
            ClipToBounds = true,
            Margin = new Thickness(0, 0, 8, 0),
            Child = titleBlock,
        };

        double closeBtnSize = (double)Application.Current.FindResource("SizeTabCloseButtonSize");
        var iconPath = IconProvider.GetFullPath("window-close.svg");

        var closeButton = new Button
        {
            Width = closeBtnSize + 6,
            Height = closeBtnSize + 6,
            Background = Brushes.Transparent,
            BorderThickness = new Thickness(0),
            Foreground = (Brush)Application.Current.FindResource(isActive ? "TextPrimaryBrush" : "TextSecondaryBrush"),
            Cursor = Cursors.Hand,
            Focusable = false,
            VerticalAlignment = VerticalAlignment.Center,
            Tag = tabId,
            Style = (Style)Application.Current.FindResource("SubtleButton"),
            Content = new SvgViewbox
            {
                UriSource = new Uri(iconPath, UriKind.Absolute),
                Width = closeBtnSize * 0.5,
                Height = closeBtnSize * 0.5,
            },
        };

        closeButton.Click += (_, _) => _tabs.CloseTab(tabId);

        var contentGrid = new Grid();
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        contentGrid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
        Grid.SetColumn(titleHost, 0);
        Grid.SetColumn(closeButton, 1);
        contentGrid.Children.Add(titleHost);
        contentGrid.Children.Add(closeButton);

        var tabGrid = new Grid();
        tabGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });
        tabGrid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(2) });
        Grid.SetRow(contentGrid, 0);
        tabGrid.Children.Add(contentGrid);

        var indicator = new Border
        {
            Height = 2,
            Background = (Brush)Application.Current.FindResource("AccentBrush"),
            Visibility = isActive ? Visibility.Visible : Visibility.Collapsed,
        };
        Grid.SetRow(indicator, 1);
        tabGrid.Children.Add(indicator);

        var border = new Border
        {
            Padding = (Thickness)Application.Current.FindResource("SpacingTabItemPadding"),
            Cursor = Cursors.Hand,
            VerticalAlignment = VerticalAlignment.Stretch,
            Background = isActive
                ? (Brush)Application.Current.FindResource("TabActiveBrush")
                : Brushes.Transparent,
            ToolTip = store.State.ActivePath,
            Child = tabGrid,
            Tag = tabId,
        };

        border.MouseLeftButtonDown += (_, e) =>
        {
            _tabs.SetActiveTab(tabId);
            e.Handled = true;
        };

        border.PreviewMouseDown += (_, e) =>
        {
            if (e.ChangedButton == MouseButton.Middle && e.ButtonState == MouseButtonState.Pressed)
            {
                _tabs.CloseTab(tabId);
                e.Handled = true;
            }
        };

        border.MouseEnter += (_, _) =>
        {
            if (!isActive)
                border.Background = (Brush)Application.Current.FindResource("TabHoverBrush");
        };

        border.MouseLeave += (_, _) =>
        {
            if (!isActive)
                border.Background = Brushes.Transparent;
        };

        void TitleHandler(TabStateRecord s)
        {
            if (s.TabId == tabId)
            {
                titleBlock.Text = _module.FileProvider.GetDisplayTitle(s.ActivePath);
                border.ToolTip = s.ActivePath;

                // A tab is re-measured inside its old (slot) width, so its size never changes and the
                // strip would keep the stale width. Re-run the strip layout so the tab auto-sizes to the
                // new title (and shrinks evenly only when the strip is actually full).
                _panel?.InvalidateMeasure();
                if (isActive && _panel is TabOverflowPanel overflow)
                    overflow.RevealActive();
            }
        }
        _titleHandlers[tabId] = TitleHandler;
        store.StateChanged += TitleHandler;

        return border;
    }

    private void UnsubscribeAll()
    {
        foreach (var (tabId, handler) in _titleHandlers)
        {
            var store = _tabs.Tabs.FirstOrDefault(t => t.State.TabId == tabId);
            if (store != null)
                store.StateChanged -= handler;
        }
        _titleHandlers.Clear();
    }
}
