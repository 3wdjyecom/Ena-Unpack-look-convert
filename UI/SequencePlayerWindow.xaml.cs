using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Yoshino_USC
{
    internal sealed class SequenceFrame
    {
        public string Label { get; init; } = string.Empty;
        public BitmapSource Image { get; init; } = null!;
    }

    public partial class SequencePlayerWindow : Window
    {
        private readonly IReadOnlyList<SequenceFrame> _frames;
        private readonly DispatcherTimer _timer;
        private int _index;
        private bool _playing;

        internal SequencePlayerWindow(
            IReadOnlyList<SequenceFrame> frames, double initialIntervalSeconds = 1.0)
        {
            InitializeComponent();
            _frames = frames;
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(initialIntervalSeconds) };
            _timer.Tick += (_, _) => ShowNext();
            Loaded += (_, _) =>
            {
                if (_frames.Count == 0)
                {
                    Close();
                    return;
                }

                _index = 0;
                ShowCurrent();
                SetPlaying(true);
            };
            Closed += (_, _) => _timer.Stop();

            IntervalCombo.SelectedIndex = Math.Abs(initialIntervalSeconds - 1.0 / 24.0) < 0.001
                ? 0
                : Math.Abs(initialIntervalSeconds - 1.0 / 12.0) < 0.001
                    ? 1
                    : Math.Abs(initialIntervalSeconds - 0.2) < 0.001
                        ? 2
                        : Math.Abs(initialIntervalSeconds - 0.5) < 0.001
                            ? 3
                            : Math.Abs(initialIntervalSeconds - 2.0) < 0.001
                                ? 5
                                : 4;
            IntervalCombo.SelectionChanged += (_, _) => UpdateInterval();
        }

        private void UpdateInterval()
        {
            double seconds = IntervalCombo.SelectedIndex switch
            {
                0 => 1.0 / 24.0,
                1 => 1.0 / 12.0,
                2 => 0.2,
                3 => 0.5,
                4 => 1.0,
                5 => 2.0,
                _ => 1.0
            };
            _timer.Interval = TimeSpan.FromSeconds(seconds);
        }

        private void ShowCurrent()
        {
            if (_frames.Count == 0)
                return;

            SequenceFrame frame = _frames[_index];
            DisplayImage.Source = frame.Image;
            CounterText.Text = $"{_index + 1} / {_frames.Count}  ·  {frame.Label}";
            Title = $"CG 差分 / MTN 播放 - {frame.Label}";
        }

        private void ShowNext()
        {
            if (_frames.Count == 0)
                return;
            _index = (_index + 1) % _frames.Count;
            ShowCurrent();
        }

        private void ShowPrevious()
        {
            if (_frames.Count == 0)
                return;
            _index = (_index - 1 + _frames.Count) % _frames.Count;
            ShowCurrent();
        }

        private void SetPlaying(bool playing)
        {
            _playing = playing;
            PlayPauseButton.Content = playing ? "暂停" : "播放";
            if (playing)
                _timer.Start();
            else
                _timer.Stop();
        }

        private void PlayPauseButton_Click(object sender, RoutedEventArgs e)
        {
            SetPlaying(!_playing);
        }

        private void PreviousButton_Click(object sender, RoutedEventArgs e)
        {
            ShowPrevious();
        }

        private void NextButton_Click(object sender, RoutedEventArgs e)
        {
            ShowNext();
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Space)
            {
                SetPlaying(!_playing);
                e.Handled = true;
            }
            else if (e.Key == Key.Left)
            {
                ShowPrevious();
                e.Handled = true;
            }
            else if (e.Key == Key.Right)
            {
                ShowNext();
                e.Handled = true;
            }
            else if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
            }
        }
    }
}
