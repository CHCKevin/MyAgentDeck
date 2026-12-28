using System.ComponentModel;
using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Shapes;
using AgentDeck.Core;

namespace AgentDeck;

public partial class MainWindow
{
    void ClickSidebarRow(ListBoxItem row)
    {
        var click = new MouseButtonEventArgs(Mouse.PrimaryDevice, Environment.TickCount, MouseButton.Left)
        {
            RoutedEvent = Mouse.PreviewMouseDownEvent
        };
        row.RaiseEvent(click);
        click.RoutedEvent = Mouse.MouseDownEvent;
        row.RaiseEvent(click);
    }

    void CheckRenderedStatusMarker(SessionTab tab)
    {
        (Ellipse Marker, ListBoxItem Row) ReadMarker()
        {
            List.UpdateLayout();
            var row = (ListBoxItem)List.ItemContainerGenerator.ContainerFromItem(tab);
            var border = (Border)row.Template.FindName("Row", row);
            var presenter = (ContentPresenter)border.Child;
            var template = (DataTemplate)List.FindResource(new DataTemplateKey(typeof(SessionTab)));
            var marker = (Ellipse)template.FindName("StatusChangeMarker", presenter);
            return (marker, row);
        }

        tab.Status = "Idle";
        var before = ReadMarker();
        double originalHeight = before.Row.ActualHeight;
        if (before.Marker.IsVisible || originalHeight <= 0)
            throw new Exception("Idle session rendered a status marker");
        tab.Status = "Working";
        var working = ReadMarker();
        if (!working.Marker.IsVisible || working.Marker.ActualWidth <= 0 ||
            working.Marker.Fill?.ToString() != "#FF64E1BC" || working.Row.ActualHeight != originalHeight)
            throw new Exception("Working marker failed to render with the status color and the existing row height");
        tab.Status = "Waiting";
        var waiting = ReadMarker();
        if (!waiting.Marker.IsVisible || waiting.Marker.Fill?.ToString() != "#FFFFB454")
            throw new Exception("Visible marker color did not follow the current status");

        sidebar.ToggleMode();
        if (ReadMarker().Marker.IsVisible)
            throw new Exception("Grouped sidebar rendered a status marker");
        sidebar.ToggleMode();
        var openOrder = ReadMarker();
        if (!openOrder.Marker.IsVisible)
            throw new Exception("Switching back to open order lost an unviewed marker");
        ClickSidebarRow(openOrder.Row);
        if (manager.Active != tab || ReadMarker().Marker.IsVisible)
            throw new Exception("Viewed session still rendered a status marker");
        tab.Status = "Idle";
    }

