using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;

namespace Yoshino_USC
{
    internal sealed class LanguageChoice
    {
        public int Ordinal { get; init; }
        public string DisplayName { get; init; } = string.Empty;
        public string Preview { get; init; } = string.Empty;
    }

    public partial class LanguageIndexDialog : Window
    {
        private readonly IReadOnlyList<LanguageChoice> _choices;

        public int LanguageOrdinal { get; private set; }

        internal LanguageIndexDialog(IReadOnlyList<LanguageChoice> choices)
        {
            InitializeComponent();
            _choices = choices;
            LanguageCombo.ItemsSource = choices;
            LanguageCombo.SelectedIndex = choices.Count > 0 ? 0 : -1;
            Loaded += (_, _) =>
            {
                LanguageCombo.Focus();
                if (LanguageCombo.SelectedIndex >= 0)
                    UpdatePreview();
            };
        }

        private void LanguageCombo_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            UpdatePreview();
        }

        private void UpdatePreview()
        {
            if (LanguageCombo.SelectedItem is not LanguageChoice choice)
            {
                PreviewText.Text = "没有可预览的语言。";
                return;
            }

            LanguageOrdinal = choice.Ordinal;
            PreviewText.Text = string.IsNullOrWhiteSpace(choice.Preview)
                ? "该语言没有可显示的对话。"
                : choice.Preview;
        }

        private void OkButton_Click(object sender, RoutedEventArgs e)
        {
            if (LanguageCombo.SelectedItem is not LanguageChoice choice)
            {
                ErrorText.Text = "请选择一种语言。";
                return;
            }

            LanguageOrdinal = choice.Ordinal;
            DialogResult = true;
        }
    }
}
