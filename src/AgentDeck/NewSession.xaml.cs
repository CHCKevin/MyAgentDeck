using System.Windows;
using System.Text.Json;
using AgentDeck.Core;

namespace AgentDeck;

public partial class NewSession : Window
{
    public Profile Result { get; private set; } = null!;
    public Launch Launch { get; private set; } = null!;

    public NewSession(Profile[] profiles)
    {
        InitializeComponent();
        Profiles.ItemsSource = profiles.Append(new Profile("自訂", "Custom", @"D:\working\", "", [], "#B8A1FF"));
        Profiles.SelectedIndex = 0;
    }

    void Pick(object sender, RoutedEventArgs e)
    {
        if (Profiles.SelectedItem is not Profile p) return;
        LabelBox.Text = p.Name;
        Executable.Text = p.Command;
        Folder.Text = p.WorkingDir;
        Arguments.Text = JsonSerializer.Serialize(p.Args);
    }

    void Start(object sender, RoutedEventArgs e)
    {
        try
        {
            var args = JsonSerializer.Deserialize<string[]>(Arguments.Text);
            if (args == null || args.Any(a => a == null) || string.IsNullOrWhiteSpace(LabelBox.Text))
                throw new ArgumentException("請檢查名稱與參數");
            Result = ((Profile)Profiles.SelectedItem) with
            {
                Name = LabelBox.Text.Trim(),
                Command = Executable.Text.Trim(),
                Args = args,
                WorkingDir = Environment.ExpandEnvironmentVariables(Folder.Text.Trim())
            };
            Launch = CommandResolver.Resolve(Result.Command, Result.WorkingDir, args);
            DialogResult = true;
        }
        catch (Exception ex) { MessageBox.Show(this, ex.Message, "請檢查指令、PATH 及工作目錄"); }
    }
}
