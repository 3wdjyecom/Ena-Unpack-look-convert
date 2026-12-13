using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using NAudio.Wave;
using Microsoft.Win32;

namespace Yoshino_USC
{
    public partial class MainWindow : Window
    {
        private enum AssetMode
        {
            None,
            Tlg,
            Pimg,
            Image,
            Video,
            Audio,
            Script,
            Text,
            Mtn
        }

        private enum MainView
        {
            Extract,
            Save,
            Tasks,
            Settings
        }

        private static readonly Brush ErrorBrush = new SolidColorBrush(Color.FromRgb(0xC0, 0x39, 0x2B));

        private readonly string? _initialPath;
        private readonly ObservableCollection<ConversionTask> _conversionTasks = new();
        private DispatcherTimer? _titleScrollTimer;
        private string _titleBase = "Ena ULC";
        private int _titleScrollOffset;
        private bool _titleScrollEnabled = true;
        private AssetMode _mode;
        private TlgImage? _image;
        private BitmapSource? _bitmap;
        private PimgFile? _pimg;
        private PimgTlgEntry? _selectedEntry;
        private ScriptDocument? _scriptDocument;
        private string? _saveFilePath;
        private bool _suppressScriptLanguageChange;
        private CgDiffWindow? _cgDiffWindow;

        private SubtitleTrack? _subtitleTrack;
        private SubtitleOverlay? _previewSubtitle;
        private SubtitleOverlay? _fullscreenSubtitle;
        private SubtitleAnimation _subtitleAnimation = SubtitleAnimation.Fade;
        private SubtitlePosition _subtitlePosition = SubtitlePosition.BottomLeft;
        private SubtitleTwoLineLayout _subtitleLayout = SubtitleTwoLineLayout.SameSide;

        private SubtitleTrack? _lyricsTrack;
        private LyricsOverlay? _lyricsOverlay;
        private IReadOnlyList<MtnImage>? _mtnImages;
        private IReadOnlyList<MtnMotionInfo>? _mtnMotions;
        private MtnImage? _selectedMtnImage;
        private MtnAnimationView? _mtnAnimationView;
        private string? _sourcePath;
        private bool _busy;
        private int _loadVersion;
        private int _previewVersion;
        private bool _mediaLoaded;
        private bool _isSeeking;
        private bool _isPlaying;
        private TimeSpan _mediaDuration;
        private DispatcherTimer? _playbackTimer;
        private DispatcherTimer? _fullscreenTimer;
        private DispatcherTimer? _fullscreenStartTimer;
        private DispatcherTimer? _colonBlinkTimer;
        private bool _colonVisible = true;
        private string? _tempAudioPath;
        private AudioPreviewPlayer? _audioPlayer;
        private bool _fullscreenActive;
        private bool _fullscreenWasPlaying;
        private bool _fullscreenPlaying;
        private bool _fullscreenSeeking;
        private TimeSpan _fullscreenReturnPosition;
        private TimeSpan _fullscreenDuration;
        private WindowStyle _previousWindowStyle;
        private WindowState _previousWindowState;
        private ResizeMode _previousResizeMode;

        private const string AllFoldersLabel = "全部文件夹";
        private MainView _currentView;
        private KrkDumpConfig? _krkDump;
        private string? _dumpOutputDirectory;
        private string? _selectedGameExe;
        private Process? _gameProcess;
        private DispatcherTimer? _processMonitorTimer;
        private DateTime _lastCpuSampleUtc;
        private TimeSpan _lastCpuTime;
        private bool _hasCpuSample;
        private DispatcherTimer? _watcherRetryTimer;
        private DispatcherTimer? _refreshDebounceTimer;
        private FileSystemWatcher? _dumpWatcher;
        private int _dumpScanVersion;
        private bool _dumpStarting;
        private List<DumpFileItem> _dumpFiles = new();
        private ListCollectionView? _dumpFileView;

        public MainWindow(string? initialPath = null)
        {
            InitializeComponent();
            _initialPath = initialPath;
            ApplyTitleScrollSetting(ToolPaths.Current.ScrollWindowTitle);

            _previewSubtitle = new SubtitleOverlay(PreviewSubtitleHost, 26, 36, 24, 760);
            _fullscreenSubtitle = new SubtitleOverlay(FullscreenSubtitleHost, 38, 60, 46, 1100);
            _lyricsOverlay = new LyricsOverlay(LyricsHost, 900);

            SubtitleAnimationCombo.ItemsSource = new[] { "淡入", "两侧滑入" };
            SubtitleAnimationCombo.SelectedIndex = 0;
            SubtitlePositionCombo.ItemsSource = new[] { "左上", "右上", "左下", "右下" };
            SubtitlePositionCombo.SelectedIndex = 2;
            SubtitleLayoutCombo.ItemsSource = new[] { "上下同侧", "上下对角" };
            SubtitleLayoutCombo.SelectedIndex = 0;
            SetFormatOptions(new[] { "PNG" }, "PNG");
            DumpCategoryCombo.ItemsSource = new[] { "全部" }
                .Concat(DumpFileScanner.Categories)
                .ToArray();
            DumpCategoryCombo.SelectedIndex = 0;
            DumpFolderCombo.ItemsSource = new[] { AllFoldersLabel };
            DumpFolderCombo.SelectedIndex = 0;
            FitWindowToWorkingArea();
            ShowView(MainView.Extract);
            Activated += (_, _) => StopTitleScrollWhileActive();
            Deactivated += (_, _) => ResumeTitleScrollWhileInactive();
            Loaded += MainWindow_Loaded;
            Closed += MainWindow_Closed;
        }

        private void FitWindowToWorkingArea()
        {
            Rect workArea = SystemParameters.WorkArea;
            if (workArea.Width < 200 || workArea.Height < 200)
                return;

            // Preserve the proportions of the reference layout on small or
            // high-DPI displays instead of stretching the right-hand panel.
            const double windowChromeWidth = 16;
            const double windowChromeHeight = 40;
            const double designWidth = 1694;
            const double designHeight = 959;

            double availableWidth = Math.Max(300, workArea.Width - 24 - windowChromeWidth);
            double availableHeight = Math.Max(300, workArea.Height - 24 - windowChromeHeight);
            double scale = Math.Min(1.0, Math.Min(availableWidth / designWidth, availableHeight / designHeight));

            Width = Math.Max(MinWidth, designWidth * scale + windowChromeWidth);
            Height = Math.Max(MinHeight, designHeight * scale + windowChromeHeight);
        }

        private async void MainWindow_Loaded(object sender, RoutedEventArgs e)
        {
            Loaded -= MainWindow_Loaded;
            InitializeKrkDump();
            StartProcessMonitor();
            if (!string.IsNullOrWhiteSpace(_initialPath) && File.Exists(_initialPath))
                await LoadFileAsync(_initialPath);
        }

        private void MainWindow_Closed(object? sender, EventArgs e)
        {
            _titleScrollTimer?.Stop();
            StopMtnAnimation();
            StopMediaPlayback();
            StopDumpWatcher();
            _watcherRetryTimer?.Stop();
            _refreshDebounceTimer?.Stop();
            _processMonitorTimer?.Stop();
            _gameProcess?.Dispose();
            _gameProcess = null;
            // Make sure no hidden window, media thread or helper keeps the
            // process alive after the main window is closed.
            try { Application.Current.Shutdown(); } catch { }
            Environment.Exit(0);
        }

        private void ShowView(MainView view)
        {
            _currentView = view;
            ExtractView.Visibility = view == MainView.Extract ? Visibility.Visible : Visibility.Collapsed;
            SaveView.Visibility = view == MainView.Save ? Visibility.Visible : Visibility.Collapsed;
            TasksView.Visibility = view == MainView.Tasks ? Visibility.Visible : Visibility.Collapsed;
            SettingsView.Visibility = view == MainView.Settings ? Visibility.Visible : Visibility.Collapsed;

            SetTabState(ExtractTabButton, view == MainView.Extract);
            SetTabState(SaveTabButton, view == MainView.Save);
            SetTabState(TasksTabButton, view == MainView.Tasks);
            SetTabState(SettingsTabButton, view == MainView.Settings);

            if (view == MainView.Settings)
            {
                SetWindowTitle("设置 - Ena ULC");
                LoadSettingsUi();
            }
            else if (view == MainView.Save)
            {
                SetWindowTitle("存档解析 - Ena ULC");
            }
            else if (view == MainView.Tasks)
            {
                SetWindowTitle("转换任务 - Ena ULC");
            }
            else
            {
                UpdateExtractTitle();
            }
        }

        private void UpdateExtractTitle()
        {
            if (string.IsNullOrEmpty(_sourcePath))
            {
                SetWindowTitle("Ena ULC");
                return;
            }

            string fileName = Path.GetFileName(_sourcePath);
            SetWindowTitle(_mode switch
            {
                AssetMode.Tlg => $"TLG 转 PNG - {fileName}",
                AssetMode.Pimg => $"PIMG 转 TLG - {fileName}",
                AssetMode.Image => $"图片预览 - {fileName}",
                AssetMode.Video => $"视频预览 - {fileName}",
                AssetMode.Audio => $"音频预览 - {fileName}",
                AssetMode.Script => $"剧本预览 - {fileName}",
                    _ => "Ena ULC"
            });
        }

        private void ApplyTitleScrollSetting(bool enabled)
        {
            _titleScrollEnabled = enabled;
            if (ScrollTitleCheckBox != null)
                ScrollTitleCheckBox.IsChecked = enabled;
            SetWindowTitle(_titleBase);
        }

        private void ScrollTitleCheckBox_Click(object sender, RoutedEventArgs e)
        {
            ApplyTitleScrollSetting(ScrollTitleCheckBox.IsChecked == true);
        }

        private void CustomTitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2)
            {
                ToggleWindowMaximize();
                return;
            }

