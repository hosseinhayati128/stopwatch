package app.stopwatch.pocket;

import android.app.*;
import android.content.*;
import android.os.*;
import android.text.InputType;
import android.widget.*;
import java.io.*;
import java.util.*;
import org.json.*;

// One update cursor per bot. Only the Android device that created a link edits it.
final class Telegram {
    private final Profiles profiles;
    private final Context app;
    private final SharedPreferences state;
    private final Handler handler=new Handler(Looper.getMainLooper());
    private final Runnable poll=this::start;
    private boolean awake;
    private volatile boolean busy;
    private volatile String status="Waiting for messages";
    private volatile long retryAt;

    private final SyncQueue queue;
    boolean connected() { return state.contains("token"); }

    Telegram(Context context,Profiles profiles,SyncQueue queue) {
        this.queue=queue;
        this.profiles=profiles;
        app=context.getApplicationContext();
        state=context.getSharedPreferences("telegram",0);
    }

    void screen(boolean open) {
        awake=open;
        schedule(1000);
    }

    private void schedule(long delay) {
        handler.removeCallbacks(poll);
        if(awake && !busy && state.contains("token"))
            handler.postDelayed(poll,Math.max(delay,retryAt-SystemClock.elapsedRealtime()));
    }

    void changed(String profile,String id,boolean created) {
        if(!state.contains("route."+profile)) return;
        if(created) state.edit().putString("out."+profile+"."+id,"0").apply();
        queue.mark("Telegram");
        if(!busy) schedule(1500);
    }

    private void start() {
        if(busy || !awake || !state.contains("token")) return;
        busy=true;
        long ticket=queue.begin("Telegram");
        new Thread(()->{
            long delay=30000;
            try {
                TelegramApi api=new TelegramApi(LocalSecret.protect("PocketTelegram",state.getString("token",""),false));
                JSONArray batch=(JSONArray)api.call("getUpdates",new JSONObject()
                    .put("offset",state.getLong("offset",0)).put("limit",10).put("timeout",0)
                    .put("allowed_updates",new JSONArray().put("message")));
                for(int i=0;i<batch.length();i++) receive(batch.getJSONObject(i));
                if(batch.length()==10) delay=1000;
                int count=0;
                status="Connected";
                for(Map.Entry<String,?> entry:state.getAll().entrySet()) {
                    String key=entry.getKey();
                    if(!key.startsWith("out.")) continue;
                    try {
                        if(send(api,key,(String)entry.getValue()) && ++count>=4) {delay=3000;break;}
                    } catch(TelegramApi.Failure e) {
                        if(e.code!=400 && e.code!=403) throw e;
                        status="A message could not be updated. Check bot permissions or message age.";
                    }
                }
            } catch(TelegramApi.Failure e) {
                status=e.code==409 ? "Another app is reading this bot." :
                    e.code==401 ? "Invalid bot token" : "Telegram unavailable. Will retry.";
                delay=Math.max(30000L,e.delay*1000L);
                if(e.delay>0) retryAt=SystemClock.elapsedRealtime()+delay;
            } catch(Exception e) {status="Connection delayed. Will retry.";}
            finally {
                long wait=delay;
                handler.post(()->{
                    busy=false;
                    queue.finish("Telegram",ticket,wait==30000 && "Connected".equals(status));
                    schedule(wait);
                });
            }
        },"Pocket Telegram").start();
    }

