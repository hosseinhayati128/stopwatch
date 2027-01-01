package app.stopwatch.pocket;

import android.app.*;
import android.content.*;
import android.os.*;
import android.text.InputType;
import android.view.WindowManager;
import android.widget.*;
import java.util.*;
import org.json.*;

final class Habitica {
    private final Handler handler=new Handler(Looper.getMainLooper());
    private final Runnable tick=this::start;
    private final SharedPreferences state;
    private final Profiles profiles;
    private final Context app;
    private boolean awake,busy;
    private HabiticaSync historyScan;
    private HabiticaSync.Request pending;
    private String status="Waiting for sync";
    private long backoff=30000;

    private final SyncQueue queue;
    private long ticket;
    boolean connected() { return state.contains("token"); }

    Habitica(Context context,Profiles profiles,SyncQueue queue) {
        this.queue=queue;
        this.profiles=profiles;
        app=context.getApplicationContext();
        state=context.getSharedPreferences("habitica",0);
    }

    void screen(boolean visible) {
        awake=visible;
        if(!visible) {pending=null;historyScan=null;}
        schedule(1500);
    }

    void changed(String profile,String id,boolean created) {
        if(!profile.equals(state.getString("profile",null)) || !state.contains("token")) return;
        if(created && !state.contains("base."+id)) state.edit().putString("new."+id,"").apply();
        queue.mark("Habitica");
        schedule(2000);
    }

    private void schedule(long delay) {
        handler.removeCallbacks(tick);
        if(awake && !busy && state.contains("token"))
            handler.postDelayed(tick,Math.max(delay,state.getLong("next",0)-System.currentTimeMillis()));
    }

    private void start() {
        if(busy || !awake || !state.contains("token")) return;
        if(state.getLong("next",0)>System.currentTimeMillis()) {schedule(1000);return;}
        if(profiles.name(state.getString("profile",""))==null) {status="Linked profile missing";return;}
        boolean history=historyScan!=null;
        HabiticaSync sync=history ? historyScan : new HabiticaSync(profiles,state);
        historyScan=null;
        HabiticaSync.Request r=pending;
        pending=null;
        if(r!=null && !sync.ready(r)) {schedule(1000);return;}
        busy=true;
        ticket=queue.begin("Habitica");
        new Thread(()->{
            try {
                if(!state.edit().putLong("next",System.currentTimeMillis()+30000).commit()) throw new java.io.IOException();
                Object result=r==null ? HabiticaApi.call(app,state,"GET","user?type="+(history?"completedTodos":"todos"),null)
                        : HabiticaApi.call(app,state,r.method,r.path,r.body);
                handler.post(()->finish(sync,r,history,result));
            } catch(Exception ex) {
                handler.post(()->{
                    busy=false;
                    queue.finish("Habitica",ticket,false);
                    int code=ex instanceof HabiticaApi.Error ? ((HabiticaApi.Error)ex).status : 0;
                    if(code==401 || code==403) {
                        disconnect();
                        status="Access denied. Check your credentials.";
                        return;
                    }
                    if(r!=null && r.path.equals("user") && code==429) state.edit().putString("new."+r.id,"").apply();
                    status=code==429 ? "Rate limited. Will retry." : "Sync delayed. Check connection or task data.";
                    schedule(backoff);
                    backoff=Math.min(900000,backoff*2);
                });
            }
        },"Habitica sync").start();
    }

    private void disconnect() {
        handler.removeCallbacks(tick);
        pending=null;historyScan=null;
        SharedPreferences.Editor edit=state.edit();
        if(!state.getBoolean("verified",false)) edit.clear().putLong("next",state.getLong("next",0));
        else edit.remove("token");
        edit.apply();
        queue.forget("Habitica");
    }

    private void finish(HabiticaSync sync,HabiticaSync.Request r,boolean history,Object result) {
        busy=false;
        try {
            if(r!=null && r.method.equals("GET") && result==null) sync.verifiedMissing(r);
            else if(r!=null) sync.accept(r,(JSONObject)result);
            else {
                sync.merge((JSONArray)result,history);
                if(!state.getBoolean("verified",false)) state.edit().putBoolean("verified",true).apply();
            }
            backoff=30000;
            if(awake) {
                pending=sync.write;
                if(pending==null && sync.checkCompleted) historyScan=sync;
            }
            status=sync.conflicts>0 ? "Conflicting edits kept. Make both copies match to resume." :
                sync.missing>0 ? "Missing or uncertain links. No duplicate sent." :
                pending!=null || historyScan!=null ? "Sync in progress" : "Last contact "+java.text.DateFormat.getTimeInstance().format(new Date());
            queue.finish("Habitica",ticket,awake && r==null && pending==null && historyScan==null && sync.conflicts==0 && sync.missing==0);
            schedule(r!=null || pending!=null || historyScan!=null ? 30000 : 300000);
        } catch(Exception e) {queue.finish("Habitica",ticket,false);status="Could not read task data. Will retry.";schedule(300000);}
    }

    private void reviewTasks(Activity a,List<String> items) {
        if(items.size()==1) {review(a,items.get(0));return;}
        String[] names=new String[items.size()];
        for(int i=0;i<names.length;i++) {
            String value=state.getString("review."+items.get(i),null);
            names[i]=value==null ? "Already resolved" : Task.decode("",value).title;
        }
        new AlertDialog.Builder(a).setTitle("Review missing tasks")
                .setItems(names,(d,i)->review(a,items.get(i))).setNegativeButton("Close",null).show();
    }

