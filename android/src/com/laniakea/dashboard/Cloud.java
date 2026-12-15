package com.laniakea.dashboard;

import java.io.*;
import java.net.HttpURLConnection;
import java.net.URL;
import java.nio.ByteBuffer;
import java.nio.charset.StandardCharsets;
import java.security.GeneralSecurityException;
import java.security.MessageDigest;
import java.util.Arrays;
import java.util.Base64;
import java.util.HashMap;
import java.util.regex.Matcher;
import java.util.regex.Pattern;
import javax.crypto.Cipher;
import javax.crypto.Mac;
import javax.crypto.spec.IvParameterSpec;
import javax.crypto.spec.SecretKeySpec;

/** Paired native HTTPS client. Neither WebView nor the server ever receives the pairing seed. */
final class Cloud {
    private static final String LABEL = "[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?";
    private static final Pattern ADDRESS = Pattern.compile(
        "(https://"+LABEL+"\\."+LABEL+"\\.workers\\.dev)/#([a-zA-Z0-9_-]{43})");
    private static final int MAX_RESPONSE = 1400 * 1024;
    private static final int IV = 16, MAC = 32;
    private static final Base64.Decoder DECODER = Base64.getUrlDecoder();
    private static final Base64.Encoder ENCODER = Base64.getUrlEncoder().withoutPadding();
    private final String origin, authorization;
    private final byte[] encKey, macKey;

    static boolean valid(String input) {
        return input!=null && input.length()<=208 && ADDRESS.matcher(input).matches();
    }

    Cloud(String input) throws IOException {
        if(!valid(input)) throw new Dashboard.Error("请粘贴电脑生成的完整云端配对链接");
        Matcher m=ADDRESS.matcher(input);
        if(!m.matches()) throw malformed();
        origin=m.group(1);
        String seed=m.group(2);
        try {
            encKey=derive("enc",seed);
            macKey=derive("mac",seed);
            authorization="Bearer "+ENCODER.encodeToString(derive("read",seed));
        }catch(GeneralSecurityException unavailable) {
            throw new Dashboard.Error("手机不支持云同步加密");
        }
    }

    private static byte[] derive(String usage,String seed) throws GeneralSecurityException {
        return MessageDigest.getInstance("SHA-256").digest(
            ("laniakea-v1:"+usage+":"+seed).getBytes(StandardCharsets.UTF_8));
    }

    static final class InvalidPairing extends IOException {
        InvalidPairing() {super("配对已失效，请重新扫描电脑上的二维码或粘贴新链接。");}
    }
    private static Dashboard.Error malformed(){
        return new Dashboard.Error("云端响应格式异常，请检查配对链接或升级看板");
    }

    // Authenticate version, IV and the entire ciphertext before padding is inspected.
    byte[] open(String encoded) throws IOException {
        try {
            if(encoded==null || encoded.length()>MAX_RESPONSE)throw malformed();
            byte[] data=DECODER.decode(encoded);
            int end=data.length-MAC, length=end-1-IV;
            if(length<16 || length%16!=0 || length>Dashboard.MAX_BYTES+16 || data[0]!=1 ||
               !ENCODER.encodeToString(data).equals(encoded)) throw malformed();
            Mac hmac=Mac.getInstance("HmacSHA256");
            hmac.init(new SecretKeySpec(macKey,"HmacSHA256"));
            hmac.update(data,0,end);
            if(!MessageDigest.isEqual(hmac.doFinal(),Arrays.copyOfRange(data,end,data.length)))
                throw new GeneralSecurityException();
            Cipher cipher=Cipher.getInstance("AES/CBC/PKCS5Padding");
            cipher.init(Cipher.DECRYPT_MODE,new SecretKeySpec(encKey,"AES"),new IvParameterSpec(data,1,IV));
            return cipher.doFinal(data,1+IV,length);
        } catch(GeneralSecurityException|IllegalArgumentException e) {
            throw new Dashboard.Error("云端数据校验失败，请核对配对链接");
        }
    }

    String page(String blob) throws IOException {
        return Dashboard.read(new ByteArrayInputStream(open(blob)));
    }

