using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Windows.Forms;

internal static class AppLauncher
{
    [STAThread]
    private static void Main()
    {
        var root = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
        var runtimeDirectory = Path.Combine(root, "app");
        var executable = Path.Combine(runtimeDirectory, "GenshinMusicStudio.WinUI.exe");

        try
        {
            if (!File.Exists(executable))
            {
                throw new FileNotFoundException("找不到 app 文件夹中的主程序，请完整解压发布包。", executable);
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = executable,
                WorkingDirectory = runtimeDirectory,
                UseShellExecute = true
            });
        }
        catch (Exception exception)
        {
            MessageBox.Show(
                exception.Message,
                "Genshin Music Studio 启动失败",
                MessageBoxButtons.OK,
                MessageBoxIcon.Error);
        }
    }
}
