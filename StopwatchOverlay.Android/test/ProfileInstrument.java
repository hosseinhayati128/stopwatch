package app.stopwatch.pocket;

import android.app.Instrumentation;
import android.graphics.Bitmap;
import android.graphics.Canvas;
import org.json.JSONObject;
import org.json.JSONArray;
import android.content.Context;
import android.os.Bundle;
import android.view.View;
import android.widget.*;

public final class ProfileInstrument extends Instrumentation {
    @Override public void onCreate(Bundle args) { start(); }

    private void check(boolean ok) {
        if(!ok) throw new AssertionError("Unexpected profile state");
    }

    private void measure(View v,int width,int heightMode) {
        v.measure(View.MeasureSpec.makeMeasureSpec(width,View.MeasureSpec.EXACTLY),heightMode);
        v.layout(0,0,width,v.getMeasuredHeight());
    }

    private void checkFloating(Context c,Task task) throws Exception {
        Profiles profiles=new Profiles(c);
        profiles.records(profiles.active()).edit().putString(task.id,task.encode()).commit();
        c.getSharedPreferences("appearance",0).edit().putInt("theme",Nika.PIXEL).commit();
        TaskPanel panel=new TaskPanel(c,new FloatingService());
        java.lang.reflect.Method bind=TaskPanel.class.getDeclaredMethod("bindProfile");
        bind.setAccessible(true);
        bind.invoke(panel);
        measure(panel,490,View.MeasureSpec.makeMeasureSpec(640,View.MeasureSpec.EXACTLY));
        FrameLayout content=(FrameLayout)panel.getChildAt(2);
        ListView list=(ListView)content.getChildAt(1);
        ListAdapter adapter=list.getAdapter();
        int position=0;
        while(!((Task)adapter.getItem(position)).id.equals(task.id)) position++;
        LinearLayout row=(LinearLayout)adapter.getView(position,null,list);
        measure(row,440,0);
        LinearLayout lines=(LinearLayout)row.getChildAt(2);
        TextView title=(TextView)lines.getChildAt(0);
        check(title.getLineCount()==3 && row.getBackground() instanceof Nika.Frame);
        check(lines.performClick());
        adapter.getView(position,row,list);
        measure(row,440,0);
        check(!panel.editing() && content.getVisibility()==View.VISIBLE && row.getBackground() instanceof Nika.Frame);
        check(title.getLineCount()>40 && title.getLayout().getLineEnd(title.getLineCount()-1)==task.title.length());
        check(lines.isLongClickable());
        lines.performClick();
        adapter.getView(position,row,list);
        measure(row,440,0);
        check(title.getLineCount()==3 && title.getEllipsize()!=null);
        row.getChildAt(3).performClick();
        LinearLayout step=(LinearLayout)adapter.getView(position+2,null,list);
        measure(step,440,0);
        TextView text=(TextView)step.getChildAt(1);
        text.performClick();
        adapter.getView(position+2,step,list);
        measure(step,440,0);
        check(text.getLineCount()>40 && text.getEllipsize()==null && !panel.editing());
        LinearLayout tools=(LinearLayout)adapter.getView(position+1,null,list);
        TextView pin=(TextView)tools.getChildAt(3);
        check("Pin".contentEquals(pin.getText()) && pin.performClick());
        check(((Task)adapter.getItem(0)).id.equals(task.id));
        adapter.getView(1,tools,list);
        check("Unpin".contentEquals(pin.getText()) && pin.performClick());
        check(!profiles.options(profiles.active()).contains("pins"));
        profiles.index.registerOnSharedPreferenceChangeListener(panel);
        LinearLayout toolbar=(LinearLayout)panel.getChildAt(0);
        ImageView logo=(ImageView)toolbar.getChildAt(0);
        check(logo.isClickable() && logo.getDrawable()!=null && logo.getVisibility()==View.VISIBLE);
        TextView header=(TextView)toolbar.getChildAt(1);
        String original=profiles.active();
        for(int target:new int[]{1,0}) {
            check(header.performClick());
            ScrollView picker=(ScrollView)panel.getChildAt(panel.getChildCount()-2);
            LinearLayout menu=(LinearLayout)picker.getChildAt(0);
            check(menu.getChildCount()==3 && menu.getChildAt(2-target).isSelected());
            TextView choice=(TextView)menu.getChildAt(target+1);
            check(choice.performClick());
            check(profiles.active().equals(profiles.ids().get(target)));
            check(header.getText().toString().startsWith(choice.getText().toString()));
            check(content.getVisibility()==View.VISIBLE && adapter.getCount()==2-target);
        }
        check(original.equals(profiles.active()) && header.performClick() && panel.closePicker());
        profiles.index.unregisterOnSharedPreferenceChangeListener(panel);
        java.lang.reflect.Method store=TaskPanel.class.getDeclaredMethod("store",Task.class);
        store.setAccessible(true);
        Task fresh=new Task("001","New on Android","",false);
        store.invoke(panel,fresh);
        check(((Task)adapter.getItem(0)).id.equals(fresh.id));
        store.invoke(panel,fresh.toggle());
        check(!((Task)adapter.getItem(0)).id.equals(fresh.id));
    }

