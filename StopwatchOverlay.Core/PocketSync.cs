using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace StopwatchOverlay;

internal sealed class SyncConflict(string message) : Exception(message);

internal sealed record PocketList(int version, Guid id, Dictionary<string,string> tasks, bool manual, string order)
{
    internal static PocketList Empty(Guid id) => new(1,id,[],false,"");

    internal bool Same(PocketList other) => id == other.id && manual == other.manual && order == other.order &&
        tasks.Count == other.tasks.Count && tasks.All(p => other.tasks.GetValueOrDefault(p.Key)==p.Value);

    internal static PocketList Merge(PocketList prior, PocketList local, PocketList remote)
    {
        foreach (var list in new[]{prior,local,remote})
            if (list.id!=local.id || list.version!=1 || list.order==null || list.tasks==null ||
                list.tasks.Any(p=>string.IsNullOrEmpty(p.Key) || p.Key.Length>128 || p.Key.Any(c=>!char.IsAsciiLetterOrDigit(c) && c!='-' && c!='_') || string.IsNullOrEmpty(p.Value)))
                throw new InvalidDataException();
        static T Pick<T>(T old,T left,T right)
        {
            if (Equals(left,right) || Equals(old,right)) return left;
            if (Equals(old,left)) return right;
            throw new SyncConflict("Conflicting edits. Both versions were kept. Make the conflicting changes match and retry.");
        }
        var merged = new Dictionary<string,string>();
        foreach (string key in local.tasks.Keys.Union(remote.tasks.Keys))
        {
            var value = Pick(prior.tasks.GetValueOrDefault(key),local.tasks.GetValueOrDefault(key),remote.tasks.GetValueOrDefault(key));
            if(value!=null) merged.Add(key,value);
        }
        string order = Pick(prior.order,local.order,remote.order);
        return new(1,local.id,merged,Pick(prior.manual,local.manual,remote.manual),
            string.Join(',',order.Split(',').Where(merged.ContainsKey).Distinct()));
    }
}

internal sealed class PocketSync
{
    private sealed record State(string Target, PocketList Base, Dictionary<string,string> Keys);
    private readonly string folder, statePath, target;
    private readonly byte[] markdown;
    private readonly byte[]? metadata, originalState;
    private readonly Dictionary<string,NoteEntry> entries = [];
    private readonly Dictionary<string,string> keys = [];
    private readonly string todoPath, metaPath;
    internal PocketList Local { get; }
    internal PocketList Base { get; }
    internal bool First => originalState==null;
    private byte[]? nextMarkdown, nextMetadata, nextState;

    internal PocketSync(string folder,string statePath,string account,Guid id)
    {
        this.folder=folder;
        this.statePath=statePath;
        todoPath=Path.Combine(folder,ObsidianNotesSync.TodosFileName);
        metaPath=Path.Combine(folder,TodoOrganizationStore.FileName);
        target=account+"/"+id;
        originalState=Optional(statePath);
        State? prior=originalState==null ? null : JsonSerializer.Deserialize<State>(originalState) ?? throw new InvalidDataException();
        if(prior!=null && prior.Target!=target) throw new SyncConflict("This folder is linked to another account or profile. Choose its original profile.");
        Base=prior?.Base ?? PocketList.Empty(id);
        markdown=File.ReadAllBytes(todoPath);
        metadata=Optional(metaPath);
        Local=Read(folder,id,prior?.Keys ?? [],entries,keys);
        if(Local.tasks.Count==0 && Base.tasks.Count>0) throw new SyncConflict("The local list is empty. Sync stopped to prevent a mass deletion.");
    }

    private static byte[]? Optional(string path)
    {
        try { return File.ReadAllBytes(path); } catch(FileNotFoundException) { return null; }
    }

