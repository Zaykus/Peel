using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using Peel.Core;

namespace Peel.UI;

public partial class HashDialog : Window
{
    private CancellationTokenSource? _cts;
    private FileHashResult? _result;

    public HashDialog(string filePath)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => DwmHelper.ApplyDarkRoundedWindow(this);
        Closed += (_, _) => { _cts?.Cancel(); _cts?.Dispose(); };
        Loaded += async (_, _) => await StartComputeAsync(filePath);
    }

    private async Task StartComputeAsync(string filePath)
    {
        _cts?.Cancel();
        _cts?.Dispose();
        _cts = new CancellationTokenSource();
        var ct = _cts.Token;

        _result = null;
        FileNameText.Text = Path.GetFileName(filePath);
        FileMetaText.Text = "Reading file in single pass...";
        CrcBox.Text = Md5Box.Text = Sha1Box.Text = Sha256Box.Text = Sha512Box.Text = "...";
        HashProgress.Value = 0;
        HashProgress.Visibility = Visibility.Visible;
        MatchPill.Visibility = Visibility.Collapsed;

        try
        {
            var prog = new Progress<(double Pct, double Speed)>(p =>
            {
                HashProgress.Value = p.Pct;
                FileMetaText.Text = $"Hashing... {p.Pct:0.0}% · {FormatHelper.FormatSpeed(p.Speed)}";
            });

            _result = await HashCalculator.ComputeAllAsync(filePath, prog, ct);
            CrcBox.Text = _result.Crc32;
            Md5Box.Text = _result.Md5;
            Sha1Box.Text = _result.Sha1;
            Sha256Box.Text = _result.Sha256;
            Sha512Box.Text = _result.Sha512;
            FileMetaText.Text = $"{FormatHelper.FormatBytes(_result.FileSizeBytes)} · computed in {_result.Elapsed.TotalSeconds:0.2}s";
            HashProgress.Visibility = Visibility.Collapsed;
            UpdateCompareState();
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            FileMetaText.Text = $"Error: {ex.Message}";
            HashProgress.Visibility = Visibility.Collapsed;
        }
    }

    private void UpdateCompareState()
    {
        string expected = CompareBox.Text.Trim();
        if (_result == null || string.IsNullOrEmpty(expected))
        {
            MatchPill.Visibility = Visibility.Collapsed;
            return;
        }

        string? matched = _result.FindMatchingAlgorithm(expected);
        MatchPill.Visibility = Visibility.Visible;
        if (matched != null)
        {
            MatchPill.Background = new SolidColorBrush(Color.FromRgb(12, 31, 20));
            MatchPill.BorderBrush = new SolidColorBrush(Color.FromRgb(34, 197, 94));
            MatchPillText.Foreground = new SolidColorBrush(Color.FromRgb(74, 222, 128));
            MatchPillText.Text = $"MATCH ({matched})";
        }
        else
        {
            MatchPill.Background = new SolidColorBrush(Color.FromRgb(36, 12, 12));
            MatchPill.BorderBrush = new SolidColorBrush(Color.FromRgb(239, 68, 68));
            MatchPillText.Foreground = new SolidColorBrush(Color.FromRgb(252, 165, 165));
            MatchPillText.Text = "MISMATCH";
        }
    }

    private void CompareBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateCompareState();

    private void CopyHash_Click(object sender, RoutedEventArgs e)
    {
        if (_result == null) return;
        string val = ((sender as FrameworkElement)?.Tag as string) switch
        {
            "CRC32" => _result.Crc32,
            "MD5" => _result.Md5,
            "SHA1" => _result.Sha1,
            "SHA256" => _result.Sha256,
            "SHA512" => _result.Sha512,
            _ => ""
        };
        if (!string.IsNullOrEmpty(val)) Clipboard.SetText(val);
    }

    private void CopyAll_Click(object sender, RoutedEventArgs e)
    {
        if (_result == null) return;
        string text =
            $"File:    {_result.FileName} ({FormatHelper.FormatBytes(_result.FileSizeBytes)})\r\n" +
            $"CRC32:   {_result.Crc32}\r\n" +
            $"MD5:     {_result.Md5}\r\n" +
            $"SHA-1:   {_result.Sha1}\r\n" +
            $"SHA-256: {_result.Sha256}\r\n" +
            $"SHA-512: {_result.Sha512}";
        Clipboard.SetText(text);
    }

    private async void PickOtherFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "Select File to Hash", Filter = "All Files|*.*" };
        if (dlg.ShowDialog(this) == true)
            await StartComputeAsync(dlg.FileName);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
