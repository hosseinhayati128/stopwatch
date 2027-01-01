package app.stopwatch.pocket;

import android.content.Context;
import android.content.SharedPreferences;
import java.text.Normalizer;
import java.util.*;

final class Profiles {
    final SharedPreferences index;
    private final Context app;

    Profiles(Context context) {
        app=context.getApplicationContext();
        index=app.getSharedPreferences("profiles",0);
        if(!index.contains("original")) {
            String id=UUID.randomUUID().toString();
            index.edit().putString("original",id).putString("active",id)
                    .putString("name."+id,"Personal").apply();
        }
    }

    String active() { return index.getString("active",null); }
    String name(String id) { return index.getString("name."+id,null); }
    List<String> ids() {
        List<String> result=new ArrayList<>();
        for(String key:index.getAll().keySet()) if(key.startsWith("name.")) result.add(key.substring(5));
        Collections.sort(result,(a,b)->name(a).compareToIgnoreCase(name(b)));
        return result;
    }

    // The original profile points at the 0.5 files directly. Never copy or clear them.
    SharedPreferences records(String id) { return file(id,"tasks"); }
    SharedPreferences options(String id) { return file(id,"appearance"); }
    private SharedPreferences file(String id,String base) {
        if(name(id)==null) throw new IllegalArgumentException("Unknown profile");
        return app.getSharedPreferences(id.equals(index.getString("original",null)) ? base : base+"."+id,0);
    }

    // Android edits and Telegram deliveries can arrive on different threads.
    static synchronized void front(SharedPreferences options,String id,boolean add) {
        String old=options.getString("front","");
        String kept=old.startsWith(id+",") ? old.substring(id.length()+1) : old.replace(","+id+",",",");
        String next=add ? id+","+kept : kept;
        if(!next.equals(old)) options.edit().putString("front",next.isEmpty() ? null : next).apply();
    }

    static void removeTask(SharedPreferences db,SharedPreferences appearance,String id) {
        front(appearance,id,false);
        Set<String> pins=new HashSet<>(appearance.getStringSet("pins",Collections.emptySet()));
        if(pins.remove(id)) appearance.edit().putStringSet("pins",pins.isEmpty()?null:pins).apply();
        db.edit().remove(id).apply();
        String old=appearance.getString("order","");
        if(old.isEmpty()) return;
        List<String> keys=new ArrayList<>(Arrays.asList(old.split(",")));
        if(!keys.remove(id)) return;
        String kept=android.text.TextUtils.join(",",keys);
        // Drop the extra order record when the remaining tasks are already in default order.
        if(kept.equals(Task.orderOf(Task.select(db.getAll(),null,"")))) kept=null;
        appearance.edit().putString("order",kept).apply();
    }

    void select(String id) {
        if(name(id)==null) throw new IllegalArgumentException("Unknown profile");
        index.edit().putString("active",id).apply();
    }

    void save(String id,String input) {
        String label=Normalizer.normalize(input.trim(),Normalizer.Form.NFC);
        if(label.isEmpty() || label.length()>40 || label.matches("(?s).*[\\p{Cntrl}].*"))
            throw new IllegalArgumentException("Use 1–40 characters");
        for(String key:ids()) if(!key.equals(id) && name(key).equalsIgnoreCase(label))
            throw new IllegalArgumentException("That profile name is in use");
        if(id==null) id=UUID.randomUUID().toString();
        index.edit().putString("name."+id,label).putString("active",id).apply();
    }
}
