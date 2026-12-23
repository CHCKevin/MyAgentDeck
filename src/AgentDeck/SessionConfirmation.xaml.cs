using System.Windows;

namespace AgentDeck;

public partial class SessionConfirmation : Window
{
    public SessionConfirmation(SessionTab tab, Profile? target)
    {
        InitializeComponent();
        Title = target == null ? "Stop Session" : "Switch CLI";
        Heading.Text = $"#{tab.Number} {tab.Title} · {tab.Profile.CliType}" +
            (target == null ? "" : $" → {target.CliType}");
        DirectoryLabel.Text = tab.Profile.WorkingDir;
        Warning.Text = target == null
            ? "停止程序會中斷目前工作。工作階段與終端畫面會保留。"
            : "切換會中斷目前工作、清空終端畫面，並在相同目錄啟動新的 CLI。";
        Accept.Content = target == null ? "Stop" : "Switch";
    }

    void Confirm(object sender, RoutedEventArgs e) => DialogResult = true;
}