    private void checkReader(Context c) throws Exception {
        StringBuilder sample=new StringBuilder();
        for(int i=0;i<45;i++) sample.append("Long task • بررسی متن ").append(i).append("\n");
        String full=sample.append("Last line").toString();
        Task task=new Task("sample",full,"",false).changeStep(0,new Task.Step(full+" step",false));
        int exact=View.MeasureSpec.EXACTLY;
        TaskPanel panel=new TaskPanel(c,null);
        TextView title=new TextView(c);
        title.setLayoutParams(new LinearLayout.LayoutParams(220,-2));
        title.setMaxLines(3);
        title.setEllipsize(android.text.TextUtils.TruncateAt.END);
        for(int index=-1;index<=0;index++) {
            String value=index<0 ? task.title : task.steps.get(0).text;
            title.setText(value);
            title.measure(View.MeasureSpec.makeMeasureSpec(220,exact),0);
            title.layout(0,0,220,title.getMeasuredHeight());
            panel.openText(title,task,index);
            check(!panel.editing());
            panel.measure(View.MeasureSpec.makeMeasureSpec(450,exact),View.MeasureSpec.makeMeasureSpec(580,exact));
            panel.layout(0,0,450,580);
            ScrollView scroll=(ScrollView)panel.getChildAt(panel.getChildCount()-2);
            TextView text=(TextView)((LinearLayout)scroll.getChildAt(0)).getChildAt(1);
            scroll.scrollTo(0,scroll.getChildAt(0).getHeight());
            check(scroll.getScrollY()>0 && value.contentEquals(text.getText()));
            check(text.getLayout().getLineEnd(text.getLineCount()-1)==value.length());
            check(text.getBottom()<=scroll.getScrollY()+scroll.getHeight());
            check(panel.closePicker());
        }
        checkFloating(c,task);
    }

    private org.json.JSONObject update(int n,long sender,long chat,int thread,String text) throws Exception {
        return new org.json.JSONObject().put("update_id",n).put("message",new org.json.JSONObject()
            .put("date",1700000000).put("text",text).put("from",new org.json.JSONObject().put("id",sender))
            .put("chat",new org.json.JSONObject().put("id",chat).put("type",chat<0?"supergroup":"private"))
            .put("is_topic_message",thread>0).put("message_thread_id",thread));
    }

