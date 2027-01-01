package app.stopwatch.pocket;

import android.content.*;
import android.graphics.*;
import android.graphics.drawable.GradientDrawable;
import android.graphics.drawable.ColorDrawable;
import android.graphics.drawable.InsetDrawable;
import android.text.*;
import android.view.*;
import android.view.inputmethod.*;
import android.widget.*;
import java.util.*;

final class TaskPanel extends LinearLayout implements SharedPreferences.OnSharedPreferenceChangeListener {
    static boolean overlayEditing, mainEditing;
    static final int PAPER=0xff15242f, SOFT=0xff243845, MINT=0xff79e6bf,
            WHITE=0xfff3f8fa, GREY=0xffafc3cf, PINK=0xffffaba4;
    private final Profiles profiles;
    private String profile;
    private SharedPreferences db;
    private final FloatingService host;
    private final TextView all, today, heading, empty, add, sort;
    private final FrameLayout content;
    private ScrollView picker;
    private boolean manual;
    private String front;
    private Set<String> pins;
    private String expanded, reading;
    private int readingStep;
    private int expandedAt=-1;
    private static final int[] RANKS={0xffcc3c36,0xffab4a28,0xff9c661d,0xff806824,0xff52704d,
            0xff226b83,0xff345e9b,0xff60578e,0xff815370,0xff435655};
    private Typeface body, strong, display;
    private SharedPreferences appearance;
    private boolean nika, pixel;
    private int theme=-1, ink, muted, accent;
    private Nika.Frame paper;
    private final ImageView logo;
    private final LinearLayout toolbar, tabs;
    private TextView syncLabel;
    private final Runnable updateSync=this::showSync;

    private void showSync() {
        String text=((SyncHost)getContext().getApplicationContext()).summary();
        syncLabel.setVisibility(text.isEmpty()?GONE:VISIBLE);
        syncLabel.setText(text);
    }
    private final ListView list;
    private final Rows adapter = new Rows();
    private List<Task> tasks = Collections.emptyList();
    private boolean todayOnly;
    private String currentDay;
    private LinearLayout editor;
    private EditText input;

    int dp(int n) { return Math.round(n * getResources().getDisplayMetrics().density); }
    static GradientDrawable shape(int color, int radius) {
        GradientDrawable bg = new GradientDrawable();
        bg.setColor(color);
        bg.setCornerRadius(radius);
        return bg;
    }
    private TextView label(String name, int size, int color) {
        TextView t = new TextView(getContext());
        t.setText(name);
        t.setTextSize(size);
        t.setTextColor(color);
        t.setGravity(Gravity.CENTER);
        t.setMinHeight(dp(48));
        return t;
    }
    private TextView button(LinearLayout bar, String name, int color, OnClickListener action) {
        TextView t = label(name, 15, color);
        t.setTypeface(Typeface.DEFAULT_BOLD);
        t.setMinWidth(dp(48));
        t.setOnClickListener(action);
        bar.addView(t, new LayoutParams(0,-2,1));
        return t;
    }

    private TextView tab(String title,boolean filter) {
        TextView t=new TextView(getContext()) {
            private final Paint line=new Paint();
            @Override protected void onDraw(Canvas c) {
                super.onDraw(c);
                if(nika && isSelected()) {
                    line.setColor(Nika.NAVY);
                    c.drawRect(0,getHeight()-dp(8),getWidth(),getHeight()-dp(6),line);
                }
            }
        };
        t.setText(title);
        t.setGravity(Gravity.CENTER);
        t.setMinHeight(dp(48));
        t.setOnClickListener(v->{todayOnly=filter; expanded=null; refresh(); list.setSelection(0);});
        tabs.addView(t);
        return t;
    }

    TaskPanel(Context c, FloatingService service) {
        super(c);
        host = service;
        profiles=new Profiles(c);
        setOrientation(VERTICAL);
        // The emblem sits closer to the frame than the inset task rows.
        setClipToPadding(false);
        setPadding(dp(12),dp(6),dp(12),dp(12));
        toolbar = new LinearLayout(c);
        // Align the two-line title with the centers of the single-line window controls.
        toolbar.setBaselineAligned(false);
        toolbar.setGravity(Gravity.CENTER_VERTICAL);
        addView(toolbar);
        logo=new ImageView(c);
        logo.setScaleType(ImageView.ScaleType.FIT_XY);
        logo.setPadding(0,0,dp(6),0);
        toolbar.addView(logo,dp(58),dp(52));
        heading = label("My tasks",19,WHITE);
        heading.setTypeface(Typeface.DEFAULT_BOLD);
        heading.setGravity(Gravity.START | Gravity.CENTER_VERTICAL);
        toolbar.addView(heading,new LayoutParams(0,-2,3));
        if (host != null) {
            host.draggable(logo,host::collapse);
            logo.setContentDescription("Minimize, drag to move");
            host.draggable(heading, this::profileMenu);
            button(toolbar,"−",WHITE,v->host.collapse()).setContentDescription("Minimize");
            button(toolbar,"×",WHITE,v->host.stopSelf()).setContentDescription("Close overlay");
        }
        tabs = new LinearLayout(c);
        addView(tabs);
        tabs.setGravity(Gravity.CENTER_VERTICAL);
        tabs.setBaselineAligned(false);
        all=tab("All",false);
        today=tab("Today",true);
        sort=label("",11,Nika.NAVY);
        sort.setOnClickListener(v->sortMenu());
        tabs.addView(sort,new LayoutParams(0,-2,1));
        if(c.getApplicationContext() instanceof SyncHost) {
            syncLabel=label("",10,Nika.NAVY);
            syncLabel.setPadding(dp(3),0,0,0);
            syncLabel.setMaxWidth(dp(58));
            syncLabel.setAccessibilityLiveRegion(ACCESSIBILITY_LIVE_REGION_POLITE);
            tabs.addView(syncLabel);
        }
        content = new FrameLayout(c);
        addView(content,new LayoutParams(-1,0,1));
        empty = label("",15,GREY);
        content.addView(empty);
        list = new ListView(c);
        list.setDivider(null);
        list.setAdapter(adapter);
        list.setEmptyView(empty);
        content.addView(list);
        add = label("＋  Add task",16,PAPER);
        add.setOnClickListener(v->{if(picker!=null) dismissPicker(); else edit(null);});
        if(host!=null) host.resizable(add);
        addView(add,new LayoutParams(-1,-2));
        applyTheme();
    }