    void CheckSidebarMouseRegrouping(SessionTab tab)
    {
        tab.Status = "Completed";
        sidebar.ToggleMode();
        List.UpdateLayout();
        var row = (ListBoxItem)List.ItemContainerGenerator.ContainerFromItem(tab);
        manager.PropertyChanged += ViewCompleted;
        try
        {
            ClickSidebarRow(row);
            var items = List.Items.Cast<object>().ToArray();
            int index = Array.IndexOf(items, tab);
            var header = items.Take(index).OfType<GroupHeader>().LastOrDefault();
            if (manager.Active != tab || tab.Status != "Idle" || header?.Group != SessionGroup.Completed)
                throw new Exception("Routed sidebar click did not activate the session and retain its completed group");
        }
        finally
        {
            manager.PropertyChanged -= ViewCompleted;
            sidebar.ToggleMode();
        }

        void ViewCompleted(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(SessionManager.Active) && manager.Active == tab)
                tab.Status = "Idle";
        }
    }

    static async Task CheckSessionStatusIndicatorsAsync()
    {
        var profile = new Profile("Sidebar smoke", "Shell", Environment.CurrentDirectory, "pwsh", [], "#FFFFFF");
        var sessions = new SessionManager();
        var first = new SessionTab(profile) { Number = 1, Status = "Idle" };
        var second = new SessionTab(profile) { Number = 2, Status = "Completed" };
        var third = new SessionTab(profile) { Number = 3, Status = "Working" };
        var removed = new SessionTab(profile) { Number = 4, Status = "Completed" };
        sessions.Tabs.Add(first);
        sessions.Tabs.Add(second);
        sessions.Tabs.Add(third);
        sessions.Tabs.Add(removed);
        var list = new SessionListViewModel(sessions, new());

        static void Expect(bool condition, string message)
        {
            if (!condition) throw new Exception(message);
        }

        Expect(sessions.Tabs.All(tab => !tab.HasStatusChange), "Initial sidebar load marked a status change");
        sessions.Active = first;
        first.Status = "Working";
        Expect(!first.HasStatusChange, "Active session gained a status marker");
        second.Status = "Working";
        Expect(second.HasStatusChange, "Background Working transition was not marked");
        second.Status = "Waiting";
        Expect(second.HasStatusChange, "Background status change cleared its marker");
        Expect(list.Rows.SequenceEqual(sessions.Tabs), "Status change reordered the open-order sidebar");
        list.SelectFromClick(second);
        Expect(sessions.Active == second && !second.HasStatusChange, "Clicking a session did not clear its marker");
        second.Status = "Completed";
        Expect(!second.HasStatusChange, "Active completion gained a status marker");
        third.Status = "Waiting";
        Expect(third.HasStatusChange, "Background Waiting transition was not marked");
        third.Status = "Idle";
        Expect(!third.HasStatusChange, "Idle did not clear the status marker");
        third.Status = "Working";
        Expect(third.HasStatusChange, "Second background transition was not marked");
        sessions.Active = third;
        Expect(!third.HasStatusChange, "Keyboard-style activation did not clear the status marker");

        list.ToggleMode();
        Expect(list.Rows.OfType<SessionTab>().SequenceEqual(new[] { third, first, second, removed }),
            "Grouped sidebar did not use status changes recorded in open order and keep unchanged rows in opening order");
        first.Status = "Starting";
        third.Status = "Starting";
        first.Status = "Working";
        Expect(list.Rows.OfType<SessionTab>().Take(2).SequenceEqual(new[] { first, third }),
            "A status change within the running group did not move the session to the top");
        third.Status = "Starting";
        Expect(list.Rows.OfType<SessionTab>().Take(2).SequenceEqual(new[] { first, third }),
            "Repeating a status reordered the running group");
        list.Toggle(SessionGroup.Ready);
        first.Status = "Completed";
        Expect(list.Rows.OfType<SessionTab>().Skip(1).SequenceEqual(new[] { first, second, removed }),
            "A session that changed groups did not move to the top of its new group");
        Expect(!first.HasStatusChange, "Grouped mode set a status marker");
        sessions.PropertyChanged += ViewCompleted;
        void ViewCompleted(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName == nameof(SessionManager.Active) && sessions.Active is { Status: "Completed" } tab)
                tab.Status = "Idle";
        }

        SessionGroup? VisibleGroup(SessionTab tab)
        {
            SessionGroup? group = null;
            foreach (var row in list.Rows)
            {
                if (row is GroupHeader header) group = header.Group;
                if (row == tab) return group;
            }
            return null;
        }

        var firstElapsed = Stopwatch.StartNew();
        list.SelectFromClick(first);
        Expect(sessions.Active == first && first.Status == "Idle", "Click delayed activation or status update");
        Expect(VisibleGroup(first) == SessionGroup.Completed, "Click immediately moved the completed session");
        Expect(list.Rows.OfType<GroupHeader>().Single(header => header.Group == SessionGroup.Completed).Count == 3,
            "Group count changed during the click delay");
        first.Status = "Waiting";
        third.Status = "Failed";
        Expect(VisibleGroup(first) == SessionGroup.Completed, "Another transition ended the click delay");
        Expect(VisibleGroup(third) == SessionGroup.Attention, "Another session was delayed by the click");

        await Task.Delay(600);
        list.SelectFromClick(first);
        Expect(VisibleGroup(first) == SessionGroup.Completed, "Repeating a click moved the session early");
        var secondElapsed = Stopwatch.StartNew();
        list.SelectFromClick(second);
        Expect(sessions.Active == second && second.Status == "Idle" && VisibleGroup(second) == SessionGroup.Completed,
            "Second session did not keep its own group after clicking");
        third.Status = "Waiting";
        Expect(list.Rows.OfType<SessionTab>().Skip(1).SequenceEqual(new[] { first, second, removed }),
            "A deferred status change reordered the original group before the click delay expired");

        var firstMoved = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondMoved = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        void ObserveMoves()
        {
            if (VisibleGroup(first) == SessionGroup.Attention)
                firstMoved.TrySetResult(firstElapsed.ElapsedMilliseconds >= 2900 &&
                    VisibleGroup(second) == SessionGroup.Completed &&
                    list.Rows.OfType<SessionTab>().Take(2).SequenceEqual(new[] { third, first }));
            if (VisibleGroup(second) == SessionGroup.Ready)
                secondMoved.TrySetResult(secondElapsed.ElapsedMilliseconds >= 2900);
        }
        list.Changed += ObserveMoves;
        ObserveMoves();
        Expect(await firstMoved.Task.WaitAsync(TimeSpan.FromSeconds(6)),
            "First click did not keep its original deadline or sorted by expiry time instead of status change");
        Expect(await secondMoved.Task.WaitAsync(TimeSpan.FromSeconds(6)),
            "Second click ended too early or left the active session hidden");
        list.Changed -= ObserveMoves;

        list.SelectFromClick(removed);
        Expect(removed.Status == "Idle" && VisibleGroup(removed) == SessionGroup.Completed,
            "Removed session did not begin in its delayed group");
        sessions.Tabs.Remove(removed);
        sessions.Active = second;
        first.Status = "Completed";
        list.SelectFromClick(first);
        Expect(VisibleGroup(first) == SessionGroup.Completed, "Mode switch test did not start with a delayed group");
        list.ToggleMode();
        list.ToggleMode();
        Expect(VisibleGroup(first) == SessionGroup.Ready && !list.Rows.Contains(removed),
            "Mode switch did not cancel pending grouping or restored a removed session");

        third.Status = "Completed";
        sessions.Active = third;
        Expect(third.Status == "Idle" && VisibleGroup(third) == SessionGroup.Ready,
            "Keyboard-style activation delayed regrouping");
        int refreshes = 0;
        list.Changed += () => refreshes++;
        await Task.WhenAll(Task.Delay(3200), CheckSidebarReturnToOriginalGroupAsync(profile));
        Expect(refreshes == 0, "Cancelled grouping refreshed the sidebar");
    }

    static async Task CheckSidebarReturnToOriginalGroupAsync(Profile profile)
    {
        var sessions = new SessionManager();
        var first = new SessionTab(profile) { Number = 1, Status = "Completed" };
        var second = new SessionTab(profile) { Number = 2, Status = "Completed" };
        sessions.Tabs.Add(first);
        sessions.Tabs.Add(second);
        var list = new SessionListViewModel(sessions, new(true, []));
        sessions.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(SessionManager.Active) && sessions.Active == second)
                second.Status = "Idle";
        };

        list.SelectFromClick(second);
        second.Status = "Completed";
        bool IsSecondFirst() => list.Rows.OfType<SessionTab>().First() == second;
        if (IsSecondFirst())
            throw new Exception("Returning to the original group reordered the session during the click delay");

        var reordered = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        list.Changed += () =>
        {
            if (IsSecondFirst()) reordered.TrySetResult(true);
        };
        await reordered.Task.WaitAsync(TimeSpan.FromSeconds(6));
    }
}
