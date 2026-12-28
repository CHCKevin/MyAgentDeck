using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Text.Json;
using AgentDeck.Core;

namespace AgentDeck;

public partial class NewSession : Window
{
    public Profile Result { get; private set; } = null!;
    public Launch Launch { get; private set; } = null!;
    readonly bool defaultRunAsAdministrator;
    CancellationTokenSource? lookup;
    Task<string[]>? results;

    public NewSession(Profile[] profiles, bool defaultRunAsAdministrator = true)
    {
        this.defaultRunAsAdministrator = defaultRunAsAdministrator;
        InitializeComponent();
        Profiles.ItemsSource = profiles.Append(new Profile("自訂", "Custom", @"D:\working\", "", [], "#B8A1FF"));
        Profiles.SelectedIndex = 0;
        Deactivated += DismissFolders;
        Closed += DismissFolders;
    }

    void Pick(object sender, RoutedEventArgs e)
    {
        if (Profiles.SelectedItem is not Profile p) return;
        LabelBox.Text = p.CustomName;
        Executable.Text = p.Command;
        Folder.Text = p.WorkingDir;
        Arguments.Text = JsonSerializer.Serialize(p.Args);
        AdministratorBox.IsChecked = p.RunAsAdministrator ?? defaultRunAsAdministrator;
    }

    void DismissFolders(object? sender, EventArgs e)
    {
        lookup?.Cancel();
        lookup?.Dispose();
        lookup = null;
        results = null;
        FolderPopup.IsOpen = false;
    }

    static async Task<string[]> SearchAsync(string text, string root, CancellationToken ct)
    {
        try
        {
            await Task.Delay(120, ct);
            return await Task.Run(() => FolderSuggestions.Find(text, root, ct), ct);
        }
        catch (OperationCanceledException) { return []; }
    }

    async void FolderChanged(object sender, TextChangedEventArgs e)
    {
        if (!Folder.IsKeyboardFocused) return;
        DismissFolders(this, e);
        if (string.IsNullOrWhiteSpace(Folder.Text) || Profiles.SelectedItem is not Profile p) return;
        lookup = new();
        var search = results = SearchAsync(Folder.Text, p.WorkingDir, lookup.Token);
        var paths = await search;
        if (search != results || paths.Length == 0) return;
        Folders.ItemsSource = paths;
        Folders.SelectedIndex = 0;
        Folders.ScrollIntoView(paths[0]);
        FolderPopup.IsOpen = true;
    }

    async void FolderKey(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.None) return;
        if (results is not { } search) return;
        var key = e.Key;
        if (key == Key.Escape)
        {
            e.Handled = true;
            DismissFolders(this, e);
            return;
        }
        if (key == Key.Tab && !FolderPopup.IsOpen)
        {
            // Tab can arrive before the debounce finishes. Suppress focus traversal immediately.
            e.Handled = true;
            var paths = await search;
            if (search != results) return;
            if (paths.Length > 0) Complete(paths[0]);
            else Folder.MoveFocus(new TraversalRequest(FocusNavigationDirection.Next));
            return;
        }
        if (!FolderPopup.IsOpen) return;
        if (key is Key.Up or Key.Down)
        {
            e.Handled = true;
            int count = Folders.Items.Count;
            Folders.SelectedIndex = (Folders.SelectedIndex + (key == Key.Down ? 1 : -1) + count) % count;
            Folders.ScrollIntoView(Folders.SelectedItem);
            return;
        }
        if (key is not (Key.Tab or Key.Enter)) return;
        e.Handled = true;
        Complete((string)Folders.SelectedItem);
    }

    void PickFolder(object sender, MouseButtonEventArgs e)
    {
        if (ItemsControl.ContainerFromElement(Folders, (DependencyObject)e.OriginalSource) is not ListBoxItem item) return;
        e.Handled = true;
        Complete((string)item.Content);
    }

    void Complete(string path)
    {
        Folder.Text = path;
        Folder.CaretIndex = path.Length;
        DismissFolders(this, EventArgs.Empty);
    }

    void Start(object sender, RoutedEventArgs e)
    {
        try
        {
            var args = JsonSerializer.Deserialize<string[]>(Arguments.Text);
            if (args == null || args.Any(a => a == null))
                throw new ArgumentException("請檢查參數");
            Result = ((Profile)Profiles.SelectedItem).WithLabel(LabelBox.Text) with
            {
                Command = Executable.Text.Trim(),
                Args = args,
                WorkingDir = Environment.ExpandEnvironmentVariables(Folder.Text.Trim()),
                RunAsAdministrator = AdministratorBox.IsChecked == true
            };
            Launch = CommandResolver.Resolve(Result.Command, Result.WorkingDir, args);
            DialogResult = true;
        }
        catch (Exception ex) { ErrorDialog.ShowError(this, ex.Message, "請檢查指令、PATH 及工作目錄"); }
    }
}
