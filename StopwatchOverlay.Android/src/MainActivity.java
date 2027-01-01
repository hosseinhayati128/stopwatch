package app.stopwatch.pocket;

import android.app.*;
import android.content.*;
import android.graphics.*;
import android.net.Uri;
import android.os.*;
import android.provider.Settings;
import android.view.*;
import android.widget.*;

public final class MainActivity extends Activity implements SharedPreferences.OnSharedPreferenceChangeListener {
    private TaskPanel panel;
    private Profiles profiles;
    private Button profileButton;
    private Button start;
    private boolean waiting;

    @Override public void onCreate(Bundle state) {
        super.onCreate(state);
        waiting = state!=null && state.getBoolean("waiting");
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setBackgroundColor(0xff0b141e);
        panel = new TaskPanel(this,null);
        int pad=panel.dp(16);
        root.setOnApplyWindowInsetsListener((v,insets)->{
            v.setPadding(pad+insets.getSystemWindowInsetLeft(),pad+insets.getSystemWindowInsetTop(),
                    pad+insets.getSystemWindowInsetRight(),pad+insets.getSystemWindowInsetBottom());
            return insets;
        });
        LinearLayout controls = new LinearLayout(this);
        start = new Button(this);
        start.setTextColor(TaskPanel.MINT);
        start.setBackground(TaskPanel.shape(TaskPanel.SOFT,pad));
        start.setAllCaps(false);
        start.setOnClickListener(v->{
            if (FloatingService.running) {
                stopService(new Intent(this,FloatingService.class));
                start.setText("Float over other apps");
            } else if (Settings.canDrawOverlays(this)) {
                openBubble();
            } else {
                waiting=true;
                try {
                    startActivity(new Intent(Settings.ACTION_MANAGE_OVERLAY_PERMISSION,
                            Uri.parse("package:"+getPackageName())));
                } catch (ActivityNotFoundException e) {
                    waiting=false;
                    Toast.makeText(this,"Enable Display over other apps for Pocket Tasks in Settings",Toast.LENGTH_LONG).show();
                }
            }
        });
        controls.addView(start,new LinearLayout.LayoutParams(0,panel.dp(52),1));
        Button theme = new Button(this);
        theme.setText("Theme");
        theme.setAllCaps(false);
        theme.setTextColor(Nika.IVORY);
        theme.setBackgroundColor(Color.TRANSPARENT);
        theme.setOnClickListener(v->new AlertDialog.Builder(this).setTitle("To-do theme")
                .setSingleChoiceItems(Nika.NAMES,Nika.selected(this),(dialog,index)->{
                    getSharedPreferences("appearance",0).edit().putInt("theme",index).apply();
                    panel.applyTheme();
                    dialog.dismiss();
                }).setNegativeButton("Cancel",null).show());
        controls.addView(theme,panel.dp(78),panel.dp(52));
        Button options = new Button(this);
        options.setText("⚙");
        options.setTextSize(20);
        options.setContentDescription("Floating panel settings");
        options.setBackgroundColor(Color.TRANSPARENT);
        options.setTextColor(TaskPanel.WHITE);
        options.setOnClickListener(v->settings());
        controls.addView(options,panel.dp(52),panel.dp(52));
        root.addView(controls);
        profiles=new Profiles(this);
        profileButton=new Button(this);
        profileButton.setAllCaps(false);
        profileButton.setTextColor(Nika.IVORY);
        profileButton.setBackgroundColor(Color.TRANSPARENT);
        profileButton.setSingleLine();
        profileButton.setEllipsize(android.text.TextUtils.TruncateAt.END);
        profileButton.setOnClickListener(v->chooseProfile());
        Intent drive=new Intent().setClassName(this,getPackageName()+".DriveActivity");
        if(drive.resolveActivity(getPackageManager())!=null) {
            LinearLayout row=new LinearLayout(this);
            root.addView(profileButton,new LinearLayout.LayoutParams(-1,panel.dp(48)));
            Button connect=new Button(this);
            connect.setText("Drive");
            connect.setOnClickListener(v->startActivity(drive));
            row.addView(connect,new LinearLayout.LayoutParams(0,panel.dp(48),1));
            Button telegram=new Button(this);
            telegram.setText("Telegram");
            telegram.setAllCaps(false);
            telegram.setOnClickListener(v->((SyncHost)getApplication()).telegram(this));
            row.addView(telegram,new LinearLayout.LayoutParams(0,panel.dp(48),1));
            Button habitica=new Button(this);
            habitica.setText("Habitica");
            habitica.setAllCaps(false);
            habitica.setOnClickListener(v->((SyncHost)getApplication()).habitica(this));
            row.addView(habitica,new LinearLayout.LayoutParams(0,panel.dp(48),1));
            root.addView(row);
        } else root.addView(profileButton,new LinearLayout.LayoutParams(-1,panel.dp(48)));
        updateProfile();
        LinearLayout.LayoutParams area = new LinearLayout.LayoutParams(-1,0,1);
        root.addView(panel,area);
        FrameLayout center = new FrameLayout(this) {
            @Override protected void onMeasure(int width, int height) {
                root.getLayoutParams().width=Math.min(View.MeasureSpec.getSize(width),panel.dp(560));
                super.onMeasure(width,height);
            }
        };
        center.setBackgroundColor(0xff0b141e);
        center.addView(root,new FrameLayout.LayoutParams(panel.dp(560),-1,Gravity.CENTER));
        setContentView(center);
    }
    @Override public void onSharedPreferenceChanged(SharedPreferences prefs,String key) {
        if("active".equals(key)) updateProfile();
    }
    private void updateProfile() {
        profileButton.setText("Profile: "+profiles.name(profiles.active())+"  ▾");
    }