    void applyTheme() {
        int next=Nika.selected(getContext());
        if (theme==next || editing()) return;
        if(picker!=null) dismissPicker();
        theme=next;
        nika=theme!=Nika.DARK;
        pixel=theme==Nika.PIXEL;
        ink=nika ? Nika.NAVY : WHITE;
        muted=nika ? Nika.MUTED : GREY;
        accent=nika ? Nika.NAVY : MINT;
        paper=nika ? Nika.paper(this,pixel) : null;
        setBackground(nika ? paper : shape(PAPER,dp(22)));
        int pad=dp(nika ? 14 : 12);
        setPadding(pad,dp(nika ? 4 : 6),pad,dp(nika ? 8 : 12));
        display=nika ? Nika.font(this,"display") : Typeface.DEFAULT_BOLD;
        body=nika ? Nika.font(this,"body") : Typeface.DEFAULT;
        strong=nika ? Nika.font(this,"strong") : Typeface.DEFAULT_BOLD;
        LayoutParams headerLayout=new LayoutParams(-1,-2);
        if(nika) headerLayout.setMargins(-dp(10),0,-dp(10),0);
        toolbar.setLayoutParams(headerLayout);
        heading.setTypeface(display);
        heading.setTextSize(nika ? (host==null ? 26 : 19) : 19);
        heading.setTextColor(nika ? Nika.IVORY : WHITE);
        logo.setVisibility(nika ? VISIBLE : GONE);
        logo.setImageResource(nika ? R.drawable.skull : 0);
        heading.setIncludeFontPadding(false);
        heading.setMaxLines(nika ? 2 : 1);
        heading.setEllipsize(TextUtils.TruncateAt.END);
        for(int i=2;i<toolbar.getChildCount();i++) {
            TextView control=(TextView)toolbar.getChildAt(i);
            control.setTextSize(22);
            control.setText(nika ? "" : i==2 ? "−" : "×");
            control.setBackground(nika ? new InsetDrawable(getContext().getDrawable(
                    i==2 ? R.drawable.collapse : R.drawable.close),dp(15)) : null);
            control.setPadding(0,0,0,0);
            control.setLayoutParams(new LayoutParams(dp(48),dp(48)));
        }
        tabs.setPadding(0,dp(nika ? 5 : 0),0,dp(nika ? 3 : 0));
        for(TextView t:new TextView[]{all,today}) {
            t.setMinWidth(dp(nika && t==today ? 52 : 48));
            t.setTextSize(nika ? 12 : 15);
            LayoutParams lp=new LayoutParams(-2,-2);
            if(nika) lp.rightMargin=dp(3);
            t.setLayoutParams(lp);
        }
        sort.setTypeface(body);
        sort.setTextColor(ink);
        if(syncLabel!=null) syncLabel.setTextColor(ink);
        sort.setBackground(new InsetDrawable(nika ? new Nika.Frame(this,pixel,Nika.CARD,Nika.BRASS)
                : shape(SOFT,dp(8)),0,dp(6),0,dp(6)));
        list.setDivider(nika ? new ColorDrawable(pixel ? Color.TRANSPARENT : 0x77956225) : null);
        list.setDividerHeight(nika ? dp(pixel ? 6 : 1) : 0);
        empty.setTextColor(nika ? ink : muted);
        empty.setTypeface(body);
        empty.setTextSize(nika ? 13 : 15);
        add.setText(nika ? "+ Add todo" : "＋  Add task");
        add.setTypeface(display);
        add.setIncludeFontPadding(!nika);
        add.setTextColor(nika ? Nika.IVORY : PAPER);
        add.setBackground(nika ? new InsetDrawable(new Nika.Frame(this,pixel,Nika.NAVY,Nika.GOLD),
                0,dp(6),0,dp(2)) : shape(MINT,dp(14)));
        add.setPadding(0,dp(nika ? 2 : 0),0,0);
        if(isAttachedToWindow()) refresh();
    }

