using System.Windows;
using System.Windows.Input;

namespace Wanlan.Desktop;

internal partial class ConfirmWindow : Window
{
    public ConfirmWindow(string message, string confirmText = "确认")
    {
        InitializeComponent();
        MessageText.Text = message;
        ConfirmButton.Content = confirmText;
    }

    private void OnTitleBarDrag(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void OnConfirmClick(object sender, RoutedEventArgs e) => DialogResult = true;

    private void OnCancelClick(object sender, RoutedEventArgs e) => DialogResult = false;
}
