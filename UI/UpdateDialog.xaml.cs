using System.Diagnostics;
using System.Windows;
using Peel.Core;

namespace Peel.UI;

public partial class UpdateDialog : Window
{
    private readonly UpdateCheckResult _check;
    private CancellationTokenSource? _cts;
    private bool _downloading;

    public bool SkippedVersion { get; private set; }
    public bool UpdateAppliedAndRestarting { get; private set; }

    public UpdateDialog(UpdateCheckResult check, bool isDarkTheme)
    {
        InitializeComponent();
        _check = check;
        SourceInitialized += (_, _) => DwmHelper.ApplyDarkRoundedWindow(this, isDarkTheme);
        Closing += (_, _) => _cts?.Cancel();

        var rel = check.LatestRelease!;
        HeadlineText.Text = $"Peel {rel.TagName} is available";
        string dateStr = rel.PublishedAt.ToLocalTime().ToString("yyyy-MM-dd");
        SublineText.Text = $"Installed: v{check.CurrentVersion}  →  Latest: {rel.TagName}  ·  Released {dateStr}";
        InstallModeText.Text = UpdateChecker.FormatInstallMode(check.InstallMode);

        if (rel.RecommendedAsset != null)
        {
            AssetNameText.Text = $"{rel.RecommendedAsset.Name}  ({FormatHelper.FormatBytes(rel.RecommendedAsset.SizeBytes)})";
        }
        else
        {
            AssetNameText.Text = "No direct binary asset matched — open GitHub Releases to download.";
            InstallBtn.IsEnabled = false;
        }

        NotesBox.Text = string.IsNullOrWhiteSpace(rel.ReleaseNotes)
            ? $"See {rel.HtmlUrl} for full release notes."
            : rel.ReleaseNotes.Trim();
    }

    private async void Install_Click(object sender, RoutedEventArgs e)
    {
        if (_downloading || _check.LatestRelease?.RecommendedAsset == null) return;

        _downloading = true;
        _cts = new CancellationTokenSource();
        InstallBtn.IsEnabled = false;
        SkipBtn.IsEnabled = false;
        LaterBtn.Content = "Cancel";
        ErrorBanner.Visibility = Visibility.Collapsed;
        ProgressPanel.Visibility = Visibility.Visible;

        var prog = new Progress<(double Pct, string Status)>(p =>
        {
            DownloadBar.Value = p.Pct;
            DownloadStatusText.Text = p.Status;
        });

        try
        {
            string verifiedFile = await UpdateChecker.DownloadAndVerifyUpdateAsync(_check.LatestRelease, prog, _cts.Token);
            DownloadStatusText.Text = "Launching updater and restarting Peel...";
            UpdateChecker.LaunchUpdateHelperAndPrepareExit(verifiedFile, _check.InstallMode);
            UpdateAppliedAndRestarting = true;
            DialogResult = true;
            Close();
        }
        catch (OperationCanceledException)
        {
            DownloadStatusText.Text = "Download cancelled.";
            ResetButtonsAfterError();
        }
        catch (Exception ex)
        {
            ErrorText.Text = ex.Message;
            ErrorBanner.Visibility = Visibility.Visible;
            ProgressPanel.Visibility = Visibility.Collapsed;
            ResetButtonsAfterError();
        }
        finally
        {
            _cts?.Dispose();
            _cts = null;
            _downloading = false;
        }
    }

    private void ResetButtonsAfterError()
    {
        InstallBtn.IsEnabled = _check.LatestRelease?.RecommendedAsset != null;
        SkipBtn.IsEnabled = true;
        LaterBtn.Content = "Later";
    }

    private void Skip_Click(object sender, RoutedEventArgs e)
    {
        SkippedVersion = true;
        DialogResult = false;
        Close();
    }

    private void OpenGitHub_Click(object sender, RoutedEventArgs e)
    {
        string url = _check.LatestRelease?.HtmlUrl ?? UpdateChecker.ReleasesPageUrl;
        Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
    }

    private void Close_Click(object sender, RoutedEventArgs e)
    {
        if (_downloading)
        {
            _cts?.Cancel();
            return;
        }
        DialogResult = false;
        Close();
    }
}
