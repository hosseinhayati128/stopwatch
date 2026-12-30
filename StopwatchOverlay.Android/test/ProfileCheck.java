package app.stopwatch.pocket;

import java.io.*;
import java.util.*;
import java.nio.charset.StandardCharsets;

public class ProfileCheck {
    public static void main(String[] args) throws IOException {
        String id=UUID.randomUUID().toString();
        Map<String,String> initial=new HashMap<>();
        initial.put("a","0:one");
        initial.put("b","0:two");
        ProfileMerge base=new ProfileMerge(id,"Home",initial,false,"");
        Map<String,String> left=new HashMap<>(initial);
        left.put("a","1:one");
        left.put("c","0:three");
        ProfileMerge local=new ProfileMerge(id,"Home",left,false,"");
        Map<String,String> right=new HashMap<>(initial);
        right.remove("b");
        right.put("d","0:four");
        ProfileMerge remote=new ProfileMerge(id,"Renamed",right,true,"d,a");
        ProfileMerge result=ProfileMerge.merge(base,local,remote);
        assert result.tasks.size()==3 && result.tasks.get("a").equals("1:one") && result.tasks.containsKey("c");
        assert !result.tasks.containsKey("b") && result.order.equals("d,a") && result.name.equals("Renamed");
        assert ProfileMerge.merge(base,remote,local).tasks.equals(result.tasks);
        assert ProfileMerge.merge(result,result,result).tasks.equals(result.tasks);
        try {
            ProfileMerge.merge(base,local,new ProfileMerge(UUID.randomUUID().toString(),"Home",right,true,""));
            throw new AssertionError("Wrong profile accepted");
        } catch(IllegalArgumentException expected) {}
        right.remove("a");
        try {
            ProfileMerge.merge(base,local,remote);
            throw new AssertionError("Conflicting delete accepted");
        } catch(IllegalStateException expected) {}
        assert left.containsKey("a") && !right.containsKey("a");
        System.out.println("Profile isolation, offline merge, deletion, idempotency and conflicts passed.");
        if(args.length>0) return;
        BufferedReader reader=new BufferedReader(new InputStreamReader(System.in,StandardCharsets.UTF_8));
        String line;
        int n=0,open=0;
        while((line=reader.readLine())!=null) {
            String encoded=new String(Base64.getDecoder().decode(line),StandardCharsets.UTF_8);
            Task t=Task.decode("sample",encoded);
            if(!encoded.equals(t.encode())) throw new AssertionError("Round trip failed at "+n);
            if(n==0) assert t.priority==10 && t.steps.get(0).done && t.steps.get(0).text.equals("item: 🥕");
            if(n>=2 && !t.done) open++;
            n++;
        }
        System.out.println("Desktop to Android round trip: "+(n-2)+" tasks ("+open+" open), plus two fixtures.");
    }
}
