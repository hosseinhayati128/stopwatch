package app.stopwatch.pocket;

import android.content.SharedPreferences;
import java.io.*;
import java.net.*;
import java.util.*;
import org.json.*;

class DriveSync {
    private final String id,target,file,token,local,email;
    private final Profiles profiles;
    private final SharedPreferences db,options;
    private String etag;
    private ProfileMerge before,remote,merged;
    private boolean first,background;
    private String originalTag;

    DriveSync(Profiles profiles,String local,String target,String file,String token,String email) {
        this.profiles=profiles;
        this.local=local;
        this.target=target;
        this.file=file;
        this.token=token;
        this.email=email;
        id=target.split("/")[1];
        db=profiles.records(local);
        options=profiles.options(local);
    }

    private ProfileMerge read(JSONObject json) throws Exception {
        if(!id.equals(json.getString("id")) || json.getInt("version")!=1) throw new IOException();
        Map<String,String> tasks=new HashMap<>();
        JSONObject map=json.getJSONObject("tasks");
        for(Iterator<String> keys=map.keys();keys.hasNext();) {
            String k=keys.next();
            String value=map.getString(k);
            if(!k.matches("[A-Za-z0-9_-]{1,128}") || !Task.decode(k,value).encode().equals(value)) throw new IOException();
            tasks.put(k,value);
        }
        return new ProfileMerge(id,"",tasks,json.getBoolean("manual"),json.getString("order"));
    }

    private String encode(ProfileMerge state) throws Exception {
        return new JSONObject().put("version",1).put("id",id).put("tasks",new JSONObject(state.tasks))
            .put("manual",state.manual).put("order",state.order).toString();
    }

    private ProfileMerge current() {
        Map<String,String> tasks=new HashMap<>();
        for(Map.Entry<String,?> item:db.getAll().entrySet()) tasks.put(item.getKey(),(String)item.getValue());
        return new ProfileMerge(id,"",tasks,options.getBoolean("manual",false),options.getString("order",""));
    }

    private static boolean same(ProfileMerge a,ProfileMerge b) {
        return a.manual==b.manual && a.order.equals(b.order) && a.tasks.equals(b.tasks);
    }

    JSONObject request(String query,String body) throws Exception {
        String path=(body==null ? "" : "upload/")+"drive/v2/files/"+file+"?"+query;
        HttpURLConnection c=(HttpURLConnection)new URL("https://www.googleapis.com/"+path).openConnection();
        try {
            c.setInstanceFollowRedirects(false);
            c.setConnectTimeout(15000);
            c.setReadTimeout(30000);
            c.setUseCaches(false);
            c.setRequestProperty("Authorization","Bearer "+token);
            if(body!=null) {
                c.setRequestMethod("PUT");
                c.setRequestProperty("If-Match",etag);
                c.setRequestProperty("Content-Type","application/json; charset=UTF-8");
                c.setDoOutput(true);
                byte[] data=body.getBytes("UTF-8");
                c.setFixedLengthStreamingMode(data.length);
                try(OutputStream out=c.getOutputStream()){out.write(data);}
            }
            if(c.getResponseCode()==412) throw new IllegalStateException();
            if(c.getResponseCode()!=200) throw new IOException();
            try(BufferedReader r=new BufferedReader(new InputStreamReader(c.getInputStream(),"UTF-8"))) {
                StringBuilder text=new StringBuilder();
                String line;
                while((line=r.readLine())!=null) text.append(line);
                return new JSONObject(text.toString());
            }
        } finally { c.disconnect(); }
    }

    boolean automatic() throws Exception {
        if(!options.contains("syncBase") || !target.equals(options.getString("syncTarget",null))) throw new IllegalStateException();
        background=true;
        originalTag=options.getString("syncTag",null);
        preview();
        if(first || (!read(new JSONObject(options.getString("syncBase",""))).tasks.isEmpty() &&
            (before.tasks.isEmpty() || remote.tasks.isEmpty() || merged.tasks.isEmpty()))) throw new IllegalStateException();
        return !same(before,merged) || !same(remote,merged) || !etag.equals(options.getString("syncTag",null));
    }

    String preview() throws Exception {
        if(!target.equals(options.getString("syncTarget",target))) throw new IllegalStateException();
        before=current();
        String saved=options.getString("syncBase",null);
        first=saved==null;
        ProfileMerge empty=new ProfileMerge(id,"",new HashMap<>(),false,"");
        ProfileMerge base=first ? empty : read(new JSONObject(saved));
        JSONObject meta=request("fields=etag,fileSize,labels(trashed)",null);
        if(meta.getJSONObject("labels").getBoolean("trashed")) throw new IOException();
        etag=meta.getString("etag");
        if(meta.getLong("fileSize")==0) {
            if(!first) throw new IOException();
            remote=empty;
        } else remote=!first && etag.equals(options.getString("syncTag",null)) ? base : read(request("alt=media",null));
        merged=ProfileMerge.merge(base,before,remote);
        int removed=0;
        for(String k:before.tasks.keySet()) if(!merged.tasks.containsKey(k)) removed++;
        int deleted=0;
        for(String k:remote.tasks.keySet()) if(!merged.tasks.containsKey(k)) deleted++;
        return "Tablet "+before.tasks.size()+" · Drive "+remote.tasks.size()+" · Result "+merged.tasks.size()+
            "\nRemoved from tablet "+removed+" · Removed from Drive "+deleted+
            (first ? "\nFirst sync keeps distinct tasks, even if titles match." : "");
    }

    private void check() {
        boolean valid=background ? SyncQueue.paired(options) && profiles.name(local)!=null
            && target.equals(options.getString("syncTarget",null)) && file.equals(options.getString("syncFile",null))
            && email.equals(options.getString("syncEmail",null)) && Objects.equals(originalTag,options.getString("syncTag",null))
            : local.equals(profiles.active());
        if(!valid || !same(current(),before)) throw new IllegalStateException();
    }

    void upload() throws Exception {
        check();
        if(!same(remote,merged) || first && remote.tasks.isEmpty())
            etag=request("uploadType=media&fields=etag",encode(merged)).getString("etag");
        else if(!etag.equals(request("fields=etag",null).getString("etag"))) throw new IllegalStateException();
    }

    void apply() throws Exception {
        check();
        String snapshot=encode(merged);
        if(!before.tasks.equals(merged.tasks)) {
            SharedPreferences.Editor editor=db.edit();
            for(String k:before.tasks.keySet()) if(!merged.tasks.containsKey(k)) editor.remove(k);
            for(Map.Entry<String,String> e:merged.tasks.entrySet())
                if(!e.getValue().equals(before.tasks.get(e.getKey()))) editor.putString(e.getKey(),e.getValue());
            if(!editor.commit()) throw new IOException();
        }
        if(!options.edit().putBoolean("manual",merged.manual).putString("order",merged.order)
            .putString("syncEmail",email).putString("syncFile",file).putString("syncTag",etag)
            .putString("syncTarget",target).putString("syncBase",snapshot).commit()) throw new IOException();
        profiles.index.edit().putString("drive."+local,target).apply();
    }
}
