using System;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Forms;

[assembly: AssemblyTitle("테크뇽 AI 학습 시뮬레이터")]
[assembly: AssemblyProduct("테크뇽 AI 학습 시뮬레이터")]
[assembly: AssemblyDescription("테크뇽 AI 학습 시뮬레이터 (Windows 64비트)")]

internal static class WindowsLauncher
{
    private const string AppTitle = "테크뇽 AI 학습 시뮬레이터";
    private const string TempPrefix = "Technyong-";

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern bool SetWindowTextW(IntPtr hWnd, string lpString);

    [STAThread]
    private static int Main(string[] args)
    {
        CleanupStaleTempDirectories();
        string gameDirectory = Path.Combine(Path.GetTempPath(), TempPrefix + Guid.NewGuid().ToString("N"));
        try
        {
            ExtractGame(gameDirectory);
            var startInfo = new ProcessStartInfo
            {
                FileName = Path.Combine(gameDirectory, "Technyong.exe"),
                Arguments = BuildArguments(args),
                WorkingDirectory = gameDirectory,
                UseShellExecute = false
            };
            using (Process game = Process.Start(startInfo))
            {
                if (game == null)
                    throw new InvalidOperationException("실행 프로세스를 시작하지 못했습니다.");

                for (int i = 0; i < 240 && !game.HasExited; i++)
                {
                    game.Refresh();
                    if (game.MainWindowHandle != IntPtr.Zero)
                    {
                        SetWindowTextW(game.MainWindowHandle, AppTitle);
                        break;
                    }
                    Thread.Sleep(50);
                }
                game.WaitForExit();
                return game.ExitCode;
            }
        }
        catch (Exception error)
        {
            MessageBox.Show("게임을 실행하지 못했습니다.\n\n" + error.Message,
                AppTitle, MessageBoxButtons.OK, MessageBoxIcon.Error);
            return 1;
        }
        finally
        {
            TryDeleteDirectoryWithRetries(gameDirectory);
        }
    }

    private static string BuildArguments(string[] args)
    {
        if (args == null || args.Length == 0) return string.Empty;
        var sb = new StringBuilder();
        for (int i = 0; i < args.Length; i++)
        {
            if (i > 0) sb.Append(' ');
            string arg = args[i] ?? string.Empty;
            if (arg.Length == 0 || arg.IndexOfAny(new[] { ' ', '\t', '"' }) >= 0)
            {
                sb.Append('"');
                int backslashes = 0;
                foreach (char c in arg)
                {
                    if (c == '\\')
                    {
                        backslashes++;
                    }
                    else if (c == '"')
                    {
                        sb.Append('\\', backslashes * 2 + 1);
                        sb.Append('"');
                        backslashes = 0;
                    }
                    else
                    {
                        if (backslashes > 0) { sb.Append('\\', backslashes); backslashes = 0; }
                        sb.Append(c);
                    }
                }
                if (backslashes > 0) sb.Append('\\', backslashes * 2);
                sb.Append('"');
            }
            else
            {
                sb.Append(arg);
            }
        }
        return sb.ToString();
    }

    private static void CleanupStaleTempDirectories()
    {
        try
        {
            string tempRoot = Path.GetTempPath();
            foreach (string dir in Directory.GetDirectories(tempRoot, TempPrefix + "*"))
            {
                try { Directory.Delete(dir, true); }
                catch (IOException) { }
                catch (UnauthorizedAccessException) { }
            }
        }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    private static void TryDeleteDirectoryWithRetries(string dir)
    {
        if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
        for (int attempt = 0; attempt < 8; attempt++)
        {
            try
            {
                Directory.Delete(dir, true);
                return;
            }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
            Thread.Sleep(150);
        }
    }

    private static void ExtractGame(string gameDirectory)
    {
        using (Stream payload = Assembly.GetExecutingAssembly().GetManifestResourceStream("TechnyongGame"))
        {
            if (payload == null)
                throw new InvalidDataException("내장된 게임 실행 패키지를 찾을 수 없습니다.");
            using (var archive = new ZipArchive(payload, ZipArchiveMode.Read))
            {
                archive.ExtractToDirectory(gameDirectory);
            }
        }
    }
}