    private void checkBot(Context c,Profiles p,String home,String work) throws Exception {
        String secret="test-value";
        String cipher=LocalSecret.protect("PocketTelegram",secret,true);
        check(!cipher.contains(secret) && LocalSecret.protect("PocketTelegram",cipher,false).equals(secret));
        Telegram bot=new Telegram(c,p,new SyncQueue(c));
        android.content.SharedPreferences s=c.getSharedPreferences("telegram",0);
        s.edit().clear().putString("pair",home).putString("bot","DemoBot").putString("code","abc")
            .putLong("expires",System.currentTimeMillis()+60000).commit();
        bot.receive(update(1,7,7,0,"/start abc"));
        bot.receive(update(2,7,7,0,"hello"));
        bot.receive(update(2,7,7,0,"hello"));
        bot.receive(update(3,8,8,0,"ignored"));
        check(p.records(home).getAll().size()==2);
        String front=p.options(home).getString("front","");
        check(front.endsWith(",") && front.indexOf(',')==front.length()-1);
        check(Task.select(p.records(home).getAll(),null,"k",java.util.Collections.emptySet(),front).get(0).title.equals("hello"));
        s.edit().putString("pair",work).putString("code","xyz").commit();
        bot.receive(update(4,8,-9,3,"/link@DemoBot xyz"));
        check(!s.contains("route."+work));
        bot.receive(update(5,7,-9,3,"/link@DemoBot xyz"));
        bot.receive(update(6,8,-9,3,"/todo ignored"));
        bot.receive(update(7,7,-9,4,"/todo ignored"));
        bot.receive(update(8,7,-9,3,"ignored"));
        bot.receive(update(9,7,-9,3,"/todo@DemoBot task"));
        check(p.records(work).getAll().size()==2);
        String id=null;
        for(String k:p.records(work).getAll().keySet()) if(!k.equals("k")) id=k;
        check("0:task".equals(p.records(work).getString(id,null)));
        String key="out."+work+"."+id;
        TelegramApi fake=new TelegramApi("123:"+"abcdefghijklmnopqrst") {
            @Override Object call(String method,org.json.JSONObject body) throws Exception {
                check(body.getLong("chat_id")==-9);
                if(method.equals("sendMessage")) {
                    check(body.getInt("message_thread_id")==3 && body.getString("text").equals("task"));
                    return new org.json.JSONObject().put("message_id",19);
                }
                check(body.getInt("message_id")==19);
                if(method.equals("editMessageText")) check(body.getJSONArray("entities").length()==1);
                else check(method.equals("deleteMessage"));
                return true;
            }
        };
        check(bot.send(fake,key,s.getString(key,null)));
        check(!bot.send(fake,key,s.getString(key,null)));
        p.records(work).edit().putString(id,"1:edited").commit();
        check(bot.send(fake,key,s.getString(key,null)));
        p.records(work).edit().remove(id).commit();
        check(bot.send(fake,key,s.getString(key,null)) && !s.contains(key));
        for(String k:p.records(home).getAll().keySet()) if(!k.equals("k")) p.records(home).edit().remove(k).commit();
        s.edit().clear().commit();
    }

