using System;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Media.Effects;

namespace Yoshino_USC
{
    /// <summary>字幕停靠的四个角。</summary>
    internal enum SubtitlePosition
    {
        TopLeft = 0,
        TopRight = 1,
        BottomLeft = 2,
        BottomRight = 3
    }

    /// <summary>两行字幕（一句里用 \n 换行）的排布方式。</summary>
    internal enum SubtitleTwoLineLayout
    {
        /// <summary>上下同侧：两行在同一侧，一上一下。</summary>
        SameSide = 0,

        /// <summary>上下对角：第二行落在对角。</summary>
        Diagonal = 1
    }

    /// <summary>
    /// 视频字幕浮层。按选定的角停靠，支持单行与「\n 换行」的两行字幕，
    /// 两行可以走「上下同侧」或「上下对角」。
    /// </summary>
    internal sealed class SubtitleOverlay
    {
        private readonly TextBlock _firstLine;
        private readonly TextBlock _secondLine;
        private readonly TranslateTransform _firstShift = new();
        private readonly TranslateTransform _secondShift = new();
        private readonly double _marginX;
        private readonly double _marginY;

        private string _current = string.Empty;

        public SubtitleOverlay(
            Panel host,
            double fontSize,
            double marginX,
            double marginY,
            double maxWidth)
        {
            _marginX = marginX;
            _marginY = marginY;

            _firstLine = CreateTextBlock(fontSize, maxWidth);
            _secondLine = CreateTextBlock(fontSize, maxWidth);
            _firstLine.RenderTransform = _firstShift;
            _secondLine.RenderTransform = _secondShift;
            _firstLine.Opacity = 0;
            _secondLine.Opacity = 0;

            host.Children.Add(_firstLine);
            host.Children.Add(_secondLine);
        }

        private static TextBlock CreateTextBlock(double fontSize, double maxWidth)
        {
            return new TextBlock
            {
                FontFamily = new FontFamily("Microsoft YaHei"),
                FontSize = fontSize,
                FontWeight = FontWeights.SemiBold,
                Foreground = Brushes.White,
                TextWrapping = TextWrapping.Wrap,
                MaxWidth = maxWidth,
                Padding = new Thickness(8, 2, 8, 2),
                Visibility = Visibility.Collapsed,
                // 没有原生描边，用零距离阴影模拟黑边，保证亮背景上也看得清
                Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    ShadowDepth = 0,
                    BlurRadius = 8,
                    Opacity = 0.95
                }
            };
        }

        /// <summary>按时间点更新字幕；text 为 null 表示当前没有台词。</summary>
        public void Update(
            string? text,
            SubtitleAnimation animation,
            SubtitlePosition position,
            SubtitleTwoLineLayout layout)
        {
            if (string.IsNullOrWhiteSpace(text))
            {
                Hide();
                return;
            }

            string normalized = text.Replace("\r\n", "\n").Replace('\r', '\n').Trim();
            if (normalized.Length == 0)
            {
                Hide();
                return;
            }

            if (normalized == _current)
                return;

            _current = normalized;

            string[] lines = normalized
                .Split('\n')
                .Select(line => line.Trim())
                .Where(line => line.Length > 0)
                .ToArray();

            if (lines.Length == 0)
            {
                Hide();
                return;
            }

            _firstLine.Text = lines[0];
            Place(_firstLine, _firstShift, position, animation);

            if (lines.Length > 1)
            {
                _secondLine.Text = string.Join("\n", lines.Skip(1));
                SubtitlePosition second = SecondPosition(position, layout);
                Place(_secondLine, _secondShift, second, animation);
            }
            else
            {
                _secondLine.Visibility = Visibility.Collapsed;
            }
        }

        public void Reset()
        {
            _current = string.Empty;
            StopAnimation(_firstLine, _firstShift);
            StopAnimation(_secondLine, _secondShift);
            _firstLine.Text = string.Empty;
            _secondLine.Text = string.Empty;
            _firstLine.Visibility = Visibility.Collapsed;
            _secondLine.Visibility = Visibility.Collapsed;
        }

        private void Hide()
        {
            if (_current.Length == 0)
                return;

            _current = string.Empty;
            Animate(_firstLine, 0, 120);
            Animate(_secondLine, 0, 120);
        }

        /// <summary>第二行的位置：两种排布都会换上下，对角再换左右。</summary>
        private static SubtitlePosition SecondPosition(
            SubtitlePosition first, SubtitleTwoLineLayout layout)
        {
            bool top = first == SubtitlePosition.TopLeft || first == SubtitlePosition.TopRight;
            bool left = first == SubtitlePosition.TopLeft || first == SubtitlePosition.BottomLeft;

            bool secondTop = !top;
            bool secondLeft = layout == SubtitleTwoLineLayout.Diagonal ? !left : left;

            if (secondTop)
                return secondLeft ? SubtitlePosition.TopLeft : SubtitlePosition.TopRight;
            return secondLeft ? SubtitlePosition.BottomLeft : SubtitlePosition.BottomRight;
        }

        private void Place(
            TextBlock block,
            TranslateTransform shift,
            SubtitlePosition position,
            SubtitleAnimation animation)
        {
            bool top = position == SubtitlePosition.TopLeft || position == SubtitlePosition.TopRight;
            bool left = position == SubtitlePosition.TopLeft || position == SubtitlePosition.BottomLeft;

            block.HorizontalAlignment = left ? HorizontalAlignment.Left : HorizontalAlignment.Right;
            block.VerticalAlignment = top ? VerticalAlignment.Top : VerticalAlignment.Bottom;
            block.TextAlignment = left ? TextAlignment.Left : TextAlignment.Right;
            block.Margin = new Thickness(
                left ? _marginX : 0,
                top ? _marginY : 0,
                left ? 0 : _marginX,
                top ? 0 : _marginY);

            block.Visibility = Visibility.Visible;
            block.BeginAnimation(UIElement.OpacityProperty, null);

            if (animation == SubtitleAnimation.SlideFromSides)
            {
                shift.BeginAnimation(TranslateTransform.XProperty, null);
                shift.X = left ? -90 : 90;
                AnimateShift(shift, 0, 240);
            }
            else
            {
                shift.BeginAnimation(TranslateTransform.XProperty, null);
                shift.X = 0;
            }

            Animate(block, 1, 180);
        }

        private static void StopAnimation(TextBlock block, TranslateTransform shift)
        {
            block.BeginAnimation(UIElement.OpacityProperty, null);
            shift.BeginAnimation(TranslateTransform.XProperty, null);
            block.Opacity = 0;
            shift.X = 0;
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
            transform.BeginAnimation(TranslateTransform.XProperty, animation);
        }
    }
}
