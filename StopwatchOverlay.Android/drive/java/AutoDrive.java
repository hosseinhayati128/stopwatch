package app.stopwatch.pocket;

import android.accounts.Account;
import android.app.*;
import android.content.*;
import android.os.*;
import android.net.*;
import com.google.android.gms.auth.api.identity.*;
import com.google.android.gms.common.api.Scope;
import com.google.android.gms.tasks.Tasks;
import java.util.*;
import java.util.concurrent.TimeUnit;

public final class AutoDrive extends Application implements SyncHost, SharedPreferences.OnSharedPreferenceChangeListener {
    private final Handler handler=new Handler(Looper.getMainLooper());
    private final Runnable run=this::start;
    private Profiles profiles;
    private Telegram bot;
    private Habitica habitica;
    private SyncQueue queue;
    private final Map<SharedPreferences,String> watched=new LinkedHashMap<>();
    private final ArrayDeque<String> remaining=new ArrayDeque<>();
    private boolean visible,manual,busy,dirty,applying,listening;
    private String problem;
    private final ConnectivityManager.NetworkCallback callback=new ConnectivityManager.NetworkCallback() {
        @Override public void onAvailable(Network n) { handler.post(AutoDrive.this::connection); }
        @Override public void onLost(Network n) { handler.post(AutoDrive.this::connection); }
        @Override public void onCapabilitiesChanged(Network n,NetworkCapabilities caps) {
            handler.post(AutoDrive.this::connection);
        }
    };
    private final NetworkRequest transport=new NetworkRequest.Builder()
        .addCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
        .addCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN).build();
    private volatile int generation;
    private String status="Pair a list using Drive first.";
    private static final int[] seconds={0,30,60,300,900};

    @Override public void onCreate() {
        super.onCreate();
        profiles=new Profiles(this);
        queue=new SyncQueue(this);
        habitica=new Habitica(this,profiles,queue);
        bot=new Telegram(this,profiles,queue);
        profiles.index.registerOnSharedPreferenceChangeListener(this);
    }

    @Override public void telegram(Activity owner) { bot.settings(owner); }
    @Override public void habitica(Activity owner) { habitica.settings(owner); }
    @Override public void telegramTask(String profile,String id) { habitica.changed(profile,id,true); }
    @Override public void taskChanged(String profile,String id,boolean created) {
        bot.changed(profile,id,created);
        habitica.changed(profile,id,created);
    }


    @Override public void screen(boolean open) {
        visible=open;
        bubbleChanged();
    }

    @Override public void bubbleChanged() {
        boolean open=visible || FloatingService.running;
        if(open==listening) return;
        listening=open;
        ConnectivityManager cm=(ConnectivityManager)getSystemService(CONNECTIVITY_SERVICE);
        if(open) cm.registerNetworkCallback(transport,callback);
        else cm.unregisterNetworkCallback(callback);
        connection();
        configure();
    }

    // A VPN can remain validated after the tablet loses its last physical connection.
    private boolean hasTransport(ConnectivityManager cm) {
        for(Network n:cm.getAllNetworks()) {
            NetworkCapabilities caps=cm.getNetworkCapabilities(n);
            if(caps!=null && caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_NOT_VPN)
                    && caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)) return true;
        }
        return false;
    }

    private void connection() {
        ConnectivityManager cm=(ConnectivityManager)getSystemService(CONNECTIVITY_SERVICE);
        NetworkCapabilities caps=listening ? cm.getNetworkCapabilities(cm.getActiveNetwork()) : null;
        boolean online=caps!=null && caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_INTERNET)
            && (caps.hasTransport(NetworkCapabilities.TRANSPORT_VPN) ? hasTransport(cm)
                : caps.hasCapability(NetworkCapabilities.NET_CAPABILITY_VALIDATED));
        if(!queue.connection(online)) return;
        remaining.clear();
        bot.screen(online);
        habitica.screen(online);
        schedule(500);
    }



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

    @Override public void observe(Runnable update,boolean add) {
        if(add) queue.listeners.add(update); else queue.listeners.remove(update);
    }

    @Override public String summary() {
        List<String> keys=new ArrayList<>();
        if(bot.connected()) keys.add("Telegram");
        if(habitica.connected()) keys.add("Habitica");
        for(String id:watched.values()) if(!keys.contains("Drive."+id)) keys.add("Drive."+id);
        return queue.summary(keys);
    }

    private void configure() {
        handler.removeCallbacks(run);
        generation++;
        remaining.clear();
        for(SharedPreferences p:watched.keySet()) p.unregisterOnSharedPreferenceChangeListener(this);
        watched.clear();
        if(!manual && listening && interval()!=0) {
            for(String id:profiles.ids()) {
                SharedPreferences options=profiles.options(id);
                if(!SyncQueue.paired(options)) continue;
                watched.put(profiles.records(id),id);
                watched.put(options,id);
            }
            for(SharedPreferences p:watched.keySet()) p.registerOnSharedPreferenceChangeListener(this);
        }
        status=interval()==0 ? "Auto-sync off" : watched.isEmpty() ? "Sync once in Drive to enable automatic updates." :
            "Auto-sync after edits and every "+interval()+" seconds";
        queue.notifyViews();
        schedule(1000);
    }

    @Override public void onSharedPreferenceChanged(SharedPreferences p,String key) {
        if(p==profiles.index) {
            if(key!=null && ("autoSeconds".equals(key) || key.startsWith("name.") || key.startsWith("drive."))) configure();
            return;
        }
        String id=watched.get(p);
        if(applying || id==null || (p!=profiles.records(id) && !"manual".equals(key) && !"order".equals(key))) return;
        queue.mark("Drive."+id);
        if(busy || !remaining.isEmpty()) dirty=true;
        else schedule(2000);
    }

    private void schedule(long delay) {
        handler.removeCallbacks(run);
        if(queue.online() && !watched.isEmpty()) handler.postDelayed(run,delay);
    }

    private void start() {
        if(!queue.online() || watched.isEmpty()) return;
        if(busy) {dirty=true;return;}
        if(remaining.isEmpty()) {
            remaining.addAll(queue.batch(watched.values()));
            problem=null;
        }
        busy=true;
        int version=generation;
        String local=remaining.removeFirst();
        long ticket=queue.begin("Drive."+local);
        SharedPreferences options=profiles.options(local);
        String target=options.getString("syncTarget",null);
        String file=options.getString("syncFile",null),email=options.getString("syncEmail",null);
        new Thread(()->{
            try {
                AuthorizationRequest auth=AuthorizationRequest.builder().setAccount(new Account(email,"com.google"))
                    .setRequestedScopes(Collections.singletonList(new Scope(DriveActivity.SCOPE))).build();
                AuthorizationResult grant=Tasks.await(Identity.getAuthorizationClient(this).authorize(auth),30,TimeUnit.SECONDS);
                if(grant.hasResolution()) {finish(version,local,ticket,null,"Open Drive to reconnect.");return;}
                DriveSync sync=new DriveSync(profiles,local,target,file,grant.getAccessToken(),email);
                boolean changed=sync.automatic();
                if(changed && version==generation) sync.upload();
                finish(version,local,ticket,changed ? sync : null,null);
            } catch(IllegalStateException e) {finish(version,local,ticket,null,"Check conflicting changes in Drive.");}
            catch(Exception e) {finish(version,local,ticket,null,"Sync delayed. Will retry.");}
        },"Drive sync").start();
    }

    private void finish(int version,String local,long ticket,DriveSync sync,String error) {
        handler.post(()->{
            busy=false;
            boolean ok=false;
            if(version==generation) {
                try {
                    applying=true;
                    if(sync!=null) sync.apply();
                    if(error!=null) problem=profiles.name(local)+" · "+error;
                    ok=error==null;
                } catch(Exception e) {problem="Sync delayed. Will retry.";}
                finally {applying=false;}
                status=problem!=null ? problem : "Drive up to date";
            }
            queue.finish("Drive."+local,ticket,ok);
            if(!remaining.isEmpty()) schedule(0);
            else {
                schedule(dirty || version!=generation ? 2000 : interval()*1000L);
                dirty=false;
            }
        });
    }
}