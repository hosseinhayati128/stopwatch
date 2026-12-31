using System;
using System.Linq;
using System.Threading;
using Avalonia.Controls;
using Avalonia.Interactivity;

namespace StopwatchOverlay.Desktop.Views;

public partial class SettingsWindow
{
    internal event Action? DriveConfigurationChanged;
    internal void ShowDriveStatus(string message) => DriveAutoStatus.Text=message;
    private PocketDrive? drive;
    private PocketDrive.Plan? pending;
    private string? previewFolder;
    private void ResetPreview()
    {
        pending=null;
        DriveSyncButton.Content="Preview sync";
    }
    private CancellationTokenSource? driveRequest;

    private async void Drive_Click(object? sender, RoutedEventArgs e)
    {
        drive ??= new();
        if (sender != DriveSyncButton) ResetPreview();
        if (sender == DriveForget)
        {
            drive.Forget();
            DriveConfigurationChanged?.Invoke();
            DriveProfiles.ItemsSource = null;
            DriveStatus.Text = "Disconnected on this PC. Drive profiles are unchanged.";
            DriveActions.IsVisible = DriveForget.IsVisible = DriveResume.IsVisible = false;
            return;
        }
        using var request = new CancellationTokenSource(TimeSpan.FromMinutes(3));
        driveRequest = request;
        DriveControls.IsEnabled = false;
        DriveStatus.Text = sender == DriveLogin ? "Finish sign-in in your browser…" : "Checking Drive…";
        try
        {
            if (sender == DriveSyncButton)
            {
                if (DriveProfiles.SelectedItem is not PocketDrive.Profile selected ||
                    string.IsNullOrWhiteSpace(_settings.ObsidianVaultFolder))
                    throw new SyncConflict("Choose a profile and local folder.");
                string folder=ObsidianNotesSync.GetNotesFolder(_settings.ObsidianVaultFolder,_settings.NotesSubfolder);
                if (pending==null || previewFolder!=folder || pending.Profile!=selected)
                {
                    pending=await drive.Preview(selected,folder,request.Token);
                    previewFolder=folder;
                    DriveStatus.Text=pending.Summary;
                    DriveSyncButton.Content="Sync now";
                }
                else
                {
                    var plan=pending;
                    ResetPreview();
                    await drive.Commit(plan,request.Token);
                    DriveConfigurationChanged?.Invoke();
                    DriveStatus.Text=$"Synced {plan.Merged.tasks.Count} tasks with {selected.Name}.";
                }
                return;
            }
            if (sender == DriveLogin)
            {
                DriveActions.IsVisible = false;
                DriveProfiles.ItemsSource = null;
                await drive.Connect(true, request.Token);
            }
            var profiles = await drive.Profiles(sender == DriveCreate ? DriveName.Text ?? "" : null, request.Token);
            DriveProfiles.ItemsSource = profiles;
            DriveProfiles.SelectedItem = profiles.FirstOrDefault(p => p.Id == drive.Selected);
            DriveActions.IsVisible = true;
            DriveStatus.Text = $"{drive.AccountName} · {profiles.Count} profiles. Preview before syncing.";
            if (sender == DriveCreate) DriveName.Clear();
        }
        catch (SyncConflict ex) { DriveStatus.Text=ex.Message; }
        catch (System.IO.FileNotFoundException) when (sender==DriveSyncButton) { DriveStatus.Text="Todos.md is missing. Sync paused."; }
        catch (OperationCanceledException) { DriveStatus.Text = "Cancelled or timed out. Try again."; }
        catch (ArgumentException ex) when (ex.ParamName == null && sender == DriveCreate) { DriveStatus.Text = ex.Message; }
        catch (System.IO.FileNotFoundException) { DriveStatus.Text = "Windows sign-in configuration is missing."; }
        catch (Exception) { DriveStatus.Text = "Couldn’t connect. Check your network or sign in again, then reload profiles."; }
        finally
        {
            if (sender==DriveLogin || sender==DriveCreate) DriveConfigurationChanged?.Invoke();
            driveRequest = null;
            DriveControls.IsEnabled = true;
            DriveForget.IsVisible = DriveResume.IsVisible = drive.Saved;
        }
    }

    private void DriveSelected(object? sender, SelectionChangedEventArgs e)
    {
        ResetPreview();
        if (driveRequest == null && DriveProfiles.SelectedItem is PocketDrive.Profile profile)
        {
            drive?.Select(profile);
            DriveConfigurationChanged?.Invoke();
        }
    }
}
