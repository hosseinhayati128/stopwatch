package app.stopwatch.pocket;

import android.app.Instrumentation;
import android.content.Context;
import android.os.Bundle;

public final class ProfileInstrument extends Instrumentation {
    @Override public void onCreate(Bundle args) { start(); }

    private void check(boolean ok) {
        if(!ok) throw new AssertionError("Unexpected profile state");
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
            result.putString("result","PASS: migration, switching, isolation, duplicate rejection and rename");
            finish(-1,result);
        } catch(Throwable ex) {
            result.putString("result",android.util.Log.getStackTraceString(ex));
            finish(0,result);
        }
    }
}
