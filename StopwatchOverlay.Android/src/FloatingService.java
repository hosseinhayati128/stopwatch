package app.stopwatch.pocket;

import android.app.*;
import android.content.*;
import android.content.res.Configuration;
import android.graphics.*;
import android.os.*;
import android.provider.Settings;
import android.util.DisplayMetrics;
import android.view.*;
import android.widget.*;
import static android.view.WindowManager.LayoutParams.*;

public final class FloatingService extends Service implements SharedPreferences.OnSharedPreferenceChangeListener {
    static boolean running;
    private WindowManager wm;
    private WindowManager.LayoutParams params;
    private FrameLayout frame;
    private TaskPanel panel;
    private int x, y, customWidth, customHeight;
    private boolean todayOnly;
    private boolean compact, translucent;
    private static final String CHANNEL="floating";
    private final BroadcastReceiver dates = new BroadcastReceiver() {
        public void onReceive(Context c, Intent i) { if (panel!=null) panel.refresh(); }
    };

    @Override public IBinder onBind(Intent intent) { return null; }

    private Notification notification() {
        NotificationManager manager = getSystemService(NotificationManager.class);
        Notification.Builder builder;
        if (Build.VERSION.SDK_INT>=26) {
            manager.createNotificationChannel(new NotificationChannel(CHANNEL,"Floating tasks",
                    NotificationManager.IMPORTANCE_LOW));
            builder = new Notification.Builder(this,CHANNEL);
        } else builder = new Notification.Builder(this).setPriority(Notification.PRIORITY_LOW);
        PendingIntent stop = PendingIntent.getService(this,0,
                new Intent(this,FloatingService.class).setAction("close"),PendingIntent.FLAG_IMMUTABLE);
        return builder.setSmallIcon(android.R.drawable.checkbox_on_background)
                .setContentTitle("Pocket Tasks").setContentText("Tap to close the floating list")
                .setOngoing(true).setContentIntent(stop).build();
    }

    @Override public int onStartCommand(Intent intent,int flags,int id) {
        if (intent==null || "close".equals(intent.getAction()) || !Settings.canDrawOverlays(this)) {
            stopSelf();
            return START_NOT_STICKY;
        }
        if (running) return START_NOT_STICKY;
        startForeground(1,notification());
        wm=getSystemService(WindowManager.class);
        params=new WindowManager.LayoutParams(dp(54),dp(54),
                Build.VERSION.SDK_INT>=26 ? TYPE_APPLICATION_OVERLAY : TYPE_PHONE,
                FLAG_NOT_FOCUSABLE | FLAG_NOT_TOUCH_MODAL, PixelFormat.TRANSLUCENT);
        params.gravity=Gravity.TOP|Gravity.LEFT;
        params.softInputMode=SOFT_INPUT_ADJUST_PAN;
        frame=new FrameLayout(this);
        SharedPreferences appearance=getSharedPreferences("appearance",0);
        readAppearance(appearance);
        SharedPreferences pos=getSharedPreferences("position",0);
        customWidth=pos.getInt("widthDp",0);
        customHeight=pos.getInt("heightDp",0);
        x=pos.getInt("x",getResources().getDisplayMetrics().widthPixels-dp(68));
        y=pos.getInt("y",dp(110));
        try {
            collapse();
            wm.addView(frame,params);
        } catch (SecurityException | WindowManager.BadTokenException e) {
            Toast.makeText(this,"Could not show floating tasks. Check overlay permission.",Toast.LENGTH_LONG).show();
            stopSelf();
            return START_NOT_STICKY;
        }
        IntentFilter filter = new IntentFilter(Intent.ACTION_DATE_CHANGED);
        filter.addAction(Intent.ACTION_TIME_CHANGED);
        filter.addAction(Intent.ACTION_TIMEZONE_CHANGED);
        if (Build.VERSION.SDK_INT>=33) registerReceiver(dates,filter,RECEIVER_NOT_EXPORTED);
        else registerReceiver(dates,filter);
        running=true;
        if(getApplication() instanceof SyncHost) ((SyncHost)getApplication()).bubbleChanged();
        appearance.registerOnSharedPreferenceChangeListener(this);
        return START_NOT_STICKY;
    }

    private void readAppearance(SharedPreferences prefs) {
        compact=prefs.getBoolean("compact",false);
        translucent=prefs.getBoolean("translucent",false);
    }

    @Override public void onSharedPreferenceChanged(SharedPreferences prefs, String key) {
        readAppearance(prefs);
        if ("compact".equals(key)) resetSize();
        if ("theme".equals(key)) {
            if (panel==null) collapse();
            else panel.applyTheme();
        }
        position();
    }

    private int dp(int value) {return Math.round(value*getResources().getDisplayMetrics().density);}

