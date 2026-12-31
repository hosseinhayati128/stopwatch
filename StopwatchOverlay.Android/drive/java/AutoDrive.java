package app.stopwatch.pocket;

import android.accounts.Account;
import android.app.*;
import android.content.*;
import android.os.*;
import com.google.android.gms.auth.api.identity.*;
import com.google.android.gms.common.api.Scope;
import com.google.android.gms.tasks.Tasks;
import java.util.*;
import java.util.concurrent.TimeUnit;

public final class AutoDrive extends Application implements SyncHost, SharedPreferences.OnSharedPreferenceChangeListener {
    private final Handler handler=new Handler(Looper.getMainLooper());
    private final Runnable run=this::start;
    private Profiles profiles;
    private SharedPreferences db,options;
    private boolean visible,manual,busy,dirty,applying;
    private volatile int generation;
    private String status="Pair a list using Drive first.";
    private static final int[] seconds={0,30,60,300,900};

    @Override public void onCreate() {
        super.onCreate();
        profiles=new Profiles(this);
        profiles.index.registerOnSharedPreferenceChangeListener(this);
    }

    @Override public void screen(boolean open) {
        visible=open;
        configure();
    }

    @Override public void bubbleChanged() { configure(); }

    void manual(boolean open) {
        manual=open;
        configure();
    }

    private int interval() { return profiles.index.getInt("autoSeconds",300); }

    @Override public void settings(Activity owner) {
        int index=0;
        for(int i=0;i<seconds.length;i++) if(seconds[i]==interval()) index=i;
        new AlertDialog.Builder(owner).setTitle("Drive auto-sync")
            .setSingleChoiceItems(new String[]{"Off","30 seconds","1 minute","5 minutes","15 minutes"},index,
                (dialog,i)->{profiles.index.edit().putInt("autoSeconds",seconds[i]).apply();dialog.dismiss();})
            .setNegativeButton("Close",null).show();
    }

    @Override public String status() { return status; }

    private void configure() {
        handler.removeCallbacks(run);
        generation++;
        if(db!=null) {
            db.unregisterOnSharedPreferenceChangeListener(this);
            options.unregisterOnSharedPreferenceChangeListener(this);
            db=null;
        }
        if(interval()==0) {status="Auto-sync off";return;}
        if(manual || !(visible || FloatingService.running)) return;
        String local=profiles.active();
        options=profiles.options(local);
        if(!options.contains("syncBase") || !options.contains("syncFile") || !options.contains("syncEmail")) {
            status="Sync once in Drive to enable automatic updates.";
            return;
        }
        db=profiles.records(local);
        db.registerOnSharedPreferenceChangeListener(this);
        options.registerOnSharedPreferenceChangeListener(this);
        status="Auto-sync after edits and every "+interval()+" seconds";
        schedule(2000);
    }

    @Override public void onSharedPreferenceChanged(SharedPreferences p,String key) {
        if(p==profiles.index) {
            if("active".equals(key) || "autoSeconds".equals(key)) configure();
        } else if(!applying && (p==db || "manual".equals(key) || "order".equals(key))) schedule(2000);
    }

    private void schedule(long delay) {
        handler.removeCallbacks(run);
        if(db!=null) handler.postDelayed(run,delay);
    }

    private void start() {
        if(db==null) return;
        if(busy) {dirty=true;return;}
        busy=true;
        int version=generation;
        String local=profiles.active(),target=options.getString("syncTarget",null);
        String file=options.getString("syncFile",null),email=options.getString("syncEmail",null);
        new Thread(()->{
            try {
                AuthorizationRequest auth=AuthorizationRequest.builder().setAccount(new Account(email,"com.google"))
                    .setRequestedScopes(Collections.singletonList(new Scope(DriveActivity.SCOPE))).build();
                AuthorizationResult grant=Tasks.await(Identity.getAuthorizationClient(this).authorize(auth),30,TimeUnit.SECONDS);
                if(grant.hasResolution()) {finish(version,null,"Open Drive to reconnect.");return;}
                DriveSync sync=new DriveSync(profiles,local,target,file,grant.getAccessToken(),email);
                boolean changed=sync.automatic();
                if(changed && version==generation) sync.upload();
                finish(version,changed ? sync : null,null);
            } catch(IllegalStateException e) {finish(version,null,"Check conflicting changes in Drive.");}
            catch(Exception e) {finish(version,null,"Sync delayed. Will retry.");}
        },"Drive sync").start();
    }

    private void finish(int version,DriveSync sync,String error) {
        handler.post(()->{
            busy=false;
            if(version==generation) {
                try {
                    applying=true;
                    if(sync!=null) sync.apply();
                    status=error!=null ? error : "Drive up to date";
                } catch(Exception e) {status="Sync delayed. Will retry.";}
                finally {applying=false;}
            }
            schedule(dirty || version!=generation ? 2000 : interval()*1000L);
            dirty=false;
        });
    }
}
