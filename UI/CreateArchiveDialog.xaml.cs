using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Win32;
using Peel.Core;

namespace Peel.UI;

public partial class CreateArchiveDialog : Window
{
    private readonly List<string> _sources = new();
    private bool _pwdRevealed;
    public ArchiveCreateOptions? ResultOptions { get; private set; }

    public CreateArchiveDialog(IEnumerable<string>? initialSources = null, string? defaultDir = null)
    {
        InitializeComponent();
        SourceInitialized += (_, _) => DwmHelper.ApplyDarkRoundedWindow(this);

        if (initialSources != null)
        {
            foreach (var p in initialSources.Where(s => File.Exists(s) || Directory.Exists(s)))
                _sources.Add(Path.GetFullPath(p));
        }

        UpdateSourcesSummary(defaultDir);
        UpdateEngineHint();
    }

    private void UpdateSourcesSummary(string? defaultDir = null)
    {
        ClearSourcesBtn.Visibility = _sources.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        if (_sources.Count == 0)
        {
            SourcesSummaryText.Text = "Click + Files, + Folder, or drag items onto this window";
            if (string.IsNullOrWhiteSpace(OutputPathBox.Text))
            {
                string dir = !string.IsNullOrWhiteSpace(defaultDir) && Directory.Exists(defaultDir)
                    ? defaultDir
                    : Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
                OutputPathBox.Text = Path.Combine(dir, "Archive.zip");
            }
            return;
        }

        long knownBytes = 0;
        bool hasDir = false;
        foreach (var s in _sources)
        {
            if (File.Exists(s)) { try { knownBytes += new FileInfo(s).Length; } catch { } }
            else if (Directory.Exists(s)) hasDir = true;
        }
        string sizeSuffix = knownBytes > 0 ? $" · {(hasDir ? "≥ " : "")}{FormatHelper.FormatBytes(knownBytes)}" : "";

        if (_sources.Count == 1)
            SourcesSummaryText.Text = Path.GetFileName(_sources[0].TrimEnd('\\')) + sizeSuffix;
        else
            SourcesSummaryText.Text = $"{_sources.Count} items{sizeSuffix} ({string.Join(", ", _sources.Take(2).Select(s => Path.GetFileName(s.TrimEnd('\\'))))}{(_sources.Count > 2 ? ", ..." : "")})";

        string parent = Path.GetDirectoryName(_sources[0].TrimEnd('\\'))
            ?? defaultDir
            ?? Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        string baseName = _sources.Count == 1
            ? (Directory.Exists(_sources[0]) ? Path.GetFileName(_sources[0].TrimEnd('\\')) : Path.GetFileNameWithoutExtension(_sources[0]))
            : Path.GetFileName(parent.TrimEnd('\\'));
        if (string.IsNullOrWhiteSpace(baseName)) baseName = "Archive";

        OutputPathBox.Text = Path.Combine(parent, baseName + GetFormatExtension());
    }

    private void Dialog_DragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private void Dialog_Drop(object sender, DragEventArgs e)
    {
        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
        {
            foreach (var p in paths.Where(x => File.Exists(x) || Directory.Exists(x)))
            {
                string full = Path.GetFullPath(p);
                if (!_sources.Contains(full, StringComparer.OrdinalIgnoreCase))
                    _sources.Add(full);
            }
            UpdateSourcesSummary();
        }
    }

    private void ClearSources_Click(object sender, RoutedEventArgs e)
    {
        _sources.Clear();
        UpdateSourcesSummary();
    }