    @Override protected void onLayout(boolean changed,int l,int t,int r,int b) {
        super.onLayout(changed,l,t,r,b);
        if(paper!=null) paper.headerHeight(editing() ? 0 : toolbar.getBottom()+dp(3));
    }
    private void bindProfile() {
        if(editing()) return; // Finish the draft against the profile that opened it.
        if(db!=null) {
            db.unregisterOnSharedPreferenceChangeListener(this);
            appearance.unregisterOnSharedPreferenceChangeListener(this);
        }
        if(picker!=null) dismissPicker();
        reading=null;
        profile=profiles.active();
        db=profiles.records(profile);
        appearance=profiles.options(profile);
        front=appearance.getString("front","");
        expanded=null;
        db.registerOnSharedPreferenceChangeListener(this);
        appearance.registerOnSharedPreferenceChangeListener(this);
        refresh();
        list.setSelection(0);
    }
    @Override protected void onAttachedToWindow() {
        super.onAttachedToWindow();
        if(syncLabel!=null) {
            ((SyncHost)getContext().getApplicationContext()).observe(updateSync,true);
            showSync();
        }
        profiles.index.registerOnSharedPreferenceChangeListener(this);
        bindProfile();
    }
    @Override protected void onDetachedFromWindow() {
        if(host!=null) overlayEditing=false; else mainEditing=false;
        profiles.index.unregisterOnSharedPreferenceChangeListener(this);
        db.unregisterOnSharedPreferenceChangeListener(this);
        appearance.unregisterOnSharedPreferenceChangeListener(this);
        if(syncLabel!=null) ((SyncHost)getContext().getApplicationContext()).observe(updateSync,false);
        super.onDetachedFromWindow();
    }
    @Override public void onSharedPreferenceChanged(SharedPreferences p,String key) {
        if(p==profiles.index) {
            if(!profiles.active().equals(profile)) bindProfile();
            else refresh();
            return;
        }
        if(p==appearance && "front".equals(key)) {
            int previous=front.length();
            front=appearance.getString("front","");
            refresh();
            if(front.length()>previous && !editing()) reveal(front.substring(0,front.indexOf(',')));
            return;
        }
        if(p==db || "holdToCheck".equals(key) || "pins".equals(key) || "showCompleted".equals(key) || "manual".equals(key) || "order".equals(key)) refresh();
    }

    void refresh() {
        if(holding!=null) holding.cancelHold();
        if(db==null) return;
        currentDay = Task.today();
        manual=appearance.getBoolean("manual",false);
        sort.setText(manual ? "Sort: Manual  ▾" : "Sort: Priority  ▾");
        pins=appearance.getStringSet("pins",Collections.emptySet());
        tasks = Task.select(db.getAll(),todayOnly ? currentDay : null,
                manual ? appearance.getString("order","") : null,pins,front);
        boolean hideDone=!appearance.getBoolean("showCompleted",true);
        boolean hadTasks=!tasks.isEmpty();
        if(hideDone) {
            for(Iterator<Task> i=tasks.iterator();i.hasNext();) if(i.next().done) i.remove();
        }
        int left=0;
        expandedAt=-1;
        for(int i=0;i<tasks.size();i++) {
            Task t=tasks.get(i);
            if(!t.done) left++;
            if(t.id.equals(expanded)) expandedAt=i;
        }
        if(expandedAt<0) expanded=null;
        boolean named=host!=null;
        if(nika) {
            String prefix=named ? profiles.name(profile)+" ▾" : "Todos";
            heading.setTypeface(named ? strong : display);
            heading.setTextSize(named ? 13 : 26);
            SpannableString title=new SpannableString(prefix+"  "+left+"\u00a0open");
            title.setSpan(new Nika.CountSpan(body,getResources().getDisplayMetrics().scaledDensity*
                    (host==null ? 13 : 10)),prefix.length()+2,title.length(),0);
            heading.setText(title);
        } else heading.setText((named ? profiles.name(profile)+" ▾" : "Tasks") + " · " + left);
        if(named) heading.setContentDescription(heading.getText()+". Tap to switch profiles, drag to move");
        for (TextView tab : new TextView[]{all,today}) {
            boolean active = (tab==today)==todayOnly;
            tab.setBackground(!nika && active ? shape(SOFT,dp(14)) : null);
            tab.setTypeface(active || !nika ? strong : body);
            tab.setTextColor(nika ? (active ? ink : muted) : active ? MINT : GREY);
            tab.setSelected(active);
        }
        empty.setText(hideDone && hadTasks ? "All done.\nTurn on Show completed to see finished tasks."
                : todayOnly ? "Nothing planned for today" : "Add your first task below");
        adapter.notifyDataSetChanged();
        if(picker!=null) content.setVisibility(GONE);
    }

    private LinearLayout showPicker(String title) {
        tabs.setVisibility(GONE);
        content.setVisibility(GONE);
        add.setText("Cancel");
        add.setTypeface(strong);
        picker=new ScrollView(getContext());
        addView(picker,indexOfChild(add),new LayoutParams(-1,0,1));
        LinearLayout menu=new LinearLayout(getContext());
        menu.setOrientation(VERTICAL);
        picker.addView(menu);
        TextView caption=label(title,13,ink);
        caption.setTypeface(strong);
        menu.addView(caption);
        return menu;
    }

    private void dismissPicker() {
        removeView(picker);
        picker=null;
        tabs.setVisibility(VISIBLE);
        content.setVisibility(VISIBLE);
        add.setText(nika ? "+ Add todo" : "＋  Add task");
        add.setTypeface(display);
    }

    boolean closePicker() {
        if(picker==null) return false;
        dismissPicker();
        return true;
    }

