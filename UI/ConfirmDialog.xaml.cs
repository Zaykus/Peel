using System.Windows;
using System.Windows.Media;
using Peel.Core;

namespace Peel.UI;

public enum DialogTone
{
    Neutral,
    Success,
    Warning,
    Danger
}

public partial class ConfirmDialog : Window
{
    public ConfirmDialog(
        string title,
        string message,
        string? details = null,
        string primaryLabel = "OK",
        string? secondaryLabel = null,
        DialogTone tone = DialogTone.Neutral)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => DwmHelper.ApplyDarkRoundedWindow(this);

        Title = title;
        HeaderTitleText.Text = title;
        MessageText.Text = message;

        if (!string.IsNullOrWhiteSpace(details))
        {
            DetailBox.Visibility = Visibility.Visible;
            DetailText.Text = details;
        }

        PrimaryBtn.Content = primaryLabel;
        if (string.IsNullOrWhiteSpace(secondaryLabel))
        {
            SecondaryBtn.Visibility = Visibility.Collapsed;
        }
        else
        {
            SecondaryBtn.Content = secondaryLabel;
        }

        switch (tone)
        {
            case DialogTone.Success:
                HeaderIcon.Data = (Geometry)FindResource("IconShieldCheck");
                HeaderIcon.Stroke = (Brush)FindResource("StatusOkBrush");
                break;
            case DialogTone.Warning:
                HeaderIcon.Data = (Geometry)FindResource("IconAlert");
                HeaderIcon.Stroke = (Brush)FindResource("StatusWarnBrush");
                break;
            case DialogTone.Danger:
                HeaderIcon.Data = (Geometry)FindResource("IconAlert");
                HeaderIcon.Stroke = (Brush)FindResource("StatusDangerBrush");
                PrimaryBtn.Style = (Style)FindResource("DangerButton");
                break;
            default:
                HeaderIcon.Data = (Geometry)FindResource("IconLayers");
                HeaderIcon.Stroke = (Brush)FindResource("PureWhiteBrush");
                break;
        }
    }

    public static bool Confirm(Window? owner, string title, string message, string? details = null, string confirmLabel = "Confirm", DialogTone tone = DialogTone.Warning)
    {
        var dlg = new ConfirmDialog(title, message, details, confirmLabel, "Cancel", tone);
        if (owner != null && owner.IsLoaded) dlg.Owner = owner;
        else dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        return dlg.ShowDialog() == true;
    }

    public static void Alert(Window? owner, string title, string message, string? details = null, DialogTone tone = DialogTone.Danger)
    {
        var dlg = new ConfirmDialog(title, message, details, "Close", null, tone);
        if (owner != null && owner.IsLoaded) dlg.Owner = owner;
        else dlg.WindowStartupLocation = WindowStartupLocation.CenterScreen;
        dlg.ShowDialog();
    }

    private void Ok_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