    private void checkHabitica(Context c,Profiles p,String home) throws Exception {
        String profile=p.ids().get(1);
        android.content.SharedPreferences state=c.getSharedPreferences("habitica",0);
        state.edit().clear().putString("profile",profile).commit();
        check(HabiticaApi.clientId(c).matches("[0-9a-f-]{36}-StopwatchOverlay"));
        String cipher=LocalSecret.protect("PocketHabitica","fake-token",true);
        check("fake-token".equals(LocalSecret.protect("PocketHabitica",cipher,false)));
        String uuid=java.util.UUID.randomUUID().toString(),id="habitica-"+uuid;
        JSONObject item=new JSONObject().put("type","todo").put("id",uuid).put("text","First")
            .put("completed",false).put("checklist",new JSONArray().put(new JSONObject()
                .put("text","Step").put("completed",false)));
        JSONArray rows=new JSONArray().put(item);
        HabiticaSync sync=new HabiticaSync(p,state);
        sync.merge(rows,false);
        check(sync.write==null && sync.db.contains(id) && !p.records(home).contains(id));
        Task local=Task.decode(id,sync.db.getString(id,null)).rank(1).edit("First",Task.today());
        sync.db.edit().putString(id,local.encode()).commit();
        item.put("text","Updated");
        item.getJSONArray("checklist").getJSONObject(0).put("completed",true);
        sync.merge(rows,false);
        local=Task.decode(id,sync.db.getString(id,null));
        check(local.title.equals("Updated") && local.priority==1 && local.day.equals(Task.today()) && local.completedSteps()==1);
        sync.db.edit().putString(id,local.toggle().encode()).commit();
        sync.merge(rows,false);
        check(sync.write.path.equals(uuid+"/score/up") && sync.ready(sync.write));
        sync.accept(sync.write,new JSONObject());
        item.put("completed",true);
        sync=new HabiticaSync(p,state);
        sync.merge(new JSONArray(),false);
        sync.merge(rows,true);
        check(sync.write==null);
        item.put("completed",false);
        sync.merge(rows,false);
        check(!Task.decode(id,sync.db.getString(id,null)).done);
        sync.db.edit().putString(id,"0:Local edit").commit();
        sync.merge(rows,false);
        check(sync.write.method.equals("PUT") && sync.write.body.getString("text").equals("Local edit"));
        item.put("text","Other edit");
        sync=new HabiticaSync(p,state);
        sync.merge(rows,false);
        check(sync.conflicts==1 && sync.write==null && sync.db.getString(id,"").equals("0:Local edit"));
        sync.db.edit().remove(id).putString("new-item","0:Created").commit();
        state.edit().putString("new.new-item","").commit();
        sync=new HabiticaSync(p,state);
        sync.merge(rows,false);
        check(!sync.db.contains(id) && sync.write.path.equals("user") && sync.ready(sync.write));
        String alias=sync.write.body.getString("alias");
        sync=new HabiticaSync(p,state);
        sync.merge(new JSONArray(),false);
        check(sync.write==null);
        item.put("alias",alias).put("text","Created").put("checklist",new JSONArray()).put("id",java.util.UUID.randomUUID().toString());
        sync.merge(rows,false);
        check(!state.contains("new.new-item") && state.getString("base.new-item","").equals("0:Created"));
        item.put("alias","stopwatch-abc").put("id",java.util.UUID.randomUUID().toString());
        sync.merge(rows,false);
        check(!sync.db.contains("habitica-"+item.getString("id")));
        sync.db.edit().remove("new-item").commit();
        state.edit().clear().commit();
    }

    private JSONObject todo(String text) throws Exception {
        return new JSONObject().put("type","todo").put("id",java.util.UUID.randomUUID().toString())
            .put("text",text).put("completed",false).put("checklist",new JSONArray());
    }

    private void checkDeletes(Context c,Profiles p) throws Exception {
        p.save(null,"Deletion checks");
        android.content.SharedPreferences state=c.getSharedPreferences("habitica",0);
        state.edit().clear().putString("profile",p.active()).commit();
        HabiticaSync s=new HabiticaSync(p,state);
        JSONObject a=todo("First"),b=todo("Second"),d=todo("Third");
        String remote=a.getString("id"),id="habitica-"+remote;
        JSONArray all=new JSONArray().put(a).put(b).put(d),other=new JSONArray().put(b).put(d);
        JSONArray empty=new JSONArray();
        s.merge(all,false);
        check(s.db.getAll().size()==3);
        s.merge(other,false);
        check(s.write==null && s.checkCompleted);
        s.merge(new JSONArray().put(a.put("completed",true)),true);
        check(s.write==null && Task.decode(id,s.db.getString(id,null)).done);
        s.merge(other,false);
        s.merge(empty,true);
        check(s.write.review && s.write.method.equals("GET"));
        s.accept(s.write,a);
        check(s.db.contains(id));
        a.put("completed",false);
        s.merge(all,false);
        s.merge(empty,false);
        s.merge(empty,true);
        check(s.write.review && s.db.getAll().size()==3);
        HabiticaSync.Request held=s.write;
        s.verifiedMissing(held);
        check(state.contains("review."+held.path) && s.db.getAll().size()==3);
        HabiticaSync.Request approved=s.review(held.path,false);
        check(approved!=null && approved.method.equals("GET"));
        s.db.edit().putString(held.id,"0:Edited while waiting").apply();
        s.verifiedMissing(approved);
        check(s.db.getString(held.id,"").equals("0:Edited while waiting"));
        s.db.edit().putString(held.id,held.value).apply();
        s.merge(all,false);
        s.merge(other,false);
        s.merge(empty,true);
        check(!s.write.review && s.ready(s.write) && s.write.path.equals(remote));
        s.verifiedMissing(s.write);
        check(!s.db.contains(id) && !state.contains("remote."+remote) && s.db.getAll().size()==2);
        s.merge(new JSONArray().put(d),false);
        s.merge(empty,true);
        check(s.write.review);
        s.verifiedMissing(s.write);
        s.verifiedMissing(s.review(b.getString("id"),false));
        check(s.db.getAll().size()==1);
        state.edit().remove("lastRemoval").apply();
        s.merge(empty,false);
        s.merge(empty,true);
        check(s.write.review && s.db.getAll().size()==1);
        s.verifiedMissing(s.write);
        String last="habitica-"+d.getString("id");
        s.review(d.getString("id"),true);
        check(s.db.contains(last) && !state.contains("remote."+d.getString("id")));
        s.merge(new JSONArray().put(d),false);
        s.db.edit().remove(last).apply();
        s.merge(new JSONArray().put(d),false);
        check(s.write==null);
        state.edit().putBoolean("delete."+last,true).apply();
        s.merge(new JSONArray().put(d),false);
        check(s.write.method.equals("DELETE") && s.ready(s.write));
        s.db.edit().putString(last,"0:Third").apply();
        check(!s.ready(s.write));
        s.db.edit().remove(last).apply();
        s.accept(s.write,new JSONObject());
        check(!state.contains("remote."+d.getString("id")) && !state.contains("delete."+last));
        check(!HabiticaApi.taskNotFound(new JSONObject().put("success",false).put("error","NotAuthorized")));
        check(HabiticaApi.taskNotFound(new JSONObject().put("success",false).put("error","NotFound")));
        state.edit().clear().commit();
    }