    void openText(TextView title,Task task,int index) {
        boolean open=task.id.equals(reading) && readingStep==index;
        Layout layout=title.getLayout();
        int last=layout==null ? -1 : layout.getLineCount()-1;
        String full=index<0 ? task.title : task.steps.get(index).text;
        if(!open && last>=0 && layout.getEllipsisCount(last)==0 && layout.getLineEnd(last)>=full.length()
                && layout.getLineBottom(last)<=title.getHeight()-title.getCompoundPaddingTop()-title.getCompoundPaddingBottom()) {
            edit(task,index);
            return;
        }
        if(host!=null) {
            int position=list.getPositionForView(title);
            reading=open ? null : task.id;
            readingStep=index;
            adapter.notifyDataSetChanged();
            if(position>=0) list.setSelectionFromTop(position,0);
            return;
        }
        LinearLayout menu=showPicker(index<0 ? "Edit task" : "Edit subtask");
        add.setText("Close");
        TextView action=(TextView)menu.getChildAt(0);
        action.setTextColor(accent);
        action.setPaintFlags(action.getPaintFlags()|Paint.UNDERLINE_TEXT_FLAG);
        action.setOnClickListener(v->{dismissPicker();edit(task,index);});
        TextView bodyText=label(full,16,ink);
        bodyText.setTypeface(body);
        bodyText.setGravity(Gravity.START|Gravity.TOP);
        bodyText.setTextDirection(TEXT_DIRECTION_FIRST_STRONG);
        bodyText.setPadding(dp(8),dp(4),dp(8),dp(16));
        menu.addView(bodyText);
    }

    private void profileMenu() {
        if(closePicker()) return;
        LinearLayout menu=showPicker("Switch profile");
        for(String id:profiles.ids()) {
            boolean active=id.equals(profile);
            TextView item=label(profiles.name(id),15,active ? (nika ? Nika.IVORY : PAPER) : ink);
            item.setTypeface(active ? strong : body);
            item.setSelected(active);
            item.setBackground(new InsetDrawable(nika ?
                    new Nika.Frame(this,pixel,active ? Nika.NAVY : Nika.CARD,Nika.BRASS)
                    : shape(active ? MINT : SOFT,dp(8)),dp(2)));
            item.setOnClickListener(v->{
                dismissPicker();
                if(active) return;
                if(mainEditing) {
                    Toast.makeText(getContext(),"Finish editing before changing profiles",Toast.LENGTH_SHORT).show();
                    return;
                }
                if(profiles.name(id)!=null) profiles.select(id);
            });
            menu.addView(item);
        }
    }

    private void sortMenu() {
        LinearLayout menu=showPicker("Sort tasks");
        LinearLayout choices=new LinearLayout(getContext());
        menu.addView(choices);
        for(boolean mode:new boolean[]{false,true}) {
            TextView choice=button(choices,mode ? "Manual" : "Priority",mode==manual ?
                    (nika ? Nika.IVORY : PAPER) : ink,v->{
                dismissPicker();
                appearance.edit().remove("front").putBoolean("manual",mode).apply();
                list.setSelection(0);
            });
            choice.setTextSize(12);
            choice.setTypeface(strong);
            choice.setBackground(new InsetDrawable(nika ?
                    new Nika.Frame(this,pixel,mode==manual ? Nika.NAVY : Nika.CARD,Nika.BRASS)
                    : shape(mode==manual ? MINT : SOFT,dp(8)),dp(2)));
        }
        option(menu,"Show completed","showCompleted",true);
        option(menu,"Hold to check (1 second)","holdToCheck",true);
    }

    private void option(LinearLayout menu,String title,String key,boolean fallback) {
        CheckBox option=new CheckBox(getContext());
        option.setText(title);
        option.setTextColor(ink);
        option.setTypeface(body);
        option.setTextSize(13);
        option.setMinHeight(dp(48));
        option.setButtonTintList(android.content.res.ColorStateList.valueOf(accent));
        option.setChecked(appearance.getBoolean(key,fallback));
        option.setOnClickListener(v->{
            dismissPicker();
            appearance.edit().putBoolean(key,option.isChecked()).apply();
        });
        menu.addView(option);
    }

    private void badge(TextView view,int rank) {
        int color=RANKS[rank-1];
        view.setText(String.valueOf(rank));
        view.setTextSize(12);
        view.setTypeface(strong);
        view.setTextColor(Nika.IVORY);
        view.setContentDescription("Priority "+rank);
        view.setBackground(new InsetDrawable(pixel ? new Nika.Frame(view,true,color,color)
                : shape(color,dp(24)),dp(6),dp(10),dp(6),dp(10)));
        view.setPadding(0,0,0,0);
    }

    private void priorityMenu(Task task) {
        LinearLayout menu=showPicker("Priority · 1 is highest");
        for(int i=0;i<2;i++) {
            LinearLayout row=new LinearLayout(getContext());
            row.setGravity(Gravity.CENTER_HORIZONTAL);
            menu.addView(row);
            for(int j=1;j<=5;j++) {
                int rank=i*5+j;
                TextView item=label("",12,ink);
                badge(item,rank);
                item.setSelected(rank==task.priority);
                if(item.isSelected()) item.setPaintFlags(item.getPaintFlags()|Paint.UNDERLINE_TEXT_FLAG);
                item.setOnClickListener(v->{
                    dismissPicker();
                    Task now=read(task.id);
                    if(!manual) Profiles.front(appearance,task.id,false);
                    if(now!=null) store(now.rank(rank));
                    reveal(task.id);
                });
                LayoutParams lp=new LayoutParams(dp(40),dp(48));
                lp.setMargins(dp(3),0,dp(3),0);
                row.addView(item,lp);
            }
        }
    }

