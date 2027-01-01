package app.stopwatch.pocket;

import android.content.*;
import java.util.*;
import org.json.*;

// Plan on the UI thread after each read, so imports see edits made during the request.
final class HabiticaSync {
    final SharedPreferences state,db,options;
    int conflicts,missing;
    boolean checkCompleted;
    Request write;
    private final Set<String> absent=new HashSet<>();
    private int survivors;

    HabiticaSync(Profiles profiles,SharedPreferences state) {
        this.state=state;
        String profile=state.getString("profile","");
        db=profiles.records(profile);
        options=profiles.options(profile);
    }

    static final class Request {
        final String method,path,id,value;
        final JSONObject body;
        final String base;
        boolean review;
        Request(String method,String path,String id,String value,JSONObject body,String base) {
            this.method=method;this.path=path;this.id=id;this.value=value;this.body=body;this.base=base;
        }
    }

    static String alias(String id) {
        return "pocket-"+UUID.nameUUIDFromBytes(id.getBytes(java.nio.charset.StandardCharsets.UTF_8));
    }

    static String shared(Task task) {
        return task.edit(task.title,"").rank(3).encode();
    }

    private static Task read(String id,JSONObject item) throws JSONException {
        Task t=new Task(id,item.getString("text"),"",item.getBoolean("completed"));
        JSONArray steps=item.getJSONArray("checklist");
        for(int i=0;i<steps.length();i++) {
            JSONObject s=steps.getJSONObject(i);
            t=t.changeStep(i,new Task.Step(s.getString("text"),s.getBoolean("completed")));
        }
        return t;
    }

    private static JSONObject payload(Task t,JSONArray old) throws JSONException {
        JSONArray steps=new JSONArray();
        for(int i=0;i<t.steps.size();i++) {
            Task.Step s=t.steps.get(i);
            JSONObject row=new JSONObject().put("text",s.text).put("completed",s.done);
            if(old!=null && i<old.length()) {
                JSONObject before=old.getJSONObject(i);
                String id=before.optString("id",before.optString("_id",""));
                if(!id.isEmpty()) row.put("id",id);
            }
            steps.put(row);
        }
        return new JSONObject().put("text",t.title).put("checklist",steps);
    }

    private static boolean managed(JSONObject t,String field) {
        JSONObject ref=t.optJSONObject(field);
        return ref!=null && !ref.isNull("id") && !ref.optString("id").isEmpty();
    }

    void merge(JSONArray rows,boolean completed) throws JSONException {
        write=null;
        checkCompleted=false;
        if(!completed) {absent.clear();survivors=0;}
        Map<String,?> saved=state.getAll();
        Map<String,String> pending=new HashMap<>();
        Set<String> unseen=new HashSet<>();
        for(String k:saved.keySet()) {
            if(k.startsWith("new.")) pending.put(alias(k.substring(4)),k.substring(4));
            if(k.startsWith("remote.")) unseen.add(k.substring(7));
        }
        SharedPreferences.Editor links=state.edit(),changes=db.edit();
        List<String> imported=new ArrayList<>();
        for(int i=rows.length()-1;i>=0;i--) {
            JSONObject item=rows.getJSONObject(i);
            String name=item.optString("alias","");
            if(!"todo".equals(item.optString("type")) || managed(item,"challenge") || managed(item,"group")
                || name.startsWith("stopwatch-")) continue;
            String remote=HabiticaApi.uuid(item.optString("id",item.optString("_id","")));
            unseen.remove(remote);
            String id=state.getString("remote."+remote,null);
            boolean recovered=false;
            if(id==null && name.startsWith("pocket-")) {
                id=pending.remove(name);
                if(id==null) continue;
                recovered=true;
            }
            boolean fresh=id==null;
            if(fresh && completed) continue;
            if(fresh) id="habitica-"+remote;
            Task incoming;
            try {incoming=read(id,item);} catch(IllegalArgumentException ex){conflicts++;continue;}
            String now=shared(incoming);
            String value=db.getString(id,null);
            String base=state.getString("base."+id,null);
            links.putBoolean("seen."+remote,true).remove("review."+remote);
            if(!completed && !fresh && value!=null && !incoming.done) survivors++;
            if(fresh) {
                if(value!=null && !shared(Task.decode(id,value)).equals(now)) {conflicts++;continue;}
                if(value==null) {changes.putString(id,now);imported.add(id);}
                links.putString("remote."+remote,id).putString("base."+id,now);
                continue;
            }
            if(recovered) {
                base=state.getString("new."+id,"");
                if(base.isEmpty()) {conflicts++;continue;}
                links.putString("remote."+remote,id).putString("base."+id,base).remove("new."+id);
            }
            if(value==null) {
                if(state.getBoolean("delete."+id,false)) {
                    if(!now.equals(base)) {conflicts++;links.remove("delete."+id);}
                    else if(write==null) write=new Request("DELETE",remote,id,null,null,base);
                }
                continue;
            }
            links.remove("delete."+id);
            Task local=Task.decode(id,value);
            String here=shared(local);
            if(here.equals(now)) {
                if(!now.equals(base)) links.putString("base."+id,now);
            } else if(here.equals(base)) {
                changes.putString(id,incoming.edit(incoming.title,local.day).rank(local.priority).encode());
                links.putString("base."+id,now);
            } else if(!now.equals(base)) {
                conflicts++;
            } else if(write==null) {
                boolean score=local.done!=incoming.done && shared(local.toggle()).equals(now);
                if(score) write=new Request("POST",remote+"/score/"+(local.done?"up":"down"),id,value,new JSONObject(),here);
                else write=new Request("PUT",remote,id,value,payload(local,item.getJSONArray("checklist")),
                        shared(local.done==incoming.done ? local : local.toggle()));
            }
        }
        changes.apply();
        links.apply();
        if(!imported.isEmpty()) {
            Collections.reverse(imported);
            Profiles.front(options,android.text.TextUtils.join(",",imported),true);
        }
        if(!completed) absent.addAll(unseen);
        else {
            absent.retainAll(unseen);
            checkMissing(absent);
        }
        for(String remote:unseen) {
            String id=state.getString("remote."+remote,"");
            String value=db.getString(id,null),base=state.getString("base."+id,null);
            if(!completed && state.contains("seen."+remote) &&
                    (value!=null || state.getBoolean("delete."+id,false))) checkCompleted=true;
            if(value==null || base==null) continue;
            Task before=Task.decode(id,base);
            if(!completed && (!before.done || !base.equals(shared(Task.decode(id,value))))) checkCompleted=true;
            if(completed && before.done && !base.equals(shared(Task.decode(id,value)))) missing++;
        }
        if(!completed && write==null) for(String id:pending.values()) {
            String value=db.getString(id,null);
            if(value==null && state.getString("new."+id,"").isEmpty()) {
                state.edit().remove("new."+id).remove("delete."+id).apply();continue;
            }
            if(!state.getString("new."+id,"").isEmpty()) {checkCompleted=true;continue;}
            Task t=Task.decode(id,value);
            write=new Request("POST","user",id,value,payload(t,null).put("type","todo").put("alias",alias(id)),
                    shared(t.done ? t.toggle() : t));
            break;
        }
        if(completed) for(String id:pending.values())
            if(!state.getString("new."+id,"").isEmpty()) missing++;
    }