    private void checkInactiveDrive(Profiles p) throws Exception {
        String active=p.active();
        p.save(null,"Offline test");
        String local=p.active(),target="account/"+local;
        p.select(active);
        JSONObject data=new JSONObject().put("id",local).put("version",1).put("manual",false)
            .put("order","").put("tasks",new JSONObject());
        p.options(local).edit().putString("syncEmail","test").putString("syncFile","file")
            .putString("syncTarget",target).putString("syncBase",data.toString()).commit();
        data.getJSONObject("tasks").put("remote",new Task("remote","From Drive","",false).encode());
        DriveSync sync=new DriveSync(p,local,target,"file","","test") {
            @Override JSONObject request(String query,String body) throws Exception {
                check(body==null);
                if(query.equals("alt=media")) return data;
                return new JSONObject().put("fileSize",100).put("etag","v1")
                    .put("labels",new JSONObject().put("trashed",false));
            }
        };
        check(sync.automatic());
        sync.upload();
        p.options(local).edit().putString("syncFile","switched").commit();
        try { sync.apply(); throw new AssertionError("Changed pairing accepted"); }
        catch(IllegalStateException expected) {}
        p.options(local).edit().putString("syncFile","file").commit();
        sync.apply();
        check(p.active().equals(active) && p.records(local).contains("remote") && !p.records(active).contains("remote"));
    }

    private void touch(View box,int action,float x) {
        long now=android.os.SystemClock.uptimeMillis();
        android.view.MotionEvent e=android.view.MotionEvent.obtain(now,now,action,x,12,0);
        box.dispatchTouchEvent(e);
        e.recycle();
    }

