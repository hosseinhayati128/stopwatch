using System;
using System.IO;
using System.Linq;
using Xunit;

namespace StopwatchOverlay.Tests;

public class PocketSyncTests
{
    [Fact]
    public void ThreeWayMergeIncludesIndependentChangesAndStopsOnConflicts()
    {
        var id=Guid.NewGuid();
        var first=PocketList.Empty(id);
        first.tasks.Add("a","0:original");
        first.tasks.Add("gone","0:removed");
        var left=PocketList.Empty(id);
        left.tasks.Add("a","1:original");
        var right=PocketList.Empty(id);
        right.tasks.Add("a","0:original");
        right.tasks.Add("gone","0:removed");
        right.tasks.Add("b","0:tablet");
        var merged=PocketList.Merge(first,left,right);
        Assert.Equal("1:original",merged.tasks["a"]);
        Assert.Equal("0:tablet",merged.tasks["b"]);
        Assert.False(merged.tasks.ContainsKey("gone"));
        right.tasks["gone"]="0:edited";
        Assert.Throws<SyncConflict>(()=>PocketList.Merge(first,left,right));
        Assert.Throws<InvalidDataException>(()=>PocketList.Merge(first,left,right with {id=Guid.NewGuid()}));
    }

    [Fact]
    public void SyncPreservesLocalNotesDueDateIdentityAndConcurrentEdits()
    {
        var root=Directory.CreateTempSubdirectory();
        try
        {
            string folder=Path.Combine(root.FullName,"Notes"), state=Path.Combine(root.FullName,"sync");
            Guid id=Guid.NewGuid();
            var time=new DateTime(2026,1,1,10,15,0);
            Assert.True(ObsidianNotesSync.AppendEntry(folder,NoteType.Todo,"First\n\n> private",timestamp:time).Success);
            NoteEntry First()=>ObsidianNotesSync.LoadAllNotes(folder).Single(e=>e.Timestamp==time);
            Assert.True(TodoOrganizationStore.SaveTodo(folder,First(),First().Text,2,time).Success);
            PocketSync Open()=>new(folder,state,"account",id);
            var start=Open();
            string key=start.Local.tasks.Keys.Single();
            Assert.DoesNotContain("private",start.Local.tasks[key]);
            var remote=PocketList.Empty(id) with {manual=true,order="tablet,"+key};
            remote.tasks.Add(key,"@4::17:Updated04:Step");
            remote.tasks.Add("tablet","0:New");
            start.Stage(remote);
            start.Apply();
            Assert.True(First().IsCompleted);
            Assert.Contains("> private",First().Text);
            Assert.Equal(time,TodoOrganizationStore.Load(folder).GetDueAt(First()));
            Assert.True(Open().Local.Same(remote));
            Assert.Throws<SyncConflict>(()=>new PocketSync(folder,state,"other",id));
            var second=Open();
            second.Stage(remote);
            File.AppendAllText(Path.Combine(folder,"Todos.md"),"\nConcurrent");
            Assert.Throws<SyncConflict>(second.Apply);
        }
        finally {root.Delete(true);}
    }
}