    private Task read(String id) {
        String value=db.getString(id,null);
        return value==null ? null : Task.decode(id,value);
    }
    private void store(Task task) {
        boolean created=!db.contains(task.id);
        db.edit().putString(task.id,task.encode()).apply();
        if(created || task.done) Profiles.front(appearance,task.id,created && !task.done);
        notifyBot(task.id,created);
    }
    private void notifyBot(String id,boolean created) {
        Context app=getContext().getApplicationContext();
        if(app instanceof SyncHost) ((SyncHost)app).taskChanged(profile,id,created);
    }
    private void togglePin(String id) {
        Set<String> next=new HashSet<>(pins);
        if(!next.remove(id)) next.add(id);
        appearance.edit().putStringSet("pins",next.isEmpty() ? null : next).apply();
    }
    private boolean linkedToHabitica(String id) {
        SharedPreferences h=getContext().getSharedPreferences("habitica",0);
        return h.contains("token") && profile.equals(h.getString("profile",null))
                && (h.contains("base."+id) || h.contains("new."+id));
    }
    private void deleteTask(String id,boolean linked) {
        Profiles.removeTask(db,appearance,id);
        if(linked && linkedToHabitica(id)) {
            SharedPreferences h=getContext().getSharedPreferences("habitica",0);
            h.edit().putBoolean("delete."+id,true).apply();
        }
        notifyBot(id,false);
    }
    private void reveal(String id) {
        for(int i=0;i<tasks.size();i++) if(tasks.get(i).id.equals(id)) {
            list.setSelection(i+(expandedAt>=0 && expandedAt<i ? adapter.extra() : 0));
            return;
        }
    }
    private void move(Task task,int direction) {
        int target=expandedAt+direction;
        if(!manual || target<0 || target>=tasks.size() || !task.id.equals(expanded)) return;
        List<Task> ordered=Task.select(db.getAll(),null,appearance.getString("order",""),
                Collections.emptySet(),appearance.getString("front",""));
        String order=Task.swap(ordered,task.id,tasks.get(target).id);
        if(order!=null) {
            appearance.edit().remove("front").putString("order",order).apply();
            reveal(task.id);
        }
    }

    private TaskCheck holding;
    private long holdStart;
    private final Paint meter=new Paint(Paint.ANTI_ALIAS_FLAG);

    private final class TaskRow extends LinearLayout {
        TaskRow() { super(TaskPanel.this.getContext()); }

        @Override protected void dispatchDraw(Canvas canvas) {
            if(holding!=null && holding==getChildAt(0)) {
                float progress=Math.min(1f,(android.os.SystemClock.uptimeMillis()-holdStart)/1000f);
                meter.setColor(nika ? 0x78f39a19 : 0x4579e6bf);
                if(pixel) drawPixels(canvas,progress);
                else {
                    int r=dp(5);
                    canvas.drawRoundRect(0,dp(1),getWidth()*progress,getHeight()-dp(1),r,r,meter);
                }
                postInvalidateOnAnimation();
            }
            super.dispatchDraw(canvas);
        }

        private void drawPixels(Canvas canvas,float progress) {
            int save=canvas.save();
            if(getBackground() instanceof Nika.Frame) ((Nika.Frame)getBackground()).clipInterior(canvas);
            // Only the leading edge needs individual tiles, even on a wide tablet.
            int tile=dp(8);
            int edge=(int)((getWidth()+2*tile)*progress/tile)*tile;
            if(edge>2*tile) canvas.drawRect(0,0,edge-2*tile,getHeight(),meter);
            for(int y=0;y<getHeight();y+=tile) {
                boolean even=(y/tile)%2==0;
                meter.setAlpha(even ? 120 : 76);
                canvas.drawRect(edge-2*tile,y,edge-tile,y+tile,meter);
                if(even) {
                    meter.setAlpha(54);
                    canvas.drawRect(edge-tile,y,edge,y+tile,meter);
                }
            }
            canvas.restoreToCount(save);
        }
    }

    private final class TaskCheck extends CheckBox implements Runnable {
        private void cancelHold() {
            if(holding!=this) return;
            holding=null;
            removeCallbacks(this);
            setPressed(false);
            if(getParent() instanceof TaskRow) ((TaskRow)getParent()).invalidate();
        }

        @Override public void run() {
            if(holding!=this) return;
            cancelHold();
            if(isShown() && isEnabled()) performClick();
        }

        @Override public boolean onTouchEvent(MotionEvent e) {
            if(!appearance.getBoolean("holdToCheck",true)) return super.onTouchEvent(e);
            if(e.getActionMasked()==MotionEvent.ACTION_DOWN) {
                if(holding!=null) holding.cancelHold();
                if(!isEnabled()) return false;
                holding=this;
                holdStart=e.getEventTime();
                setPressed(true);
                ((TaskRow)getParent()).invalidate();
                postDelayed(this,Math.max(0,holdStart+1000-android.os.SystemClock.uptimeMillis()));
            } else if(holding==this) {
                boolean inside=e.getX()>=0 && e.getX()<getWidth() && e.getY()>=0 && e.getY()<getHeight();
                if(!inside || e.getPointerCount()!=1) cancelHold();
                else if(e.getActionMasked()==MotionEvent.ACTION_UP && e.getEventTime()-holdStart>=1000) run();
                else if(e.getActionMasked()!=MotionEvent.ACTION_MOVE) cancelHold();
            }
            return true;
        }

