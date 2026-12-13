using System;
using System.Collections.Generic;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;

namespace Yoshino_USC
{
    public partial class CgDiffWindow : Window
    {
        private readonly PimgFile _pimg;
        private readonly IReadOnlyList<CgDiffVariant> _variants;
        private readonly IReadOnlyList<SequenceFrame> _frames;
        private readonly string _pimgPath;

        internal CgDiffWindow(
            PimgFile pimg,
            IReadOnlyList<CgDiffVariant> variants,
            IReadOnlyList<SequenceFrame> frames,
            string pimgPath)
        {
            InitializeComponent();
            _pimg = pimg;
            _variants = variants;
            _frames = frames;
            _pimgPath = pimgPath;

            VariantList.ItemsSource = frames;
            if (frames.Count > 0)
                VariantList.SelectedIndex = 0;
            UpdateExportButton();
        }

        private void VariantList_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (VariantList.SelectedItem is not SequenceFrame frame)
                return;

            PreviewImage.Source = frame.Image;
            StatusText.Text = $"{VariantList.SelectedIndex + 1} / {_frames.Count}  ·  {frame.Label}";
            Title = $"CG 差分 - {frame.Label}";
            UpdateExportButton();
        }

        private void UpdateExportButton()
        {
            if (ExportButton != null)
                ExportButton.IsEnabled = VariantList.SelectedIndex >= 0;
        }

        private void ExportButton_Click(object sender, RoutedEventArgs e)
        {
            ExportCurrentVariant();
        }

        /// <summary>把当前选中的差分（底图 + 该图层）按原始分辨率导出成 PNG。</summary>
        private void ExportCurrentVariant()
        {
            int index = VariantList.SelectedIndex;
            if (index < 0 || index >= _variants.Count || index >= _frames.Count)
                return;

            CgDiffVariant variant = _variants[index];
            SequenceFrame frame = _frames[index];

            string baseName = SanitizeFileName(
                string.IsNullOrWhiteSpace(variant.Name) ? frame.Label : variant.Name);
            if (string.IsNullOrWhiteSpace(baseName))
                baseName = "cg_diff";

            var dialog = new SaveFileDialog
            {
                Title = "导出当前差分",
                Filter = "PNG 图片 (*.png)|*.png",
                DefaultExt = ".png",
                AddExtension = true,
                OverwritePrompt = true,
                FileName = baseName + ".png",
                InitialDirectory = string.IsNullOrEmpty(_pimgPath)
                    ? null
                    : Path.GetDirectoryName(_pimgPath)
            };

            if (dialog.ShowDialog(this) != true)
                return;

            try
            {
                Cursor = Cursors.Wait;
                var image = CgDiffService.ComposeFull(_pimg, variant);
                ImageExporter.Save(image, dialog.FileName, "PNG");
                StatusText.Text = "已导出：" + dialog.FileName;
                ToastWindow.ShowToast("差分已导出", dialog.FileName, true);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    "导出差分失败。\n\n" + ex.Message,
                    "CG 差分",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                Cursor = null;
            }
        }

        /// <summary>把全部差分（各自的底图 + 该图层）按原始分辨率导出到一个文件夹，便于逐张比对。</summary>
        private async void ExportAllButton_Click(object sender, RoutedEventArgs e)
        {
            if (_variants.Count == 0)
                return;

            var dialog = new OpenFolderDialog
            {
                Title = "选择全部差分的导出目录",
                Multiselect = false
            };
            if (!string.IsNullOrEmpty(_pimgPath))
                dialog.InitialDirectory = Path.GetDirectoryName(_pimgPath);
            if (dialog.ShowDialog(this) != true)
                return;

            string directory = dialog.FolderName;
            Cursor = Cursors.Wait;
            ExportAllButton.IsEnabled = false;
            ExportButton.IsEnabled = false;
            try
            {
                int count = 0;
                PimgFile pimg = _pimg;
                IReadOnlyList<CgDiffVariant> variants = _variants;
                for (int i = 0; i < variants.Count; i++)
                {
                    StatusText.Text = $"正在导出 {i + 1} / {variants.Count} …";
                    CgDiffVariant variant = variants[i];
                    string name = SanitizeFileName(variant.Name);
                    if (string.IsNullOrWhiteSpace(name))
                        name = $"cg_diff_{i + 1}";
                    string path = Path.Combine(directory, $"{i + 1:D2}_{name}.png");

                    // WPF 绘制对象与窗口同属 UI 线程，这里不切到后台线程，
                    // 每张之间让出一次消息循环保持窗口可响应。
                    var image = CgDiffService.ComposeFull(pimg, variant);
                    ImageExporter.Save(image, path, "PNG");
                    count++;
                    await System.Windows.Threading.Dispatcher.Yield(
                        System.Windows.Threading.DispatcherPriority.Background);
                }

                StatusText.Text = $"已导出 {count} 张差分到：{directory}";
                ToastWindow.ShowToast("差分已全部导出", $"{count} 张 PNG 已保存到：\n{directory}", true);
            }
            catch (Exception ex)
            {
                MessageBox.Show(
                    this,
                    "导出全部差分失败。\n\n" + ex.Message,
                    "CG 差分",
                    MessageBoxButton.OK,
                    MessageBoxImage.Error);
            }
            finally
            {
                Cursor = null;
                ExportAllButton.IsEnabled = true;
                UpdateExportButton();
            }
        }

        private static string SanitizeFileName(string name)
        {
            string result = name.Trim();
            foreach (char invalid in Path.GetInvalidFileNameChars())
                result = result.Replace(invalid, '_');
            return result;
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
            else if (e.Key == Key.S && Keyboard.Modifiers.HasFlag(ModifierKeys.Control))
            {
                ExportCurrentVariant();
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