            if (e.ButtonState == MouseButtonState.Pressed)
                DragMove();
        }

        private void TitleMinimizeButton_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }

        private void TitleMaximizeButton_Click(object sender, RoutedEventArgs e)
        {
            ToggleWindowMaximize();
        }

        private void ToggleWindowMaximize()
        {
            WindowState = WindowState == WindowState.Maximized
                ? WindowState.Normal
                : WindowState.Maximized;
        }

        private void TitleCloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void SetWindowTitle(string title)
        {
            _titleBase = title ?? "Ena ULC";
            _titleScrollOffset = 0;

            if (!_titleScrollEnabled || DisplayWidth(_titleBase) <= 24)
            {
                _titleScrollTimer?.Stop();
                Title = _titleBase;
                return;
            }

            // The native title bar and the taskbar share the same Window.Title.
            // Keep the native caption static while the window is active; only
            // run the marquee when the window is inactive/minimized, which is
            // when the taskbar title is visible.
            if (IsActive)
            {
                _titleScrollTimer?.Stop();
                Title = _titleBase;
                return;
            }

            StartTitleScroll();
        }

        private void StartTitleScroll()
        {
            _titleScrollTimer ??= new DispatcherTimer
            {
                Interval = TimeSpan.FromMilliseconds(250)
            };
            _titleScrollTimer.Tick -= TitleScrollTimer_Tick;
            _titleScrollTimer.Tick += TitleScrollTimer_Tick;
            _titleScrollTimer.Start();
            UpdateScrollingTitle();
        }

        private void StopTitleScrollWhileActive()
        {
            _titleScrollTimer?.Stop();
            Title = _titleBase;
        }

        private void ResumeTitleScrollWhileInactive()
        {
            if (_titleScrollEnabled && DisplayWidth(_titleBase) > 24)
            {
                _titleScrollOffset = 0;
                StartTitleScroll();
            }
        }

        private void TitleScrollTimer_Tick(object? sender, EventArgs e)
        {
            _titleScrollOffset++;
            if (_titleScrollOffset >= _titleBase.Length + 4)
                _titleScrollOffset = 0;
            UpdateScrollingTitle();
        }

        private void UpdateScrollingTitle()
        {
            const int maxWidth = 28;
            string padded = _titleBase + "    ";
            string looped = padded + padded;
            int offset = Math.Min(_titleScrollOffset, looped.Length - 1);
            var visible = new StringBuilder();
            int width = 0;
            for (int i = offset; i < looped.Length && width < maxWidth; i++)
            {
                int cellWidth = IsWideCharacter(looped[i]) ? 2 : 1;
                if (width + cellWidth > maxWidth && visible.Length > 0)
                    break;
                visible.Append(looped[i]);
                width += cellWidth;
            }
            Title = visible.Length > 0 ? visible.ToString() : _titleBase;
        }

        private static int DisplayWidth(string text)
        {
            int width = 0;
            foreach (char ch in text)
                width += IsWideCharacter(ch) ? 2 : 1;
            return width;
        }

        private static bool IsWideCharacter(char ch)
        {
            return (ch >= '\u1100' && ch <= '\u115F') ||
                   (ch >= '\u2E80' && ch <= '\uA4CF') ||
                   (ch >= '\uAC00' && ch <= '\uD7A3') ||
                   (ch >= '\uF900' && ch <= '\uFAFF') ||
                   (ch >= '\uFE30' && ch <= '\uFE4F') ||
                   (ch >= '\uFF00' && ch <= '\uFF60') ||
                   (ch >= '\uFFE0' && ch <= '\uFFE6');
        }

        private static void SetTabState(Button button, bool active)
        {
            button.Background = active
                ? new SolidColorBrush(Color.FromRgb(0x16, 0x16, 0x16))
                : Brushes.White;
            button.Foreground = active
                ? Brushes.White
                : new SolidColorBrush(Color.FromRgb(0x16, 0x16, 0x16));
        }

        private void ExtractTabButton_Click(object sender, RoutedEventArgs e)
        {
            ShowView(MainView.Extract);
        }

        private void SaveTabButton_Click(object sender, RoutedEventArgs e)
        {
            ShowView(MainView.Save);
        }

        private async void OpenSaveFileButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "打开 Kirikiri 存档",
                Filter = "Kirikiri 存档 (*.asd;*.ksd;*.sav;*.dat;*.txt)|*.asd;*.ksd;*.sav;*.dat;*.txt|所有文件 (*.*)|*.*",
                Multiselect = false
            };

            if (dialog.ShowDialog(this) != true)
                return;

            OpenSaveFileButton.IsEnabled = false;
            SaveStatusText.Text = "正在读取并还原存档…";
            try
            {
                string path = dialog.FileName;
                SaveParseResult result = await Task.Run(() => SaveFileService.Parse(path));
                _saveFilePath = path;
                UnlockGalleryButton.Visibility = Visibility.Collapsed;
                SaveFileNameText.Text = Path.GetFileName(path);
                SaveFilePathText.Text = path;
                SaveFileSizeText.Text = FormatFileSize(new FileInfo(path).Length);
                SaveFileFormatText.Text = result.Format;
                SaveFileEncodingText.Text = result.IsBinary
                    ? result.EncodingName
                    : result.EncodingName + " · " + FormatFileSize(result.DecodedByteLength);
                SaveFileLineCountText.Text = result.LineCount.ToString("N0") + " 行";
                SaveContentBox.Text = result.Text;
                SaveEmptyText.Visibility = string.IsNullOrEmpty(result.Text)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
                SaveStatusText.Text = result.IsBinary
                    ? "解析完成（二进制预览）"
                    : "解析完成 · 内容已还原";
                SaveContentBox.ScrollToHome();

                if (result.SavePoints.Count > 0)
                {
                    var pointView = new ListCollectionView(result.SavePoints.ToList());
                    pointView.GroupDescriptions.Add(new PropertyGroupDescription(nameof(SavePoint.Group)));
                    SavePointList.ItemsSource = pointView;
                    SavePointCountText.Text = $"共 {result.SavePoints.Count} 个存档点";
                    SavePointList.SelectedIndex = 0;
                    SaveBrowserPanel.Visibility = Visibility.Visible;
                    SaveRawPanel.Visibility = Visibility.Collapsed;
                    SaveRawButton.Visibility = Visibility.Visible;
                    SaveRawButton.Content = "原始文本";
                }
                else
                {
                    SavePointList.ItemsSource = null;
                    SavePointCountText.Text = string.Empty;
                    SaveBrowserPanel.Visibility = Visibility.Collapsed;
                    SaveRawPanel.Visibility = Visibility.Visible;
                    SaveRawButton.Visibility = Visibility.Collapsed;
                }
            }
            catch (Exception ex)
            {
                SaveStatusText.Text = "解析失败：" + ex.Message;
                SaveContentBox.Text = string.Empty;
                SaveEmptyText.Visibility = Visibility.Visible;
                MessageBox.Show(
                    this,
                    "读取存档失败。\n\n" + ex.Message,
                    "Ena ULC",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                OpenSaveFileButton.IsEnabled = true;
            }
        }

        private async void UnlockGalleryButton_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrWhiteSpace(_saveFilePath))
                return;

            try
            {
                string savePath = _saveFilePath;
                GalleryUnlockPlan plan = await Task.Run(() =>
                    DatasuUnlockService.CreatePlan(savePath, _dumpOutputDirectory));
                string message =
                    "请确认当前 datasu 文件与提取素材时的游戏版本、文件夹完全匹配。\n" +
                    "如果游戏版本或目录不对，请重新提取，或更换为正确的游戏文件夹后再操作。\n\n" +
                    $"当前文件：{Path.GetFileName(savePath)}\n" +
                    (string.IsNullOrEmpty(plan.ReferencePath)
                        ? "未找到可参考的通关存档，将只写入 CG / 音乐和已有线路标记。\n"
                        : $"参考通关存档：{Path.GetFileName(plan.ReferencePath)}\n") +
                    $"\nCG 通关标记：{plan.CgKeys.Count} 个\n" +
                    $"音乐通关标记：{plan.BgmKeys.Count} 首\n" +
                    $"线路 / 剧情进度标记：{plan.ProgressKeys.Count} 个\n\n" +
                    "写入前会备份原文件为 .bak.时间戳。是否继续？";
                if (MessageBox.Show(
                        this, message, "开启所有进度",
                        MessageBoxButton.YesNo, MessageBoxImage.Warning) != MessageBoxResult.Yes)
                    return;

                UnlockGalleryButton.IsEnabled = false;
                SaveStatusText.Text = "正在写入通关标记…";
                GalleryUnlockResult result = await Task.Run(() =>
                    DatasuUnlockService.Apply(plan));
                SaveContentBox.Text = SaveFileService.Parse(savePath).Text;
                SaveStatusText.Text =
                    $"已写入 CG {result.CgCount} · 音乐 {result.BgmCount} · 进度 {result.ProgressCount}";
                ToastWindow.ShowToast(
                    "所有进度已写入",
                    $"CG {result.CgCount} 个 · 音乐 {result.BgmCount} 首 · 进度 {result.ProgressCount} 项\n备份：{Path.GetFileName(result.BackupPath)}",
                    true);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    "写入通关标记失败。\n\n" + ex.Message,
                    "Ena ULC",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                UnlockGalleryButton.IsEnabled = true;
            }
        }

        private void SavePointList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (SavePointList.SelectedItem is not SavePoint point)
                return;

            SaveDetailSlot.Text = $"{point.Group} · {point.SlotLabel}";
            SaveDetailSentence.Text = point.Sentence;
            SaveDetailChapter.Text = point.Chapter;
            SaveDetailDate.Text = point.Date;
        }

        private void SaveRawButton_Click(object sender, RoutedEventArgs e)
        {
            if (SaveBrowserPanel.Visibility == Visibility.Visible)
            {
                SaveBrowserPanel.Visibility = Visibility.Collapsed;
                SaveRawPanel.Visibility = Visibility.Visible;
                SaveRawButton.Content = "返回存档点";
            }
            else
            {
                SaveBrowserPanel.Visibility = Visibility.Visible;
                SaveRawPanel.Visibility = Visibility.Collapsed;
                SaveRawButton.Content = "原始文本";
            }
        }

        private static string FormatFileSize(long bytes)
        {
            if (bytes < 1024)
                return bytes + " B";
            if (bytes < 1024 * 1024)
                return (bytes / 1024.0).ToString("0.0") + " KB";
            return (bytes / 1024.0 / 1024.0).ToString("0.00") + " MB";
        }

        private void SettingsTabButton_Click(object sender, RoutedEventArgs e)
        {
            ShowView(MainView.Settings);
        }

        private void TasksTabButton_Click(object sender, RoutedEventArgs e)
        {
            ShowView(MainView.Tasks);
        }

        private void LoadSettingsUi()
        {
            _krkDump = KrkDumpConfig.Find();
            SettingsPathBox.Text = _krkDump?.OutputDirectory ?? string.Empty;
            SettingsConfigPathText.Text = _krkDump == null
                ? "配置文件：未找到 krkrdump\\KrkrDump.json"
                : "配置文件：" + _krkDump.ConfigPath;

            SettingsKrkDumpBox.Text = ToolPaths.Current.KrkrdumpDirectory;
            if (string.IsNullOrWhiteSpace(SettingsKrkDumpBox.Text) && _krkDump != null)
                SettingsKrkDumpBox.Text = _krkDump.DirectoryPath;

            SettingsFfmpegBox.Text = ToolPaths.Current.FfmpegPath;
            if (string.IsNullOrWhiteSpace(SettingsFfmpegBox.Text))
                SettingsFfmpegBox.Text = FfmpegLocator.Find() ?? string.Empty;

            SettingsPsbBox.Text = ToolPaths.Current.PsbDecompilePath;
            ScrollTitleCheckBox.IsChecked = ToolPaths.Current.ScrollWindowTitle;
            ApplyTitleScrollSetting(ToolPaths.Current.ScrollWindowTitle);
            if (string.IsNullOrWhiteSpace(SettingsPsbBox.Text))
                SettingsPsbBox.Text = PsbScriptService.FindTool() ?? string.Empty;

            SettingsStatusText.Text = string.Empty;
            ToolPathStatusText.Foreground = new SolidColorBrush(Color.FromRgb(0x88, 0x88, 0x88));
            ToolPathStatusText.Text = "修改工具路径后点「确定」写入 toolpaths.json。";
            UpdateCacheSizeText();
        }

        private void UpdateCacheSizeText()
        {
            try
            {
                long size = CacheCleaner.MeasureBytes();
                CacheSizeText.Text = "当前缓存：" + CacheCleaner.FormatSize(size);
            }
            catch
            {
                CacheSizeText.Text = "当前缓存：—";
            }
        }

        private void BrowseOutputButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFolderDialog { Title = "选择 KrkrDump 输出目录", Multiselect = false };
            if (!string.IsNullOrWhiteSpace(SettingsPathBox.Text) && Directory.Exists(SettingsPathBox.Text))
                dialog.InitialDirectory = SettingsPathBox.Text;
            if (dialog.ShowDialog(this) == true)
                SettingsPathBox.Text = dialog.FolderName;
        }

        private void BrowseKrkDumpButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFolderDialog { Title = "选择 KrkrDump 目录", Multiselect = false };
            if (Directory.Exists(SettingsKrkDumpBox.Text))
                dialog.InitialDirectory = SettingsKrkDumpBox.Text;
            if (dialog.ShowDialog(this) == true)
                SettingsKrkDumpBox.Text = dialog.FolderName;
        }

        private void BrowseFfmpegButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "选择 ffmpeg.exe",
                Filter = "ffmpeg.exe|ffmpeg.exe|可执行文件 (*.exe)|*.exe"
            };
            if (File.Exists(SettingsFfmpegBox.Text))
                dialog.InitialDirectory = Path.GetDirectoryName(SettingsFfmpegBox.Text);
            if (dialog.ShowDialog(this) == true)
                SettingsFfmpegBox.Text = dialog.FileName;
        }

        private void DownloadKrkrDumpButton_Click(object sender, RoutedEventArgs e)
        {
            OpenExternalPage("https://github.com/crskycode/KrkrDump/releases");
        }

        private void DownloadFfmpegButton_Click(object sender, RoutedEventArgs e)
        {
            OpenExternalPage("https://github.com/BtbN/FFmpeg-Builds/releases");
        }

        private void DownloadPsbButton_Click(object sender, RoutedEventArgs e)
        {
            OpenExternalPage("https://github.com/UlyssesWu/FreeMote/releases");
        }

        private static void OpenExternalPage(string url)
        {
            try
            {
                Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch
            {
                // The shell may not have a default browser.
            }
        }

        private void BrowsePsbButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "选择 PsbDecompile.exe",
                Filter = "PsbDecompile.exe|PsbDecompile.exe|可执行文件 (*.exe)|*.exe"
            };
            if (File.Exists(SettingsPsbBox.Text))
                dialog.InitialDirectory = Path.GetDirectoryName(SettingsPsbBox.Text);
            if (dialog.ShowDialog(this) == true)
                SettingsPsbBox.Text = dialog.FileName;
        }

        private const string ProjectUrl = "https://github.com/3wdjyecom/Ena-Unpack-look-convert";

        private void ApplyToolPathsButton_Click(object sender, RoutedEventArgs e)
        {
            var settings = new ToolPathSettings
            {
                KrkrdumpDirectory = SettingsKrkDumpBox.Text.Trim(),
                FfmpegPath = SettingsFfmpegBox.Text.Trim(),
                PsbDecompilePath = SettingsPsbBox.Text.Trim(),
                ScrollWindowTitle = ScrollTitleCheckBox.IsChecked == true
            };

            string? invalid = ValidateToolPathInput(settings);
            if (invalid != null)
            {
                ToolPathStatusText.Foreground = ErrorBrush;
                ToolPathStatusText.Text = invalid;
                return;
            }

            if (!ToolPaths.Save(settings, out string error))
            {
                ToolPathStatusText.Foreground = ErrorBrush;
                ToolPathStatusText.Text = "保存失败：" + error;
                return;
            }

            // 回填规范化后的值，让用户看到真正写进 json 的内容
            SettingsKrkDumpBox.Text = ToolPaths.Current.KrkrdumpDirectory;
            SettingsFfmpegBox.Text = ToolPaths.Current.FfmpegPath;
            SettingsPsbBox.Text = ToolPaths.Current.PsbDecompilePath;

            ToolPathStatusText.Foreground = new SolidColorBrush(Color.FromRgb(0x18, 0x9B, 0x45));
            ToolPathStatusText.Text = "已保存到：" + ToolPaths.SettingsPath;
            ToastWindow.ShowToast("工具路径已保存", "已写入 toolpaths.json，重启后依然生效。", true);
        }

        private static string? ValidateToolPathInput(ToolPathSettings settings)
        {
            if (!string.IsNullOrWhiteSpace(settings.KrkrdumpDirectory) &&
                !Directory.Exists(settings.KrkrdumpDirectory))
                return "KrkrDump 目录不存在：" + settings.KrkrdumpDirectory;

            if (!string.IsNullOrWhiteSpace(settings.FfmpegPath) &&
                !File.Exists(settings.FfmpegPath))
                return "ffmpeg.exe 不存在：" + settings.FfmpegPath;

            if (!string.IsNullOrWhiteSpace(settings.PsbDecompilePath) &&
                !File.Exists(settings.PsbDecompilePath))
                return "PsbDecompile.exe 不存在：" + settings.PsbDecompilePath;

            return null;
        }

        private void OpenProjectButton_Click(object sender, RoutedEventArgs e)
        {
            OpenExternalPage(ProjectUrl);
        }

        private void SaveSettingsButton_Click(object sender, RoutedEventArgs e)
        {
            var toolSettings = new ToolPathSettings
            {
                KrkrdumpDirectory = SettingsKrkDumpBox.Text.Trim(),
                FfmpegPath = SettingsFfmpegBox.Text.Trim(),
                PsbDecompilePath = SettingsPsbBox.Text.Trim(),
                ScrollWindowTitle = ScrollTitleCheckBox.IsChecked == true
            };

            if (!ToolPaths.Save(toolSettings, out string toolError))
            {
                SettingsStatusText.Foreground = ErrorBrush;
                SettingsStatusText.Text = "工具路径保存失败：" + toolError;
                return;
            }

            string path = SettingsPathBox.Text.Trim();
            try
            {
                _krkDump = KrkDumpConfig.Find();
                if (_krkDump == null)
                {
                    SettingsStatusText.Foreground = new SolidColorBrush(Color.FromRgb(0xC0, 0x80, 0x20));
                    SettingsStatusText.Text = "工具路径已保存，但未找到 KrkrDump.json，输出目录未同步。";
                    SettingsConfigPathText.Text = "配置文件：未找到 krkrdump\\KrkrDump.json";
                    return;
                }

                SettingsConfigPathText.Text = "配置文件：" + _krkDump.ConfigPath;
                if (string.IsNullOrWhiteSpace(path))
                {
                    SettingsStatusText.Foreground = new SolidColorBrush(Color.FromRgb(0x18, 0x9B, 0x45));
                    SettingsStatusText.Text = "工具路径已保存。";
                    return;
                }

                Directory.CreateDirectory(path);
                string normalized = Path.GetFullPath(path);

                JsonNode? node = JsonNode.Parse(File.ReadAllText(_krkDump.ConfigPath));
                if (node is not JsonObject root)
                    throw new InvalidDataException("KrkrDump.json 根节点不是对象。");

                root["outputDirectory"] = normalized;
                var options = new JsonSerializerOptions { WriteIndented = true };
                File.WriteAllText(_krkDump.ConfigPath, root.ToJsonString(options), new UTF8Encoding(false));

                _krkDump = KrkDumpConfig.Find();
                ConfigureDumpSource(normalized, true);
                DumpOutputPathText.Text = normalized;
                SettingsStatusText.Foreground = new SolidColorBrush(Color.FromRgb(0x18, 0x9B, 0x45));
                SettingsStatusText.Text = "工具路径和输出目录已保存。";
                ToastWindow.ShowToast("设置已保存", "工具路径与抓取目录已更新。", true);
            }
            catch (Exception ex)
            {
                SettingsStatusText.Foreground = ErrorBrush;
                SettingsStatusText.Text = "保存失败：" + ex.Message;
            }
        }

        private void StartProcessMonitor()
        {
            _processMonitorTimer?.Stop();
            _processMonitorTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _processMonitorTimer.Tick += (_, _) => UpdateProcessStatus();
            _processMonitorTimer.Start();
            UpdateProcessStatus();
        }

        private void UpdateProcessStatus()
        {
            bool dumpRunning = IsProcessRunning("KrkrDumpLoader") || IsProcessRunning("KrkrDump");
            if (dumpRunning)
            {
                DumpStatusText.Text = "● KrkrDump 已启动";
                DumpStatusText.Foreground = new SolidColorBrush(Color.FromRgb(0x18, 0x9B, 0x45));
            }
            else
            {
                DumpStatusText.Text = "未检测到 KrkrDump 进程";
                DumpStatusText.Foreground = new SolidColorBrush(Color.FromRgb(0x77, 0x77, 0x77));
            }

            if (string.IsNullOrWhiteSpace(_selectedGameExe))
            {
                ClearGameProcessInfo();
                return;
            }

            Process? game = FindGameProcess(_selectedGameExe);
            if (game == null)
            {
                ClearGameProcessInfo();
                return;
            }

            if (_gameProcess == null || _gameProcess.Id != game.Id)
            {
                _gameProcess?.Dispose();
                _gameProcess = game;
                _hasCpuSample = false;
            }
            else
            {
                game.Dispose();
            }

            try
            {
                Process process = _gameProcess!;
                process.Refresh();
                if (process.HasExited)
                {
                    ClearGameProcessInfo();
                    return;
                }

                DateTime now = DateTime.UtcNow;
                TimeSpan cpu = process.TotalProcessorTime;
                double percent = 0;
                if (_hasCpuSample)
                {
                    double elapsed = (now - _lastCpuSampleUtc).TotalMilliseconds;
                    if (elapsed > 0)
                        percent = (cpu - _lastCpuTime).TotalMilliseconds / elapsed / Environment.ProcessorCount * 100.0;
                }

                _lastCpuSampleUtc = now;
                _lastCpuTime = cpu;
                _hasCpuSample = true;

                GameProcessText.Text = $"游戏进程：{process.ProcessName}（PID {process.Id}）";
                GameCpuText.Text = $"CPU：{Math.Max(0, percent):0.0}%";
                GameMemoryText.Text = $"内存：{process.WorkingSet64 / 1024.0 / 1024.0:0.0} MB";
            }
            catch
            {
                GameProcessText.Text = "游戏进程：—";
                GameCpuText.Text = "CPU：—";
                GameMemoryText.Text = "内存：—";
            }
        }

        private void ClearGameProcessInfo()
        {
            _gameProcess?.Dispose();
            _gameProcess = null;
            _hasCpuSample = false;
            GameProcessText.Text = "游戏进程：—";
            GameCpuText.Text = "CPU：—";
            GameMemoryText.Text = "内存：—";
        }

        private static bool IsProcessRunning(string processName)
        {
            Process[] processes = Process.GetProcessesByName(processName);
            try
            {
                return processes.Length > 0;
            }
            finally
            {
                foreach (Process process in processes)
                    process.Dispose();
            }
        }

        private static Process? FindGameProcess(string gameExe)
        {
            try
            {
                string fullPath = Path.GetFullPath(gameExe);
                string processName = Path.GetFileNameWithoutExtension(gameExe);
                Process? best = null;
                DateTime bestStart = DateTime.MinValue;

                foreach (Process process in Process.GetProcessesByName(processName))
                {
                    try
                    {
                        string? path = process.MainModule?.FileName;
                        if (string.IsNullOrEmpty(path) ||
                            !string.Equals(Path.GetFullPath(path), fullPath, StringComparison.OrdinalIgnoreCase))
                        {
                            process.Dispose();
                            continue;
                        }

                        DateTime start = process.StartTime;
                        if (best == null || start > bestStart)
                        {
                            best?.Dispose();
                            best = process;
                            bestStart = start;
                        }
                        else
                        {
                            process.Dispose();
                        }
                    }
                    catch
                    {
                        process.Dispose();
                    }
                }

                return best;
            }
            catch
            {
                return null;
            }
        }

        // -----------------------------------------------------------------
        // TLG / PIMG loading and preview
        // -----------------------------------------------------------------

        private async Task LoadMtnAsync(string path)
        {
            int version = ++_loadVersion;
            _previewVersion++;
            StopMediaPlayback();
            SetBusy(true);

            string previousPlaceholder = PlaceholderText.Text;
            PlaceholderText.Text = "正在解析 MTN…";
            PlaceholderText.Visibility = Visibility.Visible;
            PreviewImage.Visibility = Visibility.Collapsed;
            MtnPanel.Visibility = Visibility.Collapsed;

            try
            {
                IReadOnlyList<MtnImage> images = await Task.Run(() => MtnDecoder.Decode(path));
                if (version != _loadVersion)
                    return;

                _mode = AssetMode.Mtn;
                StopMtnAnimation();
                _image = null;
                _pimg = null;
                _scriptDocument = null;
                _mtnImages = images;
                _selectedMtnImage = images[0];
                _bitmap = images[0].Image;
                _sourcePath = path;

                ApplyPreviewLayout(true);
                PimgList.ItemsSource = null;
                PimgPanel.Visibility = Visibility.Collapsed;
                MtnPanel.Visibility = Visibility.Visible;
                MtnTitle.Text = $"MTN 内容  ·  {images.Count} 张 SD 图片";
                IReadOnlyList<MtnMotionInfo> motions = MtnMotionService.GetMotions(path);
                _mtnMotions = motions;
                MtnMotionCombo.ItemsSource = motions;
                string? character = MtnMotionService.GetCharacterName(path);
                int initialMotion = -1;
                if (!string.IsNullOrWhiteSpace(character))
                {
                    for (int i = 0; i < motions.Count; i++)
                    {
                        if (motions[i].HasBackground &&
                            motions[i].LastTime > 1 &&
                            motions[i].Name.StartsWith(character, StringComparison.OrdinalIgnoreCase))
                        {
                            initialMotion = i;
                            break;
                        }
                    }
                }
                if (initialMotion < 0)
                {
                    for (int i = 0; i < motions.Count; i++)
                    {
                        if (motions[i].HasBackground &&
                            motions[i].Name.EndsWith("A", StringComparison.OrdinalIgnoreCase))
                        {
                            initialMotion = i;
                            break;
                        }
                    }
                }
                if (initialMotion < 0)
                {
                    for (int i = 0; i < motions.Count; i++)
                    {
                        if (motions[i].HasBackground)
                        {
                            initialMotion = i;
                            break;
                        }
                    }
                }
                MtnMotionCombo.SelectedIndex = initialMotion >= 0 ? initialMotion : (motions.Count > 0 ? 0 : -1);
                MotionPlayButton.IsEnabled = motions.Count > 0;
                MotionSeriesButton.IsEnabled = motions.Count > 0;
                MtnList.ItemsSource = images;
                MtnList.SelectedIndex = 0;
                SetFormatOptions(new[] { "PNG", "JPG", "BMP", "WEBP" }, "PNG");
                ShowImagePreview(images[0].Image);
                SetWindowTitle($"MTN 预览 - {Path.GetFileName(path)}");
            }
            catch (Exception ex)
            {
                if (version != _loadVersion)
                    return;
                RestorePreview(previousPlaceholder);
                MessageBox.Show(
                    this,
                    "无法解析这个 MTN 文件。\n\n" + ex.Message,
                    "MTN / SD 图片",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                if (version == _loadVersion)
                    SetBusy(false);
            }
        }

        private void MtnList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_mode != AssetMode.Mtn || MtnList.SelectedItem is not MtnImage image)
                return;

            _selectedMtnImage = image;
            _bitmap = image.Image;
            ShowImagePreview(image.Image);
            SetWindowTitle($"MTN 预览 - {Path.GetFileName(_sourcePath ?? string.Empty)}");
        }

        private void MotionPlayButton_Click(object sender, RoutedEventArgs e)
        {
            StartMtnAnimation(false);
        }

        private void MotionSeriesButton_Click(object sender, RoutedEventArgs e)
        {
            StartMtnAnimation(true);
        }

        private void MtnMotionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_busy && _mode == AssetMode.Mtn &&
                MtnMotionCombo.SelectedItem is MtnMotionInfo motion)
                _mtnAnimationView?.SelectMotion(motion.Name);
        }

        private void StartMtnAnimation(bool useDefault)
        {
            if (_busy || _mode != AssetMode.Mtn || string.IsNullOrWhiteSpace(_sourcePath))
                return;

            MtnAnimationRenderer? renderer = null;
            SetBusy(true);
            try
            {
                if (_mtnAnimationView != null)
                {
                    if (MtnMotionCombo.SelectedItem is MtnMotionInfo selected)
                        _mtnAnimationView.SelectMotion(selected.Name);
                    return;
                }

                renderer = MtnAnimationRenderer.Load(_sourcePath);
                string initial = !useDefault && MtnMotionCombo.SelectedItem is MtnMotionInfo motion
                    ? motion.Name : renderer.DefaultMotion;
                var view = new MtnAnimationView(renderer, initial);
                _mtnAnimationView = view;
                MtnAnimationHost.Content = view;
                MtnAnimationHost.Visibility = Visibility.Visible;
                PreviewImage.Visibility = Visibility.Collapsed;
                PreviewMedia.Visibility = Visibility.Collapsed;
                PlaceholderText.Visibility = Visibility.Collapsed;
                renderer = null; // The embedded view owns and disposes the renderer.
            }
            catch (Exception ex)
            {
                renderer?.Dispose();
                StopMtnAnimation();
                MessageBox.Show(this, "MTN 动画打开失败。\n\n" + ex.Message,
                    "MTN 动画", MessageBoxButton.OK, MessageBoxImage.Error);
            }
            finally { SetBusy(false); }
        }

        private void StopMtnAnimation()
        {
            _mtnAnimationView?.Dispose();
            _mtnAnimationView = null;
            MtnAnimationHost.Content = null;
            MtnAnimationHost.Visibility = Visibility.Collapsed;
        }

        private async void ExportAllMtnButton_Click(object sender, RoutedEventArgs e)
        {
            if (_mtnImages == null || _mtnImages.Count == 0)
                return;

            var dialog = new OpenFolderDialog
            {
                Title = "选择 SD 图片导出目录",
                Multiselect = false
            };
            if (!string.IsNullOrWhiteSpace(_sourcePath))
                dialog.InitialDirectory = Path.GetDirectoryName(_sourcePath);
            if (dialog.ShowDialog(this) != true)
                return;

            string outputDirectory = dialog.FolderName;
            SetBusy(true);
            try
            {
                IReadOnlyList<MtnImage> images = _mtnImages;
                IReadOnlyList<string> written = await Task.Run(
                    () => MtnDecoder.ExportImages(images, outputDirectory));
                ToastWindow.ShowToast(
                    "MTN 导出完成",
                    $"已导出 {written.Count} 张 SD 图片到：\n{outputDirectory}",
                    true);
                ShellOperations.OpenFolder(outputDirectory, out _);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    "MTN 导出失败。\n\n" + ex.Message,
                    "MTN / SD 图片",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private async void OpenButton_Click(object sender, RoutedEventArgs e)
        {
            if (_busy)
                return;

            var dialog = new OpenFileDialog
            {
                Title = "打开素材文件",
                Filter = "支持的素材 (*.tlg;*.tlg5;*.tlg6;*.pimg;*.png;*.amv;*.wmv;*.mp4;*.ogg;*.opus;*.mp3;*.ks.scn;*.mtn;*.tjs;*.sli;*.csv;*.txt;*.ks;*.json)|*.tlg;*.tlg5;*.tlg6;*.pimg;*.png;*.amv;*.wmv;*.mp4;*.ogg;*.opus;*.mp3;*.ks.scn;*.mtn;*.tjs;*.sli;*.csv;*.txt;*.ks;*.json|TLG / PIMG (*.tlg;*.pimg)|*.tlg;*.tlg5;*.tlg6;*.pimg|图片 (*.png)|*.png|视频 (*.amv;*.wmv;*.mp4)|*.amv;*.wmv;*.mp4|音频 (*.ogg;*.opus;*.mp3)|*.ogg;*.opus;*.mp3|剧本 (*.ks.scn;*.tjs;*.sli;*.csv;*.txt;*.ks)|*.ks.scn;*.tjs;*.sli;*.csv;*.txt;*.ks|MTN (*.mtn)|*.mtn|所有文件 (*.*)|*.*",
                CheckFileExists = true,
                Multiselect = false
            };

            if (dialog.ShowDialog(this) == true)
                await LoadFileAsync(dialog.FileName);
        }

        private async Task LoadFileAsync(string path)
        {
            if (_fullscreenActive)
                ExitFullscreen();
            if (_currentView != MainView.Extract)
                ShowView(MainView.Extract);
            path = Path.GetFullPath(path);
            if (path.EndsWith(".ks.scn", StringComparison.OrdinalIgnoreCase))
            {
                await LoadScriptAsync(path);
                return;
            }

            if (TextPreviewService.IsTextPreviewFile(path))
            {
                await LoadTextAsync(path);
                return;
            }

            string extension = Path.GetExtension(path);
            if (extension.Equals(".mtn", StringComparison.OrdinalIgnoreCase))
            {
                await LoadMtnAsync(path);
                return;
            }
            if (extension.Equals(".pimg", StringComparison.OrdinalIgnoreCase))
                await LoadPimgAsync(path);
            else if (extension.Equals(".tlg", StringComparison.OrdinalIgnoreCase) ||
                     extension.Equals(".tlg5", StringComparison.OrdinalIgnoreCase) ||
                     extension.Equals(".tlg6", StringComparison.OrdinalIgnoreCase))
                await LoadTlgAsync(path);
            else if (extension.Equals(".png", StringComparison.OrdinalIgnoreCase))
                await LoadImageAsync(path);
            else if (extension.Equals(".amv", StringComparison.OrdinalIgnoreCase))
                await LoadAmvAsync(path);
            else if (extension.Equals(".wmv", StringComparison.OrdinalIgnoreCase) ||
                     extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase))
                await LoadVideoAsync(path);
            else if (extension.Equals(".ogg", StringComparison.OrdinalIgnoreCase) ||
                     extension.Equals(".opus", StringComparison.OrdinalIgnoreCase) ||
                     extension.Equals(".mp3", StringComparison.OrdinalIgnoreCase) ||
                     extension.Equals(".wav", StringComparison.OrdinalIgnoreCase))
                await LoadAudioAsync(path);
            else
                ToastWindow.ShowToast("不支持的文件", "目前支持 TLG、PIMG、PNG、AMV、WMV、MP4、OGG、Opus、MP3 和 WAV 文件。", false);
        }

        private async Task LoadTlgAsync(string path)
        {
            int version = ++_loadVersion;
            _previewVersion++;
            StopMediaPlayback();
            SetBusy(true);

            string previousPlaceholder = PlaceholderText.Text;
            PlaceholderText.Text = "正在载入…";
            PlaceholderText.Visibility = Visibility.Visible;
            PreviewImage.Visibility = Visibility.Collapsed;

            try
            {
                var result = await Task.Run(() =>
                {
                    var decoded = TlgDecoder.Decode(path);
                    return (Image: decoded, Bitmap: decoded.CreateBitmapSource());
                });

                if (version != _loadVersion)
                    return;

                _mode = AssetMode.Tlg;
                _image = result.Image;
                _bitmap = result.Bitmap;
                _pimg = null;
                _selectedEntry = null;
                _sourcePath = path;

                ApplyPreviewLayout(false);
                PimgList.ItemsSource = null;
                SetFormatOptions(new[] { "PNG", "JPG", "BMP", "WEBP" }, "PNG");
                ShowImagePreview(_bitmap);
                SetWindowTitle($"TLG 转 PNG - {Path.GetFileName(path)}");
            }
            catch (Exception ex)
            {
                if (version != _loadVersion)
                    return;
                RestorePreview(previousPlaceholder);
                MessageBox.Show(
                    this,
                    "无法打开这个文件。\n\n" + ex.Message,
                    "Ena ULC",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                if (version == _loadVersion)
                    SetBusy(false);
            }
        }

        private async Task LoadPimgAsync(string path)
        {
            int version = ++_loadVersion;
            _previewVersion++;
            StopMediaPlayback();
            SetBusy(true);

            string previousPlaceholder = PlaceholderText.Text;
            PlaceholderText.Text = "正在载入…";
            PlaceholderText.Visibility = Visibility.Visible;
            PreviewImage.Visibility = Visibility.Collapsed;

            try
            {
                PimgFile pimg = await Task.Run(() => PimgFile.Load(path));
                if (version != _loadVersion)
                    return;

                _mode = AssetMode.Pimg;
                _image = null;
                _bitmap = null;
                _pimg = pimg;
                _selectedEntry = null;
                _sourcePath = path;

                ApplyPreviewLayout(true);
                PimgPanel.Visibility = Visibility.Visible;
                MtnPanel.Visibility = Visibility.Collapsed;
                PimgTitle.Text = $"PIMG 内容  ·  {pimg.Entries.Count} 个 TLG";
                PimgList.ItemsSource = null;
                PimgList.ItemsSource = pimg.Entries;
                SetFormatOptions(new[] { "TLG", "PNG", "JPG", "BMP", "WEBP" }, "TLG");
                SetWindowTitle($"PIMG 转 TLG - {Path.GetFileName(path)}");

                if (pimg.Entries.Count > 0)
                    PimgList.SelectedIndex = 0;
                else
                    PlaceholderText.Text = "预览区";
            }
            catch (Exception ex)
            {
                if (version != _loadVersion)
                    return;
                RestorePreview(previousPlaceholder);
                MessageBox.Show(
                    this,
                    "无法打开这个 PIMG 文件。\n\n" + ex.Message,
                    "Ena ULC",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                if (version == _loadVersion)
                    SetBusy(false);
            }
        }

        private async Task LoadImageAsync(string path)
        {
            int version = ++_loadVersion;
            _previewVersion++;
            StopMediaPlayback();
            SetBusy(true);

            string previousPlaceholder = PlaceholderText.Text;
            PlaceholderText.Text = "正在载入图片…";
            PlaceholderText.Visibility = Visibility.Visible;
            PreviewImage.Visibility = Visibility.Collapsed;

            try
            {
                BitmapImage bitmap = await Task.Run(() => LoadBitmap(path));
                if (version != _loadVersion)
                    return;

                _mode = AssetMode.Image;
                _image = null;
                _pimg = null;
                _selectedEntry = null;
                _bitmap = bitmap;
                _sourcePath = path;

                ApplyPreviewLayout(false);
                PimgList.ItemsSource = null;
                SetFormatOptions(new[] { "PNG", "JPG", "BMP", "WEBP" }, "PNG");
                ShowImagePreview(bitmap);
                SetWindowTitle($"图片预览 - {Path.GetFileName(path)}");
            }
            catch (Exception ex)
            {
                if (version != _loadVersion)
                    return;
                RestorePreview(previousPlaceholder);
                ToastWindow.ShowToast("无法打开图片", ex.Message, false);
            }
            finally
            {
                if (version == _loadVersion)
                    SetBusy(false);
            }
        }

        private async Task LoadAmvAsync(string path)
        {
            int version = ++_loadVersion;
            _previewVersion++;
            StopMediaPlayback();

            // 打开 AMV 前先问：画面里的黑色要不要当成透明
            SetBusy(true);

            string previousPlaceholder = PlaceholderText.Text;
            PlaceholderText.Text = "正在解码 AMV…";
            PlaceholderText.Visibility = Visibility.Visible;
            PreviewImage.Visibility = Visibility.Collapsed;
            PreviewMedia.Visibility = Visibility.Collapsed;

            try
            {
                var progress = new Progress<double>(value =>
                {
                    if (version == _loadVersion)
                        PlaceholderText.Text = $"正在解码 AMV… {value:0}%";
                });
                string mp4 = await Task.Run(() => AmvConverter.ConvertToMp4(path, progress));
                if (version != _loadVersion)
                    return;

                await LoadVideoAsync(mp4);
                SetWindowTitle($"AMV 预览 - {Path.GetFileName(path)}");
            }
            catch (Exception ex)
            {
                if (version != _loadVersion)
                    return;
                RestorePreview(previousPlaceholder);
                MessageBox.Show(
                    this,
                    "无法打开 AMV 文件。\n\n" + ex.Message,
                    "Ena ULC",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                // LoadVideoAsync increments the load version once more.
                if (_loadVersion <= version + 1)
                    SetBusy(false);
            }
        }

        private Task LoadVideoAsync(string path)
        {
            _loadVersion++;
            _previewVersion++;
            StopMediaPlayback();
            ClearSubtitle();

            _mode = AssetMode.Video;
            _image = null;
            _pimg = null;
            _selectedEntry = null;
            _bitmap = null;
            _sourcePath = path;

            ApplyPreviewLayout(false);
            PimgList.ItemsSource = null;
            SetFormatOptions(new[] { "MP4", "MKV", "AVI", "GIF" }, "MP4");

            PreviewImage.Source = null;
            PreviewImage.Visibility = Visibility.Collapsed;
            AudioCard.Visibility = Visibility.Collapsed;
            PreviewMedia.Visibility = Visibility.Visible;
            PlayerControls.Visibility = Visibility.Visible;
            SetSubtitleControlsVisible(true);
            FullscreenButton.Visibility = Visibility.Visible;
            PlaceholderText.Text = "正在载入视频…";
            PlaceholderText.Visibility = Visibility.Visible;
            PlayPauseButton.Content = "播放";
            SeekSlider.Value = 0;
            SetPlaybackTime(TimeSpan.Zero, TimeSpan.Zero);
            SetWindowTitle($"视频预览 - {Path.GetFileName(path)}");

            try
            {
                PreviewMedia.Source = new Uri(path, UriKind.Absolute);
                PreviewMedia.Play();
            }
            catch (Exception ex)
            {
                ToastWindow.ShowToast("视频载入失败", ex.Message, false);
            }

            return Task.CompletedTask;
        }

        private async Task LoadAudioAsync(string path)
        {
            int version = ++_loadVersion;
            _previewVersion++;
            StopMediaPlayback();
            SetBusy(true);

            PlaceholderText.Text = "正在准备音频…";
            PlaceholderText.Visibility = Visibility.Visible;
            PreviewImage.Visibility = Visibility.Collapsed;

            try
            {
                string extension = Path.GetExtension(path).ToLowerInvariant();
                bool directPlayback = extension == ".mp3" || extension == ".wav";
                bool streamingOpus = extension == ".ogg" || extension == ".opus";
                string tempPath = path;
                OpusWaveStream? opusStream = null;

                if (streamingOpus)
                {
                    // Decode Ogg Opus packets on demand instead of writing the
                    // whole track to a temporary WAV before playback starts.
                    opusStream = await Task.Run(() => new OpusWaveStream(path));
                }
                else if (!directPlayback)
                {
                    tempPath = await Task.Run(() =>
                    {
                        MediaExporter.PrepareAudioPreview(path, out string wavPath);
                        return wavPath;
                    });
                }

                if (version != _loadVersion)
                {
                    opusStream?.Dispose();
                    if (!directPlayback && opusStream == null)
                    {
                        try { File.Delete(tempPath); } catch { }
                    }
                    return;
                }

                _tempAudioPath = !directPlayback && opusStream == null ? tempPath : null;
                _mode = AssetMode.Audio;
                _image = null;
                _pimg = null;
                _selectedEntry = null;
                _bitmap = null;
                _sourcePath = path;

                ApplyPreviewLayout(false);
                PimgList.ItemsSource = null;
                SetFormatOptions(new[] { "MP3", "WAV", "FLAC", "OGG" }, "MP3");

                PreviewImage.Source = null;
                PreviewImage.Visibility = Visibility.Collapsed;
                PreviewMedia.Visibility = Visibility.Collapsed;
                PreviewMedia.Source = null;
                IReadOnlyDictionary<string, string> soundTitles = SoundListService.LoadForDirectory(
                    _dumpOutputDirectory, Path.GetDirectoryName(path));
                string displayAudioName = SoundListService.ResolveTitle(path, soundTitles)
                    ?? Path.GetFileName(path);
                AudioFileName.Text = displayAudioName;
                AudioFileName.ToolTip = Path.GetFileName(path);
                AudioCard.Visibility = Visibility.Visible;
                PlayerControls.Visibility = Visibility.Visible;
                SetSubtitleControlsVisible(false);
                FullscreenButton.Visibility = Visibility.Collapsed;

                // 同目录同名 .lrc / .srt / .vtt 自动当作歌词挂上
                TryAutoMountLyrics(path);

                _audioPlayer = new AudioPreviewPlayer();
                _audioPlayer.PlaybackStopped += AudioPlayer_PlaybackStopped;
                if (opusStream != null)
                    _audioPlayer.Load(opusStream);
                else
                    _audioPlayer.Load(tempPath);

                _mediaLoaded = true;
                _mediaDuration = _audioPlayer.Duration;
                SeekSlider.Maximum = Math.Max(1, _mediaDuration.TotalSeconds);
                SeekSlider.Value = 0;
                SetPlaybackTime(TimeSpan.Zero, _mediaDuration);
                PlaceholderText.Visibility = Visibility.Collapsed;
                _isPlaying = true;
                PlayPauseButton.Content = "暂停";
                StartPlaybackTimer();
                SetWindowTitle($"音频预览 - {displayAudioName}");
            }
            catch (Exception ex)
            {
                if (version != _loadVersion)
                    return;
                StopMediaPlayback();
                PlaceholderText.Text = "音频载入失败";
                PlaceholderText.Visibility = Visibility.Visible;
                ToastWindow.ShowToast("音频载入失败", ex.Message, false);
            }
            finally
            {
                if (version == _loadVersion)
                    SetBusy(false);
            }
        }

        private async Task LoadScriptAsync(string path)
        {
            int version = ++_loadVersion;
            _previewVersion++;
            StopMediaPlayback();
            SetBusy(true);

            string previousPlaceholder = PlaceholderText.Text;
            PlaceholderText.Text = "正在解析剧本…";
            PlaceholderText.Visibility = Visibility.Visible;
            PreviewImage.Visibility = Visibility.Collapsed;
            ScriptPanel.Visibility = Visibility.Collapsed;

            try
            {
                ScriptDocument script = await Task.Run(() => PsbScriptService.Load(path));
                if (version != _loadVersion)
                    return;

                _mode = AssetMode.Script;
                _image = null;
                _pimg = null;
                _selectedEntry = null;
                _bitmap = null;
                _scriptDocument = script;
                _sourcePath = path;

                ApplyPreviewLayout(false);
                PimgList.ItemsSource = null;
                SetFormatOptions(new[] { "TXT" }, "TXT");

                PreviewImage.Source = null;
                PreviewImage.Visibility = Visibility.Collapsed;
                PreviewMedia.Visibility = Visibility.Collapsed;
                AudioCard.Visibility = Visibility.Collapsed;
                PlayerControls.Visibility = Visibility.Collapsed;

                ScriptTitle.Text = script.Title;
                _suppressScriptLanguageChange = true;
                ScriptLanguageCombo.ItemsSource = script.Options;
                ScriptLanguageCombo.SelectedIndex = script.SelectedOptionIndex;
                _suppressScriptLanguageChange = false;
                ScriptInfo.Text = script.DialogueCount > 0
                    ? $"已提取 {script.DialogueCount} 句对话 · {script.SelectedLanguageDisplay}"
                    : "该剧本没有可显示的 texts 对话";
                ScriptViewer.Document = BuildScriptDocument(script);
                ScriptPanel.Visibility = Visibility.Visible;
                PlaceholderText.Visibility = Visibility.Collapsed;
                SetWindowTitle($"剧本预览 - {Path.GetFileName(path)}");
            }
            catch (Exception ex)
            {
                if (version != _loadVersion)
                    return;
                RestorePreview(previousPlaceholder);
                ToastWindow.ShowToast("剧本解析失败", ex.Message, false);
            }
            finally
            {
                if (version == _loadVersion)
                    SetBusy(false);
            }
        }

        private async Task LoadTextAsync(string path)
        {
            int version = ++_loadVersion;
            _previewVersion++;
            StopMediaPlayback();
            SetBusy(true);

            string previousPlaceholder = PlaceholderText.Text;
            PlaceholderText.Text = "正在读取文本…";
            PlaceholderText.Visibility = Visibility.Visible;
            TextPanel.Visibility = Visibility.Collapsed;

            try
            {
                TextPreviewDocument text = await Task.Run(() => TextPreviewService.Load(path));
                if (version != _loadVersion)
                    return;

                _mode = AssetMode.Text;
                _image = null;
                _bitmap = null;
                _pimg = null;
                _selectedEntry = null;
                _scriptDocument = null;
                _sourcePath = path;

                ApplyPreviewLayout(false);
                PimgList.ItemsSource = null;
                PimgPanel.Visibility = Visibility.Collapsed;
                MtnPanel.Visibility = Visibility.Collapsed;
                ScriptPanel.Visibility = Visibility.Collapsed;
                PreviewImage.Source = null;
                PreviewImage.Visibility = Visibility.Collapsed;
                PreviewMedia.Visibility = Visibility.Collapsed;
                PreviewMedia.Source = null;
                AudioCard.Visibility = Visibility.Collapsed;
                PlayerControls.Visibility = Visibility.Collapsed;
                SetFormatOptions(new[] { "TXT" }, "TXT");

                TextTitle.Text = text.Title;
                TextInfo.Text = text.Info;
                TextCodeViewer.Text = text.Text;
                TextCodeViewer.CaretIndex = 0;
                TextCodeViewer.ScrollToHome();
                TextPanel.Visibility = Visibility.Visible;
                PlaceholderText.Visibility = Visibility.Collapsed;
                SetWindowTitle($"文本预览 - {Path.GetFileName(path)}");
            }
            catch (Exception ex)
            {
                if (version != _loadVersion)
                    return;
                RestorePreview(previousPlaceholder);
                ToastWindow.ShowToast("文本读取失败", ex.Message, false);
            }
            finally
            {
                if (version == _loadVersion)
                    SetBusy(false);
            }
        }

        private void ApplyLyrics(string path, bool showToast)
        {
            try
            {
                SubtitleTrack track = SubtitleTrack.Load(path);
                _lyricsTrack = track;
                _lyricsOverlay?.Reset();

                LyricsHost.Visibility = Visibility.Visible;
                // 有歌词时把音乐图标收起来，歌名挪到预览区顶部
                AudioIconBorder.Visibility = Visibility.Collapsed;
                AudioFileName.Visibility = Visibility.Collapsed;
                AudioHintText.Visibility = Visibility.Collapsed;
                LyricsTitleText.Text = AudioFileName.Text;
                LyricsTitleText.ToolTip = AudioFileName.ToolTip;
                LyricsTitleText.Visibility = Visibility.Visible;
                AudioCard.VerticalAlignment = VerticalAlignment.Bottom;
                AudioCard.Margin = new Thickness(0, 0, 0, 26);

                UpdateLyrics(CurrentAudioPosition());
                if (showToast)
                    ToastWindow.ShowToast("歌词已挂载", $"{track.Name} · {track.Count} 行", true);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    "挂载歌词失败。\n\n" + ex.Message,
                    "歌词",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        /// <summary>同目录下同名 .lrc / .srt / .vtt 自动挂载。</summary>
        private void TryAutoMountLyrics(string audioPath)
        {
            try
            {
                string? directory = Path.GetDirectoryName(audioPath);
                if (string.IsNullOrEmpty(directory))
                    return;

                string stem = Path.Combine(directory, Path.GetFileNameWithoutExtension(audioPath));
                foreach (string extension in new[] { ".lrc", ".srt", ".vtt" })
                {
                    string candidate = stem + extension;
                    if (File.Exists(candidate))
                    {
                        ApplyLyrics(candidate, showToast: false);
                        return;
                    }
                }
            }
            catch
            {
                // 自动挂载失败就当没有歌词，不影响播放
            }
        }

        private void ClearLyrics()
        {
            _lyricsTrack = null;
            _lyricsOverlay?.Reset();
            LyricsHost.Visibility = Visibility.Collapsed;
            LyricsTitleText.Text = string.Empty;
            LyricsTitleText.Visibility = Visibility.Collapsed;
            AudioIconBorder.Visibility = Visibility.Visible;
            AudioFileName.Visibility = Visibility.Visible;
            AudioHintText.Visibility = Visibility.Visible;
            AudioCard.VerticalAlignment = VerticalAlignment.Center;
            AudioCard.Margin = new Thickness(0);
        }

        /// <summary>字幕的动画 / 位置 / 两行排布只对视频有意义，音频时先收起来。</summary>
        private void SetSubtitleControlsVisible(bool visible)
        {
            Visibility state = visible ? Visibility.Visible : Visibility.Collapsed;
            SubtitleAnimationCombo.Visibility = state;
            SubtitlePositionCombo.Visibility = state;
            SubtitleLayoutCombo.Visibility = state;
        }

        private TimeSpan CurrentAudioPosition()
        {
            try
            {
                return _audioPlayer?.Position ?? TimeSpan.Zero;
            }
            catch
            {
                return TimeSpan.Zero;
            }
        }

        private void UpdateLyrics(TimeSpan position)
        {
            if (_lyricsTrack == null)
                return;

            string? text = _lyricsTrack.TextAt(position);
            string? next = _lyricsTrack.NextTextAfter(position, text);
            _lyricsOverlay?.Update(text, next);
        }

        private void MountSoundListButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new OpenFileDialog
            {
                Title = "选择 soundlist CSV",
                Filter = "soundlist CSV (*.csv)|*.csv|所有文件 (*.*)|*.*",
                Multiselect = false
            };

            if (!string.IsNullOrEmpty(_sourcePath))
            {
                string? directory = Path.GetDirectoryName(_sourcePath);
                if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
                    dialog.InitialDirectory = directory;
            }

            if (dialog.ShowDialog(this) != true)
                return;

            try
            {
                int count = SoundListService.Mount(dialog.FileName);
                ApplySoundListToDumpFiles();
                RefreshAudioDisplayName();
                SoundListStatus.Text = $"已挂载：{Path.GetFileName(dialog.FileName)}（{count} 条）";
                ToastWindow.ShowToast(
                    "soundlist 已挂载",
                    $"已读取 {count} 条曲名，并应用到音频文件。",
                    true);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    "挂载 soundlist 失败。\n\n" + ex.Message,
                    "Ena ULC",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void ApplySoundListToDumpFiles()
        {
            bool hasSoundList = SoundListService.HasEntries;
            foreach (DumpFileItem item in _dumpFiles)
            {
                if (!IsAudioFile(item.FullPath))
                    continue;
                string? title = SoundListService.ResolveTitle(item.FileName);
                item.RealName = title ?? string.Empty;
                item.Category = title != null
                    ? "音乐"
                    : hasSoundList ? "语音（.opus）" : "音乐";
            }
            ApplyDumpFilter();
        }

        private void RefreshAudioDisplayName()
        {
            if (_mode != AssetMode.Audio || string.IsNullOrEmpty(_sourcePath))
                return;

            string displayName = SoundListService.ResolveTitle(_sourcePath)
                ?? Path.GetFileName(_sourcePath);
            AudioFileName.Text = displayName;
            AudioFileName.ToolTip = Path.GetFileName(_sourcePath);
            SetWindowTitle($"音频预览 - {displayName}");
        }

        private void ScriptLanguageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (_suppressScriptLanguageChange || _mode != AssetMode.Script ||
                _scriptDocument == null || ScriptLanguageCombo.SelectedIndex < 0)
                return;

            ScriptDocument updated = _scriptDocument.WithLanguage(ScriptLanguageCombo.SelectedIndex);
            _scriptDocument = updated;
            ScriptViewer.Document = BuildScriptDocument(updated);
            ScriptInfo.Text = $"已提取 {updated.DialogueCount} 句对话 · {updated.SelectedLanguageDisplay}";
        }

        private static FlowDocument BuildScriptDocument(ScriptDocument script)
        {
            var document = new FlowDocument
            {
                FontFamily = new FontFamily("Microsoft YaHei"),
                FontSize = 15,
                PagePadding = new Thickness(14, 10, 14, 16)
            };

            foreach (ScriptLine line in script.Lines)
            {
                if (line.IsSceneHeader)
                {
                    document.Blocks.Add(new Paragraph(new Run(line.Text))
                    {
                        FontSize = 17,
                        FontWeight = FontWeights.SemiBold,
                        Margin = new Thickness(0, 12, 0, 5),
                        Foreground = new SolidColorBrush(Color.FromRgb(0x33, 0x33, 0x33))
                    });
                    continue;
                }

                var paragraph = new Paragraph { Margin = new Thickness(0, 4, 0, 0), LineHeight = 24 };
                if (!string.IsNullOrWhiteSpace(line.Speaker))
                    paragraph.Inlines.Add(new Run(line.Speaker + "：") { FontWeight = FontWeights.SemiBold });
                paragraph.Inlines.Add(new Run(line.Text));
                document.Blocks.Add(paragraph);
            }

            return document;
        }

        private static BitmapImage LoadBitmap(string path)
        {
            using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.StreamSource = stream;
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }

        private void ShowImagePreview(BitmapSource bitmap)
        {
            StopMtnAnimation();
            ScriptPanel.Visibility = Visibility.Collapsed;
            TextPanel.Visibility = Visibility.Collapsed;
            PreviewMedia.Visibility = Visibility.Collapsed;
            AudioCard.Visibility = Visibility.Collapsed;
            PlayerControls.Visibility = Visibility.Collapsed;
            _previewSubtitle?.Reset();
            PreviewImage.Source = bitmap;
            PreviewImage.Visibility = Visibility.Visible;
            PlaceholderText.Visibility = Visibility.Collapsed;
        }

        private void SetFormatOptions(IEnumerable<string> options, string selected)
        {
            OutputFormatCombo.Items.Clear();
            foreach (string option in options)
                OutputFormatCombo.Items.Add(option);
            OutputFormatCombo.SelectedItem = selected;
        }

        private string GetSelectedFormat(string fallback)
        {
            return OutputFormatCombo.SelectedItem as string ?? fallback;
        }

        private void ApplyPreviewLayout(bool listMode)
        {
            PreviewBorder.Height = listMode ? 430 : 747;
            PimgPanel.Visibility = Visibility.Collapsed;
            MtnPanel.Visibility = Visibility.Collapsed;
        }

        private void StopMediaPlayback()
        {
            StopMtnAnimation();
            _playbackTimer?.Stop();
            _fullscreenTimer?.Stop();
            StopTimeBlink();
            FullscreenButton.Visibility = Visibility.Collapsed;
            _mediaLoaded = false;
            _isPlaying = false;
            _isSeeking = false;
            ScriptPanel.Visibility = Visibility.Collapsed;
            ScriptViewer.Document = null;
            TextPanel.Visibility = Visibility.Collapsed;
            TextCodeViewer.Text = string.Empty;
            _scriptDocument = null;

            if (_audioPlayer != null)
            {
                _audioPlayer.PlaybackStopped -= AudioPlayer_PlaybackStopped;
                _audioPlayer.Dispose();
                _audioPlayer = null;
            }

            try
            {
                PreviewMedia.Stop();
                PreviewMedia.Source = null;
                // 让 Media Foundation 立刻释放解码器和缓冲，不然预览过大视频后内存一直挂着
                PreviewMedia.Close();
            }
            catch
            {
                // MediaElement may already be closed.
            }

            PreviewMedia.Visibility = Visibility.Collapsed;
            PreviewMedia.Opacity = 1;
            PlayerControls.Visibility = Visibility.Collapsed;
            AudioCard.Visibility = Visibility.Collapsed;
            ClearLyrics();
            SeekSlider.Value = 0;
            SetPlaybackTime(TimeSpan.Zero, TimeSpan.Zero);

            if (!string.IsNullOrEmpty(_tempAudioPath))
            {
                try { File.Delete(_tempAudioPath); } catch { }
                _tempAudioPath = null;
            }
        }

        private void PreviewMedia_MediaOpened(object sender, RoutedEventArgs e)
        {
            if (_mode != AssetMode.Video)
                return;

            _mediaLoaded = true;
            _mediaDuration = PreviewMedia.NaturalDuration.HasTimeSpan
                ? PreviewMedia.NaturalDuration.TimeSpan
                : TimeSpan.Zero;

            SeekSlider.Maximum = Math.Max(1, _mediaDuration.TotalSeconds);
            SeekSlider.Value = 0;
            SetPlaybackTime(TimeSpan.Zero, _mediaDuration);
            PlaceholderText.Visibility = Visibility.Collapsed;

            PreviewMedia.Visibility = Visibility.Visible;
            PreviewMedia.Opacity = 1;
            AudioCard.Visibility = Visibility.Collapsed;
            PlayerControls.Visibility = Visibility.Visible;
            _isPlaying = true;
            PlayPauseButton.Content = "暂停";
            StartPlaybackTimer();
            PreviewMedia.Play();
        }

        private void StartPlaybackTimer()
        {
            _playbackTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            _playbackTimer.Tick -= PlaybackTimer_Tick;
            _playbackTimer.Tick += PlaybackTimer_Tick;
            _playbackTimer.Start();
            StartTimeBlink();
        }

        private void StartTimeBlink()
        {
            _colonBlinkTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
            _colonBlinkTimer.Tick -= ColonBlinkTimer_Tick;
            _colonBlinkTimer.Tick += ColonBlinkTimer_Tick;
            _colonVisible = true;
            SetColonOpacity(1);
            _colonBlinkTimer.Start();
        }

        private void StopTimeBlink()
        {
            _colonBlinkTimer?.Stop();
            _colonVisible = true;
            SetColonOpacity(1);
        }

        private void ColonBlinkTimer_Tick(object? sender, EventArgs e)
        {
            _colonVisible = !_colonVisible;
            SetColonOpacity(_colonVisible ? 1 : 0);
        }

        private void SetColonOpacity(double opacity)
        {
            PlaybackColonText.Opacity = opacity;
            FullscreenColonText.Opacity = opacity;
        }

        private void SetPlaybackTime(TimeSpan position, TimeSpan duration)
        {
            PlaybackCurrentPrefixText.Text = position.TotalHours >= 1
                ? $"{(int)position.TotalHours:00}:"
                : string.Empty;
            PlaybackCurrentMinuteText.Text = position.Minutes.ToString("00");
            PlaybackCurrentSecondText.Text = position.Seconds.ToString("00");
            PlaybackTotalTimeText.Text = FormatTime(duration);
        }

        private void SetFullscreenTime(TimeSpan position, TimeSpan duration)
        {
            FullscreenCurrentPrefixText.Text = position.TotalHours >= 1
                ? $"{(int)position.TotalHours:00}:"
                : string.Empty;
            FullscreenCurrentMinuteText.Text = position.Minutes.ToString("00");
            FullscreenCurrentSecondText.Text = position.Seconds.ToString("00");
            FullscreenTotalTimeText.Text = FormatTime(duration);
        }

        private void AudioPlayer_PlaybackStopped(object? sender, EventArgs e)
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_mode != AssetMode.Audio || _audioPlayer == null)
                    return;
                _isPlaying = false;
                PlayPauseButton.Content = "播放";
                StopTimeBlink();
                SeekSlider.Value = SeekSlider.Maximum;
                UpdatePlaybackTime(_mediaDuration);
            }));
        }

        private void PreviewMedia_MediaEnded(object sender, RoutedEventArgs e)
        {
            if (_mode != AssetMode.Video)
                return;
            _isPlaying = false;
            PlayPauseButton.Content = "播放";
            StopTimeBlink();
            SeekSlider.Value = SeekSlider.Maximum;
            UpdatePlaybackTime(_mediaDuration);
        }

        private void PreviewMedia_MediaFailed(object sender, RoutedEventArgs e)
        {
            if (_mode != AssetMode.Video)
                return;
            StopMediaPlayback();
            PlaceholderText.Text = "视频无法播放";
            PlaceholderText.Visibility = Visibility.Visible;
            string message = (e as ExceptionRoutedEventArgs)?.ErrorException?.Message ?? "未知媒体错误。";
            ToastWindow.ShowToast("视频播放失败", message, false);
        }

        private void PlaybackTimer_Tick(object? sender, EventArgs e)
        {
            if (!_mediaLoaded || _isSeeking)
                return;

            try
            {
                TimeSpan position = _mode == AssetMode.Audio && _audioPlayer != null
                    ? _audioPlayer.Position
                    : PreviewMedia.Position;
                if (position.TotalSeconds < 0)
                    position = TimeSpan.Zero;
                SeekSlider.Value = Math.Min(position.TotalSeconds, SeekSlider.Maximum);
                UpdatePlaybackTime(position);
                if (_mode == AssetMode.Video)
                    UpdateSubtitle(position);
                else if (_mode == AssetMode.Audio)
                    UpdateLyrics(position);
            }
            catch
            {
                // Position is not always readable while the media is opening.
            }
        }

        private void LoadSubtitleButton_Click(object sender, RoutedEventArgs e)
        {
            // 音频走歌词、视频走字幕，入口统一成工具条上这一个按钮
            bool audioMode = _mode == AssetMode.Audio;

            var dialog = new OpenFileDialog
            {
                Title = audioMode ? "挂载歌词 / 字幕" : "加载字幕",
                Filter = "歌词字幕 (*.lrc;*.srt;*.vtt;*.ass;*.ssa)|*.lrc;*.srt;*.vtt;*.ass;*.ssa;*.txt|所有文件 (*.*)|*.*",
                CheckFileExists = true,
                Multiselect = false
            };

            if (!string.IsNullOrEmpty(_sourcePath))
            {
                string? directory = Path.GetDirectoryName(_sourcePath);
                if (!string.IsNullOrEmpty(directory) && Directory.Exists(directory))
                    dialog.InitialDirectory = directory;
            }

            if (dialog.ShowDialog(this) != true)
                return;

            if (audioMode)
            {
                ApplyLyrics(dialog.FileName, showToast: true);
                return;
            }

            try
            {
                SubtitleTrack track = SubtitleTrack.Load(dialog.FileName);
                _subtitleTrack = track;
                _previewSubtitle?.Reset();
                _fullscreenSubtitle?.Reset();
                UpdateSubtitle(CurrentSubtitlePosition());
                ToastWindow.ShowToast("字幕已加载", $"{track.Name} · {track.Count} 条", true);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    "加载字幕失败。\n\n" + ex.Message,
                    "字幕",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private void SubtitleAnimationCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            _subtitleAnimation = SubtitleAnimationCombo.SelectedIndex == 1
                ? SubtitleAnimation.SlideFromSides
                : SubtitleAnimation.Fade;
            RefreshSubtitle();
        }

        private void SubtitlePositionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            _subtitlePosition = (SubtitlePosition)Math.Clamp(SubtitlePositionCombo.SelectedIndex, 0, 3);
            RefreshSubtitle();
        }

        private void SubtitleLayoutCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            _subtitleLayout = SubtitleLayoutCombo.SelectedIndex == 1
                ? SubtitleTwoLineLayout.Diagonal
                : SubtitleTwoLineLayout.SameSide;
            RefreshSubtitle();
        }

        private void RefreshSubtitle()
        {
            _previewSubtitle?.Reset();
            _fullscreenSubtitle?.Reset();
            UpdateSubtitle(CurrentSubtitlePosition());
        }

        private TimeSpan CurrentSubtitlePosition()
        {
            try
            {
                return _fullscreenActive ? FullscreenMedia.Position : PreviewMedia.Position;
            }
            catch
            {
                return TimeSpan.Zero;
            }
        }

        private void UpdateSubtitle(TimeSpan position)
        {
            string? text = _subtitleTrack?.TextAt(position);
            _previewSubtitle?.Update(text, _subtitleAnimation, _subtitlePosition, _subtitleLayout);
            _fullscreenSubtitle?.Update(text, _subtitleAnimation, _subtitlePosition, _subtitleLayout);
        }

        private void ClearSubtitle()
        {
            _subtitleTrack = null;
            _previewSubtitle?.Reset();
            _fullscreenSubtitle?.Reset();
        }

        private void UpdatePlaybackTime(TimeSpan position)
        {
            SetPlaybackTime(position, _mediaDuration);
        }

        private static string FormatTime(TimeSpan time)
        {
            if (time.TotalHours >= 1)
                return $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}";
            return $"{time.Minutes:00}:{time.Seconds:00}";
        }

        private void PlayPauseButton_Click(object sender, RoutedEventArgs e)
        {
            if (!_mediaLoaded)
                return;

            if (_mode == AssetMode.Audio && _audioPlayer != null)
            {
                if (_isPlaying)
                {
                    _audioPlayer.Pause();
                    _isPlaying = false;
                    PlayPauseButton.Content = "播放";
                    StopTimeBlink();
                }
                else
                {
                    _audioPlayer.Play();
                    _isPlaying = true;
                    PlayPauseButton.Content = "暂停";
                    StartTimeBlink();
                }
                return;
            }

            if (_isPlaying)
            {
                PreviewMedia.Pause();
                _isPlaying = false;
                PlayPauseButton.Content = "播放";
                StopTimeBlink();
            }
            else
            {
                if (_mediaDuration > TimeSpan.Zero &&
                    PreviewMedia.Position >= _mediaDuration - TimeSpan.FromMilliseconds(300))
                    PreviewMedia.Position = TimeSpan.Zero;
                PreviewMedia.Play();
                _isPlaying = true;
                PlayPauseButton.Content = "暂停";
                StartTimeBlink();
            }
        }

        private void PreviewMedia_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (_mode == AssetMode.Video && e.ClickCount == 2)
                EnterFullscreen();
        }

        private void FullscreenButton_Click(object sender, RoutedEventArgs e)
        {
            EnterFullscreen();
        }

        private void EnterFullscreen()
        {
            if (_fullscreenActive || _mode != AssetMode.Video || PreviewMedia.Source == null)
                return;

            _fullscreenReturnPosition = PreviewMedia.Position;
            _fullscreenWasPlaying = _isPlaying;
            _playbackTimer?.Stop();
            _fullscreenStartTimer?.Stop();
            _previousWindowStyle = WindowStyle;
            _previousWindowState = WindowState;
            _previousResizeMode = ResizeMode;
            _fullscreenActive = true;

            PreviewMedia.Pause();
            WindowStyle = WindowStyle.None;
            ResizeMode = ResizeMode.NoResize;
            WindowState = WindowState.Maximized;
            FullscreenOverlay.Visibility = Visibility.Visible;
            FullscreenMedia.Source = PreviewMedia.Source;
            // Manual-loaded MediaElement must be started once so MediaOpened
            // fires; it is paused and seeked in the handler below.
            FullscreenMedia.Play();
            FullscreenPlayPauseButton.Content = _fullscreenWasPlaying ? "暂停" : "播放";
            _fullscreenPlaying = _fullscreenWasPlaying;
            SetFullscreenTime(TimeSpan.Zero, TimeSpan.Zero);
            FullscreenSeekSlider.Value = 0;
        }

        private void FullscreenMedia_MediaOpened(object sender, RoutedEventArgs e)
        {
            if (!_fullscreenActive)
                return;

            _fullscreenDuration = FullscreenMedia.NaturalDuration.HasTimeSpan
                ? FullscreenMedia.NaturalDuration.TimeSpan
                : TimeSpan.Zero;
            FullscreenSeekSlider.Maximum = Math.Max(1, _fullscreenDuration.TotalSeconds);
            double position = Math.Min(_fullscreenReturnPosition.TotalSeconds, FullscreenSeekSlider.Maximum);
            FullscreenMedia.Position = TimeSpan.FromSeconds(position);
            FullscreenSeekSlider.Value = position;
            SetFullscreenTime(TimeSpan.FromSeconds(position), _fullscreenDuration);

            FullscreenMedia.Pause();
            FullscreenMedia.Position = TimeSpan.FromSeconds(position);
            if (_fullscreenWasPlaying)
            {
                _fullscreenPlaying = true;
                FullscreenPlayPauseButton.Content = "暂停";
                ScheduleFullscreenPlayback(position);
            }
            else
            {
                _fullscreenPlaying = false;
                FullscreenPlayPauseButton.Content = "播放";
            }

            StartFullscreenTimer();
        }

        private void ScheduleFullscreenPlayback(double positionSeconds)
        {
            _fullscreenStartTimer?.Stop();
            _fullscreenStartTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            _fullscreenStartTimer.Tick += (_, _) =>
            {
                _fullscreenStartTimer?.Stop();
                if (!_fullscreenActive)
                    return;

                try
                {
                    FullscreenMedia.Position = TimeSpan.FromSeconds(positionSeconds);
                    FullscreenMedia.Play();
                    _fullscreenPlaying = true;
                    FullscreenPlayPauseButton.Content = "暂停";
                }
                catch
                {
                    // Keep the fullscreen overlay usable if the seek fails.
                }
            };
            _fullscreenStartTimer.Start();
        }

        private void FullscreenPlayPauseButton_Click(object sender, RoutedEventArgs e)
        {
            if (!_fullscreenActive)
                return;

            if (_fullscreenPlaying)
            {
                FullscreenMedia.Pause();
                _fullscreenPlaying = false;
                FullscreenPlayPauseButton.Content = "播放";
                StopTimeBlink();
            }
            else
            {
                FullscreenMedia.Play();
                _fullscreenPlaying = true;
                FullscreenPlayPauseButton.Content = "暂停";
                StartTimeBlink();
            }
        }

        private void FullscreenMedia_MediaEnded(object sender, RoutedEventArgs e)
        {
            _fullscreenPlaying = false;
            FullscreenPlayPauseButton.Content = "播放";
            StopTimeBlink();
            FullscreenSeekSlider.Value = FullscreenSeekSlider.Maximum;
            SetFullscreenTime(_fullscreenDuration, _fullscreenDuration);
        }

        private void FullscreenMedia_MediaFailed(object sender, RoutedEventArgs e)
        {
            string message = (e as ExceptionRoutedEventArgs)?.ErrorException?.Message ?? "未知视频错误。";
            ExitFullscreen();
            ToastWindow.ShowToast("全屏播放失败", message, false);
        }

        private void FullscreenSeekSlider_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _fullscreenSeeking = true;
            SeekFullscreenToPoint(e);
        }

        private void FullscreenSeekSlider_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_fullscreenActive)
            {
                FullscreenMedia.Position = TimeSpan.FromSeconds(FullscreenSeekSlider.Value);
                SetFullscreenTime(
                    TimeSpan.FromSeconds(FullscreenSeekSlider.Value), _fullscreenDuration);
            }
            _fullscreenSeeking = false;
        }

        private void SeekFullscreenToPoint(MouseButtonEventArgs e)
        {
            if (!_fullscreenActive || FullscreenSeekSlider.ActualWidth <= 0)
                return;

            double ratio = Math.Clamp(
                e.GetPosition(FullscreenSeekSlider).X / FullscreenSeekSlider.ActualWidth, 0, 1);
            double value = FullscreenSeekSlider.Minimum +
                           ratio * (FullscreenSeekSlider.Maximum - FullscreenSeekSlider.Minimum);
            FullscreenSeekSlider.Value = value;
            FullscreenMedia.Position = TimeSpan.FromSeconds(value);
            SetFullscreenTime(TimeSpan.FromSeconds(value), _fullscreenDuration);
        }

        private void StartFullscreenTimer()
        {
            _fullscreenTimer ??= new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            _fullscreenTimer.Tick -= FullscreenTimer_Tick;
            _fullscreenTimer.Tick += FullscreenTimer_Tick;
            _fullscreenTimer.Start();
        }

        private void FullscreenTimer_Tick(object? sender, EventArgs e)
        {
            if (!_fullscreenActive || _fullscreenSeeking)
                return;

            try
            {
                TimeSpan position = FullscreenMedia.Position;
                FullscreenSeekSlider.Value = Math.Min(position.TotalSeconds, FullscreenSeekSlider.Maximum);
                SetFullscreenTime(position, _fullscreenDuration);
                UpdateSubtitle(position);
            }
            catch
            {
                // MediaElement position is not readable while opening.
            }
        }

        private void FullscreenExitButton_Click(object sender, RoutedEventArgs e)
        {
            ExitFullscreen();
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (_fullscreenActive && e.Key == Key.Escape)
            {
                ExitFullscreen();
                e.Handled = true;
                return;
            }

            if (e.Key == Key.Space && !IsTextEntryFocused() &&
                (_fullscreenActive || _mode == AssetMode.Video || _mode == AssetMode.Audio))
            {
                TogglePlayback();
                e.Handled = true;
            }
            else if (_currentView == MainView.Extract && _mode == AssetMode.Mtn &&
                     _mtnAnimationView != null && !IsTextEntryFocused() &&
                     !IsMtnComboDropDownOpen() &&
                     _mtnAnimationView.HandleKey(e.Key, Keyboard.Modifiers))
            {
                e.Handled = true;
            }
            else if (!_busy && _currentView == MainView.Extract && _mode == AssetMode.Mtn &&
                     _mtnAnimationView == null && _mtnImages?.Count > 0 &&
                     !IsTextEntryFocused() && !IsMtnComboDropDownOpen() &&
                     Keyboard.Modifiers == ModifierKeys.None &&
                     e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.PageUp or Key.PageDown)
            {
                int delta = e.Key is Key.Left or Key.Up or Key.PageUp ? -1 : 1;
                MtnList.SelectedIndex = Math.Clamp(MtnList.SelectedIndex + delta, 0, _mtnImages.Count - 1);
                MtnList.ScrollIntoView(MtnList.SelectedItem);
                e.Handled = true;
            }
        }

        private static bool IsMtnComboDropDownOpen()
        {
            DependencyObject? node = Keyboard.FocusedElement as DependencyObject;
            while (node != null)
            {
                if (node is ComboBox combo && combo.IsDropDownOpen) return true;
                if (node is System.Windows.Media.Visual || node is System.Windows.Media.Media3D.Visual3D)
                    node = VisualTreeHelper.GetParent(node);
                else
                    node = LogicalTreeHelper.GetParent(node);
            }
            return false;
        }

        private static bool IsTextEntryFocused()
        {
            return Keyboard.FocusedElement is TextBoxBase || Keyboard.FocusedElement is PasswordBox;
        }

        private void TogglePlayback()
        {
            if (_fullscreenActive)
            {
                FullscreenPlayPauseButton_Click(this, new RoutedEventArgs());
                return;
            }

            if (_mode == AssetMode.Video || _mode == AssetMode.Audio)
                PlayPauseButton_Click(this, new RoutedEventArgs());
        }

        private void ExitFullscreen()
        {
            if (!_fullscreenActive)
                return;

            TimeSpan position = FullscreenMedia.NaturalDuration.HasTimeSpan
                ? FullscreenMedia.Position
                : _fullscreenReturnPosition;
            bool wasPlaying = _fullscreenPlaying;

            _fullscreenActive = false;
            _fullscreenTimer?.Stop();
            _fullscreenStartTimer?.Stop();
            try
            {
                FullscreenMedia.Stop();
                FullscreenMedia.Source = null;
            }
            catch
            {
                // Media may already be closed.
            }

            FullscreenOverlay.Visibility = Visibility.Collapsed;
            WindowStyle = _previousWindowStyle;
            ResizeMode = _previousResizeMode;
            WindowState = _previousWindowState;

            if (_mediaLoaded && _mode == AssetMode.Video)
            {
                try
                {
                    PreviewMedia.Pause();
                    PreviewMedia.Position = position;
                    if (wasPlaying)
                    {
                        PreviewMedia.Play();
                        _isPlaying = true;
                        PlayPauseButton.Content = "暂停";
                        StartPlaybackTimer();
                        Dispatcher.BeginInvoke(new Action(() =>
                        {
                            if (!_fullscreenActive && _mode == AssetMode.Video)
                            {
                                try { PreviewMedia.Position = position; } catch { }
                            }
                        }), DispatcherPriority.Background);
                    }
                    else
                    {
                        _isPlaying = false;
                        PlayPauseButton.Content = "播放";
                    }
                }
                catch
                {
                    // Keep the main preview usable even if seeking fails.
                }
            }
        }

        private void SeekSlider_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            _isSeeking = true;
            SeekToSliderPoint(e);
        }

        private void SeekSlider_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (_mediaLoaded)
            {
                var position = TimeSpan.FromSeconds(SeekSlider.Value);
                if (_mode == AssetMode.Audio && _audioPlayer != null)
                    _audioPlayer.Position = position;
                else
                    PreviewMedia.Position = position;
                UpdatePlaybackTime(position);
            }
            _isSeeking = false;
        }

        private void SeekToSliderPoint(MouseButtonEventArgs e)
        {
            if (!_mediaLoaded || SeekSlider.ActualWidth <= 0)
                return;

            double ratio = Math.Clamp(e.GetPosition(SeekSlider).X / SeekSlider.ActualWidth, 0, 1);
            double value = SeekSlider.Minimum + ratio * (SeekSlider.Maximum - SeekSlider.Minimum);
            SeekSlider.Value = value;
            var position = TimeSpan.FromSeconds(value);
            if (_mode == AssetMode.Audio && _audioPlayer != null)
                _audioPlayer.Position = position;
            else
                PreviewMedia.Position = position;
            UpdatePlaybackTime(position);
        }

        private void RestorePreview(string previousPlaceholder)
        {
            if (_bitmap != null && _mode != AssetMode.None)
            {
                PreviewImage.Source = _bitmap;
                PreviewImage.Visibility = Visibility.Visible;
                PlaceholderText.Visibility = Visibility.Collapsed;
            }
            else
            {
                PlaceholderText.Text = previousPlaceholder;
                PlaceholderText.Visibility = Visibility.Visible;
                PreviewImage.Source = null;
                PreviewImage.Visibility = Visibility.Collapsed;
            }
        }

        private async void PimgList_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            if (_mode != AssetMode.Pimg || _pimg == null)
                return;

            if (PimgList.SelectedItem is PimgTlgEntry entry)
            {
                _selectedEntry = entry;
                await ShowPimgEntryAsync(entry);
            }
            else
            {
                _selectedEntry = null;
            }
        }

        private async Task ShowPimgEntryAsync(PimgTlgEntry entry)
        {
            int version = ++_previewVersion;
            PlaceholderText.Text = "正在载入…";
            PlaceholderText.Visibility = Visibility.Visible;
            PreviewImage.Visibility = Visibility.Collapsed;

            try
            {
                BitmapSource bitmap = await Task.Run(() =>
                    TlgDecoder.Decode(entry.Data).CreateBitmapSource());

                if (version != _previewVersion || _mode != AssetMode.Pimg)
                    return;

                _bitmap = bitmap;
                ShowImagePreview(bitmap);
            }
            catch (Exception ex)
            {
                if (version != _previewVersion || _mode != AssetMode.Pimg)
                    return;

                _bitmap = null;
                PreviewImage.Source = null;
                PreviewImage.Visibility = Visibility.Collapsed;
                PlaceholderText.Text = "预览失败";
                PlaceholderText.Visibility = Visibility.Visible;

                MessageBox.Show(
                    this,
                    "无法预览这个 TLG 图层。\n\n" + ex.Message,
                    "Ena ULC",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private async void ConfirmButton_Click(object sender, RoutedEventArgs e)
        {
            if (_busy)
                return;

            string format = GetSelectedFormat("PNG");

            if (_mode == AssetMode.Script)
            {
                await SaveScriptAsync();
                return;
            }

            if (_mode == AssetMode.Pimg)
            {
                if (format == "TLG")
                    await SaveSelectedPimgLayerAsync();
                else
                    await SaveImageAsync(format);
                return;
            }

            if (_mode == AssetMode.Tlg || _mode == AssetMode.Image || _mode == AssetMode.Mtn)
            {
                await SaveImageAsync(format);
                return;
            }

            if (_mode == AssetMode.Video || _mode == AssetMode.Audio)
            {
                await SaveMediaAsync(format);
                return;
            }

            MessageBox.Show(
                this,
                "请先点击“打开文件”选择一个素材。",
                "Ena ULC",
                MessageBoxButton.OK,
                MessageBoxImage.Information);
        }

        private async Task SaveImageAsync(string format)
        {
            if (_bitmap == null)
            {
                ToastWindow.ShowToast("无法导出", "当前没有可导出的图片。", false);
                return;
            }

            string extension = format.ToLowerInvariant() switch
            {
                "jpg" => "jpg",
                "webp" => "webp",
                "bmp" => "bmp",
                _ => "png"
            };
            string filter = format.ToUpperInvariant() switch
            {
                "JPG" => "JPEG 图片 (*.jpg)|*.jpg",
                "BMP" => "BMP 图片 (*.bmp)|*.bmp",
                "WEBP" => "WebP 图片 (*.webp)|*.webp",
                _ => "PNG 图片 (*.png)|*.png"
            };

            string baseName = string.IsNullOrEmpty(_sourcePath)
                ? "image"
                : Path.GetFileNameWithoutExtension(_sourcePath);
            if (string.IsNullOrWhiteSpace(baseName))
                baseName = "image";

            var dialog = new SaveFileDialog
            {
                Title = "导出图片",
                Filter = filter,
                DefaultExt = "." + extension,
                AddExtension = true,
                OverwritePrompt = true,
                FileName = baseName + "." + extension,
                InitialDirectory = string.IsNullOrEmpty(_sourcePath)
                    ? null
                    : Path.GetDirectoryName(_sourcePath)
            };

            if (dialog.ShowDialog(this) != true)
                return;

            SetBusy(true);
            bool usesFfmpeg = format == "WEBP";
            if (usesFfmpeg)
                ShowConversionProgress(true);
            try
            {
                string outputPath = dialog.FileName;
                BitmapSource bitmap = _bitmap;
                string ffmpeg = string.Empty;

                if (usesFfmpeg)
                {
                    string? found = FfmpegLocator.Find();
                    if (found == null)
                        throw new FileNotFoundException("未找到 ffmpeg.exe，无法导出 WebP。");
                    ffmpeg = found;
                }

                await Task.Run(() =>
                {
                    if (usesFfmpeg)
                        ImageExporter.SaveWebp(bitmap, outputPath, ffmpeg);
                    else
                        ImageExporter.Save(bitmap, outputPath, format);
                });

                ToastWindow.ShowToast("转换完成", $"{format} 已保存到：\n{outputPath}", true);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    "图片导出失败。\n\n" + ex.Message,
                    "Ena ULC",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                if (usesFfmpeg)
                    HideConversionProgress();
                SetBusy(false);
            }
        }

        private async Task SaveMediaAsync(string format)
        {
            if (string.IsNullOrEmpty(_sourcePath) || !File.Exists(_sourcePath))
            {
                ToastWindow.ShowToast("无法导出", "找不到源媒体文件。", false);
                return;
            }

            string extension = format.ToLowerInvariant();
            string filter = format.ToUpperInvariant() switch
            {
                "MP4" => "MP4 视频 (*.mp4)|*.mp4",
                "MKV" => "MKV 视频 (*.mkv)|*.mkv",
                "AVI" => "AVI 视频 (*.avi)|*.avi",
                "GIF" => "GIF 动图 (*.gif)|*.gif",
                "MP3" => "MP3 音频 (*.mp3)|*.mp3",
                "WAV" => "WAV 音频 (*.wav)|*.wav",
                "FLAC" => "FLAC 音频 (*.flac)|*.flac",
                _ => "OGG 音频 (*.ogg)|*.ogg"
            };

            string baseName = Path.GetFileNameWithoutExtension(_sourcePath);
            var dialog = new SaveFileDialog
            {
                Title = "转换并导出",
                Filter = filter,
                DefaultExt = "." + extension,
                AddExtension = true,
                OverwritePrompt = true,
                FileName = baseName + "." + extension,
                InitialDirectory = Path.GetDirectoryName(_sourcePath)
            };

            if (dialog.ShowDialog(this) != true)
                return;

            SetBusy(true);
            ShowConversionProgress(false);
            try
            {
                string inputPath = _sourcePath;
                string outputPath = dialog.FileName;
                var progress = new Progress<double>(UpdateConversionProgress);
                await Task.Run(() => MediaExporter.Convert(inputPath, outputPath, format, progress));
                ToastWindow.ShowToast("转换完成", $"{format} 已导出到：\n{outputPath}", true);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    "媒体转换失败。\n\n" + ex.Message,
                    "媒体转换",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                HideConversionProgress();
                SetBusy(false);
            }
        }

        private void ShowConversionProgress(bool indeterminate)
        {
            ConversionProgressPanel.Visibility = Visibility.Visible;
            ConversionProgressBar.IsIndeterminate = indeterminate;
            ConversionProgressBar.Value = 0;
            ConversionProgressText.Text = indeterminate ? "转换中…" : "0%";
        }

        private void UpdateConversionProgress(double percent)
        {
            if (percent < 0)
            {
                ConversionProgressBar.IsIndeterminate = true;
                ConversionProgressText.Text = "转换中…";
                return;
            }

            ConversionProgressBar.IsIndeterminate = false;
            ConversionProgressBar.Value = Math.Clamp(percent, 0, 100);
            ConversionProgressText.Text = $"{Math.Clamp(percent, 0, 100):0}%";
        }

        private void HideConversionProgress()
        {
            ConversionProgressBar.IsIndeterminate = false;
            ConversionProgressPanel.Visibility = Visibility.Collapsed;
        }

        private async Task SaveScriptAsync()
        {
            if (_scriptDocument == null)
                return;

            string baseName = string.IsNullOrEmpty(_sourcePath)
                ? "script"
                : Path.GetFileNameWithoutExtension(_sourcePath) ?? "script";
            if (string.IsNullOrWhiteSpace(baseName))
                baseName = "script";

            var dialog = new SaveFileDialog
            {
                Title = "导出剧本对话",
                Filter = "文本文件 (*.txt)|*.txt",
                DefaultExt = ".txt",
                AddExtension = true,
                OverwritePrompt = true,
                FileName = baseName + ".txt",
                InitialDirectory = string.IsNullOrEmpty(_sourcePath)
                    ? null
                    : Path.GetDirectoryName(_sourcePath)
            };

            if (dialog.ShowDialog(this) != true)
                return;

            SetBusy(true);
            try
            {
                ScriptDocument script = _scriptDocument;
                string outputPath = dialog.FileName;
                await Task.Run(() => File.WriteAllText(outputPath, script.PlainText, new UTF8Encoding(false)));
                ToastWindow.ShowToast("导出完成", "剧本对话已保存到：\n" + outputPath, true);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    "导出剧本失败。\n\n" + ex.Message,
                    "剧本预览",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private async Task SaveSelectedPimgLayerAsync()
        {
            PimgTlgEntry? entry = _selectedEntry;
            if (entry == null)
            {
                MessageBox.Show(
                    this,
                    "请先在下方列表中选择一个 TLG 图层。",
                    "PIMG 转 TLG",
                    MessageBoxButton.OK,
                    MessageBoxImage.Information);
                return;
            }

            string baseName = string.IsNullOrEmpty(_sourcePath)
                ? "pimg"
                : Path.GetFileNameWithoutExtension(_sourcePath);
            if (string.IsNullOrWhiteSpace(baseName))
                baseName = "pimg";

            var dialog = new SaveFileDialog
            {
                Title = "保存选中的 TLG 图层",
                Filter = "TLG 图片 (*.tlg)|*.tlg",
                DefaultExt = ".tlg",
                AddExtension = true,
                OverwritePrompt = true,
                FileName = entry.SuggestedFileName(baseName),
                InitialDirectory = string.IsNullOrEmpty(_sourcePath)
                    ? null
                    : Path.GetDirectoryName(_sourcePath)
            };

            if (dialog.ShowDialog(this) != true)
                return;

            SetBusy(true);
            try
            {
                string outputPath = dialog.FileName;
                await Task.Run(() => PimgExporter.ExportOne(entry, outputPath));
                ToastWindow.ShowToast("导出完成", "TLG 已保存到：\n" + outputPath, true);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    "导出 TLG 失败。\n\n" + ex.Message,
                    "PIMG 转 TLG",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private async void CgDiffButton_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || _mode != AssetMode.Pimg || _pimg == null || string.IsNullOrEmpty(_sourcePath))
                return;

            SetBusy(true);
            ShowConversionProgress(true);
            ConversionProgressText.Text = "合成 CG 差分…";
            try
            {
                PimgFile pimg = _pimg;
                string pimgPath = _sourcePath;
                IReadOnlyList<CgDiffVariant> variants = CgDiffService.GetVariants(
                    pimg, pimgPath, _dumpOutputDirectory);
                if (variants.Count == 0)
                {
                    ToastWindow.ShowToast("CG 差分", "没有找到可用的 CG 差分图层。", false);
                    return;
                }

                await Dispatcher.Yield(DispatcherPriority.Background);
                if (_cgDiffWindow != null && _cgDiffWindow.IsVisible)
                {
                    _cgDiffWindow.Activate();
                    return;
                }

                IReadOnlyList<SequenceFrame> frames = CgDiffService.Compose(pimg, variants);
                var cgWindow = new CgDiffWindow(pimg, variants, frames, pimgPath) { Owner = this };
                _cgDiffWindow = cgWindow;
                cgWindow.Closed += (_, _) => _cgDiffWindow = null;
                cgWindow.Show();
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    "CG 差分合成失败。\n\n" + ex.Message,
                    "CG 差分",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                HideConversionProgress();
                SetBusy(false);
            }
        }

        private async void ExportAllButton_Click(object sender, RoutedEventArgs e)
        {
            if (_busy || _mode != AssetMode.Pimg || _pimg == null)
                return;

            var dialog = new OpenFolderDialog
            {
                Title = "选择 TLG 导出文件夹",
                Multiselect = false
            };

            string? sourceDirectory = string.IsNullOrEmpty(_sourcePath)
                ? null
                : Path.GetDirectoryName(_sourcePath);
            if (!string.IsNullOrEmpty(sourceDirectory) && Directory.Exists(sourceDirectory))
                dialog.InitialDirectory = sourceDirectory;

            if (dialog.ShowDialog(this) != true)
                return;

            SetBusy(true);
            try
            {
                PimgFile pimg = _pimg;
                string pimgPath = _sourcePath ?? string.Empty;
                string directory = dialog.FolderName;
                var files = await Task.Run(() => PimgExporter.ExportAll(pimg, pimgPath, directory));

                ToastWindow.ShowToast("导出完成", $"已导出 {files.Count} 个 TLG 到：\n{directory}", true);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    "批量导出失败。\n\n" + ex.Message,
                    "PIMG 转 TLG",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            OpenButton.IsEnabled = !busy;
            ConfirmButton.IsEnabled = !busy;
            ExportAllButton.IsEnabled = !busy;
            CgDiffButton.IsEnabled = !busy;
            ExportAllMtnButton.IsEnabled = !busy;
            OrganizeTachieButton.IsEnabled = !busy;
            OrganizeDumpFilesButton.IsEnabled = !busy;
            BatchExportButton.IsEnabled = !busy;
            DifferentialPlayButton.IsEnabled = !busy;
            PlayMtnButton.IsEnabled = !busy;
            MotionPlayButton.IsEnabled = !busy;
            MotionSeriesButton.IsEnabled = !busy;
            SelectAllFilesCheckBox.IsEnabled = !busy;
            Mouse.OverrideCursor = busy ? Cursors.Wait : null;
        }

        private void PreviewBorder_DragOver(object sender, DragEventArgs e)
        {
            e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop)
                ? DragDropEffects.Copy
                : DragDropEffects.None;
            e.Handled = true;
        }

        private async void PreviewBorder_Drop(object sender, DragEventArgs e)
        {
            if (_busy || !e.Data.GetDataPresent(DataFormats.FileDrop))
                return;

            if (e.Data.GetData(DataFormats.FileDrop) is string[] files && files.Length > 0)
            {
                string file = files[0];
                if (File.Exists(file))
                    await LoadFileAsync(file);
            }
        }

        // -----------------------------------------------------------------
        // KrkrDump launcher
        // -----------------------------------------------------------------

        private void InitializeKrkDump()
        {
            _krkDump = KrkDumpConfig.Find();
            if (_krkDump == null)
            {
                DumpStatusText.Text = "未找到 krkrdump";
                DumpStatusText.Foreground = ErrorBrush;
                DumpOutputPathText.Text = "请将 krkrdump 文件夹放在程序目录下。";
                return;
            }

            ConfigureDumpSource(string.IsNullOrWhiteSpace(_krkDump.OutputDirectory)
                ? null
                : _krkDump.OutputDirectory, true);
        }

        private void SelectGameExeButton_Click(object sender, RoutedEventArgs e)
        {
            if (_dumpStarting)
                return;

            var dialog = new OpenFileDialog
            {
                Title = "选择游戏 EXE",
                Filter = "游戏程序 (*.exe)|*.exe|所有文件 (*.*)|*.*",
                CheckFileExists = true,
                Multiselect = false
            };

            if (dialog.ShowDialog(this) == true)
                StartDump(dialog.FileName);
        }

#if DEBUG
        internal void StartDumpForTesting(string gameExe)
        {
            StartDump(gameExe);
        }
#endif

        private void StartDump(string gameExe)
        {
            _dumpStarting = true;
            SelectGameExeButton.IsEnabled = false;
            _selectedGameExe = gameExe;
            ClearGameProcessInfo();
            DumpGamePathText.Text = gameExe;
            DumpStatusText.Text = "正在发送启动命令…";
            DumpStatusText.Foreground = Brushes.DimGray;

            try
            {
                _krkDump = KrkDumpConfig.Find();
                if (_krkDump == null)
                    throw new FileNotFoundException("未找到 krkrdump 文件夹，或其中缺少 KrkrDumpLoader.exe / KrkrDump.dll / KrkrDump.json。");

                string outputDirectory = string.IsNullOrWhiteSpace(_krkDump.OutputDirectory)
                    ? KrkDumpConfig.ReadOutputDirectory(_krkDump.ConfigPath, _krkDump.DirectoryPath)
                    : _krkDump.OutputDirectory;
                ConfigureDumpSource(string.IsNullOrWhiteSpace(outputDirectory) ? null : outputDirectory, true);

                // Use the Windows shell exactly like dragging the game exe onto
                // KrkrDumpLoader.exe.  This preserves the shell environment and
                // the game's working directory for plugin/patch DLL resolution.
                if (!ShellOperations.LaunchGame(_krkDump.LoaderPath, gameExe, out string launchError))
                    throw new InvalidOperationException(launchError);

                DumpStatusText.Text = "等待 KrkrDump 进程…";
                DumpStatusText.Foreground = Brushes.DimGray;
                ToastWindow.ShowToast("已执行启动", "已调用 KrkrDumpLoader 启动游戏，正在检测进程状态。");
            }
            catch (Exception ex)
            {
                DumpStatusText.Text = "启动命令发送失败";
                DumpStatusText.Foreground = ErrorBrush;
                ToastWindow.ShowToast("启动命令发送失败", ex.Message, false);
            }
            finally
            {
                _dumpStarting = false;
                SelectGameExeButton.IsEnabled = true;
            }
        }

        // -----------------------------------------------------------------
        // Dump output folder and file classification
        // -----------------------------------------------------------------

        private void ConfigureDumpSource(string? path, bool scanNow)
        {
            _dumpOutputDirectory = path;
            StopDumpWatcher();

            if (string.IsNullOrWhiteSpace(path))
            {
                DumpOutputPathText.Text = "配置中未指定 outputDirectory";
                ClearDumpFiles("尚未配置抓取输出目录");
                return;
            }

            DumpOutputPathText.Text = path;
            if (Directory.Exists(path))
            {
                SetupDumpWatcher(path);
                if (scanNow)
                    _ = RefreshDumpFilesAsync();
            }
            else
            {
                ClearDumpFiles("等待抓取输出目录创建…");
                StartWatcherRetry(path);
            }
        }

        private void SetupDumpWatcher(string path)
        {
            try
            {
                _dumpWatcher = new FileSystemWatcher(path)
                {
                    IncludeSubdirectories = true,
                    NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName |
                                   NotifyFilters.LastWrite | NotifyFilters.Size,
                    EnableRaisingEvents = true
                };
                _dumpWatcher.Created += DumpFolderChanged;
                _dumpWatcher.Changed += DumpFolderChanged;
                _dumpWatcher.Deleted += DumpFolderChanged;
                _dumpWatcher.Renamed += DumpFolderRenamed;
            }
            catch
            {
                // Manual refresh still works when FileSystemWatcher cannot start.
            }
        }

        private void StartWatcherRetry(string path)
        {
            _watcherRetryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _watcherRetryTimer.Tick += (_, _) =>
            {
                if (!Directory.Exists(path))
                    return;

                _watcherRetryTimer?.Stop();
                SetupDumpWatcher(path);
                _ = RefreshDumpFilesAsync();
            };
            _watcherRetryTimer.Start();
        }

        private void DumpFolderChanged(object sender, FileSystemEventArgs e)
        {
            ScheduleDumpRefresh();
        }

        private void DumpFolderRenamed(object sender, RenamedEventArgs e)
        {
            ScheduleDumpRefresh();
        }

        private void ScheduleDumpRefresh()
        {
            Dispatcher.BeginInvoke(new Action(() =>
            {
                if (_refreshDebounceTimer == null)
                {
                    _refreshDebounceTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(700) };
                    _refreshDebounceTimer.Tick += (_, _) =>
                    {
                        _refreshDebounceTimer!.Stop();
                        _ = RefreshDumpFilesAsync();
                    };
                }
                _refreshDebounceTimer.Stop();
                _refreshDebounceTimer.Start();
            }));
        }

        private async Task RefreshDumpFilesAsync()
        {
            int version = ++_dumpScanVersion;
            string? path = _dumpOutputDirectory;
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            {
                ClearDumpFiles("尚未找到抓取文件");
                return;
            }

            DumpEmptyText.Text = "正在扫描…";
            DumpEmptyText.Visibility = Visibility.Visible;

            List<DumpFileItem> items = await Task.Run(() => DumpFileScanner.Scan(path));
            if (version != _dumpScanVersion)
                return;

            _dumpFiles = items;
            string? extraSoundDirectory = string.IsNullOrWhiteSpace(_selectedGameExe)
                ? null
                : Path.GetDirectoryName(_selectedGameExe);
            IReadOnlyDictionary<string, string> soundTitles =
                SoundListService.LoadForDirectory(_dumpOutputDirectory, extraSoundDirectory);
            bool hasSoundList = soundTitles.Count > 0;
            foreach (DumpFileItem item in items)
            {
                if (!IsAudioFile(item.FullPath))
                    continue;

                string? title = SoundListService.ResolveTitle(item.FileName, soundTitles);
                item.RealName = title ?? string.Empty;
                item.Category = title != null
                    ? "音乐"
                    : hasSoundList ? "语音（.opus）" : "音乐";
            }

            SelectAllFilesCheckBox.IsChecked = false;
            UpdateDumpFolderOptions();
            var view = new ListCollectionView(items);
            view.GroupDescriptions.Add(new PropertyGroupDescription(nameof(DumpFileItem.Category)));
            _dumpFileView = view;
            DumpFileList.ItemsSource = view;
            ApplyDumpFilter();
        }

        private void ClearDumpFiles(string message)
        {
            _dumpScanVersion++;
            _dumpFiles = new List<DumpFileItem>();
            _dumpFileView = null;
            DumpFileList.ItemsSource = null;
            SelectAllFilesCheckBox.IsChecked = false;
            DumpFolderCombo.ItemsSource = new[] { AllFoldersLabel };
            DumpFolderCombo.SelectedIndex = 0;
            DumpFileCountText.Text = "0 个";
            DumpEmptyText.Text = message;
            DumpEmptyText.Visibility = Visibility.Visible;
        }

        private void UpdateDumpFolderOptions()
        {
            string selected = DumpFolderCombo.SelectedItem as string ?? AllFoldersLabel;
            var folders = _dumpFiles
                .Select(file => file.Folder)
                .Where(folder => !string.IsNullOrWhiteSpace(folder))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .OrderBy(folder => folder, StringComparer.OrdinalIgnoreCase)
                .ToList();
            folders.Insert(0, AllFoldersLabel);

            DumpFolderCombo.ItemsSource = folders;
            int index = folders.FindIndex(folder =>
                string.Equals(folder, selected, StringComparison.OrdinalIgnoreCase));
            DumpFolderCombo.SelectedIndex = index >= 0 ? index : 0;
        }

        private void DumpFolderCombo_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            ApplyDumpFilter();
        }

        private void SelectAllFilesCheckBox_Click(object sender, RoutedEventArgs e)
        {
            if (_dumpFileView == null)
                return;

            bool isChecked = SelectAllFilesCheckBox.IsChecked == true;
            foreach (DumpFileItem file in _dumpFileView.Cast<DumpFileItem>())
                file.IsChecked = isChecked;
        }

        private void DifferentialPlayButton_Click(object sender, RoutedEventArgs e)
        {
            var selected = _dumpFiles
                .Where(file => file.IsChecked)
                .Where(file => IsImageSequenceFile(file.FullPath) ||
                               file.FileName.EndsWith(".mtn", StringComparison.OrdinalIgnoreCase))
                .OrderBy(file => file.FileName, StringComparer.OrdinalIgnoreCase)
                .ToList();

            if (selected.Count == 0)
            {
                ToastWindow.ShowToast("差分播放", "请先勾选图片或 MTN 文件。", false);
                return;
            }

            var frames = new List<SequenceFrame>();
            foreach (DumpFileItem file in selected)
            {
                try
                {
                    if (file.FileName.EndsWith(".mtn", StringComparison.OrdinalIgnoreCase))
                    {
                        foreach (MtnImage image in MtnDecoder.Decode(file.FullPath))
                            frames.Add(new SequenceFrame { Label = image.RelativePath, Image = image.Image });
                    }
                    else
                    {
                        frames.Add(new SequenceFrame
                        {
                            Label = file.FileName,
                            Image = LoadSequenceImage(file.FullPath)
                        });
                    }
                }
                catch
                {
                    // Skip an unreadable variant and continue with the rest.
                }
            }

            if (frames.Count == 0)
            {
                ToastWindow.ShowToast("差分播放", "没有可播放的图片。", false);
                return;
            }

            new SequencePlayerWindow(frames) { Owner = this }.Show();
        }

        private void PlayMtnButton_Click(object sender, RoutedEventArgs e)
        {
            if (_mtnImages == null || _mtnImages.Count == 0)
                return;

            StopMtnAnimation();
            if (MtnList.SelectedIndex < 0) MtnList.SelectedIndex = 0;
            if (MtnList.SelectedItem is MtnImage image)
            {
                _bitmap = image.Image;
                ShowImagePreview(image.Image);
            }
        }

        private static bool IsBatchImageFile(string path)
        {
            string extension = Path.GetExtension(path);
            return extension.Equals(".tlg", StringComparison.OrdinalIgnoreCase) ||
                   extension.Equals(".tlg5", StringComparison.OrdinalIgnoreCase) ||
                   extension.Equals(".tlg6", StringComparison.OrdinalIgnoreCase) ||
                   extension.Equals(".png", StringComparison.OrdinalIgnoreCase) ||
                   extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
                   extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ||
                   extension.Equals(".bmp", StringComparison.OrdinalIgnoreCase) ||
                   extension.Equals(".webp", StringComparison.OrdinalIgnoreCase) ||
                   extension.Equals(".pimg", StringComparison.OrdinalIgnoreCase) ||
                   extension.Equals(".mtn", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsAudioFile(string path)
        {
            string extension = Path.GetExtension(path);
            return extension.Equals(".ogg", StringComparison.OrdinalIgnoreCase) ||
                   extension.Equals(".opus", StringComparison.OrdinalIgnoreCase) ||
                   extension.Equals(".mp3", StringComparison.OrdinalIgnoreCase) ||
                   extension.Equals(".wav", StringComparison.OrdinalIgnoreCase) ||
                   extension.Equals(".flac", StringComparison.OrdinalIgnoreCase) ||
                   extension.Equals(".m4a", StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsImageSequenceFile(string path)
        {
            string extension = Path.GetExtension(path);
            return extension.Equals(".png", StringComparison.OrdinalIgnoreCase) ||
                   extension.Equals(".jpg", StringComparison.OrdinalIgnoreCase) ||
                   extension.Equals(".jpeg", StringComparison.OrdinalIgnoreCase) ||
                   extension.Equals(".bmp", StringComparison.OrdinalIgnoreCase) ||
                   extension.Equals(".webp", StringComparison.OrdinalIgnoreCase);
        }

        private static BitmapSource LoadSequenceImage(string path)
        {
            var bitmap = new BitmapImage();
            bitmap.BeginInit();
            bitmap.CacheOption = BitmapCacheOption.OnLoad;
            bitmap.UriSource = new Uri(path, UriKind.Absolute);
            bitmap.EndInit();
            bitmap.Freeze();
            return bitmap;
        }

        private static IReadOnlyList<LanguageChoice> BuildLanguageChoices(ScriptDocument? script)
        {
            var choices = new List<LanguageChoice>();
            if (script == null)
            {
                choices.Add(new LanguageChoice
                {
                    Ordinal = 0,
                    DisplayName = "自动检测",
                    Preview = "无法读取剧本预览。"
                });
                return choices;
            }

            ScriptLanguageOption autoOption = script.Options[script.AutoOptionIndex];
            choices.Add(new LanguageChoice
            {
                Ordinal = 0,
                DisplayName = autoOption.DisplayName,
                Preview = GetScriptPreviewLine(script)
            });

            var translated = script.Options
                .Where(option => !option.IsAuto &&
                                 !option.Code.Equals("source", StringComparison.OrdinalIgnoreCase))
                .ToList();
            for (int i = 0; i < translated.Count; i++)
            {
                int optionIndex = -1;
                for (int j = 0; j < script.Options.Count; j++)
                {
                    if (ReferenceEquals(script.Options[j], translated[i]))
                    {
                        optionIndex = j;
                        break;
                    }
                }
                if (optionIndex < 0)
                    continue;

                ScriptDocument localized = script.WithLanguage(optionIndex);
                choices.Add(new LanguageChoice
                {
                    Ordinal = i + 1,
                    DisplayName = $"{i + 1}. {translated[i].DisplayName}",
                    Preview = GetScriptPreviewLine(localized)
                });
            }

            return choices;
        }

        private static string GetScriptPreviewLine(ScriptDocument script)
        {
            ScriptLine? line = script.Lines.FirstOrDefault(item =>
                !item.IsSceneHeader && !string.IsNullOrWhiteSpace(item.Text));
            if (line == null)
                return "该语言没有可显示的对话。";
            return string.IsNullOrWhiteSpace(line.Speaker)
                ? line.Text
                : $"{line.Speaker}：{line.Text}";
        }

        private async void BatchExportButton_Click(object sender, RoutedEventArgs e)
        {
            List<DumpFileItem> selected = _dumpFiles.Where(file => file.IsChecked).ToList();
            if (selected.Count == 0)
            {
                ToastWindow.ShowToast("批量导出", "请先勾选需要导出的文件。", false);
                return;
            }

            bool hasImages = selected.Any(file =>
                IsBatchImageFile(file.FullPath));
            bool hasVideos = selected.Any(file =>
                BatchExporter.IsVideoFile(file.FullPath));
            bool hasAudio = selected.Any(file =>
                IsAudioFile(file.FullPath));
            bool hasScripts = selected.Any(file =>
                file.FileName.EndsWith(".ks.scn", StringComparison.OrdinalIgnoreCase) ||
                TextPreviewService.IsTextPreviewFile(file.FullPath));

            string currentFormat = GetSelectedFormat("PNG").ToUpperInvariant();
            string imageDefault = currentFormat is "PNG" or "JPG" or "BMP" or "WEBP"
                ? currentFormat
                : "PNG";
            string videoDefault = currentFormat is "MP4" or "MKV" or "AVI" or "GIF"
                ? currentFormat
                : "MP4";
            string audioDefault = currentFormat is "MP3" or "WAV" or "FLAC" or "OGG"
                ? currentFormat
                : "MP3";

            var formatDialog = new BatchFormatDialog(
                hasImages, hasVideos, hasAudio, hasScripts,
                imageDefault, videoDefault, audioDefault)
            {
                Owner = this
            };
            if (formatDialog.ShowDialog() != true)
                return;
            BatchFormatOptions formats = formatDialog.Options;

            int scriptLanguageOrdinal = 0;
            DumpFileItem? firstScript = selected.FirstOrDefault(file =>
                file.FileName.EndsWith(".ks.scn", StringComparison.OrdinalIgnoreCase));
            if (firstScript != null && !formats.KeepScriptOriginal)
            {
                ScriptDocument? previewScript = null;
                SetBusy(true);
                try
                {
                    string scriptPath = firstScript.FullPath;
                    previewScript = await Task.Run(() => PsbScriptService.Load(scriptPath));
                }
                catch (Exception ex)
                {
                    ToastWindow.ShowToast("剧本预览失败", ex.Message, false);
                }
                finally
                {
                    SetBusy(false);
                }

                IReadOnlyList<LanguageChoice> choices = BuildLanguageChoices(previewScript);
                var languageDialog = new LanguageIndexDialog(choices) { Owner = this };
                if (languageDialog.ShowDialog() != true)
                    return;
                scriptLanguageOrdinal = languageDialog.LanguageOrdinal;
            }

            var dialog = new OpenFolderDialog
            {
                Title = "选择批量导出目录",
                Multiselect = false
            };
            if (!string.IsNullOrWhiteSpace(_dumpOutputDirectory) &&
                Directory.Exists(_dumpOutputDirectory))
                dialog.InitialDirectory = _dumpOutputDirectory;
            if (dialog.ShowDialog(this) != true)
                return;

            string outputDirectory = dialog.FolderName;
            PrepareConversionTasks(selected);
            SetBusy(true);
            ShowConversionProgress(false);
            try
            {
                IReadOnlyDictionary<string, string> soundTitles = SoundListService.LoadForDirectory(
                    _dumpOutputDirectory,
                    string.IsNullOrWhiteSpace(_selectedGameExe)
                        ? null
                        : Path.GetDirectoryName(_selectedGameExe));

                int exported = 0;
                int skipped = 0;
                int completed = 0;
                int total = _conversionTasks.Count;
                var errors = new List<string>();

                while (true)
                {
                    ConversionTask? task = _conversionTasks.FirstOrDefault(
                        item => item.State == ConversionTaskState.Pending);
                    if (task == null)
                        break;

                    task.State = ConversionTaskState.Running;
                    task.Progress = 0;
                    task.Status = "转换中";
                    ConversionTaskList.SelectedItem = task;
                    ConversionTaskList.ScrollIntoView(task);

                    var fileProgress = new Progress<double>(value =>
                    {
                        task.Progress = Math.Clamp(value, 0, 100);
                        task.IsIndeterminate = false;
                    });
                    BatchExportResult single = await Task.Run(() =>
                        BatchExporter.Export(
                            new[] { task.File }, outputDirectory, formats, null,
                            scriptLanguageOrdinal, soundTitles, fileProgress));

                    task.Progress = 100;
                    if (single.Errors.Count > 0)
                    {
                        task.State = ConversionTaskState.Failed;
                        task.Status = "失败";
                        errors.AddRange(single.Errors);
                    }
                    else if (single.Exported == 0)
                    {
                        task.State = ConversionTaskState.Done;
                        task.Status = "跳过";
                        skipped++;
                    }
                    else
                    {
                        task.State = ConversionTaskState.Done;
                        task.Status = $"完成 · {single.Exported}";
                        exported += single.Exported;
                    }

                    completed++;
                    UpdateConversionProgress(total == 0 ? 100 : completed * 100.0 / total);
                }

                if (errors.Count > 0)
                {
                    string details = string.Join("\n", errors.Take(8));
                    if (errors.Count > 8)
                        details += $"\n… 还有 {errors.Count - 8} 个错误";
                    MessageBox.Show(
                        this,
                        $"已导出 {exported} 个文件，跳过 {skipped} 个。\n\n{details}",
                        "批量导出结果",
                        MessageBoxButton.OK,
                        MessageBoxImage.Warning);
                }
                else
                {
                    ToastWindow.ShowToast(
                        "批量导出完成",
                        $"已导出 {exported} 个文件到：\n{outputDirectory}",
                        true);
                }

                if (exported > 0)
                    ShellOperations.OpenFolder(outputDirectory, out _);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    "批量导出失败。\n\n" + ex.Message,
                    "批量导出",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                HideConversionProgress();
                SetBusy(false);
            }
        }

        private void PrepareConversionTasks(IReadOnlyList<DumpFileItem> files)
        {
            _conversionTasks.Clear();
            foreach (DumpFileItem file in files)
            {
                _conversionTasks.Add(new ConversionTask
                {
                    File = file,
                    Priority = _conversionTasks.Count + 1
                });
            }

            ConversionTaskList.ItemsSource = null;
            ConversionTaskList.ItemsSource = _conversionTasks;
            ConversionTaskCountText.Text = $"{_conversionTasks.Count} 个文件 · 可调整顺序";
            ConversionTaskPanel.Visibility = Visibility.Visible;
            ConversionEmptyText.Visibility = _conversionTasks.Count > 0
                ? Visibility.Collapsed
                : Visibility.Visible;
            if (_conversionTasks.Count > 0)
                ConversionTaskList.SelectedIndex = 0;
        }

        private void MoveTask(int delta)
        {
            if (ConversionTaskList.SelectedItem is not ConversionTask task)
                return;
            if (task.State == ConversionTaskState.Running)
            {
                ToastWindow.ShowToast("转换任务", "正在转换的任务不能移动。", false);
                return;
            }

            int index = _conversionTasks.IndexOf(task);
            int target = index + delta;
            if (index < 0 || target < 0 || target >= _conversionTasks.Count)
                return;

            _conversionTasks.Move(index, target);
            for (int i = 0; i < _conversionTasks.Count; i++)
                _conversionTasks[i].Priority = i + 1;
            ConversionTaskList.SelectedItem = task;
            ConversionTaskList.ScrollIntoView(task);
        }

        private void MoveTaskUpButton_Click(object sender, RoutedEventArgs e)
        {
            MoveTask(-1);
        }

        private void MoveTaskDownButton_Click(object sender, RoutedEventArgs e)
        {
            MoveTask(1);
        }

        private void HideTaskPanelButton_Click(object sender, RoutedEventArgs e)
        {
            ShowView(MainView.Extract);
        }

        private void DumpCategoryCombo_SelectionChanged(object sender, System.Windows.Controls.SelectionChangedEventArgs e)
        {
            ApplyDumpFilter();
        }

        private void DumpSearchBox_TextChanged(object sender, System.Windows.Controls.TextChangedEventArgs e)
        {
            if (DumpSearchPlaceholder != null)
                DumpSearchPlaceholder.Visibility = string.IsNullOrEmpty(DumpSearchBox.Text)
                    ? Visibility.Visible
                    : Visibility.Collapsed;
            ApplyDumpFilter();
        }

        private void ApplyDumpFilter()
        {
            if (_dumpFileView == null)
                return;

            string category = DumpCategoryCombo.SelectedItem as string ?? "全部";
            string folder = DumpFolderCombo.SelectedItem as string ?? AllFoldersLabel;
            string search = DumpSearchBox.Text?.Trim() ?? string.Empty;

            _dumpFileView.Filter = item =>
            {
                if (item is not DumpFileItem file)
                    return false;
                if (category != "全部" && !string.Equals(file.Category, category, StringComparison.Ordinal))
                    return false;
                if (folder != AllFoldersLabel &&
                    !string.Equals(file.Folder, folder, StringComparison.OrdinalIgnoreCase) &&
                    !file.Folder.StartsWith(folder + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase))
                    return false;
                if (search.Length > 0 &&
                    !file.FileName.Contains(search, StringComparison.OrdinalIgnoreCase) &&
                    !file.RelativePath.Contains(search, StringComparison.OrdinalIgnoreCase) &&
                    !file.DisplayName.Contains(search, StringComparison.OrdinalIgnoreCase))
                    return false;
                return true;
            };
            _dumpFileView.Refresh();

            int visible = _dumpFileView.Cast<object>().Count();
            string suffix = " · 双击预览";
            bool filtered = category != "全部" || search.Length > 0 || folder != AllFoldersLabel;
            DumpFileCountText.Text = !filtered
                ? $"{visible} 个文件{suffix}"
                : $"{visible} / {_dumpFiles.Count} 个文件{suffix}";

            DumpEmptyText.Visibility = visible == 0 ? Visibility.Visible : Visibility.Collapsed;
            DumpEmptyText.Text = _dumpFiles.Count == 0 ? "尚未找到抓取文件" : "没有匹配的文件";

            _ = Dispatcher.BeginInvoke(new Action(() =>
            {
                if (FindVisualChild<System.Windows.Controls.ScrollViewer>(DumpFileList) is { } scrollViewer)
                    scrollViewer.ScrollToTop();
            }), DispatcherPriority.ContextIdle);
        }

        private void StopDumpWatcher()
        {
            if (_dumpWatcher != null)
            {
                _dumpWatcher.EnableRaisingEvents = false;
                _dumpWatcher.Created -= DumpFolderChanged;
                _dumpWatcher.Changed -= DumpFolderChanged;
                _dumpWatcher.Deleted -= DumpFolderChanged;
                _dumpWatcher.Renamed -= DumpFolderRenamed;
                _dumpWatcher.Dispose();
                _dumpWatcher = null;
            }

            _watcherRetryTimer?.Stop();
            _watcherRetryTimer = null;
            _refreshDebounceTimer?.Stop();
            _refreshDebounceTimer = null;
        }

        private async void RefreshDumpButton_Click(object sender, RoutedEventArgs e)
        {
            if (_krkDump != null)
            {
                try
                {
                    string output = KrkDumpConfig.ReadOutputDirectory(_krkDump.ConfigPath, _krkDump.DirectoryPath);
                    ConfigureDumpSource(string.IsNullOrWhiteSpace(output) ? null : output, false);
                }
                catch (Exception ex)
                {
                    ToastWindow.ShowToast("读取配置失败", ex.Message, false);
                }
            }

            await RefreshDumpFilesAsync();
        }

        private void OpenDumpFolderButton_Click(object sender, RoutedEventArgs e)
        {
            string? path = _dumpOutputDirectory;
            if (string.IsNullOrWhiteSpace(path) || !Directory.Exists(path))
            {
                ToastWindow.ShowToast("无法打开目录", "抓取输出目录尚未创建。", false);
                return;
            }

            if (!ShellOperations.OpenFolder(path, out string error))
                ToastWindow.ShowToast("无法打开目录", error, false);
        }

        private async void OrganizeTachieButton_Click(object sender, RoutedEventArgs e)
        {
            string? root = _dumpOutputDirectory;
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            {
                ToastWindow.ShowToast("无法整理立绘", "抓取输出目录尚未创建。", false);
                return;
            }

            IReadOnlyList<string> characters;
            try
            {
                characters = await Task.Run(() => TachieOrganizer.FindCharacters(root));
            }
            catch (Exception ex)
            {
                ToastWindow.ShowToast("无法整理立绘", ex.Message, false);
                return;
            }

            if (characters.Count == 0)
            {
                ToastWindow.ShowToast("没有找到立绘", "输出目录（含子目录）里没有 .stand 人物文件。", false);
                return;
            }

            string organizeRoot = Path.Combine(root, "立绘整理");
            MessageBoxResult confirm = MessageBox.Show(
                this,
                $"将识别 {characters.Count} 个人物（会扫描输出目录的所有子目录），\n" +
                $"把同名 TLG、sinfo、psd、stand 文件移动到：\n\n{organizeRoot}\\人物名\\\n\n继续整理？",
                "一键整理立绘",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes)
                return;

            SetBusy(true);
            try
            {
                TachieOrganizeResult result = await Task.Run(() => TachieOrganizer.Organize(root));
                await RefreshDumpFilesAsync();
                if (result.AlreadyOrganized)
                {
                    ToastWindow.ShowToast(
                        "立绘已整理",
                        $"识别到 {result.CharacterCount} 个人物，文件都已经在 {DumpFileOrganizer.TachieFolderName} 里了，不需要再移动。",
                        true);
                    ShellOperations.OpenFolder(result.OutputRoot, out _);
                    return;
                }

                string names = string.Join("、", result.Characters.Take(8));
                if (result.Characters.Count > 8)
                    names += " 等";
                string skipped = result.SkippedCount > 0
                    ? $"\n另有 {result.SkippedCount} 个文件本来就在正确位置，已跳过。"
                    : string.Empty;
                ToastWindow.ShowToast(
                    "立绘整理完成",
                    $"已整理 {result.CharacterCount} 个人物，共移动 {result.FileCount} 个文件。{skipped}\n{names}",
                    true);
                ShellOperations.OpenFolder(result.OutputRoot, out _);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    "整理立绘失败。\n\n" + ex.Message,
                    "一键整理立绘",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private async void OrganizeDumpFilesButton_Click(object sender, RoutedEventArgs e)
        {
            string? root = _dumpOutputDirectory;
            if (string.IsNullOrWhiteSpace(root) || !Directory.Exists(root))
            {
                ToastWindow.ShowToast("无法归类", "抓取输出目录尚未创建。", false);
                return;
            }

            int count;
            try
            {
                count = await Task.Run(() => DumpFileOrganizer.CountMovable(root));
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "统计待归类文件失败。\n\n" + ex.Message,
                    "一键归类全部文件", MessageBoxButton.OK, MessageBoxImage.Error);
                return;
            }

            if (count == 0)
            {
                ToastWindow.ShowToast("没有需要归类的文件", "输出目录里的文件已经归类过了。", false);
                return;
            }

            string folders = string.Join("、", DumpFileScanner.Categories.Select(DumpFileOrganizer.FolderNameFor));
            MessageBoxResult confirm = MessageBox.Show(
                this,
                $"将把 {count} 个文件移动到输出目录下的分类文件夹：\n\n{folders}\n\n" +
                "已经在分类文件夹和「立绘整理」里的文件会跳过。继续？",
                "一键归类全部文件",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question);
            if (confirm != MessageBoxResult.Yes)
                return;

            SetBusy(true);
            try
            {
                DumpOrganizeResult result = await Task.Run(() => DumpFileOrganizer.Organize(root));
                await RefreshDumpFilesAsync();

                string detail = string.Join("、", result.Categories.Select(pair =>
                    $"{DumpFileOrganizer.FolderNameFor(pair.Key)} {pair.Value}"));
                ToastWindow.ShowToast(
                    "归类完成",
                    $"已移动 {result.FileCount} 个文件。\n{detail}",
                    true);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    "归类失败。\n\n" + ex.Message,
                    "一键归类全部文件",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void ClearCacheButton_Click(object sender, RoutedEventArgs e)
        {
            StopMediaPlayback();

            long size = 0;
            try { size = CacheCleaner.MeasureBytes(); } catch { }

            string directories = string.Join("\n", CacheCleaner.Directories);
            MessageBoxResult confirm = MessageBox.Show(
                this,
                $"将删除以下缓存目录里的全部文件：\n\n{directories}\n\n" +
                $"当前占用 {CacheCleaner.FormatSize(size)}。删除后下次预览会重新生成。继续？",
                "清理所有缓存",
                MessageBoxButton.YesNo,
                MessageBoxImage.Question,
                MessageBoxResult.No);
            if (confirm != MessageBoxResult.Yes)
                return;

            try
            {
                CacheCleanResult result = CacheCleaner.Clear();
                UpdateCacheSizeText();

                string message = $"已删除 {result.FileCount} 个文件，释放 {CacheCleaner.FormatSize(result.Bytes)}。";
                if (result.FailedCount > 0)
                    message += $"\n{result.FailedCount} 个文件正在使用，未能删除。";
                ToastWindow.ShowToast("缓存已清理", message, result.FailedCount == 0);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    "清理缓存失败。\n\n" + ex.Message,
                    "清理所有缓存",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
        }

        private static bool IsCheckBoxSource(object source)
        {
            DependencyObject? current = source as DependencyObject;
            while (current != null)
            {
                if (current is CheckBox)
                    return true;
                current = VisualTreeHelper.GetParent(current);
            }
            return false;
        }

        private static T? FindVisualChild<T>(DependencyObject parent) where T : DependencyObject
        {
            int count = VisualTreeHelper.GetChildrenCount(parent);
            for (int i = 0; i < count; i++)
            {
                DependencyObject child = VisualTreeHelper.GetChild(parent, i);
                if (child is T match)
                    return match;
                if (FindVisualChild<T>(child) is { } nested)
                    return nested;
            }
            return null;
        }

        private async void DumpFileList_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
        {
            if (IsCheckBoxSource(e.OriginalSource))
                return;
            if (_busy || DumpFileList.SelectedItem is not DumpFileItem item)
                return;
            bool isScript = item.FileName.EndsWith(".ks.scn", StringComparison.OrdinalIgnoreCase);
            bool isAmv = item.FileName.EndsWith(".amv", StringComparison.OrdinalIgnoreCase);
            bool isText = TextPreviewService.IsTextPreviewFile(item.FullPath);
            if (!isScript && !isAmv && !isText)
                return;
            if (_mode == AssetMode.Script && isScript &&
                string.Equals(_sourcePath, item.FullPath, StringComparison.OrdinalIgnoreCase))
                return;
            if (_mode == AssetMode.Text && isText &&
                string.Equals(_sourcePath, item.FullPath, StringComparison.OrdinalIgnoreCase))
                return;

            await LoadFileAsync(item.FullPath);
        }

        private async void DumpFileList_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            if (IsCheckBoxSource(e.OriginalSource))
                return;
            if (_busy)
                return;
            if (DumpFileList.SelectedItem is not DumpFileItem item || !File.Exists(item.FullPath))
                return;

            string extension = Path.GetExtension(item.FullPath);
            if (item.FileName.EndsWith(".ks.scn", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".mtn", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".tlg", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".tlg5", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".tlg6", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".pimg", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".png", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".amv", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".wmv", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".mp4", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".ogg", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".opus", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".mp3", StringComparison.OrdinalIgnoreCase) ||
                extension.Equals(".wav", StringComparison.OrdinalIgnoreCase) ||
                TextPreviewService.IsTextPreviewFile(item.FullPath))
            {
                await LoadFileAsync(item.FullPath);
                return;
            }

            try
            {
                Process.Start(new ProcessStartInfo(item.FullPath) { UseShellExecute = true });
            }
            catch
            {
                // Not every captured file type needs a shell association.
            }
        }
    }
}
