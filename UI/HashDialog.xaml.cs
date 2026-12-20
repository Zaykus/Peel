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
            MatchPill.Background = (Brush)FindResource("SuccessBgBrush");
            MatchPill.BorderBrush = (Brush)FindResource("SuccessBorderBrush");
            MatchPillText.Foreground = (Brush)FindResource("SuccessTextBrush");
            MatchPillText.Text = $"MATCH ({matched})";
        }
        else
        {
            MatchPill.Background = (Brush)FindResource("DangerBgBrush");
            MatchPill.BorderBrush = (Brush)FindResource("DangerBorderBrush");
            MatchPillText.Foreground = (Brush)FindResource("DangerTextBrush");
            MatchPillText.Text = "MISMATCH";
        }
    }

    private void CompareBox_TextChanged(object sender, TextChangedEventArgs e) => UpdateCompareState();

    private async void FlashCopied(Button? btn, string originalLabel)
    {
        if (btn == null) return;
        btn.Content = "Copied ✓";
        await Task.Delay(1300);
        if (IsLoaded) btn.Content = originalLabel;
    }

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
        if (!string.IsNullOrEmpty(val))
        {
            Clipboard.SetText(val);
            FlashCopied(sender as Button, "Copy");
        }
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
        FlashCopied(CopyAllBtn, "Copy All");
    }

    private void Dialog_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void Dialog_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files)
        {
            string? first = files.FirstOrDefault(File.Exists);
            if (first != null) await StartComputeAsync(first);
        }
    }

    private async void PickOtherFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "Select File to Hash", Filter = "All Files|*.*" };
        if (dlg.ShowDialog(this) == true)
            await StartComputeAsync(dlg.FileName);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
