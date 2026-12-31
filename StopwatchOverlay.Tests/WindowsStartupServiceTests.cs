using System.IO;
using StopwatchOverlay.Platform.Windows;
using Xunit;

namespace StopwatchOverlay.Tests;

public sealed class WindowsStartupServiceTests
{
    [Fact]
    public void BuildLaunchCommand_PrefersTheInstalledDesktopApp()
    {
        var localAppData = Directory.CreateTempSubdirectory("StopwatchStartupTests-");
        try
        {
            var installDirectory = Directory.CreateDirectory(
                Path.Combine(localAppData.FullName, "Programs", "StopwatchOverlay"));
            var installedExe = Path.Combine(installDirectory.FullName, "StopwatchOverlay.Desktop.exe");
            File.WriteAllText(installedExe, "");

            var command = WindowsStartupService.BuildLaunchCommand(
                @"C:\dev\bin\StopwatchOverlay.Desktop.exe", null, localAppData.FullName);

            Assert.Equal($"\"{installedExe}\"", command);
        }
        finally
        {
            localAppData.Delete(recursive: true);
        }
    }

    [Fact]
    public void BuildLaunchCommand_UsesPortableHostWhenThereIsNoManagedInstall()
    {
        var localAppData = Directory.CreateTempSubdirectory("StopwatchStartupTests-");
        try
        {
            var host = @"C:\Program Files\dotnet\dotnet.exe";
            var assembly = Path.Combine(localAppData.FullName, "StopwatchOverlay.Desktop.dll");
            File.WriteAllText(assembly, "");

            Assert.Equal($"\"{host}\" \"{assembly}\"",
                WindowsStartupService.BuildLaunchCommand(host, assembly, localAppData.FullName));
        }
        finally
        {
            localAppData.Delete(recursive: true);
        }
    }
}
