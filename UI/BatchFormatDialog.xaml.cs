using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;

namespace Yoshino_USC
{
    internal sealed class FormatChoice
    {
        public string DisplayName { get; init; } = string.Empty;
        public string Value { get; init; } = string.Empty;

        public override string ToString() => DisplayName;
    }

    public partial class BatchFormatDialog : Window
    {
        private readonly bool _hasImages;
        private readonly bool _hasVideo;
        private readonly bool _hasAudio;
        private readonly bool _hasScript;

        internal BatchFormatOptions Options { get; private set; } = new();

        internal BatchFormatDialog(
            bool hasImages, bool hasVideo, bool hasAudio, bool hasScript,
            string imageDefault, string videoDefault, string audioDefault)
        {
            InitializeComponent();
            _hasImages = hasImages;
            _hasVideo = hasVideo;
            _hasAudio = hasAudio;
            _hasScript = hasScript;

            ImageRow.Visibility = hasImages ? Visibility.Visible : Visibility.Collapsed;
            VideoRow.Visibility = hasVideo ? Visibility.Visible : Visibility.Collapsed;
            AudioRow.Visibility = hasAudio ? Visibility.Visible : Visibility.Collapsed;
            ScriptRow.Visibility = hasScript ? Visibility.Visible : Visibility.Collapsed;

            ImageCombo.ItemsSource = new[]
            {
                new FormatChoice { DisplayName = "保留原格式", Value = "ORIGINAL" },
                new FormatChoice { DisplayName = "PNG", Value = "PNG" },
                new FormatChoice { DisplayName = "JPG", Value = "JPG" },
                new FormatChoice { DisplayName = "BMP", Value = "BMP" },
                new FormatChoice { DisplayName = "WEBP", Value = "WEBP" }
            };
            VideoCombo.ItemsSource = new[]
            {
                new FormatChoice { DisplayName = "保留原格式", Value = "ORIGINAL" },
                new FormatChoice { DisplayName = "MP4", Value = "MP4" },
                new FormatChoice { DisplayName = "MKV", Value = "MKV" },
                new FormatChoice { DisplayName = "AVI", Value = "AVI" },
                new FormatChoice { DisplayName = "GIF", Value = "GIF" }
            };
            AudioCombo.ItemsSource = new[]
            {
                new FormatChoice { DisplayName = "保留原格式", Value = "ORIGINAL" },
                new FormatChoice { DisplayName = "MP3", Value = "MP3" },
                new FormatChoice { DisplayName = "WAV", Value = "WAV" },
                new FormatChoice { DisplayName = "FLAC", Value = "FLAC" },
                new FormatChoice { DisplayName = "OGG", Value = "OGG" }
            };
            ScriptCombo.ItemsSource = new[]
            {
                new FormatChoice { DisplayName = "TXT（提取文本）", Value = "TXT" },
                new FormatChoice { DisplayName = "保留原格式（.ks.scn）", Value = "ORIGINAL" }
            };

            Select(ImageCombo, imageDefault);
            Select(VideoCombo, videoDefault);
            Select(AudioCombo, audioDefault);
            Select(ScriptCombo, "TXT");
        }

        private static void Select(ComboBox combo, string value)
        {
            FormatChoice? choice = (combo.ItemsSource as IEnumerable<FormatChoice>)?
                .FirstOrDefault(item => item.Value.Equals(value, StringComparison.OrdinalIgnoreCase));
            combo.SelectedItem = choice ?? combo.Items[0];
        }

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            Options = new BatchFormatOptions
            {
                ImageFormat = GetValue(ImageCombo, "PNG"),
                VideoFormat = GetValue(VideoCombo, "MP4"),
                AudioFormat = GetValue(AudioCombo, "MP3"),
                ScriptFormat = GetValue(ScriptCombo, "TXT")
            };
            DialogResult = true;
        }

        private static string GetValue(ComboBox combo, string fallback)
        {
            return combo.SelectedItem is FormatChoice choice ? choice.Value : fallback;
        }
    }
}
