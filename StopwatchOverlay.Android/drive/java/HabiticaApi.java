package app.stopwatch.pocket;

import android.content.SharedPreferences;
import java.io.*;
import java.net.*;
import java.util.*;
import org.json.*;

final class HabiticaApi {
    static String uuid(String value) {
        if(!UUID.fromString(value).toString().equalsIgnoreCase(value)) throw new IllegalArgumentException();
        return value.toLowerCase(Locale.ROOT);
    }

    static final class Error extends IOException {
        final int status;
        Error(int status) {this.status=status;}
    }

    static long deadline(HttpURLConnection c,int status,long now) {
        long next=now+(status==429 ? 60000 : 30000);
        String retry=c.getHeaderField("Retry-After");
        if(retry!=null) {
            try {next=Math.max(next,now+Long.parseLong(retry)*1000L);}
            catch(NumberFormatException e){next=Math.max(next,c.getHeaderFieldDate("Retry-After",0));}
        }
        if(status==429 || "0".equals(c.getHeaderField("X-RateLimit-Remaining"))) {
            String reset=c.getHeaderField("X-RateLimit-Reset");
            if(reset!=null) {
                try {
                    long time=Long.parseLong(reset);
                    next=Math.max(next,time<100000000000L ? time*1000 : time);
                } catch(NumberFormatException e){next=Math.max(next,c.getHeaderFieldDate("X-RateLimit-Reset",0));}
            }
        }
        return next;
    }

    static boolean taskNotFound(JSONObject error) {
        return Boolean.FALSE.equals(error.opt("success")) && ("NotFound".equals(error.optString("error"))
                || "TaskNotFound".equals(error.optString("error")));
    }

    static String clientId(android.content.Context context) throws IOException {
        try(BufferedReader in=new BufferedReader(new InputStreamReader(context.getAssets().open("habitica-author.txt"),"UTF-8"))) {
            return uuid(in.readLine().trim())+"-StopwatchOverlay";
        }
    }

    static Object call(android.content.Context context,SharedPreferences state,String method,String path,JSONObject body) throws Exception {
        String user=uuid(state.getString("user",""));
        String key=LocalSecret.protect("PocketHabitica",state.getString("token",""),false);
        String client=clientId(context);
        HttpURLConnection c=(HttpURLConnection)new URL("https://habitica.com/api/v3/tasks/"+path).openConnection();
        try {
            c.setInstanceFollowRedirects(false);
            c.setUseCaches(false);
            c.setConnectTimeout(12000);
            c.setReadTimeout(20000);
            c.setRequestMethod(method);
            c.setRequestProperty("x-api-user",user);
            c.setRequestProperty("x-api-key",key);
            c.setRequestProperty("x-client",client);
            if(body!=null) {
                c.setDoOutput(true);
                c.setRequestProperty("Content-Type","application/json");
                byte[] bytes=body.toString().getBytes("UTF-8");
                c.setFixedLengthStreamingMode(bytes.length);
                try(OutputStream out=c.getOutputStream()){out.write(bytes);}
            }
            int code=c.getResponseCode();
            if(!state.edit().putLong("next",deadline(c,code,System.currentTimeMillis())).commit()) throw new IOException();
            if(code==404 && method.equals("GET") && !path.startsWith("user")) {
                try(InputStream err=c.getErrorStream()) {
                    if(err==null) throw new Error(code);
                    ByteArrayOutputStream bytes=new ByteArrayOutputStream();
                    for(int b;bytes.size()<8192 && (b=err.read())!=-1;) bytes.write(b);
                    if(taskNotFound(new JSONObject(bytes.toString("UTF-8")))) return null;
                }
            }
            if(code<200 || code>=300) throw new Error(code);
            if(method.equals("DELETE") && code==204) return new JSONObject();
            try(InputStream stream=c.getInputStream()) {
                ByteArrayOutputStream buf=new ByteArrayOutputStream();
                byte[] data=new byte[8192];
                for(int n;(n=stream.read(data))!=-1;) {
                    if(buf.size()+n>4194304) throw new IOException();
                    buf.write(data,0,n);
                }
                JSONObject result=new JSONObject(buf.toString("UTF-8"));
                if(!result.getBoolean("success")) throw new IOException();
                return method.equals("DELETE") ? new JSONObject() : result.get("data");
            }
        } finally {c.disconnect();}
    }
}