        @Override protected void onDetachedFromWindow() {
            cancelHold();
            super.onDetachedFromWindow();
        }

        @Override public void onStartTemporaryDetach() {
            cancelHold();
            super.onStartTemporaryDetach();
        }

        private Nika.Frame box,checked;
        private int current=-1;
        private final Paint tick=new Paint();

        TaskCheck() {
            super(TaskPanel.this.getContext());
            tick.setColor(Nika.IVORY);
            tick.setStrokeWidth(dp(2));
            tick.setStrokeCap(Paint.Cap.SQUARE);
        }

        @Override protected void onDraw(Canvas canvas) {
            if (!nika) { super.onDraw(canvas); return; }
            if(current!=theme) {
                box=new Nika.Frame(this,pixel,Color.TRANSPARENT,Nika.NAVY);
                checked=new Nika.Frame(this,pixel,Nika.NAVY,Nika.NAVY);
                current=theme;
                tick.setAntiAlias(!pixel);
            }
            int x=getWidth()/2,y=getHeight()/2,s=dp(9);
            Nika.Frame bg=isChecked() ? checked : box;
            bg.setBounds(x-s,y-s,x+s,y+s);
            bg.draw(canvas);
            if (isChecked()) {
                canvas.drawLine(x-dp(5),y,x-dp(1),y+dp(4),tick);
                canvas.drawLine(x-dp(1),y+dp(4),x+dp(5),y-dp(4),tick);
            }
        }
    }

    private String holdHint() {
        return appearance.getBoolean("holdToCheck",true) ? "Hold for one second to toggle. " : "";
    }