    private void checkFill(TaskPanel panel,LinearLayout row,int theme) {
        int w=row.getWidth(),h=row.getHeight();
        boolean task=row.getChildCount()==4;
        View text=row.getChildAt(task ? 2 : 1);
        TextView title=task ? (TextView)((LinearLayout)text).getChildAt(0) : (TextView)text;
        check(title.getLineCount()>1);
        Bitmap before=Bitmap.createBitmap(w,h,Bitmap.Config.ARGB_8888);
        Bitmap during=Bitmap.createBitmap(w,h,Bitmap.Config.ARGB_8888);
        runOnMainSync(()->{
            int paper=theme==Nika.DARK ? TaskPanel.PAPER : 0xfff4d79a;
            before.eraseColor(paper);
            during.eraseColor(paper);
            row.draw(new Canvas(before));
            long start=android.os.SystemClock.uptimeMillis()-560;
            android.view.MotionEvent e=android.view.MotionEvent.obtain(start,start,0,12,12,0);
            row.getChildAt(0).dispatchTouchEvent(e);
            e.recycle();
            row.draw(new Canvas(during));
            touch(row.getChildAt(0),3,12);
        });
        // The fill covers the upper and lower row behind the letters, never the ink.
        int letters=0;
        for(int y=0;y<h;y++) for(int x=text.getLeft();x<w/2;x++) {
            if(before.getPixel(x,y)!=title.getCurrentTextColor()) continue;
            check(during.getPixel(x,y)==before.getPixel(x,y));
            letters++;
        }
        check(letters>0);
        for(int y:new int[]{panel.dp(8),h-panel.dp(8)}) {
            check(before.getPixel(panel.dp(12),y)!=during.getPixel(panel.dp(12),y));
            check(before.getPixel(w*3/4,y)==during.getPixel(w*3/4,y));
        }
        before.recycle();
        during.recycle();
    }

    private void checkHold(Context c,Profiles p) throws Exception {
        p.save(null,"Hold test");
        String id=p.active();
        Task sample=new Task("hold","Review the launch notes\nand confirm the schedule\nwith the team","",false)
            .changeStep(0,new Task.Step("Confirm the meeting time\nand update the invitation\nfor the design team",false));
        p.records(id).edit().putString(sample.id,sample.encode()).commit();
        android.app.Activity a=startActivitySync(new android.content.Intent(c,android.app.Activity.class)
            .addFlags(android.content.Intent.FLAG_ACTIVITY_NEW_TASK));
        try {
            TaskPanel[] panels=new TaskPanel[1];
            runOnMainSync(()->{
                panels[0]=new TaskPanel(a,new FloatingService());
                a.setContentView(panels[0],new android.view.ViewGroup.LayoutParams(panels[0].dp(430),-1));
            });
            waitForIdleSync();
            TaskPanel panel=panels[0];
            ListView list=(ListView)((FrameLayout)panel.getChildAt(2)).getChildAt(1);
            check(!p.options(id).contains("holdToCheck"));
            for(int theme:new int[]{Nika.CLASSIC,Nika.DARK,Nika.PIXEL}) {
                runOnMainSync(()->{
                    c.getSharedPreferences("appearance",0).edit().putInt("theme",theme).apply();
                    panel.applyTheme();
                });
                waitForIdleSync();
                checkFill(panel,(LinearLayout)list.getChildAt(0),theme);
            }
            LinearLayout row=(LinearLayout)list.getChildAt(0);
            View box=row.getChildAt(0);
            runOnMainSync(()->{
                touch(box,0,12);touch(box,1,12);
                touch(box,0,12);touch(box,2,-1);touch(box,1,12);
                touch(box,0,12);touch(box,3,12);
            });
            Thread.sleep(1100);
            check(sample.encode().equals(p.records(id).getString("hold","")));
            runOnMainSync(()->touch(box,0,12));
            Thread.sleep(1150);
            check(sample.toggle().encode().equals(p.records(id).getString("hold","")));
            runOnMainSync(()->touch(box,1,12));
            waitForIdleSync();
            runOnMainSync(()->touch(((LinearLayout)list.getChildAt(0)).getChildAt(0),0,12));
            Thread.sleep(1150);
            check(sample.encode().equals(p.records(id).getString("hold","")));
            runOnMainSync(()->((LinearLayout)list.getChildAt(0)).getChildAt(3).performClick());
            waitForIdleSync();
            checkFill(panel,(LinearLayout)list.getChildAt(2),Nika.PIXEL);
            runOnMainSync(()->touch(((LinearLayout)list.getChildAt(2)).getChildAt(0),0,12));
            Thread.sleep(1150);
            check(Task.decode("hold",p.records(id).getString("hold","")).steps.get(0).done);
            runOnMainSync(()->{
                ((LinearLayout)panel.getChildAt(1)).getChildAt(2).performClick();
                LinearLayout menu=(LinearLayout)((ScrollView)panel.getChildAt(3)).getChildAt(0);
                menu.getChildAt(3).performClick();
            });
            waitForIdleSync();
            check(!p.options(id).getBoolean("holdToCheck",true));
            runOnMainSync(()->{
                View tap=((LinearLayout)list.getChildAt(0)).getChildAt(0);
                touch(tap,0,12);touch(tap,1,12);
            });
            waitForIdleSync();
            check(Task.decode("hold",p.records(id).getString("hold","")).done);
        } finally { runOnMainSync(a::finish); }
    }

