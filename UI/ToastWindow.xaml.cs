using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace Yoshino_USC
{
    public partial class ToastWindow : Window
    {
        private static ToastWindow? _current;
        private readonly DispatcherTimer _closeTimer;
        private bool _closing;

        private ToastWindow(string title, string message, bool success)
        {
            InitializeComponent();
            TitleText.Text = title;
            MessageText.Text = message;

            if (success)
            {
                IconBackground.Background = new SolidColorBrush(Color.FromRgb(0x1F, 0x9B, 0x4D));
                IconText.Text = "✓";
                IconText.FontSize = 15;
            }

            _closeTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(4.2) };
            _closeTimer.Tick += (_, _) => BeginClose();
            Loaded += OnLoaded;
        }

        public static void ShowToast(string title, string message, bool success = false)
        {
            _current?.CloseImmediately();

            var toast = new ToastWindow(title, message, success);
            _current = toast;
            toast.Show();
        }

        private void OnLoaded(object sender, RoutedEventArgs e)
        {
            Rect area = SystemParameters.WorkArea;
            Left = area.Right - ActualWidth - 12;
            Top = area.Bottom - ActualHeight - 12;

            Opacity = 0;
            BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(180)));
            _closeTimer.Start();
        }

        private void CloseButton_Click(object sender, System.Windows.Input.MouseButtonEventArgs e)
        {
            BeginClose();
        }

        private void BeginClose()
        {
            if (_closing)
                return;
            _closing = true;
            _closeTimer.Stop();

            var fade = new DoubleAnimation(Opacity, 0, TimeSpan.FromMilliseconds(160));
            fade.Completed += (_, _) => CloseImmediately();
            BeginAnimation(OpacityProperty, fade);
        }

        private void CloseImmediately()
        {
            try
            {
                Close();
            }
            catch
            {
                // The toast may already be closing.
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            if (ReferenceEquals(_current, this))
                _current = null;
            base.OnClosed(e);
        }
    }
}