    private void review(Activity a,String remote) {
        String value=state.getString("review."+remote,null);
        if(value==null) return;
        new AlertDialog.Builder(a).setTitle("Missing from Habitica")
            .setMessage(Task.decode("",value).title+"\n\nDelete from this profile after checking again? This can also affect linked Drive and Telegram copies.")
            .setNegativeButton("Later",null)
            .setNeutralButton("Keep local",(d,i)->decide(a,remote,true))
            .setPositiveButton("Delete",(d,i)->decide(a,remote,false)).show();
    }

    private void decide(Activity a,String remote,boolean keep) {
        if(busy || !state.contains("token")) {notice(a,"Wait for sync to finish");return;}
        HabiticaSync sync=new HabiticaSync(profiles,state);
        HabiticaSync.Request check=sync.review(remote,keep);
        if(check!=null) {pending=check;historyScan=null;schedule(0);notice(a,"Checking Habitica again before deletion");}
        else if(!keep) notice(a,"Task changed. Kept the local copy.");
    }

    private EditText field(Activity a,LinearLayout form,String hint,boolean secret) {
        EditText input=new EditText(a);
        input.setHint(hint);
        input.setSingleLine();
        input.setSaveEnabled(false);
        input.setInputType(InputType.TYPE_CLASS_TEXT | (secret ? InputType.TYPE_TEXT_VARIATION_PASSWORD : InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS));
        form.addView(input);
        return input;
    }

    void settings(Activity a) {
        String profile=profiles.active();
        String linked=state.getString("profile",profile);
        AlertDialog.Builder dialog=new AlertDialog.Builder(a).setTitle("Habitica · "+profiles.name(linked))
            .setNegativeButton("Close",null);
        if(state.contains("token")) {
            List<String> review=new ArrayList<>();
            for(String k:state.getAll().keySet()) if(k.startsWith("review.")) review.add(k.substring(7));
            dialog.setMessage((busy?"Checking Habitica…":status)+"\nSync runs while Pocket Tasks or the bubble is open. Allow 30 seconds between requests. Linked deletions sync both ways."+
                    (review.isEmpty() ? "" : "\n"+review.size()+" missing tasks need individual review."))
                .setPositiveButton(review.isEmpty() ? "Sync now" : "Review",(d,i)->{
                    if(!review.isEmpty()) reviewTasks(a,review);
                    else {schedule(0);notice(a,"Check queued");}
                })
                .setNeutralButton("Disconnect",(d,i)->{
                    if(busy) {notice(a,"Wait for the current request to finish");return;}
                    disconnect();
                    status="Disconnected. Saved links retained.";
                }).show();
            return;
        }
        LinearLayout form=new LinearLayout(a);
        form.setOrientation(LinearLayout.VERTICAL);
        int pad=(int)(20*a.getResources().getDisplayMetrics().density);
        form.setPadding(pad,0,pad,0);
        TextView info=new TextView(a);
        info.setText((state.contains("user")?status+"\n":"")+"Import open personal To-Dos. Send new Android and Telegram tasks. Linked edits, deletions, checklists and completion sync both ways, including Habitica scoring. Drive may share imported tasks with your other devices. Use one Android device per profile.");
        form.addView(info);
        EditText user=field(a,form,"Habitica User ID",false);
        user.setText(state.getString("user",""));
        EditText token=field(a,form,"Habitica API token",true);
        CheckBox existing=new CheckBox(a);
        existing.setText("Also send existing open Android tasks (may duplicate earlier copies)");
        form.addView(existing);
        ScrollView scroll=new ScrollView(a);
        scroll.addView(form);
        AlertDialog box=dialog.setView(scroll).setPositiveButton("Connect",null).create();
        box.getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE);
        box.show();
        box.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(v->{
            if(busy || !profiles.active().equals(profile)) {notice(a,"Reopen settings to connect");return;}
            String account;
            try {account=HabiticaApi.uuid(user.getText().toString().trim());}
            catch(Exception e){user.setError("Enter your full User ID");return;}
            if(!account.equals(state.getString("user",account)) || !linked.equals(profile)) {
                notice(a,"Reconnect the original account and profile to preserve task links.");return;
            }
            String secret=token.getText().toString().trim();
            if(!secret.matches("[!-~]{8,256}")) {token.setError("Enter your API token");return;}
            token.setText("");
            box.dismiss();
            boolean include=existing.isChecked();
            busy=true;
            new Thread(()->{
                try {
                    String encrypted=LocalSecret.protect("PocketHabitica",secret,true);
                    SharedPreferences.Editor edit=state.edit().putString("user",account).remove("client")
                        .putString("profile",profile).putString("token",encrypted);
                    if(include) for(Map.Entry<String,?> entry:profiles.records(profile).getAll().entrySet()) {
                        String id=entry.getKey();
                        if(!id.startsWith("pc-") && !id.startsWith("habitica-") && !state.contains("base."+id)
                                && !state.contains("new."+id) && !Task.decode(id,(String)entry.getValue()).done)
                            edit.putString("new."+id,"");
                    }
                    if(!edit.commit()) throw new java.io.IOException();
                    handler.post(()->{busy=false;status="Waiting for first check";schedule(0);notice(a,"Saved. Open Habitica again to check sync.");});
                } catch(Exception e) {handler.post(()->{busy=false;notice(a,"Could not protect Habitica settings");});}
            },"Save Habitica").start();
        });
    }

    private static void notice(Activity a,String text) {Toast.makeText(a,text,Toast.LENGTH_LONG).show();}
}
