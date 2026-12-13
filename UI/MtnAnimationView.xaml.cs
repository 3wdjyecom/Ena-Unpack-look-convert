using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Microsoft.Win32;

namespace Yoshino_USC
{
    public partial class MtnAnimationView : UserControl, IDisposable
    {
        private readonly MtnAnimationRenderer _renderer;
        private readonly Stopwatch _clock = new();
        private MtnMotionInfo? _motion;
        private double _position;
        private double _clockPosition;
        private double _lastPresentation = double.NegativeInfinity;
        private bool _playing;
        private bool _updatingPosition;
        private bool _ready;
        private bool _initialized;
        private bool _unloaded;
        private bool _rendererDisposed;
        private bool _resumeAfterExport;
        private string _initialMotion;
        private string? _pendingMotion;
        private CancellationTokenSource? _exportCancellation;

        internal MtnAnimationView(MtnAnimationRenderer renderer, string initialMotion)
        {
            _renderer = renderer ?? throw new ArgumentNullException(nameof(renderer));
            _initialMotion = initialMotion;
            InitializeComponent();
            if (renderer.Warnings.Count > 0)
                StatusText.Text = string.Join("；", renderer.Warnings);
            CanvasBorder.Width = DisplayImage.Width = renderer.Width;
            CanvasBorder.Height = DisplayImage.Height = renderer.Height;
            MotionCombo.ItemsSource = renderer.Motions;
            Loaded += OnLoaded;
            Unloaded += OnUnloaded;
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            if (_initialized || _unloaded)
                return;
            _initialized = true;
            _ready = true;
            CompositionTarget.Rendering += OnRendering;
            string? name = _renderer.Motions.FirstOrDefault(m => m.Name == _initialMotion)?.Name
                ?? _renderer.Motions.FirstOrDefault(m => m.Name == _renderer.DefaultMotion)?.Name
                ?? _renderer.Motions.FirstOrDefault()?.Name;
            if (name != null)
                SelectMotion(name);
            else
            {
                StatusText.Text = "此 MTN 没有可播放的动作。";
                MotionCombo.IsEnabled = PlaybackPanel.IsEnabled = ExportPanel.IsEnabled = TourCheck.IsEnabled = false;
            }
        }

        private void OnUnloaded(object sender, RoutedEventArgs e) => Dispose();

        public void Dispose()
        {
            if (_unloaded)
                return;
            _unloaded = true;
            _ready = false;
            _playing = false;
            _clock.Stop();
            CompositionTarget.Rendering -= OnRendering;
            DisplayImage.Source = null;
            _pendingMotion = null;
            // Export renders on this dispatcher. Its finally owns disposal until it unwinds.
            if (_exportCancellation != null)
                _exportCancellation.Cancel();
            else
                DisposeRenderer();
        }

        private void DisposeRenderer()
        {
            if (_rendererDisposed)
                return;
            _rendererDisposed = true;
            _renderer.Dispose();
        }

        internal void SelectMotion(string name)
        {
            if (_unloaded)
                return;
            MtnMotionInfo? motion = _renderer.Motions.FirstOrDefault(m => m.Name == name);
            if (motion == null)
                return;
            if (!_ready)
            {
                _initialMotion = name;
                return;
            }
            if (_exportCancellation != null)
            {
                _pendingMotion = name;
                _exportCancellation.Cancel();
                return;
            }
            LoopCheck.IsChecked = false;
            TourCheck.IsChecked = false;
            if (ReferenceEquals(MotionCombo.SelectedItem, motion))
                StartMotion(motion);
            else
                MotionCombo.SelectedItem = motion;
        }

        private double EndTime => Math.Max(1, _motion?.LastTime ?? 1);
        private bool HasMotionLoop => _motion != null && double.IsFinite(_motion.LoopTime)
            && _motion.LoopTime >= 0 && _motion.LoopTime < EndTime;
        private double LoopStart => HasMotionLoop ? _motion!.LoopTime : 0;

