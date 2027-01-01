package app.stopwatch.pocket;

import java.io.*;
import java.net.*;
import java.nio.charset.StandardCharsets;
import org.json.*;

class TelegramApi {
    private final String token;
    TelegramApi(String token) {
        if(!token.matches("[0-9]+:[A-Za-z0-9_-]{20,128}")) throw new IllegalArgumentException();
        this.token=token;
    }

    static final class Failure extends IOException {
        final int code,delay;
        Failure(int code,int delay) {this.code=code;this.delay=delay;}
    }

    Object call(String method,JSONObject body) throws Exception {
        HttpURLConnection c=(HttpURLConnection)new URL("https://api.telegram.org/bot"+token+"/"+method).openConnection();
        try {
            c.setInstanceFollowRedirects(false);
            c.setConnectTimeout(10000);
            c.setReadTimeout(15000);
            c.setDoOutput(true);
            c.setRequestProperty("Content-Type","application/json");
            byte[] data=body.toString().getBytes(StandardCharsets.UTF_8);
            c.setFixedLengthStreamingMode(data.length);
            try(OutputStream out=c.getOutputStream()){out.write(data);}
            int status=c.getResponseCode();
            try(InputStream in=status==200 ? c.getInputStream() : c.getErrorStream()) {
                if(in==null) throw new IOException();
                ByteArrayOutputStream bytes=new ByteArrayOutputStream();
                byte[] buf=new byte[4096];
                for(int n;(n=in.read(buf))!=-1;) {
                    if(bytes.size()+n>1048576) throw new IOException();
                    bytes.write(buf,0,n);
                }
                JSONObject json=new JSONObject(bytes.toString("UTF-8"));
                if(json.optBoolean("ok")) return json.get("result");
                String reason=json.optString("description");
                if(method.equals("editMessageText") && reason.contains("message is not modified") ||
                   method.equals("deleteMessage") && reason.contains("message to delete not found")) return true;
                JSONObject params=json.optJSONObject("parameters");
                throw new Failure(status,params==null ? 0 : params.optInt("retry_after"));
            }
        } finally {c.disconnect();}
    }
}