    private void chooseProfile() {
        if(panel.editing() || TaskPanel.overlayEditing) {
            Toast.makeText(this,"Finish editing before changing profiles",Toast.LENGTH_SHORT).show();
            return;
        }
        java.util.List<String> ids=profiles.ids();
        String current=profiles.active();
        String[] names=new String[ids.size()];
        for(int i=0;i<names.length;i++) names[i]=profiles.name(ids.get(i));
        AlertDialog.Builder chooser=new AlertDialog.Builder(this).setTitle("Task profiles")
                .setSingleChoiceItems(names,ids.indexOf(current),(d,i)->{
                    profiles.select(ids.get(i));
                    updateProfile();
                    d.dismiss();
                }).setPositiveButton("New",(d,i)->nameProfile(null))
                .setNeutralButton("Rename",(d,i)->nameProfile(current));
        if(!current.equals(profiles.index.getString("original",null)) &&
                !getSharedPreferences("telegram",0).contains("route."+current) &&
                !current.equals(getSharedPreferences("habitica",0).getString("profile",null)) &&
                profiles.records(current).getAll().isEmpty()) {
            chooser.setNegativeButton("Remove empty",(d,i)->{
                if(profiles.records(current).getAll().isEmpty()) {
                    profiles.select(profiles.index.getString("original",null));
                    profiles.options(current).edit().clear().apply();
                    profiles.index.edit().remove("name."+current).remove("drive."+current).apply();
                    updateProfile();
                }
            });
        }
        chooser.show();
    }

    private void nameProfile(String id) {
        EditText name=new EditText(this);
        name.setSingleLine();
        name.setHint("Work, Study…");
        if(id!=null) name.setText(profiles.name(id));
        FrameLayout field=new FrameLayout(this);
        field.setPadding(panel.dp(20),0,panel.dp(20),0);
        field.addView(name);
        AlertDialog dialog=new AlertDialog.Builder(this).setTitle(id==null ? "New profile" : "Rename profile")
                .setView(field)
                .setNegativeButton("Cancel",null).setPositiveButton("Save",null).show();
        dialog.getButton(AlertDialog.BUTTON_POSITIVE).setOnClickListener(v->{
            try {
                profiles.save(id,name.getText().toString());
                updateProfile();
                dialog.dismiss();
            } catch(IllegalArgumentException ex) { name.setError(ex.getMessage()); }
        });
    }

    private void settings() {
        SharedPreferences prefs=getSharedPreferences("appearance",0);
        boolean[] values={prefs.getBoolean("compact",false),prefs.getBoolean("translucent",false)};
        AlertDialog.Builder builder=new AlertDialog.Builder(this).setTitle("Floating panel");
        if(getApplication() instanceof SyncHost) {
            SyncHost sync=(SyncHost)getApplication();
            builder.setTitle("Floating panel · "+sync.status())
                .setNeutralButton("Auto-sync",(dialog,which)->sync.settings(this));
        }
        builder
            .setMultiChoiceItems(new String[]{"Compact size","85% opacity"},values,
                (dialog,i,checked)->values[i]=checked)
            .setPositiveButton("Apply",(dialog,which)->prefs.edit()
                .putBoolean("compact",values[0]).putBoolean("translucent",values[1]).apply())
            .setNegativeButton("Cancel",null).show();
    }
    @Override public void onSaveInstanceState(Bundle out) {
        out.putBoolean("waiting",waiting);
        super.onSaveInstanceState(out);
    }
    @Override public void onStart() {
        super.onStart();
        profiles.index.registerOnSharedPreferenceChangeListener(this);
        updateProfile();
        if(getApplication() instanceof SyncHost) ((SyncHost)getApplication()).screen(true);
    }
    @Override public void onStop() {
        if(getApplication() instanceof SyncHost) ((SyncHost)getApplication()).screen(false);
        profiles.index.unregisterOnSharedPreferenceChangeListener(this);
        super.onStop();
    }
    @Override public void onResume() {
        super.onResume();
        panel.refresh();
        start.setText(FloatingService.running ? "Stop floating" : "Float over other apps");
        if (waiting) {
            waiting=false;
            if (Settings.canDrawOverlays(this)) openBubble();
        }
    }
    private void openBubble() {
        if (Build.VERSION.SDK_INT>=33 && checkSelfPermission("android.permission.POST_NOTIFICATIONS")!=0
                && !getPreferences(0).getBoolean("asked",false)) {
            getPreferences(0).edit().putBoolean("asked",true).apply();
            requestPermissions(new String[]{"android.permission.POST_NOTIFICATIONS"},1);
            return;
        }
        Intent service = new Intent(this,FloatingService.class);
        if (Build.VERSION.SDK_INT>=26) startForegroundService(service);
        else startService(service);
        finish();
    }
    @Override public void onRequestPermissionsResult(int code,String[] names,int[] results) {
        super.onRequestPermissionsResult(code,names,results);
        if (code==1 && Settings.canDrawOverlays(this)) openBubble();
    }
    @Override public void onBackPressed() {
        if (panel.editing()) panel.endEdit();
        else if(!panel.closePicker()) super.onBackPressed();
    }
}
