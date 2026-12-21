using System.Windows;

namespace AgentDeck;

public partial class RenameDialog : Window
{
    public RenameDialog(string name)
    {
        InitializeComponent();
        TitleBox.Text = name;
        TitleBox.SelectAll();
        Loaded += (_, _) => TitleBox.Focus();
    }

    void Confirm(object sender, RoutedEventArgs e) => DialogResult = true;
}
