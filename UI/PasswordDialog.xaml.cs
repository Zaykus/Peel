using System.Windows;
using Peel.Core;

namespace Peel.UI;

public partial class PasswordDialog : Window
{
    private bool _revealed;
    public string EnteredPassword { get; private set; } = "";
    public bool SaveToVault => SaveVaultCheck.IsChecked == true;

    public PasswordDialog(string archiveName, string? errorHint = null)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => DwmHelper.ApplyDarkRoundedWindow(this);

        PromptText.Text = $"Enter password to unlock \"{archiveName}\":";
        if (!string.IsNullOrWhiteSpace(errorHint))
        {
            ErrorInlineText.Text = errorHint;
            ErrorInlineText.Visibility = Visibility.Visible;
        }
        Loaded += (_, _) => PwdBox.Focus();
    }

    private void ToggleEye_Click(object sender, RoutedEventArgs e)
    {
        _revealed = !_revealed;
        if (_revealed)
        {
            PlainPwdBox.Text = PwdBox.Password;
            PwdBox.Visibility = Visibility.Collapsed;
            PlainPwdBox.Visibility = Visibility.Visible;
            PlainPwdBox.Focus();
            PlainPwdBox.CaretIndex = PlainPwdBox.Text.Length;
        }
        else
        {
            PwdBox.Password = PlainPwdBox.Text;
            PlainPwdBox.Visibility = Visibility.Collapsed;
            PwdBox.Visibility = Visibility.Visible;
            PwdBox.Focus();
        }
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        EnteredPassword = _revealed ? PlainPwdBox.Text : PwdBox.Password;
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