    private void position() {
        DisplayMetrics m=getResources().getDisplayMetrics();
        boolean editing=panel!=null && panel.editing();
        int width=customWidth>0 ? customWidth : compact ? PanelSize.MIN_WIDTH : 336;
        int height=customHeight>0 ? customHeight : compact ? PanelSize.MIN_HEIGHT : 424;
        params.alpha=translucent && !editing ? 0.85f : 1f;
        params.width=Math.min(m.widthPixels,dp(panel==null ? 54 : width));
        params.height=Math.min(m.heightPixels,dp(panel==null ? 54 : editing ? 176 : height));
        params.x=Math.max(0,Math.min(x,m.widthPixels-params.width));
        params.y=editing ? 0 : Math.max(0,Math.min(y,m.heightPixels-params.height));
        if (running) wm.updateViewLayout(frame,params);
    }
    void keyboard(boolean enabled) {
        if (enabled) params.flags &= ~FLAG_NOT_FOCUSABLE;
        else params.flags |= FLAG_NOT_FOCUSABLE;
        position();
    }
    void collapse() {
        if (panel!=null) todayOnly=panel.isTodayOnly();
        panel=null;
        frame.removeAllViews();
        TextView bubble = new TextView(this);
        boolean dark=Nika.selected(this)==Nika.DARK;
        if (dark) bubble.setText("✓");
        bubble.setTextSize(27);
        bubble.setTypeface(Typeface.DEFAULT_BOLD);
        bubble.setTextColor(TaskPanel.PAPER);
        bubble.setContentDescription("Open tasks, drag to move");
        bubble.setGravity(Gravity.CENTER);
        bubble.setBackground(dark ? TaskPanel.shape(TaskPanel.MINT,dp(27)) : getDrawable(R.drawable.skull));
        draggable(bubble,()->{
            panel=new TaskPanel(this,this);
            panel.setTodayOnly(todayOnly);
            frame.removeAllViews();
            frame.addView(panel);
            position();
        });
        frame.addView(bubble);
        keyboard(false);
    }
    private void resetSize() {
        customWidth=customHeight=0;
        getSharedPreferences("position",0).edit().remove("widthDp").remove("heightDp").apply();
        position();
    }

    void resizable(View button) {
        button.setOnTouchListener(new View.OnTouchListener() {
            final int slop=ViewConfiguration.get(button.getContext()).getScaledTouchSlop();
            float startX,startY;
            int width,height,oldWidth,oldHeight,oldX,oldY;
            boolean moved,corner;
            @Override public boolean onTouch(View v,MotionEvent ev) {
                if(ev.getActionMasked()==MotionEvent.ACTION_DOWN)
                    corner=ev.getX()>=v.getWidth()-dp(48) && ev.getY()>=v.getHeight()-dp(48);
                if(!corner) return false;
                float dx=ev.getRawX()-startX,dy=ev.getRawY()-startY;
                switch(ev.getActionMasked()) {
                    case MotionEvent.ACTION_DOWN:
                        startX=ev.getRawX(); startY=ev.getRawY();
                        width=params.width; height=params.height;
                        oldWidth=customWidth; oldHeight=customHeight;
                        oldX=x; oldY=y;
                        moved=false;
                        v.setPressed(true);
                        break;
                    case MotionEvent.ACTION_MOVE:
                        if(!moved && Math.abs(dx)<slop && Math.abs(dy)<slop) break;
                        if(!moved) {
                            // Expansion from an edge bubble may have clamped the panel origin.
                            x=params.x; y=params.y;
                            moved=true;
                        }
                        DisplayMetrics m=getResources().getDisplayMetrics();
                        int w=PanelSize.resize(width,dx,m.density,PanelSize.MIN_WIDTH,m.widthPixels-x);
                        int h=PanelSize.resize(height,dy,m.density,PanelSize.MIN_HEIGHT,m.heightPixels-y);
                        if(w!=customWidth || h!=customHeight) {
                            customWidth=w; customHeight=h;
                            position();
                        }
                        break;
                    case MotionEvent.ACTION_UP:
                        v.setPressed(false);
                        if(!moved) {
                            if(ev.getEventTime()-ev.getDownTime()>=ViewConfiguration.getLongPressTimeout()) resetSize();
                            else v.performClick();
                        } else getSharedPreferences("position",0).edit()
                            .putInt("widthDp",customWidth).putInt("heightDp",customHeight)
                            .putInt("x",x).putInt("y",y).apply();
                        break;
                    case MotionEvent.ACTION_CANCEL:
                        v.setPressed(false);
                        x=oldX; y=oldY;
                        customWidth=oldWidth; customHeight=oldHeight;
                        position();
                        break;
                }
                return true;
            }
        });
    }

    void draggable(View view, Runnable tap) {
        view.setOnClickListener(v->tap.run());
        view.setOnTouchListener(new View.OnTouchListener() {
            final int slop=ViewConfiguration.get(view.getContext()).getScaledTouchSlop();
            float startX,startY;
            int baseX,baseY;
            boolean moved;
            public boolean onTouch(View v,MotionEvent ev) {
                float dx=ev.getRawX()-startX,dy=ev.getRawY()-startY;
                switch (ev.getActionMasked()) {
                    case MotionEvent.ACTION_DOWN:
                        startX=ev.getRawX(); startY=ev.getRawY();
                        baseX=params.x; baseY=params.y; moved=false;
                        break;
                    case MotionEvent.ACTION_MOVE:
                        if (!moved && Math.abs(dx)<slop && Math.abs(dy)<slop) break;
                        moved=true;
                        x=baseX+Math.round(dx); y=baseY+Math.round(dy);
                        position();
                        break;
                    case MotionEvent.ACTION_UP:
                        if (!moved) v.performClick();
                        else {
                            x=params.x; y=params.y;
                            getSharedPreferences("position",0).edit().putInt("x",x).putInt("y",y).apply();
                        }
                        break;
                }
                return true;
            }
        });
    }
    @Override public void onConfigurationChanged(Configuration config) {
        super.onConfigurationChanged(config);
        if (running) position();
    }
    @Override public void onDestroy() {
        if (running) {
            running=false;
        if(getApplication() instanceof SyncHost) ((SyncHost)getApplication()).bubbleChanged();
            getSharedPreferences("appearance",0).unregisterOnSharedPreferenceChangeListener(this);
            unregisterReceiver(dates);
            wm.removeViewImmediate(frame);
        }
        stopForeground(true);
        super.onDestroy();
    }
}