    @Override public void onStart() {
        Bundle result=new Bundle();
        try {
            Context c=getTargetContext();
            check("app.stopwatch.pocket.checks".equals(c.getPackageName()));
            c.getSharedPreferences("tasks",0).edit().putString("k","0:legacy").commit();
            Profiles p=new Profiles(c);
            String original=p.active();
            check(p.records(original).getString("k","").equals("0:legacy"));
            p.save(null,"Work");
            String work=p.active();
            check(!work.equals(original) && p.records(work).getAll().isEmpty());
            p.records(work).edit().putString("k","1:work").commit();
            p.options(work).edit().putString("order","k").commit();
            p.save(work,"کار");
            check(work.equals(p.active()) && p.name(work).equals("کار"));
            try {
                p.save(null," personal ");
                throw new AssertionError("Duplicate accepted");
            } catch(IllegalArgumentException expected) {}
            p.select(original);
            Profiles reopened=new Profiles(c);
            check(reopened.ids().size()==2 && reopened.active().equals(original));
            check(!reopened.options(original).contains("order"));
            check(reopened.records(work).getString("k","").equals("1:work"));
            check(reopened.records(original).getString("k","").equals("0:legacy"));
            SyncQueue queue=new SyncQueue(c);
            String drive="Drive."+work;
            java.util.List<String> keys=java.util.Arrays.asList(drive,"Telegram","Habitica");
            for(String key:keys) queue.mark(key);
            check(queue.summary(keys).equals("Offline"));
            queue=new SyncQueue(c);
            check(queue.connection(true) && !queue.connection(true));
            check(queue.summary(keys).equals("Pending"));
            check(queue.batch(java.util.Arrays.asList(original,work,work)).equals(java.util.Arrays.asList(work,original)));
            long ticket=queue.begin(drive);
            check(queue.summary(keys).equals("Syncing"));
            queue.mark(drive);
            queue.finish(drive,ticket,true);
            check(queue.summary(keys.subList(0,1)).equals("Pending"));
            queue.finish(drive,queue.begin(drive),false);
            check(queue.summary(keys).equals("Pending"));
            for(String key:keys) queue.finish(key,queue.begin(key),true);
            check(queue.summary(keys).equals("Up to date"));
            check(queue.connection(false) && queue.summary(keys).equals("Offline"));
            check(queue.connection(true) && queue.summary(keys).equals("Waiting"));
            check(!SyncQueue.paired(p.options(work)));
            p.options(work).edit().putString("syncTarget","fake/work").putString("syncBase","{}")
                .putString("syncFile","file").putString("syncEmail","fake").apply();
            check(SyncQueue.paired(p.options(work)) && !SyncQueue.paired(p.options(original)) && original.equals(p.active()));
            checkBot(c,p,original,work);
            checkHabitica(c,p,original);
            java.util.concurrent.FutureTask<Void> test=new java.util.concurrent.FutureTask<>(()->{checkReader(c);return null;});
            runOnMainSync(test);
            test.get();
            checkDeletes(c,p);
            checkInactiveDrive(p);
            checkHold(c,p);
            result.putString("result","PASS: default hold, single-tap opt-out, multiline fills behind text in all themes, cancellations, reopen, subtask, persistent queue, concurrent edits, status, inactive pairing, two-way deletion and bulk guard, direct Habitica two-way merge and recovery, new tasks first, Telegram routing and lifecycle, pin and unpin, floating profile switch, return, cancel, main reader, floating Pixel frame, task expand/collapse and inline subtask");
            finish(-1,result);
        } catch(Throwable ex) {
            result.putString("result",android.util.Log.getStackTraceString(ex));
            finish(0,result);
        }
    }
}