    private final class Rows extends BaseAdapter {
        // Only one group is expanded. Recycle the action bar and subtask rows as they scroll.
        int extra() {return expandedAt<0 ? 0 : 1+tasks.get(expandedAt).steps.size();}
        public int getCount() {return tasks.size()+extra();}
        public int getViewTypeCount() {return 3;}
        public int getItemViewType(int i) {
            if(i<=expandedAt || i>expandedAt+extra()) return 0;
            return i==expandedAt+1 ? 1 : 2;
        }
        public Task getItem(int i) {
            if(getItemViewType(i)!=0) return tasks.get(expandedAt);
            return tasks.get(i>expandedAt ? i-extra() : i);
        }
        public long getItemId(int i) {return i;}
        private View tools(Task t,LinearLayout row) {
            if(row==null) {
                row=new LinearLayout(getContext());
                row.addView(label("+ Subtask",12,ink),new LayoutParams(0,-2,1));
                row.addView(label("↑",19,ink),dp(48),dp(48));
                row.addView(label("↓",19,ink),dp(48),dp(48));
                row.addView(label("",12,ink),dp(64),dp(48));
            }
            TextView create=(TextView)row.getChildAt(0);
            create.setTextColor(accent);
            create.setTypeface(strong);
            create.setOnClickListener(v->edit(t,t.steps.size()));
            TextView pin=(TextView)row.getChildAt(3);
            pin.setText(pins.contains(t.id) ? "Unpin" : "Pin");
            pin.setTypeface(strong);
            pin.setTextColor(accent);
            pin.setOnClickListener(v->{togglePin(t.id);reveal(t.id);});
            for(int j=1;j<=2;j++) {
                int delta=j==1 ? -1 : 1;
                int index=expandedAt+delta;
                TextView arrow=(TextView)row.getChildAt(j);
                boolean enabled=index>=0 && index<tasks.size() && tasks.get(index).done==t.done
                        && pins.contains(t.id)==pins.contains(tasks.get(index).id);
                arrow.setVisibility(manual ? VISIBLE : GONE);
                arrow.setTextColor(ink);
                arrow.setAlpha(enabled ? 1f : .32f);
                arrow.setEnabled(enabled);
                arrow.setContentDescription(delta<0 ? "Move up" : "Move down");
                arrow.setOnClickListener(v->move(t,delta));
            }
            return row;
        }
        private void bindText(LinearLayout row,View target,TextView title,Task task,int index) {
            boolean open=task.id.equals(reading) && readingStep==index;
            title.setMaxLines(open ? Integer.MAX_VALUE : 3);
            title.setEllipsize(open ? null : TextUtils.TruncateAt.END);
            row.setGravity(open ? Gravity.TOP : Gravity.CENTER_VERTICAL);
            target.setOnClickListener(v->openText(title,task,index));
            if(host!=null) target.setOnLongClickListener(v->{edit(task,index);return true;});
        }
        private View step(Task parent,int index,LinearLayout row) {
            Task.Step s=parent.steps.get(index);
            if(row==null) {
                row=new TaskRow();
                row.setPadding(dp(24),0,dp(6),0);
                row.setGravity(Gravity.CENTER_VERTICAL);
                row.addView(new TaskCheck(),dp(48),dp(48));
                TextView text=label("",13,ink);
                text.setGravity(Gravity.START|Gravity.CENTER_VERTICAL);
                row.addView(text,new LayoutParams(0,-2,1));
            }
            row.setBackgroundColor(pixel ? 0x99fff0c6 : Color.TRANSPARENT);
            CheckBox check=(CheckBox)row.getChildAt(0);
            check.setButtonTintList(android.content.res.ColorStateList.valueOf(accent));
            check.setChecked(s.done);
            check.setContentDescription(holdHint()+"Subtask: "+s.text);
            check.setOnClickListener(v->store(parent.changeStep(index,new Task.Step(s.text,!s.done))));
            TextView text=(TextView)row.getChildAt(1);
            text.setText(s.text);
            text.setTypeface(body);
            text.setTextColor(s.done ? muted : ink);
            text.setPaintFlags(s.done ? text.getPaintFlags()|Paint.STRIKE_THRU_TEXT_FLAG
                    : text.getPaintFlags() & ~Paint.STRIKE_THRU_TEXT_FLAG);
            bindText(row,text,text,parent,index);
            return row;
        }
        public View getView(int i, View reuse, ViewGroup parent) {
            LinearLayout row = (LinearLayout)reuse;
            Task t=getItem(i);
            if(getItemViewType(i)==1) return tools(t,row);
            if(getItemViewType(i)==2) return step(t,i-expandedAt-2,row);
            if (row==null) {
                row = new TaskRow();
                row.setGravity(Gravity.CENTER_VERTICAL);
                CheckBox check = new TaskCheck();
                check.setGravity(Gravity.CENTER);
                row.addView(check,dp(40),dp(48));
                row.addView(label("",12,WHITE),dp(40),dp(48));
                LinearLayout lines=new LinearLayout(getContext());
                lines.setOrientation(VERTICAL);
                lines.setPadding(dp(4),dp(6),0,dp(6));
                row.addView(lines,new LayoutParams(0,-2,1));
                TextView text = label("",16,WHITE);
                text.setMinHeight(0);
                text.setGravity(Gravity.START|Gravity.CENTER_VERTICAL);
                lines.addView(text);
                TextView summary=label("",10,muted);
                summary.setMinHeight(0);
                summary.setGravity(Gravity.START);
                lines.addView(summary);
                row.addView(label("",17,ink),dp(40),dp(48));
            }
            if (pixel && row.getBackground()==null) {
                row.setBackground(new Nika.Frame(row,true,0xbffff0c6,Nika.BRASS));
                row.setPadding(0,0,0,0);
            } else if (!pixel && row.getBackground()!=null) {
                row.setBackground(null);
                row.setPadding(0,0,0,0);
            }
            CheckBox check = (CheckBox)row.getChildAt(0);
            check.invalidate();
            check.setButtonTintList(android.content.res.ColorStateList.valueOf(accent));
            check.setChecked(t.done);
            check.setContentDescription(holdHint()+t.title);
            check.setOnClickListener(v->store(t.toggle()));
            TextView rank=(TextView)row.getChildAt(1);
            badge(rank,t.priority);
            rank.setOnClickListener(v->priorityMenu(t));
            LinearLayout lines=(LinearLayout)row.getChildAt(2);
            TextView title = (TextView)lines.getChildAt(0);
            title.setText(t.title);
            title.setTypeface(nika && !t.done ? strong : body);
            title.setTextSize(nika ? 14 : 16);
            title.setTextColor(t.done ? muted : ink);
            title.setPaintFlags(t.done ? title.getPaintFlags()|Paint.STRIKE_THRU_TEXT_FLAG
                    : title.getPaintFlags() & ~Paint.STRIKE_THRU_TEXT_FLAG);
            bindText(row,lines,title,t,-1);
            TextView mark = (TextView)lines.getChildAt(1);
            mark.setTypeface(body);
            mark.setTextColor(muted);
            String summary=t.steps.isEmpty() ? "" : t.completedSteps()+"/"+t.steps.size()+" subtask"+(t.steps.size()==1?"":"s");
            if(!todayOnly && currentDay.equals(t.day)) summary+=summary.isEmpty() ? "Today" : " · Today";
            if(pins.contains(t.id)) summary=summary.isEmpty() ? "Pinned" : "Pinned · "+summary;
            mark.setText(summary);
            mark.setVisibility(summary.isEmpty() ? GONE : VISIBLE);
            TextView arrow=(TextView)row.getChildAt(3);
            arrow.setTextColor(ink);
            arrow.setText(i==expandedAt ? "▴" : "▾");
            arrow.setContentDescription((i==expandedAt ? "Collapse " : "Subtasks, pinning and ordering for ")+t.title);
            arrow.setOnClickListener(v->{
                expanded=t.id.equals(expanded) ? null : t.id;
                refresh();
                if(expanded!=null) reveal(t.id);
            });
            return row;
        }
    }

    boolean editing() { return editor!=null; }
    boolean isTodayOnly() { return todayOnly; }
    void setTodayOnly(boolean enabled) {
        todayOnly=enabled;
        if (isAttachedToWindow()) refresh();
    }

    private void edit(Task task) { edit(task,-1); }