    private void checkMissing(Set<String> unseen) {
        List<Request> candidates=new ArrayList<>();
        int missingLinked=0;
        for(String remote:unseen) {
            String id=state.getString("remote."+remote,null);
            if(id==null || !state.contains("seen."+remote)) continue;
            String base=state.getString("base."+id,null),value=db.getString(id,null);
            if(base==null) continue;
            if(value==null) {
                if(state.getBoolean("delete."+id,false) && write==null)
                    write=new Request("GET",remote,id,null,null,base);
                continue;
            }
            missingLinked++;
            if(!shared(Task.decode(id,value)).equals(base)) { conflicts++;continue; }
            candidates.add(new Request("GET",remote,id,value,null,base));
        }
        for(Request r:candidates) {
            if(write!=null) break;
            if(state.contains("review."+r.path)) continue;
            r.review=missingLinked>1 || survivors==0 || Task.decode(r.id,r.base).done ||
                    System.currentTimeMillis()-state.getLong("lastRemoval",0)<600000;
            write=r;
        }
    }

    private void unlink(Request r) {
        state.edit().remove("remote."+r.path).remove("seen."+r.path).remove("review."+r.path)
                .remove("base."+r.id).remove("delete."+r.id).apply();
    }

    void verifiedMissing(Request r) {
        if(!"GET".equals(r.method) || !ready(r)) return;
        if(r.value!=null) {
            if(r.review || (!state.contains("review."+r.path) && db.getAll().size()<=1)) {
                state.edit().putString("review."+r.path,r.value).apply();
                return;
            }
            state.edit().putLong("lastRemoval",System.currentTimeMillis()).apply();
            Profiles.removeTask(db,options,r.id);
        }
        unlink(r);
    }

    Request review(String remote,boolean keep) {
        String id=state.getString("remote."+remote,null);
        String value=state.getString("review."+remote,null);
        if(id==null || value==null) return null;
        Request r=new Request("GET",remote,id,value,null,state.getString("base."+id,null));
        if(!keep) return ready(r) ? r : null;
        unlink(r);
        return null;
    }

    boolean ready(Request r) {
        if(!Objects.equals(r.value,db.getString(r.id,null))) return false;
        if(r.method.equals("GET") || r.method.equals("DELETE")) {
            return r.id.equals(state.getString("remote."+r.path,null)) &&
                r.base!=null && r.base.equals(state.getString("base."+r.id,null)) &&
                (r.value==null ? state.getBoolean("delete."+r.id,false) : shared(Task.decode(r.id,r.value)).equals(r.base));
        }
        return !r.path.equals("user") || state.edit().putString("new."+r.id,r.base).commit();
    }

    void accept(Request r,JSONObject response) throws JSONException {
        if(r.method.equals("DELETE")) {unlink(r);return;}
        if(r.method.equals("GET")) {
            if(!ready(r) || !r.path.equals(response.optString("id",response.optString("_id","")))) return;
            state.edit().remove("review."+r.path).remove("seen."+r.path).apply();
            if(!"todo".equals(response.optString("type")) || managed(response,"group") || managed(response,"challenge")
                    || response.optString("alias","").startsWith("stopwatch-")) return;
            String now=shared(read(r.id,response));
            if(r.value==null) {
                if(now.equals(r.base)) write=new Request("DELETE",r.path,r.id,null,null,r.base);
                else {conflicts++;state.edit().remove("delete."+r.id).apply();}
            } else if(!now.equals(r.base)) {
                Task local=Task.decode(r.id,r.value);
                Task t=Task.decode(r.id,now);
                db.edit().putString(r.id,t.edit(t.title,local.day).rank(local.priority).encode()).apply();
                state.edit().putString("base."+r.id,now).apply();
            }
            return;
        }
        SharedPreferences.Editor edit=state.edit();
        if(r.path.equals("user")) {
            if(!alias(r.id).equals(response.getString("alias"))) throw new JSONException("Unexpected alias");
            String remote=HabiticaApi.uuid(response.optString("id",response.optString("_id","")));
            edit.putString("remote."+remote,r.id).putBoolean("seen."+remote,true).remove("new."+r.id);
        }
        edit.putString("base."+r.id,r.base).apply();
    }
}
