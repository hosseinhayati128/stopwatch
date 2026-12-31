namespace StopwatchOverlay;

internal sealed class PocketAuto : IDisposable
{
    internal static readonly int[] Intervals = [0,30,60,300,900];
    private readonly PocketDrive drive = new();
    private readonly CancellationTokenSource stop = new();
    private readonly Timer timer;
    private readonly FileSystemWatcher watcher;
    private readonly string folder;
    private readonly int seconds;
    private readonly object gate = new();
    private bool busy,dirty,disposed;
    private PocketDrive.Profile? profile;
    internal string Status { get; private set; } = "Waiting to check Drive.";

    internal PocketAuto(string folder,int seconds)
    {
        if(!Intervals.Contains(seconds) || seconds==0) throw new ArgumentOutOfRangeException(nameof(seconds));
        this.folder=folder;
        this.seconds=seconds;
        watcher=new FileSystemWatcher(folder);
        watcher.Filters.Add(ObsidianNotesSync.TodosFileName);
        watcher.Filters.Add(TodoOrganizationStore.FileName);
        watcher.Changed+=Changed;
        watcher.Created+=Changed;
        watcher.Deleted+=Changed;
        watcher.Renamed+=Changed;
        timer=new Timer(Tick,null,Timeout.Infinite,Timeout.Infinite);
        watcher.EnableRaisingEvents=true;
        timer.Change(2000,Timeout.Infinite);
    }

    private void Changed(object sender,FileSystemEventArgs e)
    {
        lock(gate)
        {
            if(disposed) return;
            if(busy) dirty=true;
            else timer.Change(2000,Timeout.Infinite);
        }
    }

    private async void Tick(object? state)
    {
        lock(gate)
        {
            if(disposed || busy) return;
            busy=true;
        }
        try
        {
            using var timeout=CancellationTokenSource.CreateLinkedTokenSource(stop.Token);
            timeout.CancelAfter(TimeSpan.FromMinutes(2));
            var ct=timeout.Token;
            if(profile==null)
            {
                var profiles=await drive.Profiles(null,ct);
                profile=profiles.SingleOrDefault(p=>p.Id==drive.Selected) ?? throw new SyncConflict("Select the linked Drive profile.");
            }
            await drive.Automatic(profile,folder,ct);
            Status=$"Last checked at {DateTime.Now:t}.";
        }
        catch(SyncConflict ex) { Status=ex.Message; }
        catch(Exception) { Status="Sync delayed. Check your connection or sign in again."; profile=null; }
        finally
        {
            lock(gate)
            {
                busy=false;
                if(!disposed) timer.Change(dirty ? 2000 : seconds*1000,Timeout.Infinite);
                dirty=false;
            }
        }
    }

    public void Dispose()
    {
        lock(gate)
        {
            if(disposed) return;
            disposed=true;
            timer.Dispose();
        }
        stop.Cancel();
        watcher.Dispose();
        stop.Dispose();
    }
}
