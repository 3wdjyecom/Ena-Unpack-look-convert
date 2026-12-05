using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace Yoshino_USC
{
    public partial class CgDiffWindow : Window
    {
        private readonly IReadOnlyList<SequenceFrame> _frames;

        internal CgDiffWindow(IReadOnlyList<SequenceFrame> frames)
        {
            InitializeComponent();
            _frames = frames;
            VariantList.ItemsSource = frames;
            if (frames.Count > 0)
                VariantList.SelectedIndex = 0;
        }

        private void VariantList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (VariantList.SelectedItem is not SequenceFrame frame)
                return;

            PreviewImage.Source = frame.Image;
            StatusText.Text = $"{VariantList.SelectedIndex + 1} / {_frames.Count}  ·  {frame.Label}";
            Title = $"CG 差分 - {frame.Label}";
        }

        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }

        private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Left && VariantList.SelectedIndex > 0)
            {
                VariantList.SelectedIndex--;
                e.Handled = true;
            }
            else if (e.Key == Key.Right && VariantList.SelectedIndex < _frames.Count - 1)
            {
                VariantList.SelectedIndex++;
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