    private void edit(Task task,int index) {
        if (editing()) return;
        boolean child=index>=0;
        Task.Step step=child && index<task.steps.size() ? task.steps.get(index) : null;
        boolean existing=child ? step!=null : task!=null;
        Context c = getContext();
        if(host==null) mainEditing=true;
        editor = new LinearLayout(c);
        editor.setOrientation(VERTICAL);
        for (int i=0;i<getChildCount();i++) getChildAt(i).setVisibility(GONE);
        addView(editor);
        input = new EditText(c);
        input.setHint(child ? "Subtask" : "What needs doing?");
        input.setHintTextColor(muted);
        input.setTextColor(ink);
        if(nika) {
            input.setTypeface(body);
            input.setTextSize(15);
            input.setBackground(new Nika.Frame(this,pixel,Nika.CARD,Nika.BRASS));
            input.setPadding(dp(8),0,dp(8),0);
        }
        input.setSingleLine();
        input.setImeOptions(EditorInfo.IME_ACTION_DONE);
        // Desktop tasks may already exceed the old 500-character mobile entry limit.
        int limit=existing ? Math.max(500,(child ? step.text : task.title).length()) : 500;
        input.setFilters(new InputFilter[]{new InputFilter.LengthFilter(limit)});
        if (existing) {
            input.setText(child ? step.text : task.title);
            input.setSelection(input.length());
        }
        editor.addView(input,new LayoutParams(-1,dp(56)));
        CheckBox plan = new CheckBox(c);
        plan.setText("Today");
        plan.setTypeface(body);
        plan.setTextColor(ink);
        plan.setButtonTintList(android.content.res.ColorStateList.valueOf(accent));
        plan.setChecked(task==null ? todayOnly : task.day.equals(Task.today()));
        if(child) {
            TextView parent=label(task.title,12,muted);
            parent.setSingleLine();
            parent.setEllipsize(TextUtils.TruncateAt.END);
            editor.addView(parent,new LayoutParams(-1,dp(48)));
        } else editor.addView(plan,new LayoutParams(-1,dp(48)));
        LinearLayout actions = new LinearLayout(c);
        editor.addView(actions);
        if (existing) {
            button(actions,"Delete",nika ? 0xff932d21 : PINK,v->{
                TextView remove = (TextView)v;
                remove.setText("Confirm");
                boolean linked=!child && linkedToHabitica(task.id);
                if(linked || (!child && !task.steps.isEmpty())) {
                    plan.setText(linked ? "Delete here and in Habitica?" : "Delete with subtasks?");
                    plan.setEnabled(false);
                }
                remove.setOnClickListener(ok->{
                    if(!unchanged(task)) return;
                    if(child) store(task.changeStep(index,null));
                    else deleteTask(task.id,linked);
                    endEdit();
                });
            });
        }
        button(actions,"Cancel",muted,v->endEdit());
        TextView save = button(actions,"Save",accent,v->{
            String value = input.getText().toString().trim();
            if (value.isEmpty()) { input.setError("Enter a task"); return; }
            if(task!=null && !unchanged(task)) return;
            String date=plan.isChecked()?Task.today():"";
            Task updated=child ? task.changeStep(index,new Task.Step(value,existing && step.done))
                    : task==null ? new Task(System.currentTimeMillis()+"-"+UUID.randomUUID(),value,date,false)
                    : task.edit(value,date);
            store(updated);
            if (!child && !plan.isChecked()) todayOnly=false;
            endEdit();
            if(child && expandedAt>=0) list.setSelection(expandedAt+2+index);
            else reveal(updated.id);
        });
        if(nika) {
            for(int i=0;i<actions.getChildCount();i++) {
                TextView action=(TextView)actions.getChildAt(i);
                action.setTypeface(body);
                action.setTextSize(12);
                action.setBackground(new InsetDrawable(new Nika.Frame(this,pixel,
                        action==save ? Nika.NAVY : Nika.CARD,Nika.BRASS),dp(2),dp(5),dp(2),dp(5)));
            }
            save.setTextColor(Nika.IVORY);
        }
        input.setOnEditorActionListener((v,action,event)->{
            if (action!=EditorInfo.IME_ACTION_DONE) return false;
            return save.performClick();
        });
        if (host!=null) {
            overlayEditing=true;
            host.keyboard(true);
        }
        input.requestFocus();
        if (hasWindowFocus()) showKeyboard();
    }
    // The full app and overlay can both edit the same record.
    private boolean unchanged(Task task) {
        if(task.encode().equals(db.getString(task.id,null))) return true;
        input.setError("Task changed. Cancel and reopen it.");
        return false;
    }
    // The overlay only receives window focus after WindowManager applies its new flags.
    @Override public void onWindowFocusChanged(boolean focused) {
        super.onWindowFocusChanged(focused);
        if (focused && editing()) showKeyboard();
    }
    private void showKeyboard() {
        input.post(()->{
            if (editing() && input.hasWindowFocus()) ime().showSoftInput(input,InputMethodManager.SHOW_IMPLICIT);
        });
    }
    private InputMethodManager ime() {return getContext().getSystemService(InputMethodManager.class);}
    void endEdit() {
        ime().hideSoftInputFromWindow(getWindowToken(),0);
        removeView(editor);
        editor=null;
        if(host==null) mainEditing=false;
        if(!profiles.active().equals(profile)) bindProfile();
        input=null;
        applyTheme();
        for (int i=0;i<getChildCount();i++) getChildAt(i).setVisibility(VISIBLE);
        if (host!=null) {
            overlayEditing=false;
            host.keyboard(false);
        }
        refresh();
    }
    @Override public boolean dispatchKeyEvent(KeyEvent event) {
        if (editing() && event.getKeyCode()==KeyEvent.KEYCODE_BACK) {
            if (event.getAction()==KeyEvent.ACTION_UP) endEdit();
            return true;
        }
        return super.dispatchKeyEvent(event);
    }
}
