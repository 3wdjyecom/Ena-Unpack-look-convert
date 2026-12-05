using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Yoshino_USC
{
    internal static class ShellOperations
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        private static extern IntPtr ShellExecute(
            IntPtr hwnd, string? operation, string file, string? parameters, string? directory, int showCommand);

        public static bool OpenFolder(string path, out string error)
        {
            return Execute("open", path, null, null, 1, out error);
        }

        public static bool LaunchGame(string loaderPath, string gameExe, out string error)
        {
            string? gameDirectory = Path.GetDirectoryName(gameExe);
            return Execute("open", loaderPath, $"\"{gameExe}\"", gameDirectory, 1, out error);
        }

        private static bool Execute(
            string operation, string file, string? parameters, string? directory, int showCommand, out string error)
        {
            try
            {
                IntPtr result = ShellExecute(IntPtr.Zero, operation, file, parameters, directory, showCommand);
                long code = result.ToInt64();
                if (code > 32)
                {
                    error = string.Empty;
                    return true;
                }

                error = code switch
                {
                    2 => "找不到指定的文件。",
                    3 => "找不到指定的路径。",
                    5 => "访问被拒绝。",
                    8 => "内存不足。",
                    31 => "没有关联的应用程序。",
                    _ => $"ShellExecute 执行失败（代码 {code}）。"
                };
                return false;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }
}
