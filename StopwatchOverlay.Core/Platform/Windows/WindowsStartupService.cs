using System;
using System.IO;
using System.Reflection;
using System.Runtime.Versioning;
using Microsoft.Win32;
using StopwatchOverlay.Platform;

namespace StopwatchOverlay.Platform.Windows;

[SupportedOSPlatform("windows")]
public sealed class WindowsStartupService : IStartupService
{
    private const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "StopwatchOverlay";

    public bool IsSupported => OperatingSystem.IsWindows();

    public bool IsEnabled()
    {
        try
        {
            using var runKey = Registry.CurrentUser.OpenSubKey(RunKeyPath, writable: false);
            return runKey?.GetValue(ValueName) != null;
        }
        catch
        {
            return false;
        }
    }

    public void SetEnabled(bool enabled)
    {
        using var runKey = Registry.CurrentUser.CreateSubKey(RunKeyPath, writable: true)
            ?? throw new InvalidOperationException("Windows startup settings could not be opened.");

        if (enabled)
        {
            runKey.SetValue(ValueName, BuildLaunchCommand(), RegistryValueKind.String);
        }
        else
        {
            runKey.DeleteValue(ValueName, throwOnMissingValue: false);
        }
    }

    private static string BuildLaunchCommand()
    {
        var entryAssemblyName = Assembly.GetEntryAssembly()?.GetName().Name;
        var entryAssemblyPath = string.IsNullOrWhiteSpace(entryAssemblyName)
            ? null
            : Path.Combine(AppContext.BaseDirectory, $"{entryAssemblyName}.dll");
        return BuildLaunchCommand(Environment.ProcessPath, entryAssemblyPath,
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData));
    }

    internal static string BuildLaunchCommand(string? processPath, string? entryAssemblyPath, string localAppData)
    {
        if (!string.IsNullOrWhiteSpace(localAppData))
        {
            var installedExecutable = Path.Combine(localAppData, "Programs", "StopwatchOverlay",
                "StopwatchOverlay.Desktop.exe");
            if (File.Exists(installedExecutable))
                return $"\"{installedExecutable}\"";
        }

        if (string.IsNullOrWhiteSpace(processPath))
            throw new InvalidOperationException("The application executable path is unavailable.");

        if (string.Equals(Path.GetFileNameWithoutExtension(processPath), "dotnet",
                StringComparison.OrdinalIgnoreCase)
            && entryAssemblyPath != null
            && File.Exists(entryAssemblyPath))
        {
            return $"\"{processPath}\" \"{entryAssemblyPath}\"";
        }

        return $"\"{processPath}\"";
    }
}
