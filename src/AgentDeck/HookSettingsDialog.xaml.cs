using System.Text;
using System.Windows;
using AgentDeck.Core;

namespace AgentDeck;

public partial class HookSettingsDialog : Window
{
    readonly HookSettingsViewModel vm;
    ConfigPreview? pending;
    bool enable;

    readonly Func<NotificationSettings, string> save;
    readonly Func<bool, string> saveDefaultRunAsAdministrator;
    NotificationSettings preferences;

    public HookSettingsDialog(HookSettingsViewModel vm, NotificationSettings settings,
        string diagnostic, Func<NotificationSettings, string> save,
        bool defaultRunAsAdministrator, Func<bool, string> saveDefaultRunAsAdministrator,
        string elevationStorageNotice = "")
    {
        this.save = save;
        this.saveDefaultRunAsAdministrator = saveDefaultRunAsAdministrator;
        preferences = settings;
        this.vm = vm;
        InitializeComponent();
        DataContext = vm;
        Cli.SelectedItem = vm.Provider;
        EnabledBox.IsChecked = settings.Enabled;
        ToastBox.IsChecked = settings.ToastEnabled;
        FlashBox.IsChecked = settings.TaskbarFlashEnabled;
        WaitingBox.IsChecked = settings.Waiting;
        CompletedBox.IsChecked = settings.Completed;
        FailedBox.IsChecked = settings.Failed;
        InterruptedBox.IsChecked = settings.Interrupted;
        ExitedBox.IsChecked = settings.Exited;
        Notice.Text = diagnostic;
        DefaultAdministratorBox.IsChecked = defaultRunAsAdministrator;
        ElevationNotice.Text = elevationStorageNotice;
    }

    void SaveElevationPreference(object sender, RoutedEventArgs e) =>
        ElevationNotice.Text = saveDefaultRunAsAdministrator(DefaultAdministratorBox.IsChecked == true);

    void SavePreferences(object sender, RoutedEventArgs e)
    {
        preferences = preferences with
        {
            Enabled = EnabledBox.IsChecked == true,
            ToastEnabled = ToastBox.IsChecked == true,
            TaskbarFlashEnabled = FlashBox.IsChecked == true,
            Waiting = WaitingBox.IsChecked == true,
            Completed = CompletedBox.IsChecked == true,
            Failed = FailedBox.IsChecked == true,
            Interrupted = InterruptedBox.IsChecked == true,
            Exited = ExitedBox.IsChecked == true
        };
        Notice.Text = save(preferences);
    }

    void SelectProvider(object sender, RoutedEventArgs e)
    {
        if (Cli.SelectedItem is not string name) return;
        vm.Provider = name;
        Refresh(sender, e);
    }

    void Refresh(object sender, RoutedEventArgs e)
    {
        pending = null;
        Confirm.IsEnabled = false;
        vm.Refresh();
        var config = vm.Config(vm.Provider);
        bool session = vm.Provider == "Claude";
        Scope.Text = session ? "使用單次 --settings，不改全域設定。已有 --settings 時使用畫面推估。" :
            "使用者層級 · 其他 CLI 工作階段也可能載入此命令。僅 AgentDeck 啟動時回傳事件。\n" + config.FileName;
        Actions.Visibility = Confirm.Visibility = session ? Visibility.Collapsed : Visibility.Visible;
        try
        {
            Preview.Text = session ? config.SessionSettings() :
                "選擇預覽後核對命令及完整設定。預覽可能包含原檔的敏感資料，請勿分享。";
        }
        catch (Exception ex) { Preview.Text = ex.Message; }
    }

    void Disable(object sender, RoutedEventArgs e) => Change(false);
    void Enable(object sender, RoutedEventArgs e) => Change(true);

    void Change(bool on)
    {
        try
        {
            if (on && vm.Provider != "Claude" && !vm.Config(vm.Provider).Installed) { ShowPreview(true); return; }
            vm.Enable(on);
            Refresh(this, new RoutedEventArgs());
        }
        catch (Exception ex) { ErrorDialog.ShowError(this, ex.Message, "無法變更狀態"); }
    }

    void Install(object sender, RoutedEventArgs e) => ShowPreview(true);
    void Remove(object sender, RoutedEventArgs e) => ShowPreview(false);
    void Restore(object sender, RoutedEventArgs e) => ShowPreview(null);

    void ShowPreview(bool? install)
    {
        Confirm.IsEnabled = false;
        try
        {
            var config = vm.Config(vm.Provider);
            pending = install.HasValue ? config.Preview(install.Value) : config.Restore();
            enable = install == true;
            static string Format(byte[]? data) => data == null ? "（無檔案）" : Encoding.UTF8.GetString(data);
            Preview.Text = $"轉接命令\n{config.Command}\n\n變更前\n{Format(pending.Before)}\n\n變更後\n{Format(pending.After)}";
            Confirm.Content = install switch { true => "備份並安裝", false => "備份並移除", null => "備份並還原" };
            Confirm.IsEnabled = true;
        }
        catch (Exception ex) { Preview.Text = ex.Message; }
    }

    void Apply(object sender, RoutedEventArgs e)
    {
        if (pending == null) return;
        try
        {
            vm.Config(vm.Provider).Apply(pending);
            vm.Enable(enable || vm.Config(vm.Provider).Installed);
            Refresh(sender, e);
            Preview.Text = "已套用。請重新啟動對應工作階段。";
        }
        catch (Exception ex) { Confirm.IsEnabled = false; Preview.Text = ex.Message; }
    }
}
