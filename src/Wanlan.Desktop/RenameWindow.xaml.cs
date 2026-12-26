using System.Windows;
using System.Windows.Input;

namespace Wanlan.Desktop;

internal partial class RenameWindow : Window
{
    public RenameWindow(string title)
    {
        InitializeComponent();
        TitleBox.Text = title;
        Loaded += (_, _) =>
        {
            TitleBox.Focus();
            TitleBox.SelectAll();
        };
    }

    public string SessionTitle => TitleBox.Text.Trim();

    private void OnTitleBarDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void OnSaveClick(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrWhiteSpace(TitleBox.Text))
        {
            return;
        }

        DialogResult = true;
    }

    private void OnCancelClick(object sender, RoutedEventArgs e) => DialogResult = false;
}
