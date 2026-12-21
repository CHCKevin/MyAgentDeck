using System.Windows;

namespace AgentDeck;

public partial class ErrorDialog : Window
{
    public ErrorDialog() => InitializeComponent();

    public static void ShowError(Window owner, string message, string title)
    {
        var dialog = new ErrorDialog { Owner = owner, Title = title };
        dialog.Message.Text = message;
        dialog.ShowDialog();
    }

    void Dismiss(object sender, RoutedEventArgs e) => Close();
}
