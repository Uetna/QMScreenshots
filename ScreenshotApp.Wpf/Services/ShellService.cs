using System.IO;
using System.Diagnostics;
using ScreenshotApp.Core.Logging;

namespace ScreenshotApp.Wpf.Services;

/// <summary>
/// Работа с проводником Windows. Сетевые адреса не используются.
/// </summary>
public static class ShellService
{
    public static void OpenFolder(string folder)
    {
        try
        {
            Directory.CreateDirectory(folder);
            Process.Start(new ProcessStartInfo
            {
                FileName = folder,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            AppLogger.Error($"Не удалось открыть папку: {folder}", ex);
        }
    }

    public static void SelectFile(string file)
    {
        try
        {
            if (!File.Exists(file))
            {
                OpenFolder(Path.GetDirectoryName(file) ?? string.Empty);
                return;
            }

            Process.Start(new ProcessStartInfo
            {
                FileName = "explorer.exe",
                Arguments = $"/select,\"{file}\"",
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            AppLogger.Error($"Не удалось показать файл в проводнике: {file}", ex);
        }
    }

    public static void OpenFile(string file)
    {
        try
        {
            if (File.Exists(file))
            {
                Process.Start(new ProcessStartInfo { FileName = file, UseShellExecute = true });
            }
        }
        catch (Exception ex)
        {
            AppLogger.Error($"Не удалось открыть файл: {file}", ex);
        }
    }
}
