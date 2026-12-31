package app.stopwatch.pocket;

import android.accounts.Account;
import android.accounts.AccountManager;
import android.app.*;
import android.content.*;
import android.os.Bundle;
import android.widget.*;
import com.google.android.gms.auth.api.identity.*;
import com.google.android.gms.common.api.Scope;
import java.io.*;
import java.net.*;
import java.util.*;
import org.json.*;

public final class DriveActivity extends Activity {
    static final String SCOPE="https://www.googleapis.com/auth/drive.appdata";
    private Profiles profiles;
    private String local;
    private TextView status;

    @Override protected void onCreate(Bundle state) {
        super.onCreate(state);
        ((AutoDrive)getApplication()).manual(true);
        profiles=new Profiles(this);
        local=state==null ? profiles.active() : state.getString("local");
        status=new TextView(this);
        status.setPadding(32,64,32,32);
        status.setText("Connecting to Google Drive…");
        setContentView(status);
        if(state==null) {
            try {
                startActivityForResult(AccountManager.newChooseAccountIntent(null,null,
                    new String[]{"com.google"},null,null,null,null),1);
            } catch(Exception e) { failed(); }
        } else if(state.getBoolean("loading")) failed();
    }

    @Override protected void onDestroy() {
        ((AutoDrive)getApplication()).manual(false);
        super.onDestroy();
    }

    private boolean loading;
    @Override protected void onSaveInstanceState(Bundle state) {
        state.putString("local",local);
        state.putBoolean("loading",loading);
        super.onSaveInstanceState(state);
    }

    @Override protected void onActivityResult(int request,int result,Intent data) {
        super.onActivityResult(request,result,data);
        if(result!=RESULT_OK || data==null) { finish(); return; }
        try {
            AuthorizationClient client=Identity.getAuthorizationClient(this);
            if(request==1) {
                Account account=new Account(data.getStringExtra(AccountManager.KEY_ACCOUNT_NAME),"com.google");
                AuthorizationRequest auth=AuthorizationRequest.builder().setAccount(account)
                    .setRequestedScopes(Collections.singletonList(new Scope(SCOPE))).build();
                loading=true;
                client.authorize(auth).addOnSuccessListener(this,this::authorized)
                    .addOnFailureListener(this,e->failed());
            } else authorized(client.getAuthorizationResultFromIntent(data));
        } catch(Exception e) { failed(); }
    }

    private void failed() {
        if(!isFinishing() && !isDestroyed())
            status.setText("Couldn’t load Drive profiles. Go back and try again. Review changes before retrying.");
    }

    private void authorized(AuthorizationResult result) {
        if(result.hasResolution()) {
            try {
                loading=false;
                startIntentSenderForResult(result.getPendingIntent().getIntentSender(),2,null,0,0,0);
            } catch(Exception e) { failed(); }
            return;
        }
        loading=true;
        new Thread(()->{
            try {
                String token=result.getAccessToken();
                JSONObject user=get(token,"about?fields=user(permissionId,emailAddress)").getJSONObject("user");
                String query=URLEncoder.encode("trashed = false and appProperties has { key='kind' and value='pocket-profile-v1' }","UTF-8");
                List<String> filesById=new ArrayList<>(), ids=new ArrayList<>(), names=new ArrayList<>();
                String page="";
                do {
                    JSONObject response=get(token,"files?spaces=appDataFolder&fields=nextPageToken,files(id,name,appProperties)&q="+query+page);
                    JSONArray files=response.getJSONArray("files");
                    for(int i=0;i<files.length();i++) {
                        JSONObject file=files.getJSONObject(i);
                        String id=UUID.fromString(file.getJSONObject("appProperties").getString("profileId")).toString();
                        filesById.add(file.getString("id"));
                        ids.add(user.getString("permissionId")+"/"+id);
                        names.add(file.getString("name")+" · "+id.substring(0,8));
                    }
                    String next=response.optString("nextPageToken");
                    page=next.isEmpty() ? "" : "&pageToken="+URLEncoder.encode(next,"UTF-8");
                } while(!page.isEmpty() && !isDestroyed());
                runOnUiThread(()->showProfiles(user.optString("emailAddress"),ids,names,filesById,token));
            } catch(Exception e) { runOnUiThread(this::failed); }
        }).start();
    }

    private static JSONObject get(String token,String path) throws Exception {
        HttpURLConnection c=(HttpURLConnection)new URL("https://www.googleapis.com/drive/v3/"+path).openConnection();
        try {
            c.setInstanceFollowRedirects(false);
            c.setConnectTimeout(15000);
            c.setReadTimeout(20000);
            c.setRequestProperty("Authorization","Bearer "+token);
            try(BufferedReader reader=new BufferedReader(new InputStreamReader(c.getInputStream(),"UTF-8"))) {
                StringBuilder text=new StringBuilder();
                String line;
                while((line=reader.readLine())!=null) text.append(line);
                return new JSONObject(text.toString());
            }
        } finally { c.disconnect(); }
    }

    private void showProfiles(String account,List<String> ids,List<String> names,List<String> files,String token) {
        if(isFinishing() || isDestroyed()) return;
        String key="drive."+local;
        status.setText(account+"\n"+(ids.isEmpty() ? "Create a Drive profile on Windows first." : "Choose a Drive profile to preview changes."));
        new AlertDialog.Builder(this).setTitle(account+"\nDrive profile for "+profiles.name(local))
            .setSingleChoiceItems(names.toArray(new String[0]),ids.indexOf(profiles.index.getString(key,null)),null)
            .setPositiveButton("Preview",(dialog,which)->{
                int selected=((AlertDialog)dialog).getListView().getCheckedItemPosition();
                if(selected>=0 && local.equals(profiles.active())) {
                    String target=ids.get(selected);
                    for(String id:profiles.ids()) if(!id.equals(local) && target.equals(profiles.index.getString("drive."+id,null))) {
                        status.setText("Already selected for "+profiles.name(id));
                        return;
                    }
                    preview(new DriveSync(profiles,local,target,files.get(selected),token,account),names.get(selected));
                    return;
                }
                finish();
            }).setNegativeButton("Cancel",(d,i)->finish())

            .setOnCancelListener(d->finish()).show();
    }

    private void preview(DriveSync sync,String name) {
        status.setText("Checking changes…");
        new Thread(()->{
            try {
                String summary=sync.preview();
                runOnUiThread(()->{
                    if(isFinishing() || isDestroyed()) return;
                    new AlertDialog.Builder(this).setTitle("Sync "+profiles.name(local)+" with "+name+"?")
                        .setMessage(summary+"\nAuto-sync follows your setting under ⚙ → Auto-sync.").setNegativeButton("Cancel",(d,i)->finish())
                        .setPositiveButton("Sync now",(d,i)->transfer(sync))
                        .setOnCancelListener(d->finish()).show();
                });
            } catch(Exception e) { runOnUiThread(()->syncError(e)); }
        }).start();
    }

    private void syncError(Exception e) {
        if(e instanceof IllegalStateException) status.setText("Profile mismatch, conflicting edits or changed tasks. Check both lists and retry.");
        else failed();
    }

    private void transfer(DriveSync sync) {
        status.setText("Syncing…");
        new Thread(()->{
            try {
                sync.upload();
                runOnUiThread(()->{
                    try {
                        sync.apply();
                        Toast.makeText(this,"Tasks synced",Toast.LENGTH_SHORT).show();
                        finish();
                    } catch(Exception e) { syncError(e); }
                });
            } catch(Exception e) { runOnUiThread(()->syncError(e)); }
        }).start();
    }
}