    private static PocketList Read(string dir, Guid id,Dictionary<string,string> oldKeys,
        Dictionary<string,NoteEntry> entries,Dictionary<string,string> keys)
    {
        var prefs=TodoOrganizationStore.Read(Path.Combine(dir,TodoOrganizationStore.FileName));
        var known=oldKeys.ToDictionary(p=>prefs.Aliases.GetValueOrDefault(p.Key,p.Key),p=>p.Value);
        var tasks=new Dictionary<string,string>();
        foreach(var entry in ObsidianNotesSync.ReadTodoFile(Path.Combine(dir,ObsidianNotesSync.TodosFileName)))
        {
            string key=TodoOrganizationStore.GetKey(entry);
            string stable=known.GetValueOrDefault(key,"pc-"+key);
            if(!keys.TryAdd(key,stable) || !entries.TryAdd(stable,entry))
                throw new SyncConflict("Two tasks have the same text and minute. Rename one before syncing.");
            string date=prefs.TodayTasks.Contains(key) ? prefs.TodayDate?.ToString("yyyyMMdd",CultureInfo.InvariantCulture) ?? "" : "";
            tasks.Add(stable,Encode(entry,date,prefs.Priorities.GetValueOrDefault(key,3)));
        }
        string order=string.Join(',',prefs.ManualOrder.Where(keys.ContainsKey).Select(k=>keys[k]).Distinct());
        return new(1,id,tasks,prefs.SortMode=="Manual",order);
    }

    private static string Encode(NoteEntry task,string date,int priority)
    {
        if(priority is <1 or >10) throw new InvalidDataException("Invalid priority.");
        var parsed = TodoDetails.Parse(task.Text);
        var text = parsed.Body.Trim();
        if(text.Length==0) throw new InvalidDataException("A task has no title.");
        var steps = parsed.Items.Where(s=>s.Kind==TodoDetailKind.Subtask);
        if(priority==3 && !steps.Any()) return (task.IsCompleted?"1":"0")+date+":"+text;
        var encoded = new StringBuilder(FormattableString.Invariant($"@{priority}:{date}:"));
        void Append(bool done,string content)
        {
            if(string.IsNullOrWhiteSpace(content)) throw new InvalidDataException("Empty subtask.");
            encoded.Append(done?'1':'0').Append(content.Length.ToString(CultureInfo.InvariantCulture)).Append(':').Append(content);
        }
        Append(task.IsCompleted,text);
        foreach(var step in steps) Append(step.IsCompleted,step.Text.Trim());
        return encoded.ToString();
    }



    private static (string Text,int Priority, bool Done,string Day) Decode(string value,NoteEntry? prior)
    {
        int pos=0;
        string Field()
        {
            int end=value.IndexOf(':',pos);
            string field=value[pos..end]; pos=end+1; return field;
        }
        bool Flag() => value[pos++] switch {'0'=>false,'1'=>true,_=>throw new InvalidDataException()};
        string Text()
        {
            int size=int.Parse(Field(),CultureInfo.InvariantCulture);
            string text=value.Substring(pos,size); pos+=size; return text;
        }
        bool complex=value.StartsWith('@');
        if(complex) pos++;
        int priority=complex ? int.Parse(Field(),CultureInfo.InvariantCulture) : 3;
        bool done=!complex && Flag();
        string day=Field();
        if(complex) done=Flag();
        string title=complex ? Text() : value[pos..];
        string text=title;
        if(complex) while(pos<value.Length)
        {
            bool check=Flag();
            string step=Text();
            text+="\n\n- ["+(check?"x":" ")+"] "+step.Replace("\n","\n  ");
        }
        if(prior!=null)
        {
            foreach(var note in TodoDetails.Parse(prior.Text).Items.Where(i=>i.Kind==TodoDetailKind.Note))
                text+="\n\n"+note.Source;
        }
        return (text,priority,done,day);
    }

    private static void Require(NoteSyncResult result)
    {
        if(!result.Success) throw new SyncConflict("The Markdown edit could not be safely applied. No local changes were made.");
    }