    static final class State {
        final boolean online, busy;
        final long updatedAt, heartbeatAt, requested, done;
        final String result, blob;
        State(String json,boolean includePage) throws IOException {
            Fields data=new Fields(json);
            online=data.flag("online");
            busy=data.flag("busy");
            updatedAt=data.number("updatedAt");
            heartbeatAt=data.number("heartbeatAt");
            requested=data.number("requested");
            done=data.number("done");
            result=data.string("result");
            if(!result.matches("ok|partial|failed|expired|"))throw malformed();
            blob=includePage?data.string("blob"):"";
            if(includePage && (updatedAt==0)!=blob.isEmpty())throw malformed();
        }
        boolean working() {return online&&(busy||requested>done);}
        int intervalMs() {return working()?9000:30000;}
        String summary() {
            if(!online)return "电脑离线";
            if(busy)return "电脑正在查询";
            if(requested>done)return "已请求刷新，等待电脑响应";
            if("partial".equals(result))return "电脑在线 · 部分项目未更新";
            if("failed".equals(result))return "电脑在线 · 上次查询失败";
            if("expired".equals(result))return "电脑在线 · 上次请求已过期";
            return "电脑在线";
        }
    }

    // v1 is deliberately a flat ASCII object with plain field names, unescaped
    // base64url/status labels, booleans and nonnegative integers. Reject duplicate
    // fields, unexpected types and nested data. No general JSON evaluation.
    private static final class Fields {
        private static final Pattern MEMBER=Pattern.compile(
            "\\s*\"([A-Za-z][A-Za-z0-9_]{0,31})\"\\s*:\\s*(\"[A-Za-z0-9_-]*+\"|true|false|0|[1-9][0-9]{0,15})\\s*");
        private final HashMap<String,String> values=new HashMap<>();
        Fields(String input) throws IOException {
            String json=input.trim();
            if(json.length()>MAX_RESPONSE||!json.startsWith("{")||!json.endsWith("}"))throw malformed();
            Matcher member=MEMBER.matcher(json);
            int pos=1,end=json.length()-1;
            while(true) {
                if(!member.region(pos,end).lookingAt()||values.size()>=24||
                   values.put(member.group(1),member.group(2))!=null)throw malformed();
                pos=member.end();
                if(pos==end)break;
                if(json.charAt(pos++)!=',')throw malformed();
            }
        }
        String string(String name) throws IOException {
            String v=values.get(name);
            if(v==null||v.charAt(0)!='"')throw malformed();
            return v.substring(1,v.length()-1);
        }
        boolean flag(String name) throws IOException {
            String v=values.get(name);
            if("true".equals(v))return true;
            if("false".equals(v))return false;
            throw malformed();
        }
        long number(String name) throws IOException {
            String v=values.get(name);
            if(v==null||!Character.isDigit(v.charAt(0)))throw malformed();
            return Long.parseLong(v);
        }
    }

    State fetch(Dashboard.Open connector) throws IOException {return request(false,connector);}

    /** Only an explicit user tap calls this method. Automatic retries always use GET. */
    State refresh(Dashboard.Open connector) throws IOException {return request(true,connector);}

    private State request(boolean refresh, Dashboard.Open connector) throws IOException {
        if(Thread.currentThread().isInterrupted())throw new InterruptedIOException();
        URL url=new URL(origin+(refresh?"/v1/refresh":"/v1/state"));
        HttpURLConnection h=connector.get(url);
        try {
            h.setConnectTimeout(9000);
            h.setReadTimeout(12000);
            h.setUseCaches(false);
            h.setInstanceFollowRedirects(false);
            h.setRequestMethod(refresh?"POST":"GET");
            h.setRequestProperty("Authorization",authorization);
            h.setRequestProperty("Cache-Control","no-store");
            h.setRequestProperty("Accept","application/json");
            h.setRequestProperty("Accept-Encoding","identity");
            if(refresh){
                h.setRequestProperty("Content-Type","application/json");
                h.setDoOutput(true);
                h.setFixedLengthStreamingMode(2);
                try(OutputStream out=h.getOutputStream()){out.write(new byte[]{'{','}'});}
            }
            int status=h.getResponseCode();
            if(status==401)throw new InvalidPairing();
            if(status==403)throw new Dashboard.Error("当前网络无权访问云端，请检查网络或配对地址");
            // Re-read the server's authoritative status even if the machine
            // went offline between the last heartbeat and the refresh tap.
            if(status==409&&refresh)return null;
            if(status==429)throw new Dashboard.Error("刷新较频繁，请稍后重试");
            if(status==404||status==410)throw new Dashboard.Error("未找到云看板，请核对配对地址");
            if(status!=200 && !(refresh&&status==202))
                throw new Dashboard.Error("云服务暂时不可用（HTTP "+status+"）");
            String type=h.getContentType();
            int max=refresh?8192:MAX_RESPONSE;
            if(type==null || !"application/json".equalsIgnoreCase(type.split(";",2)[0].trim())||
               h.getContentLengthLong()>max)throw malformed();
            try(InputStream in=h.getInputStream()) {
                return new State(Dashboard.readUtf8(in,max),!refresh);
            }
        } finally {
            h.disconnect();
        }
    }
}
