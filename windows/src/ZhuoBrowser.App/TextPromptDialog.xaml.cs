using System.Windows;

namespace ZhuoBrowser.App;

/// <summary>Small input dialog for folder names and bookmark titles (WPF has no InputBox).</summary>
public partial class TextPromptDialog : Window
{
    public TextPromptDialog(string title, string prompt, string initial)
    {
        InitializeComponent();
        Title = title;
        PromptText.Text = prompt;
        InputBox.Text = initial;
        Loaded += (_, _) =>
        {
            InputBox.Focus();
            InputBox.SelectAll();
        };
    }

    public string Value => InputBox.Text.Trim();

    public static string? Ask(Window owner, string title, string prompt, string initial = "")
    {
        var dialog = new TextPromptDialog(title, prompt, initial) { Owner = owner };
        return dialog.ShowDialog() == true ? dialog.Value : null;
    }

    private void OnConfirm(object sender, RoutedEventArgs e)
    {
        if (Value.Length == 0)
        {
            return;
        }

        DialogResult = true;
    }
}
