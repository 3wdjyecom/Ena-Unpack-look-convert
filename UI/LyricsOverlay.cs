using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace Yoshino_USC
{
    /// <summary>
    /// 音频歌词浮层：上一行 / 当前行 / 下一行三段式，换行时整体向上滚入。
    /// 挂在预览区中央，底部留给音频卡片。
    /// </summary>
    internal sealed class LyricsOverlay
    {
        private readonly StackPanel _stack;
        private readonly TextBlock _previous;
        private readonly TextBlock _current;
        private readonly TextBlock _next;
        private readonly TranslateTransform _shift = new();

        private string _shown = string.Empty;
        private string _last = string.Empty;

        public LyricsOverlay(Panel host, double maxWidth)
        {
            _previous = CreateTextBlock(16, 0.38, maxWidth);
            _current = CreateTextBlock(26, 1.0, maxWidth);
            _next = CreateTextBlock(16, 0.38, maxWidth);

            _stack = new StackPanel
            {
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center,
                RenderTransform = _shift,
                Opacity = 0,
                Margin = new Thickness(0, 8, 0, 8)
            };
            _stack.Children.Add(_previous);
            _stack.Children.Add(_current);
            _stack.Children.Add(_next);

            host.Children.Add(_stack);
        }

        private static TextBlock CreateTextBlock(double fontSize, double opacity, double maxWidth)
        {
            return new TextBlock
            {
                FontFamily = new FontFamily("Microsoft YaHei"),
                FontSize = fontSize,
                FontWeight = FontWeights.SemiBold,
                // 音频预览是白底，歌词用深色，不用视频字幕那套黑边白字
                Foreground = new SolidColorBrush(Color.FromRgb(0x16, 0x16, 0x16)),
                Opacity = opacity,
                TextAlignment = TextAlignment.Center,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = maxWidth,
                HorizontalAlignment = HorizontalAlignment.Center,
                Margin = new Thickness(0, 6, 0, 6)
            };
        }

        /// <summary>按当前播放位置更新歌词；current 为 null 表示这句已结束。</summary>
        public void Update(string? current, string? next)
        {
            if (string.IsNullOrWhiteSpace(current))
            {
                if (_shown.Length != 0)
                {
                    _shown = string.Empty;
                    Animate(_stack, 0, 160);
                }
                return;
            }

            if (current == _shown)
            {
                _next.Text = next ?? string.Empty;
                return;
            }

            _previous.Text = _last;
            _current.Text = current;
            _next.Text = next ?? string.Empty;

            _shown = current;
            _last = current;

            // 内容整体从下方滚入，做出“歌词往上走”的观感
            _shift.BeginAnimation(TranslateTransform.YProperty, null);
            _shift.Y = 34;
            AnimateShift(_shift, 0, 240);
            Animate(_stack, 1, 220);
        }

        public void Reset()
        {
            _shown = string.Empty;
            _last = string.Empty;
            _previous.Text = string.Empty;
            _current.Text = string.Empty;
            _next.Text = string.Empty;
            _stack.BeginAnimation(UIElement.OpacityProperty, null);
            _shift.BeginAnimation(TranslateTransform.YProperty, null);
            _stack.Opacity = 0;
            _shift.Y = 0;
        }

        private static void Animate(UIElement element, double opacity, int milliseconds)
        {
            var animation = new DoubleAnimation
            {
                To = opacity,
                Duration = TimeSpan.FromMilliseconds(milliseconds),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            element.BeginAnimation(UIElement.OpacityProperty, animation);
        }

        private static void AnimateShift(TranslateTransform transform, double to, int milliseconds)
        {
            var animation = new DoubleAnimation
            {
                To = to,
                Duration = TimeSpan.FromMilliseconds(milliseconds),
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
            };
            transform.BeginAnimation(TranslateTransform.YProperty, animation);
        }
    }
}