    internal void Stage(PocketList merged)
    {
        if(merged.tasks.Count==0 && Local.tasks.Count>0 && Base.tasks.Count>0)
            throw new SyncConflict("Drive has no tasks. Sync stopped to prevent a mass deletion.");
        var temp=Directory.CreateTempSubdirectory("pocket-");
        try
        {
            string dir=Path.Combine(temp.FullName,"Notes");
            Directory.CreateDirectory(dir);
            string file=Path.Combine(dir,ObsidianNotesSync.TodosFileName);
            string meta=Path.Combine(dir,TodoOrganizationStore.FileName);
            File.WriteAllBytes(file,markdown);
            if(metadata!=null) File.WriteAllBytes(meta,metadata);
            var map=new Dictionary<string,string>(keys);
            foreach(var (id,entry) in entries)
                if(!merged.tasks.ContainsKey(id))
                {
                    Require(ObsidianNotesSync.DeleteTodo(dir,entry));
                    map.Remove(TodoOrganizationStore.GetKey(entry));
                }
            foreach(var (id,value) in merged.tasks)
            {
                if(Local.tasks.GetValueOrDefault(id)==value) continue;
                var old=entries.GetValueOrDefault(id);
                var task=Decode(value,old);
                var now=DateTime.Now;
                var entry=old ?? new NoteEntry(NoteType.Todo,now.AddTicks(-(now.Ticks % TimeSpan.TicksPerMinute)),task.Text);
                if(old==null) Require(ObsidianNotesSync.AppendEntry(dir,NoteType.Todo,entry.Text,timestamp:entry.Timestamp));
                else map.Remove(TodoOrganizationStore.GetKey(old));
                var prefs=TodoOrganizationStore.Load(dir);
                Require(TodoOrganizationStore.SaveTodo(dir,entry,task.Text,task.Priority,prefs.GetDueAt(entry)));
                entry=entry with {Text=task.Text};
                if(entry.IsCompleted!=task.Done) Require(ObsidianNotesSync.SetTodoCompleted(dir,entry,task.Done));
                map.Add(TodoOrganizationStore.GetKey(entry),id);
            }
            var byId=map.ToDictionary(p=>p.Value,p=>p.Key);
            var settings=TodoOrganizationStore.Read(meta);
            var dates=merged.tasks.Values.Select(v=>v.StartsWith('@') ? v.Split(':',3)[1] : v[1..v.IndexOf(':')]).ToArray();
            var days=dates.Where(d=>d.Length!=0).Distinct().ToArray();
            if(days.Length>1) throw new SyncConflict("Today lists have different dates. Clear older Today flags before syncing.");
            settings.TodayDate=days.Length==0 ? null : DateOnly.ParseExact(days[0],"yyyyMMdd",CultureInfo.InvariantCulture);
            settings.TodayTasks=merged.tasks.Keys.Where((_,i)=>dates[i]!="").Select(id=>byId[id]).ToHashSet();
            settings.SortMode=merged.manual ? "Manual" : "Priority";
            settings.ManualOrder=merged.order.Split(',',StringSplitOptions.RemoveEmptyEntries).Select(id=>byId[id]).ToList();
            if(!Local.Same(merged)) File.WriteAllBytes(meta,JsonSerializer.SerializeToUtf8Bytes(settings));
            var check=Read(dir,merged.id,map,[],[]);
            if(!check.Same(merged)) throw new SyncConflict("A task cannot round-trip through Markdown. No changes applied.");
            nextMarkdown=File.ReadAllBytes(file);
            nextMetadata=Optional(meta);
            nextState=JsonSerializer.SerializeToUtf8Bytes(new State(target,merged,map));
        }
        finally { temp.Delete(true); }
    }

    internal void Check()
    {
        if(!markdown.SequenceEqual(File.ReadAllBytes(todoPath)) || !Equal(metadata,Optional(metaPath)) ||
            !Equal(originalState,Optional(statePath))) throw new SyncConflict("Local tasks changed. Preview again.");
    }
    private static bool Equal(byte[]? a,byte[]? b)=>a==null ? b==null : b!=null && a.SequenceEqual(b);
    private static void Write(string path, byte[] data)
    {
        var temp=path+"."+Guid.NewGuid()+".tmp";
        try { File.WriteAllBytes(temp,data); File.Move(temp,path,true); }
        finally { File.Delete(temp); }
    }

    internal void Apply()
    {
        Check();
        if(nextState==null || nextMarkdown==null) throw new InvalidOperationException();
        if(!Equal(markdown,nextMarkdown) || !Equal(metadata,nextMetadata))
        {
            Write(statePath+".backup",JsonSerializer.SerializeToUtf8Bytes(new {markdown,metadata,originalState}));
            try
            {
                if(!Equal(markdown,nextMarkdown)) Write(todoPath,nextMarkdown);
                if(nextMetadata!=null && !Equal(metadata,nextMetadata)) Write(metaPath,nextMetadata);
                Write(statePath,nextState);
            }
            catch
            {
                Write(todoPath,markdown);
                if(metadata==null) File.Delete(metaPath); else Write(metaPath,metadata);
                throw;
            }
        }
        else if(!Equal(originalState,nextState)) Write(statePath,nextState);
    }
}