using StopwatchOverlay;
using System.Text.Json;
using System.Diagnostics;
using System.Text;

var dir=Directory.CreateTempSubdirectory("pocket-profile-check-");
try {
    string file=Path.Combine(dir.FullName,"Todos.md");
    File.WriteAllText(file,"## 2026-01-03\n- [ ] 11:10 خرید ☕\n    - [x] item: 🥕\n    > Desktop note\n- [x] 09:00 Finish\n");
    PocketList Read(string path)
    {
        if (!string.Equals(Path.GetFileName(path),ObsidianNotesSync.TodosFileName,StringComparison.OrdinalIgnoreCase))
            throw new ArgumentException("Choose a Todos.md file.");
        return new PocketSync(Path.GetDirectoryName(path)!,Path.Combine(dir.FullName,"unused.sync"),"local",Guid.NewGuid()).Local;
    }
    var entries=ObsidianNotesSync.ReadTodoFile(file);
    string first=TodoOrganizationStore.GetKey(entries[0]);
    string second=TodoOrganizationStore.GetKey(entries[1]);
    File.WriteAllText(Path.Combine(dir.FullName,TodoOrganizationStore.FileName),
        JsonSerializer.Serialize(new{Version=2,SortMode="Manual",ManualOrder=new[]{second,first},
            Priorities=new Dictionary<string,int>{{first,10}},TodayDate="2026-01-03",TodayTasks=new[]{first}}));
    var fixture=Read(file);
    if(fixture.tasks.Count!=2 || !fixture.manual || fixture.order!="pc-"+second+",pc-"+first ||
       fixture.tasks["pc-"+first]!="@10:20260103:06:خرید ☕18:item: 🥕" || fixture.tasks["pc-"+second]!="1:Finish")
        throw new Exception("Task mapping failed.");
    try { Read(Path.Combine(dir.FullName,"Notes","Todos.md")); throw new Exception("Missing folder was accepted."); }
    catch(DirectoryNotFoundException) {}
    if(Directory.Exists(Path.Combine(dir.FullName,"Notes"))) throw new Exception("Nested Notes was created.");
    Console.WriteLine("Exact file, UTF-16 lengths, priority, Today, order, subtask and note exclusion passed.");
    if(args.Length>0) {
        string path=Path.GetFullPath(args[0]);
        var profile=Read(path);
        Console.WriteLine($"Read-only preflight: {profile.tasks.Count} tasks, {JsonSerializer.SerializeToUtf8Bytes(profile).Length} JSON bytes");
        if(args.Length>1) {
            var start=new ProcessStartInfo("java"){RedirectStandardInput=true,StandardInputEncoding=new UTF8Encoding(false),UseShellExecute=false};
            foreach(string argument in new[]{"-ea","-cp",args[1],"app.stopwatch.pocket.ProfileCheck"}) start.ArgumentList.Add(argument);
            using var child=Process.Start(start)!;
            foreach(string value in fixture.tasks.Values.Concat(profile.tasks.Values))
                child.StandardInput.WriteLine(Convert.ToBase64String(Encoding.UTF8.GetBytes(value)));
            child.StandardInput.Close();
            child.WaitForExit();
            if(child.ExitCode!=0) throw new Exception("Android decoder rejected desktop data.");
        }
    }
} finally {
    foreach(var item in dir.EnumerateFiles()) item.Delete();
    dir.Delete();
}