    void receive(JSONObject update) throws Exception {
        long number=update.getLong("update_id");
        if(number<state.getLong("offset",0)) return;
        SharedPreferences.Editor edit=state.edit().putLong("offset",number+1);
        JSONObject msg=update.optJSONObject("message");
        if(msg!=null && msg.has("text") && msg.has("from") && !msg.has("sender_chat") && !msg.has("forward_origin")
                && !msg.getJSONObject("from").optBoolean("is_bot")) {
            long sender=msg.getJSONObject("from").getLong("id");
            JSONObject chat=msg.getJSONObject("chat");
            long id=chat.getLong("id");
            boolean direct="private".equals(chat.optString("type")) && id==sender;
            long topic=msg.optBoolean("is_topic_message") ? msg.optLong("message_thread_id") : 0;
            String route=id+":"+topic;
            String text=msg.getString("text").trim();
            String suffix="@"+state.getString("bot","");
            int space=text.indexOf(' ');
            String command=space<0 ? text : text.substring(0,space);
            if(command.endsWith(suffix)) command=command.substring(0,command.length()-suffix.length());
            String rest=space<0 ? "" : text.substring(space+1).trim();
            String pending=state.getString("pair",null);
            long owner=state.getLong("owner",0);
            boolean matches=pending!=null && profiles.name(pending)!=null && !rest.isEmpty()
                    && rest.equals(state.getString("code",null)) && System.currentTimeMillis()<state.getLong("expires",0);
            if(direct && owner==0 && matches && command.equals("/start")) {
                edit.putLong("owner",sender).putString("inbox",pending).putString("route."+pending,route).remove("pair").remove("code");
            } else if(owner==sender && owner>0) {
                if(!direct && matches && command.equals("/link") && id<0 && destination(route)==null
                        && !state.contains("route."+pending)) {
                    edit.putString("route."+pending,route).remove("pair").remove("code");
                } else {
                    String profile=direct ? state.getString("inbox",null) : destination(route);
                    String title=command.equals("/todo") ? rest : direct && !text.startsWith("/") ? text : "";
                    if(profile!=null && profiles.name(profile)!=null && !title.isEmpty()) {
                        String taskId=msg.getLong("date")+"000-"+UUID.nameUUIDFromBytes(
                                (state.getString("bot","")+":"+number).getBytes("UTF-8"));
                        SharedPreferences db=profiles.records(profile);
                        if(!db.contains(taskId)) {
                            if(!db.edit().putString(taskId,new Task(taskId,title,"",false).encode()).commit())
                                throw new IOException();
                            Profiles.front(profiles.options(profile),taskId,true);
                            if(app instanceof SyncHost) handler.post(()->((SyncHost)app).telegramTask(profile,taskId));
                        }
                        edit.putString("out."+profile+"."+taskId,"0");
                    }
                }
            }
        }
        if(!edit.commit()) throw new IOException();
    }

    private String destination(String route) {
        for(String profile:profiles.ids()) if(route.equals(state.getString("route."+profile,null))) return profile;
        return null;
    }
    boolean send(TelegramApi api,String key,String link) throws Exception {
        String[] parts=key.split("\\.",3);
        String profile=parts[1],id=parts[2];
        if(profiles.name(profile)==null) return false;
        String[] route=state.getString("route."+profile,"").split(":");
        String value=profiles.records(profile).getString(id,null);
        String[] saved=link.split(":");
        long message=Long.parseLong(saved[0]);
        JSONObject body=new JSONObject().put("chat_id",Long.parseLong(route[0]));
        if(message!=0) body.put("message_id",message);
        if(value==null) {
            if(message!=0) api.call("deleteMessage",body);
            state.edit().remove(key).commit();
            return message!=0;
        }
        String hash=android.util.Base64.encodeToString(java.security.MessageDigest.getInstance("SHA-256")
                .digest(value.getBytes("UTF-8")),2);
        if(saved.length==2 && hash.equals(saved[1])) return false;
        Task task=Task.decode(id,value);
        StringBuilder text=new StringBuilder(task.title);
        for(Task.Step step:task.steps) text.append(step.done ? "\n☑ " : "\n☐ ").append(step.text);
        if(text.length()>4096) {
            int end=4095;
            if(Character.isHighSurrogate(text.charAt(end-1))) end--;
            text.setLength(end);
            text.append("…");
        }
        body.put("text",text.toString()).put("link_preview_options",new JSONObject().put("is_disabled",true));
        JSONArray entities=new JSONArray();
        if(task.done) entities.put(new JSONObject().put("type","strikethrough").put("offset",0).put("length",text.length()));
        body.put("entities",entities);
        if(message==0) {
            if(!route[1].equals("0")) body.put("message_thread_id",Long.parseLong(route[1]));
            message=((JSONObject)api.call("sendMessage",body)).getLong("message_id");
        } else api.call("editMessageText",body);
        if(!state.edit().putString(key,message+":"+hash).commit()) throw new IOException();
        return true;
    }

