package app.stopwatch.pocket;

import android.content.*;
import java.util.*;

// The task stores and service links already hold the payload. Persist only wakeups.
final class SyncQueue {
    private final SharedPreferences pending;
    private final Set<String> running=new HashSet<>(), checked=new HashSet<>();
    final Set<Runnable> listeners=new HashSet<>();
    private boolean online;

    boolean online() { return online; }

    boolean connection(boolean available) {
        if(online==available) return false;
        online=available;
        checked.clear();
        notifyViews();
        return true;
    }

    SyncQueue(Context c) { pending=c.getSharedPreferences("sync-queue",0); }

    static boolean paired(SharedPreferences options) {
        return options.contains("syncTarget") && options.contains("syncBase")
            && options.contains("syncFile") && options.contains("syncEmail");
    }

    List<String> batch(Collection<String> ids) {
        List<String> result=new ArrayList<>(new LinkedHashSet<>(ids));
        Collections.sort(result,(a,b)->Boolean.compare(pending.contains("Drive."+b),pending.contains("Drive."+a)));
        return result;
    }

    void notifyViews() { for(Runnable r:listeners) r.run(); }

    void mark(String key) {
        if(!pending.contains(key) || running.contains(key)) {
            pending.edit().putLong(key,pending.getLong(key,0)+1).apply();
            notifyViews();
        }
    }

    long begin(String key) {
        running.add(key);
        notifyViews();
        return pending.getLong(key,0);
    }

    void finish(String key,long version,boolean ok) {
        running.remove(key);
        if(ok && version==pending.getLong(key,0)) {
            pending.edit().remove(key).apply();
            checked.add(key);
        } else mark(key);
        notifyViews();
    }

    void forget(String key) {
        pending.edit().remove(key).apply();
        checked.remove(key);
        notifyViews();
    }

    String summary(Collection<String> keys) {
        if(keys.isEmpty()) return "";
        if(!online) return "Offline";
        for(String key:keys) if(running.contains(key)) return "Syncing";
        for(String key:keys) if(pending.contains(key)) return "Pending";
        return checked.containsAll(keys) ? "Up to date" : "Waiting";
    }
}