    private void TogglePwdEye_Click(object sender, RoutedEventArgs e)
    {
        _pwdRevealed = !_pwdRevealed;
        if (_pwdRevealed)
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

    private ArchiveOutputFormat GetSelectedFormat() => FormatCombo.SelectedIndex switch
    {
        1 => ArchiveOutputFormat.SevenZip,
        2 => ArchiveOutputFormat.TarGz,
        3 => ArchiveOutputFormat.Tar,
        _ => ArchiveOutputFormat.Zip
    };

    private string GetFormatExtension() => GetSelectedFormat() switch
    {
        ArchiveOutputFormat.SevenZip => ".7z",
        ArchiveOutputFormat.TarGz => ".tar.gz",
        ArchiveOutputFormat.Tar => ".tar",
        _ => ".zip"
    };

    private void UpdateEngineHint()
    {
        if (!IsLoaded) return;
        var fmt = GetSelectedFormat();
        EncryptNamesCheck.IsEnabled = fmt == ArchiveOutputFormat.SevenZip;
        bool has7z = SevenZipEngine.FindSevenZipExe() != null;
        if (!has7z && fmt != ArchiveOutputFormat.Zip)
        {
            HintText.Text = "7-Zip was not detected on this PC. Install 7-Zip or switch to ZIP (built-in engine).";
            HintText.Visibility = Visibility.Visible;
        }
        else
        {
            HintText.Visibility = Visibility.Collapsed;
        }
    }

    private void FormatCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!IsLoaded) return;
        string cur = OutputPathBox.Text.Trim();
        if (!string.IsNullOrWhiteSpace(cur))
        {
            string dir = Path.GetDirectoryName(cur) ?? "";
            string name = Path.GetFileName(cur);
            if (name.EndsWith(".tar.gz", StringComparison.OrdinalIgnoreCase)) name = name[..^7];
            else name = Path.GetFileNameWithoutExtension(name);
            OutputPathBox.Text = Path.Combine(dir, name + GetFormatExtension());
        }
        UpdateEngineHint();
    }

    private void AddFiles_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog { Title = "Select Files to Archive", Multiselect = true };
        if (dlg.ShowDialog(this) == true)
        {
            foreach (var f in dlg.FileNames)
                if (!_sources.Contains(f, StringComparer.OrdinalIgnoreCase)) _sources.Add(f);
            UpdateSourcesSummary();
        }
    }

    private void AddFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Select Folder to Archive" };
        if (dlg.ShowDialog(this) == true)
        {
            if (!_sources.Contains(dlg.FolderName, StringComparer.OrdinalIgnoreCase))
                _sources.Add(dlg.FolderName);
            UpdateSourcesSummary();
        }
    }

    private void BrowseOutput_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new SaveFileDialog
        {
            Title = "Save Archive As",
            FileName = Path.GetFileName(OutputPathBox.Text),
            InitialDirectory = Path.GetDirectoryName(OutputPathBox.Text),
            Filter = "ZIP Archive (*.zip)|*.zip|7-Zip Archive (*.7z)|*.7z|TAR.GZ (*.tar.gz)|*.tar.gz|TAR (*.tar)|*.tar"
        };
        if (dlg.ShowDialog(this) == true)
            OutputPathBox.Text = dlg.FileName;
    }

    private void Create_Click(object sender, RoutedEventArgs e)
    {
        if (_sources.Count == 0)
        {
            HintText.Text = "Please add at least one file or folder first.";
            HintText.Visibility = Visibility.Visible;
            return;
        }
        string outPath = OutputPathBox.Text.Trim();
        if (string.IsNullOrWhiteSpace(outPath))
        {
            HintText.Text = "Please specify an output archive path.";
            HintText.Visibility = Visibility.Visible;
            return;
        }

        string? splitTag = (SplitCombo.SelectedItem as ComboBoxItem)?.Tag as string;
        string pwd = _pwdRevealed ? PlainPwdBox.Text : PwdBox.Password;
        ResultOptions = new ArchiveCreateOptions
        {
            SourcePaths = new List<string>(_sources),
            OutputPath = outPath,
            Format = GetSelectedFormat(),
            Level = (CompressionPreset)Math.Clamp(LevelCombo.SelectedIndex, 0, 4),
            Password = string.IsNullOrEmpty(pwd) ? null : pwd,
            EncryptHeaders = EncryptNamesCheck.IsChecked == true,
            SplitVolumeSize = splitTag,
            DeleteSourcesAfterSuccess = DeleteSrcCheck.IsChecked == true
        };
        DialogResult = true;
        Close();
    }

    private void Cancel_Click(object sender, RoutedEventArgs e)
    {
        DialogResult = false;
        Close();
    }
}
