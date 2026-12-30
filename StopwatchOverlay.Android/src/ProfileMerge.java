package app.stopwatch.pocket;

import java.util.*;

// A missing record is a deletion only if it existed at the last successful sync.
// On a conflict, neither store is modified. Both versions remain available for review.
final class ProfileMerge {
    final String id, name, order;
    final boolean manual;
    final Map<String,String> tasks;

    ProfileMerge(String id,String name,Map<String,String> tasks,boolean manual,String order) {
        this.id=UUID.fromString(id).toString();
        this.name=name;
        this.tasks=tasks;
        this.manual=manual;
        this.order=order;
    }

    private static <T> T choose(T base,T local,T remote) {
        if(Objects.equals(local,remote) || Objects.equals(base,remote)) return local;
        if(Objects.equals(base,local)) return remote;
        throw new IllegalStateException("Conflicting edits. Both copies have been kept.");
    }

    static ProfileMerge merge(ProfileMerge base,ProfileMerge local,ProfileMerge remote) {
        if(!local.id.equals(remote.id) || !local.id.equals(base.id))
            throw new IllegalArgumentException("Profile mismatch");
        Set<String> ids=new HashSet<>(local.tasks.keySet());
        ids.addAll(remote.tasks.keySet());
        Map<String,String> merged=new HashMap<>();
        for(String key:ids) {
            String result=choose(base.tasks.get(key),local.tasks.get(key),remote.tasks.get(key));
            if(result!=null) {
                if(!Task.decode(key,result).encode().equals(result))
                    throw new IllegalArgumentException("Invalid task record");
                merged.put(key,result);
            }
        }
        String order=choose(base.order,local.order,remote.order);
        StringBuilder kept=new StringBuilder();
        for(String key:order.split(",")) if(merged.containsKey(key)) {
            if(kept.length()>0) kept.append(',');
            kept.append(key);
        }
        return new ProfileMerge(local.id,choose(base.name,local.name,remote.name),merged,
                choose(base.manual,local.manual,remote.manual),kept.toString());
    }
}
