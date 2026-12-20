using System.Diagnostics;
using System.IO;
using System.Text;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using Peel.Core;

namespace Peel.UI;

public partial class QuickLookDialog : Window
{
    private static readonly HashSet<string> ImageExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".ico", ".tif", ".tiff", ".webp"
    };

    private static readonly HashSet<string> TextExts = new(StringComparer.OrdinalIgnoreCase)
    {
        ".txt", ".md", ".json", ".xml", ".yaml", ".yml", ".ini", ".cfg", ".conf", ".toml", ".nfo", ".log", ".csv",
        ".cs", ".csproj", ".xaml", ".rs", ".py", ".js", ".ts", ".jsx", ".tsx", ".html", ".htm", ".css", ".scss",
        ".c", ".h", ".cpp", ".hpp", ".java", ".go", ".rb", ".php", ".sql", ".sh", ".bat", ".cmd", ".ps1", ".iss",
        ".gitignore", ".editorconfig", ".manifest", ".def", ".asm", ".bas", ".cls", ".lua"
    };

    private readonly string _filePath;
    private readonly string _displayTitle;

    public QuickLookDialog(string filePath, string? displayTitle = null)
    {
        InitializeComponent();
        _filePath = filePath;
        _displayTitle = displayTitle ?? Path.GetFileName(filePath);
        SourceInitialized += (_, _) => DwmHelper.ApplyDarkRoundedWindow(this);
        Loaded += (_, _) => LoadPreview();
    }

    private void LoadPreview()
    {
        TitleFileName.Text = _displayTitle;
        if (!File.Exists(_filePath))
        {
            ShowBinaryFallback("File not found on disk.");
            return;
        }

        var fi = new FileInfo(_filePath);
        string ext = fi.Extension;
        TitleMetaText.Text = $"{FormatHelper.FormatBytes(fi.Length)} · {(string.IsNullOrEmpty(ext) ? "FILE" : ext.TrimStart('.').ToUpperInvariant())}";

        if (ImageExts.Contains(ext))
        {
            try
            {
                var bmp = new BitmapImage();
                bmp.BeginInit();
                bmp.CacheOption = BitmapCacheOption.OnLoad;
                bmp.UriSource = new Uri(_filePath, UriKind.Absolute);
                bmp.EndInit();
                bmp.Freeze();

                PreviewImage.Source = bmp;
                TitleMetaText.Text = $"{bmp.PixelWidth} × {bmp.PixelHeight} px · {FormatHelper.FormatBytes(fi.Length)}";
                ImagePreviewHost.Visibility = Visibility.Visible;
                return;
            }
            catch { }
        }

        if (TextExts.Contains(ext) || IsLikelyTextFile(_filePath))
        {
            try
            {
                const int maxBytes = 256 * 1024;
                byte[] bytes;
                bool truncated = fi.Length > maxBytes;
                using (var fs = new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    int toRead = (int)Math.Min(maxBytes, fi.Length);
                    bytes = new byte[toRead];
                    int read = fs.Read(bytes, 0, toRead);
                    if (read < toRead) Array.Resize(ref bytes, read);
                }

                string content = Encoding.UTF8.GetString(bytes);
                TextPreviewBox.Text = truncated ? content + "\r\n\r\n--- [Preview truncated at 256 KiB] ---" : content;
                TextPreviewBox.Visibility = Visibility.Visible;
                WrapToggleBtn.Visibility = Visibility.Visible;
                CopyTextBtn.Visibility = Visibility.Visible;
                int lines = content.Count(c => c == '\n') + 1;
                FooterHintText.Text = truncated
                    ? $"Showing first 256 KiB of {FormatHelper.FormatBytes(fi.Length)} · Press Space or Esc to close"
                    : $"{lines:N0} lines · Press Space or Esc to close";
                return;
            }
            catch { }
        }

        ShowBinaryFallback($"{FormatHelper.FormatBytes(fi.Length)} · Modified {fi.LastWriteTime:yyyy-MM-dd HH:mm}\nBinary file — open externally or inspect checksums.");
    }

    private void ShowBinaryFallback(string info)
    {
        BinaryNameText.Text = _displayTitle;
        BinaryInfoText.Text = info;
        BinaryPreviewHost.Visibility = Visibility.Visible;
        if (FileManagerIntegration.FindDirectLookExe() != null)
            DirectLookBtn.Visibility = Visibility.Visible;
    }

    private static bool IsLikelyTextFile(string path)
    {
        try
        {
            using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            byte[] probe = new byte[Math.Min(4096, fs.Length)];
            int read = fs.Read(probe, 0, probe.Length);
            if (read == 0) return true;
            int nonPrintable = 0;
            for (int i = 0; i < read; i++)
            {
                byte b = probe[i];
                if (b == 0) return false;
                if (b < 0x09 || (b > 0x0D && b < 0x20)) nonPrintable++;
            }
            return (double)nonPrintable / read < 0.05;
        }
        catch { return false; }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape || (e.Key == Key.Space && Keyboard.Modifiers == ModifierKeys.None))
        {
            e.Handled = true;
            Close();
        }
    }

    public static string FormatHexDump(ReadOnlySpan<byte> data)
    {
        var sb = new StringBuilder(data.Length * 5);
        for (int offset = 0; offset < data.Length; offset += 16)
        {
            sb.Append(offset.ToString("X8"));
            sb.Append("  ");
            int lineLen = Math.Min(16, data.Length - offset);
            for (int i = 0; i < 16; i++)
            {
                if (i == 8) sb.Append(' ');
                if (i < lineLen) sb.Append(data[offset + i].ToString("X2")).Append(' ');
                else sb.Append("   ");
            }
            sb.Append(" |");
            for (int i = 0; i < lineLen; i++)
            {
                byte b = data[offset + i];
                sb.Append(b is >= 32 and <= 126 ? (char)b : '.');
            }
            sb.Append('|');
            if (offset + 16 < data.Length) sb.AppendLine();
        }
        return sb.ToString();
    }

    private void ShowHex_Click(object sender, RoutedEventArgs e)
    {
        if (!File.Exists(_filePath)) return;
        try
        {
            const int maxBytes = 4096;
            byte[] buf;
            long totalLen;
            using (var fs = new FileStream(_filePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                totalLen = fs.Length;
                int toRead = (int)Math.Min(maxBytes, totalLen);
                buf = new byte[toRead];
                int read = fs.Read(buf, 0, toRead);
                if (read < toRead) Array.Resize(ref buf, read);
            }

            BinaryPreviewHost.Visibility = Visibility.Collapsed;
            TextPreviewBox.TextWrapping = TextWrapping.NoWrap;
            TextPreviewBox.Text = FormatHexDump(buf);
            TextPreviewBox.Visibility = Visibility.Visible;
            CopyTextBtn.Visibility = Visibility.Visible;
            FooterHintText.Text = totalLen > maxBytes
                ? $"Hex Inspector · First 4 KiB of {FormatHelper.FormatBytes(totalLen)} · Press Space or Esc to close"
                : $"Hex Inspector · {FormatHelper.FormatBytes(totalLen)} · Press Space or Esc to close";
        }
        catch { }
    }

    private void ToggleWrap_Click(object sender, RoutedEventArgs e)
    {
        bool wrap = TextPreviewBox.TextWrapping == TextWrapping.NoWrap;
        TextPreviewBox.TextWrapping = wrap ? TextWrapping.Wrap : TextWrapping.NoWrap;
        WrapToggleBtn.Content = wrap ? "No Wrap" : "Word Wrap";
    }

    private async void CopyText_Click(object sender, RoutedEventArgs e)
    {
        if (string.IsNullOrEmpty(TextPreviewBox.Text)) return;
        Clipboard.SetText(TextPreviewBox.Text);
        CopyTextBtn.Content = "Copied ✓";
        await Task.Delay(1300);
        if (IsLoaded) CopyTextBtn.Content = "Copy Text";
    }

    private void Checksums_Click(object sender, RoutedEventArgs e)
    {
        if (File.Exists(_filePath))
        {
            var dlg = new HashDialog(_filePath) { Owner = this };
            dlg.ShowDialog();
        }
    }

    private void OpenExternal_Click(object sender, RoutedEventArgs e)
    {
        if (File.Exists(_filePath))
            Process.Start(new ProcessStartInfo(_filePath) { UseShellExecute = true });
    }

    private void OpenDirectLook_Click(object sender, RoutedEventArgs e)
    {
        if (!FileManagerIntegration.TryOpenWithDirectLook(_filePath))
            OpenExternal_Click(sender, e);
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
