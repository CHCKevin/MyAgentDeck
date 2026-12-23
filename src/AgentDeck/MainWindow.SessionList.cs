using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using AgentDeck.Core;

namespace AgentDeck;

public sealed class SessionStyleSelector : StyleSelector
{
    public Style Header { get; set; } = null!;
    public Style Session { get; set; } = null!;
    public override Style SelectStyle(object item, DependencyObject container) =>
        item is GroupHeader ? Header : Session;
}

public partial class MainWindow
{
    SessionListViewModel sidebar = null!;
    bool updatingList;
    SessionTab? clickTarget;

    void InitializeSessionList()
    {
        SessionListSettings settings = new();
        if (!smoke)
        {
            try { settings = preferences.LoadList(); }
            catch (Exception) { ListWarning.Text = "無法讀取清單設定，暫用預設值。"; }
        }
        sidebar = new(manager, settings);
        sidebar.Changed += RenderList;
        sidebar.ActiveRegrouped += HighlightActive;
        List.AddHandler(Mouse.MouseDownEvent, new MouseButtonEventHandler(EndListClick), handledEventsToo: true);
        sidebar.Save += value =>
        {
            if (smoke) return;
            try { preferences.SaveList(value); ListWarning.Text = ""; }
            catch (Exception) { ListWarning.Text = "未儲存清單設定，請檢查 settings.json。"; }
        };
        manager.PropertyChanged += ActiveChanged;
        RenderList();
    }

    void RenderList()
    {
        GroupMode.Content = sidebar.Grouped ? "依開啟順序" : "狀態分組";
        GroupMode.ToolTip = sidebar.Grouped ? "切回原始排列" : "依狀態分組，點選造成的移動會延後 3 秒";
        List.Tag = sidebar.Grouped;
        // Replacing the projection clears ListBox selection. Never feed that back to the PTY.
        updatingList = true;
        try
        {
            List.ItemsSource = sidebar.Rows;
            List.SelectedItem = manager.Active;
        }
        finally { updatingList = false; }
    }

    void ToggleMode(object sender, RoutedEventArgs e) => sidebar.ToggleMode();

    void ToggleGroup(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is GroupHeader header) sidebar.Toggle(header.Group);
    }

    void Selected(object sender, RoutedEventArgs e)
    {
        if (updatingList || stopping || List.SelectedItem is not SessionTab tab) return;
        if (clickTarget == tab)
        {
            clickTarget = null;
            sidebar.SelectFromClick(tab);
        }
        else manager.Active = tab;
    }

    void BeginListClick(object sender, MouseButtonEventArgs e)
    {
        // ListBoxItem updates selection while handling the matching bubbling mouse event.
        clickTarget = e.ChangedButton == MouseButton.Left && e.OriginalSource is DependencyObject source &&
            ItemsControl.ContainerFromElement(List, source) is ListBoxItem { Content: SessionTab tab } ? tab : null;
    }

    void EndListClick(object sender, MouseButtonEventArgs e) => clickTarget = null;

    void ActiveChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (stopping || e.PropertyName != nameof(SessionManager.Active)) return;
        DisplayActive();
        HighlightActive();
    }

    void HighlightActive()
    {
        List.SelectedItem = manager.Active;
        if (List.SelectedItem is SessionTab tab) List.ScrollIntoView(tab);
    }

    void Navigate(SessionTab tab)
    {
        if (tab.Closing) return;
        manager.Active = tab;
        // Viewing a completed turn may already have moved the tab into Ready.
        sidebar.Reveal(tab);
        HighlightActive();
    }
}