        private MtnMotionInfo[] TourMotions => _renderer.Motions
            .Where(m => m.HasBackground && !string.IsNullOrWhiteSpace(m.Name)
                && !m.Name.Contains("复制", StringComparison.Ordinal)
                && !m.Name.Contains("コピー", StringComparison.Ordinal)
                && m.Name.All(c => c >= ' ' && c <= '~'))
            .ToArray();

        private void TourCheck_Changed(object sender, RoutedEventArgs e)
        {
            if (!_ready || _exportCancellation != null || TourCheck.IsChecked != true)
                return;
            MtnMotionInfo[] motions = TourMotions;
            if (motions.Length == 0)
            {
                TourCheck.IsChecked = false;
                StatusText.Text = "没有符合巡览筛选的完整动作（含背景、ASCII 名称）；仍可手动选择任意动作。";
                return;
            }
            MotionCombo.SelectedItem = motions.FirstOrDefault(m => m.Name == _motion?.Name) ?? motions[0];
            _position = 0;
            SetPlaying(true);
            ShowFrame();
            StatusText.Text = "巡览按动作列表原序播放，不代表游戏剧情编排；导出仍只导出当前动作。";
        }

        private bool AdvanceTour()
        {
            MtnMotionInfo[] motions = TourMotions;
            if (motions.Length == 0)
                return false;
            int index = Array.FindIndex(motions, m => m.Name == _motion?.Name);
            int next = index + 1;
            if (next >= motions.Length)
            {
                if (LoopCheck.IsChecked != true)
                    return false;
                next = 0;
            }
            MotionCombo.SelectedItem = motions[next];
            _position = 0;
            ResetClock();
            return true;
        }
        private int PresentationFps => FpsCombo.SelectedIndex == 1 ? 30 : 60;

        private void MotionCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (!_ready || _exportCancellation != null)
                return;
            if (MotionCombo.SelectedItem is not MtnMotionInfo motion)
                return;
            StartMotion(motion);
        }

        private void StartMotion(MtnMotionInfo motion)
        {
            _motion = motion;
            if (TourCheck.IsChecked == true && !TourMotions.Any(m => m.Name == _motion.Name))
            {
                TourCheck.IsChecked = false;
                StatusText.Text = "已手动选择巡览范围以外的动作，巡览已关闭。";
            }
            _position = 0;
            _updatingPosition = true;
            try
            {
                PositionSlider.Maximum = Math.Max(0, EndTime - 1);
                PositionSlider.Value = 0;
            }
            finally
            {
                _updatingPosition = false;
            }
            MotionInfoText.Text = _motion.HasBackground
                ? "完整动作 · 含背景图层" : "效果 / 透明动作 · 不叠加推测底图";
            MotionInfoText.ToolTip = _motion.Name + " · " + MotionInfoText.Text;
            UpdateMotionButtons();
            SetPlaying(true);
            ShowFrame();
        }

        private void UpdateMotionButtons()
        {
            int index = MotionCombo.SelectedIndex;
            PreviousMotionButton.IsEnabled = index > 0;
            NextMotionButton.IsEnabled = index >= 0 && index < _renderer.Motions.Count - 1;
        }

        private void MoveMotion(int direction)
        {
            if (!_ready || _unloaded || _exportCancellation != null)
                return;
            int index = MotionCombo.SelectedIndex + direction;
            if (index >= 0 && index < _renderer.Motions.Count)
                SelectMotion(_renderer.Motions[index].Name);
        }

        private void PreviousMotionButton_Click(object sender, RoutedEventArgs e) => MoveMotion(-1);

        private void NextMotionButton_Click(object sender, RoutedEventArgs e) => MoveMotion(1);

        private void ResetClock()
        {
            _clockPosition = _position;
            _lastPresentation = double.NegativeInfinity;
            _clock.Restart();
            if (!_playing)
                _clock.Stop();
        }

        private void SetPlaying(bool playing)
        {
            _playing = playing && _ready && !_unloaded && _motion != null && _exportCancellation == null;
            PlayPauseButton.Content = _playing ? "暂停" : "播放";
            ResetClock();
        }

