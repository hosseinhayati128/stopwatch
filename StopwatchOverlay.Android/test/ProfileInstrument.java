package app.stopwatch.pocket;

import android.app.Instrumentation;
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
            java.util.concurrent.FutureTask<Void> test=new java.util.concurrent.FutureTask<>(()->{checkReader(c);return null;});
            runOnMainSync(test);
            test.get();
            result.putString("result","PASS: floating profile switch, return, cancel, main reader, floating Pixel frame, task expand/collapse and inline subtask");
            finish(-1,result);
        } catch(Throwable ex) {
            result.putString("result",android.util.Log.getStackTraceString(ex));
            finish(0,result);
        }
    }
}