    void settings(Activity a) {
        String profile=profiles.active();
        AlertDialog.Builder dialog=new AlertDialog.Builder(a).setTitle("Telegram · "+profiles.name(profile))
                .setNegativeButton("Close",null);
        if(!state.contains("token")) {
            EditText token=new EditText(a);
            token.setHint("Bot token from @BotFather");
            token.setSingleLine();
            token.setInputType(InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_VARIATION_PASSWORD);
            token.setSaveEnabled(false);
            dialog.setMessage("Use a bot only this tablet reads. Other readers may miss messages. New tasks will go to your paired chat. Existing tasks stay private.")
                .setView(token).setPositiveButton("Connect",(d,i)->{
                    if(busy) {notice(a,"Try again in a moment");return;}
                    String secret=token.getText().toString().trim();
                    token.setText("");
                    busy=true;
                    new Thread(()->{
                        try {
                            TelegramApi api=new TelegramApi(secret);
                            String name=((JSONObject)api.call("getMe",new JSONObject())).getString("username");
                            if(!((JSONObject)api.call("getWebhookInfo",new JSONObject())).getString("url").isEmpty()) {
                                handler.post(()->notice(a,"This bot has a webhook. Use a separate bot."));
                                return;
                            }
                            String encrypted=LocalSecret.protect("PocketTelegram",secret,true);
                            handler.post(()->{
                                if(a.isDestroyed() || a.isFinishing() || !profile.equals(profiles.active())) return;
                                state.edit().putString("token",encrypted).putString("bot",name).apply();
                                pair(a,profile);
                            });
                        } catch(Exception ex) {handler.post(()->notice(a,"Check the bot token and connection."));}
                        finally {handler.post(()->{busy=false;schedule(1000);});}
                    },"Check Telegram").start();
                });
        } else {
            String name="@"+state.getString("bot","");
            boolean owner=state.contains("owner");
            boolean linked=state.contains("route."+profile);
            String info=linked ? profile.equals(state.getString("inbox",null)) ?
                    "Private chat · Send text to create tasks." : "Group · Send /todo"+name+" followed by your task in the linked topic."
                    : owner ? "Link a group topic for this profile." : "Pair your private chat first.";
            dialog.setMessage(name+"\n"+info+"\n"+status+"\nChecks every 30 seconds while the app or bubble is open.")
                .setNeutralButton("Disconnect",(d,i)->new AlertDialog.Builder(a).setTitle("Disconnect all profiles?")
                    .setMessage("Tasks and Telegram messages stay. Pending updates and message links will be forgotten.")
                    .setNegativeButton("Cancel",null).setPositiveButton("Disconnect",(x,y)->{
                        if(busy) {notice(a,"Sync in progress. Try again shortly.");return;}
                        handler.removeCallbacks(poll);
                        state.edit().clear().apply();
                        queue.forget("Telegram");
                        status="Waiting for messages";
                        retryAt=0;
                    }).show());
            if(linked) dialog.setPositiveButton("Sync now",(d,i)->schedule(0));
            else dialog.setPositiveButton(owner ? "Link topic" : "Pair chat",(d,i)->pair(a,profile));
        }
        dialog.show();
    }

    private void pair(Activity a,String profile) {
        String code=UUID.randomUUID().toString().replace("-","").substring(0,12);
        boolean group=state.contains("owner");
        String bot="@"+state.getString("bot","");
        state.edit().putString("pair",profile).putString("code",code)
                .putLong("expires",System.currentTimeMillis()+600000).apply();
        String command=(group ? "/link"+bot : "/start")+" "+code;
        AlertDialog link=new AlertDialog.Builder(a).setTitle("Link "+profiles.name(profile))
            .setMessage((group ? "Add "+bot+" to the group. Everyone in the chosen topic will see new tasks. Send there:" :
                "Send this privately to "+bot+". Keep the code secret.")+"\n\n"+command+
                "\n\nValid for 10 minutes. Come back and tap Check, then reopen Telegram settings to confirm.")
            .setNeutralButton("Copy command",null)
            .setNegativeButton("Cancel",(d,i)->state.edit().remove("pair").remove("code").apply())
            .setPositiveButton("Check",(d,i)->schedule(0)).show();
        link.getButton(AlertDialog.BUTTON_NEUTRAL).setOnClickListener(v->{
            ClipData clip=ClipData.newPlainText("Pairing command",command);
            if(Build.VERSION.SDK_INT>=24) {
                PersistableBundle extras=new PersistableBundle();
                extras.putBoolean("android.content.extra.IS_SENSITIVE",true);
                clip.getDescription().setExtras(extras);
            }
            a.getSystemService(ClipboardManager.class).setPrimaryClip(clip);
        });
    }

    private static void notice(Activity a,String text) {Toast.makeText(a,text,Toast.LENGTH_LONG).show();}
}