        private void OnRendering(object? sender, EventArgs e)
        {
            if (!_playing || _unloaded || _motion == null)
                return;
            double elapsed = _clock.Elapsed.TotalSeconds;
            if (elapsed - _lastPresentation < 1.0 / PresentationFps)
                return;
            _lastPresentation = elapsed;
            _position = _clockPosition + elapsed * 60.0;
            if (_position >= EndTime)
            {
                if (TourCheck.IsChecked == true && AdvanceTour())
                {
                    // Selection resets the clock; each list item gets one full intro + loop pass.
                }
                else if (TourCheck.IsChecked != true && LoopCheck.IsChecked == true)
                {
                    // Negative/invalid LoopTime means no embedded loop: repeat from frame zero.
                    _position = LoopStart + (_position - EndTime) % (EndTime - LoopStart);
                    ResetClock();
                }
                else
                {
                    _position = EndTime - 1;
                    SetPlaying(false);
                }
            }
            ShowFrame();
        }

        private void ShowFrame()
        {
            if (_motion == null || !_ready || _unloaded)
                return;
            try
            {
                DisplayImage.Source = _renderer.RenderPreviewFrame(_motion.Name, _position);
                _updatingPosition = true;
                PositionSlider.Value = Math.Min(_position, PositionSlider.Maximum);
                string loopText = HasMotionLoop ? $"循环起点 {LoopStart:0.##}" : "无内置循环；循环时从头重播";
                TimeText.Text = $"{_position / 60.0:0.000} / {EndTime / 60.0:0.000} 秒  ·  帧 {_position:0.##} / {EndTime:0}（60 fps 时间单位）  ·  {loopText}";
            }
            catch (Exception ex)
            {
                SetPlaying(false);
                StatusText.Text = $"渲染失败：{ex.Message}";
            }
            finally
            {
                _updatingPosition = false;
            }
        }

        private void PositionSlider_ValueChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
        {
            if (!_ready || _updatingPosition || _exportCancellation != null)
                return;
            _position = e.NewValue;
            ResetClock();
            ShowFrame();
        }

        private void PlayPauseButton_Click(object sender, RoutedEventArgs e)
        {
            if (!_ready || _unloaded || _exportCancellation != null)
                return;
            if (!_playing && _position >= EndTime - 1)
                _position = 0;
            SetPlaying(!_playing);
        }

        private void ExportPngButton_Click(object sender, RoutedEventArgs e)
        {
            if (_motion == null || !_ready || _unloaded || _exportCancellation != null)
                return;
            var dialog = new SaveFileDialog
            {
                Title = "导出当前 MTN 帧（保留透明度）",
                Filter = "PNG 图片|*.png",
                FileName = SafeName(_motion.Name) + $"_{_position:0}.png"
            };
            if (ShowSaveDialog(dialog) != true || _unloaded)
                return;
            try
            {
                SavePng(_renderer.RenderFrame(_motion.Name, _position), dialog.FileName);
                StatusText.Text = "当前帧已导出 PNG（不含预览棋盘格）。";
            }
            catch (Exception ex)
            {
                ShowMessage(ex.Message, "PNG 导出失败", MessageBoxImage.Error);
            }
        }

        private bool? ShowSaveDialog(SaveFileDialog dialog)
        {
            Window? owner = Window.GetWindow(this);
            return owner != null ? dialog.ShowDialog(owner) : dialog.ShowDialog();
        }

        private void ShowMessage(string message, string caption, MessageBoxImage icon)
        {
            if (_unloaded)
                return;
            Window? owner = Window.GetWindow(this);
            if (owner != null)
                MessageBox.Show(owner, message, caption, MessageBoxButton.OK, icon);
            else
                MessageBox.Show(message, caption, MessageBoxButton.OK, icon);
        }

        private static string SafeName(string name)
        {
            foreach (char invalid in Path.GetInvalidFileNameChars())
                name = name.Replace(invalid, '_');
            return string.IsNullOrWhiteSpace(name) ? "MTN" : name;
        }

