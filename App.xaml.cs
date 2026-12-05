using System;
using System.IO;
using System.Linq;
using System.Windows;

namespace Yoshino_USC
{
    public partial class App : Application
    {
        protected override void OnStartup(StartupEventArgs e)
        {
            base.OnStartup(e);
            ToolPaths.Load();

            if (e.Args.Length > 0 && string.Equals(e.Args[0], "--convert", StringComparison.OrdinalIgnoreCase))
            {
                RunConvertCommand(e.Args);
                return;
            }

            if (e.Args.Length > 0 && string.Equals(e.Args[0], "--extract-pimg", StringComparison.OrdinalIgnoreCase))
            {
                RunExtractPimgCommand(e.Args);
                return;
            }

#if DEBUG
            if (e.Args.Length >= 2 && string.Equals(e.Args[0], "--dump-test", StringComparison.OrdinalIgnoreCase))
            {
                var testWindow = new MainWindow();
                MainWindow = testWindow;
                testWindow.Show();
                testWindow.Dispatcher.BeginInvoke(new Action(() => testWindow.StartDumpForTesting(e.Args[1])));
                return;
            }

            if (e.Args.Length >= 1 && string.Equals(e.Args[0], "--toast-test", StringComparison.OrdinalIgnoreCase))
            {
                var toastWindow = new MainWindow();
                MainWindow = toastWindow;
                toastWindow.Show();
                toastWindow.Dispatcher.BeginInvoke(new Action(() =>
                    ToastWindow.ShowToast("转换完成", "PNG 已保存到：\nD:\\Yoshino USC\\示例文件\\１芳乃\\芳乃a_0_1855.png", true)));
                return;
            }
#endif

            string? initialFile = e.Args.FirstOrDefault(arg =>
                !arg.StartsWith("--", StringComparison.Ordinal) && File.Exists(arg));

            var window = new MainWindow(initialFile);
            MainWindow = window;
            window.Show();
        }

        private void RunExtractPimgCommand(string[] args)
        {
            if (args.Length != 3)
            {
                Console.Error.WriteLine("用法: Ena ULC.exe --extract-pimg <输入.pimg> <输出文件夹>");
                Shutdown(2);
                return;
            }

            try
            {
                PimgFile pimg = PimgFile.Load(args[1]);
                Directory.CreateDirectory(args[2]);
                IReadOnlyList<string> files = PimgExporter.ExportAll(pimg, args[1], args[2]);
                Console.WriteLine($"已导出 {files.Count} 个 TLG。");
                Shutdown(0);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                Shutdown(1);
            }
        }

        private void RunConvertCommand(string[] args)
        {
            if (args.Length != 3)
            {
                Console.Error.WriteLine("用法: Ena ULC.exe --convert <输入.tlg> <输出.png>");
                Shutdown(2);
                return;
            }

            try
            {
                TlgImage image = TlgDecoder.Decode(args[1]);
                PngWriter.Save(image, args[2]);
                Console.WriteLine("已保存: " + Path.GetFullPath(args[2]));
                Shutdown(0);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex);
                Shutdown(1);
            }
        }
    }
}