        private static void SavePng(BitmapSource image, string path)
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(image));
            using var stream = File.Create(path);
            encoder.Save(stream);
        }

        private async void ExportMp4Button_Click(object sender, RoutedEventArgs e)
        {
            if (_motion == null || !_ready || _unloaded || _exportCancellation != null)
                return;
            string? ffmpeg = FfmpegLocator.Find();
            if (ffmpeg == null)
            {
                ShowMessage("未找到 FFmpeg，请先配置 FFmpeg 路径。", "无法导出 MP4", MessageBoxImage.Information);
                return;
            }
            double durationFrames = ExportLengthCombo.SelectedIndex == 1
                ? LoopStart + (EndTime - LoopStart) * 3 : EndTime;
            if (ExportLengthCombo.SelectedIndex == 2)
            {
                if (!double.TryParse(ExportSecondsText.Text, NumberStyles.Float, CultureInfo.CurrentCulture, out double seconds)
                    || !double.IsFinite(seconds) || seconds <= 0 || seconds > 3600)
                {
                    ShowMessage("请输入大于 0 且不超过 3600 的秒数。", "导出时长", MessageBoxImage.Information);
                    return;
                }
                durationFrames = Math.Max(EndTime, seconds * 60);
            }
            int fps = PresentationFps;
            double frameCount = Math.Ceiling(durationFrames * fps / 60.0);
            if (!double.IsFinite(frameCount) || frameCount < 1 || frameCount > int.MaxValue)
            {
                ShowMessage("此动作的导出帧数超出支持范围。", "导出时长", MessageBoxImage.Information);
                return;
            }
            int count = (int)frameCount;
            var dialog = new SaveFileDialog
            {
                Title = "导出 MTN 动画（MP4 不支持透明度，透明区域为黑色）",
                Filter = "MP4 视频|*.mp4",
                FileName = SafeName(_motion.Name) + ".mp4"
            };
            if (ShowSaveDialog(dialog) != true || _unloaded)
                return;
            _resumeAfterExport = _playing;
            SetPlaying(false);
            string motion = _motion.Name;
            bool motionHasLoop = HasMotionLoop;
            double motionEnd = EndTime;
            // Only this unique, newly created directory is ever recursively removed.
            string temporary = Path.Combine(Path.GetTempPath(), "Yoshino-MTN-" + Guid.NewGuid().ToString("N"));
            var cancellation = new CancellationTokenSource();
            _exportCancellation = cancellation;
            MotionCombo.IsEnabled = PlaybackPanel.IsEnabled = ExportPanel.IsEnabled = TourCheck.IsEnabled = false;
            CancelExportButton.Visibility = Visibility.Visible;
            try
            {
                Directory.CreateDirectory(temporary);
                for (int i = 0; i < count; i++)
                {
                    cancellation.Token.ThrowIfCancellationRequested();
                    // RenderFrame and PNG encoding stay on the WPF UI thread. No sequence is retained in memory.
                    double sampleTime = i * 60.0 / fps;
                    if (!motionHasLoop)
                        sampleTime %= motionEnd;
                    SavePng(_renderer.RenderFrame(motion, sampleTime), Path.Combine(temporary, $"frame-{i:D8}.png"));
                    if (i % 5 == 0 || i == count - 1)
                    {
                        StatusText.Text = $"正在渲染 {i + 1} / {count} 帧；临时 PNG 会在导出后清理。";
                        await Dispatcher.Yield(DispatcherPriority.Background);
                    }
                }
                cancellation.Token.ThrowIfCancellationRequested();
                StatusText.Text = "FFmpeg 正在编码 MP4（透明区域为黑色）…";
                string encoded = Path.Combine(temporary, "animation.mp4");
                var start = new ProcessStartInfo(ffmpeg)
                {
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    RedirectStandardError = true
                };
                foreach (string argument in new[]
                {
                    "-hide_banner", "-loglevel", "error", "-nostdin", "-y", "-framerate", fps.ToString(CultureInfo.InvariantCulture),
                    "-start_number", "0", "-i", Path.Combine(temporary, "frame-%08d.png"),
                    "-filter_complex", $"color=c=black:s={(_renderer.Width + 1) / 2 * 2}x{(_renderer.Height + 1) / 2 * 2}:r={fps}[bg];[bg][0:v]overlay=shortest=1:format=auto,format=yuv420p",
                    "-frames:v", count.ToString(CultureInfo.InvariantCulture), "-c:v", "libx264", "-crf", "18", "-preset", "medium", "-movflags", "+faststart", encoded
                })
                    start.ArgumentList.Add(argument);
                using var process = new Process { StartInfo = start };
                if (!process.Start())
                    throw new InvalidOperationException("FFmpeg 未能启动。");
                // Drain stderr concurrently so a full pipe cannot deadlock the encoder.
                Task<string> stderr = process.StandardError.ReadToEndAsync();
                using var registration = cancellation.Token.Register(() =>
                {
                    try { if (!process.HasExited) process.Kill(entireProcessTree: true); }
                    catch (InvalidOperationException) { }
                    catch (Win32Exception) { }
                });
                await process.WaitForExitAsync();
                string error = await stderr;
                cancellation.Token.ThrowIfCancellationRequested();
                if (process.ExitCode != 0)
                    throw new InvalidOperationException("FFmpeg 编码失败：" + (error.Length > 3000 ? error[^3000..] : error));
                File.Copy(encoded, dialog.FileName, overwrite: true);
                StatusText.Text = $"MP4 已导出：{count} 帧，{fps} fps，{count / (double)fps:0.###} 秒。";
            }
            catch (OperationCanceledException)
            {
                if (!_unloaded)
                    StatusText.Text = "已取消导出。";
            }
            catch (Exception ex)
            {
                if (!_unloaded)
                {
                    StatusText.Text = "MP4 导出失败。";
                    ShowMessage(ex.Message, "MP4 导出失败", MessageBoxImage.Error);
                }
            }
            finally
            {
                try
                {
                    if (Directory.Exists(temporary))
                        Directory.Delete(temporary, recursive: true);
                }
                catch (Exception ex)
                {
                    if (!_unloaded)
                        StatusText.Text += $" 临时目录清理失败：{temporary}（{ex.Message}）";
                }
                _exportCancellation = null;
                cancellation.Dispose();
                if (_unloaded)
                    DisposeRenderer();
                else
                {
                    MotionCombo.IsEnabled = PlaybackPanel.IsEnabled = ExportPanel.IsEnabled = TourCheck.IsEnabled = true;
                    CancelExportButton.Visibility = Visibility.Collapsed;
                    if (_pendingMotion is string pending)
                    {
                        _pendingMotion = null;
                        SelectMotion(pending);
                    }
                    else
                    {
                        ShowFrame();
                        SetPlaying(_resumeAfterExport);
                    }
                }
            }
        }

        private void CancelExportButton_Click(object sender, RoutedEventArgs e)
        {
            _resumeAfterExport = false;
            _exportCancellation?.Cancel();
            SetPlaying(false);
        }

        internal bool HandleKey(Key key, ModifierKeys modifiers)
        {
            if (!_ready || _unloaded)
                return false;
            if (modifiers == ModifierKeys.None && key == Key.Escape)
            {
                _resumeAfterExport = false;
                _exportCancellation?.Cancel();
                SetPlaying(false);
                return true;
            }
            if (_exportCancellation != null || _motion == null)
                return false;
            if (modifiers == ModifierKeys.Shift && (key == Key.Left || key == Key.Right))
            {
                SetPlaying(false);
                _position = Math.Clamp(Math.Floor(_position) + (key == Key.Right ? 1 : -1), 0, EndTime - 1);
                ResetClock();
                ShowFrame();
                return true;
            }
            if (modifiers != ModifierKeys.None)
                return false;
            switch (key)
            {
                case Key.Left:
                case Key.Up:
                case Key.PageUp:
                    MoveMotion(-1);
                    return true;
                case Key.Right:
                case Key.Down:
                case Key.PageDown:
                    MoveMotion(1);
                    return true;
                case Key.Space:
                    PlayPauseButton_Click(this, new RoutedEventArgs());
                    return true;
                default:
                    return false;
            }
        }
    }
}
