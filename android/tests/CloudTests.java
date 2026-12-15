package com.laniakea.dashboard;

import java.io.*;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Paths;
import java.security.MessageDigest;
import java.util.*;
import javax.crypto.*;
import javax.crypto.spec.*;

public final class CloudTests {
    private static final String SEED="AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
    private static final String ROOT="https://quota-test.mock.workers.dev";
    private static final String SAMPLE=ROOT+"/#"+SEED;
    private static final long TS=1711111111000L;

    private static void check(boolean valid,String reason){
        if(!valid)throw new AssertionError(reason);
    }
    interface Try {void run() throws Exception;}
    static void reject(Try action,String reason) throws Exception{
        try {action.run();throw new AssertionError("Accepted "+reason);}
        catch(IOException expected){}
    }
    private static byte[] key(String part) throws Exception{
        return MessageDigest.getInstance("SHA-256").digest(
                ("laniakea-v1:"+part+":"+SEED).getBytes(StandardCharsets.UTF_8));
    }
    private static String encode(byte[] data){
        return Base64.getUrlEncoder().withoutPadding().encodeToString(data);
    }
    private static String fixture(String page) throws Exception{
        byte[] iv=new byte[16];
        for(int i=0;i<iv.length;i++)iv[i]=(byte)(18+i);
        ByteArrayOutputStream bytes=new ByteArrayOutputStream();
        bytes.write(1);
        bytes.write(iv);
        Cipher c=Cipher.getInstance("AES/CBC/PKCS5Padding");
        c.init(Cipher.ENCRYPT_MODE,new SecretKeySpec(key("enc"),"AES"),new IvParameterSpec(iv));
        bytes.write(c.doFinal(page.getBytes(StandardCharsets.UTF_8)));
        Mac sign=Mac.getInstance("HmacSHA256");
        sign.init(new SecretKeySpec(key("mac"),"HmacSHA256"));
        bytes.write(sign.doFinal(bytes.toByteArray()));
        return encode(bytes.toByteArray());
    }
    static String json(boolean online,boolean busy,int request,int done,String status,String blob){
        return "{\"online\":"+online+",\"busy\":"+busy+",\"updatedAt\":"+
            ("".equals(blob)?0:TS)+",\"heartbeatAt\":"+TS+",\"requested\":"+request+
            ",\"done\":"+done+",\"result\":\""+status+"\""+(blob==null?"":",\"blob\":\""+blob+"\"")+"}";
    }
    static final class Mock extends HttpURLConnection {
        int status=200;
        long bytes=-1;
        boolean closed,consumed;
        String contentType="application/json; charset=utf-8", response;
        final ByteArrayOutputStream payload=new ByteArrayOutputStream();
        Mock(String data)throws Exception {super(new URL(ROOT));response=data;}
        HttpURLConnection start(URL endpoint){this.url=endpoint;return this;}
        @Override public int getResponseCode(){return status;}
        @Override public void disconnect(){closed=true;}
        @Override public boolean usingProxy(){return false;}
        @Override public void connect(){}
        @Override public long getContentLengthLong(){return bytes;}
        @Override public String getContentType(){return contentType;}
        @Override public OutputStream getOutputStream(){return payload;}
        @Override public InputStream getInputStream(){
            consumed=true;
            return new ByteArrayInputStream(response.getBytes(StandardCharsets.UTF_8));
        }
        void policy(boolean post)throws Exception {
            check(getURL().toExternalForm().equals(ROOT+(post?"/v1/refresh":"/v1/state")),"URL leak");
            check(getRequestMethod().equals(post?"POST":"GET"),"method");
            check(("Bearer "+encode(key("read"))).equals(getRequestProperty("Authorization")),"access key");
            check((post?"{}":"").equals(payload.toString("UTF-8")),"unexpected body");
            check(!getRequestProperties().toString().contains(SEED),"pairing seed in header");
            check(!getInstanceFollowRedirects()&&!getUseCaches()&&closed,"cache/redirect/close");
            check(getConnectTimeout()>0&&getReadTimeout()>0,"deadlines");
        }
    }
    public static void main(String[] args)throws Exception{
        check(Cloud.valid(SAMPLE),"cloud URL");
        for(String bad:new String[]{null,"",SAMPLE+"x",SAMPLE.substring(0,SAMPLE.length()-1),
            SAMPLE+"\n",SAMPLE+"=",SAMPLE.replace("#","?seed="),SAMPLE.replace("/#","/other/#"),
            SAMPLE.replace("https:","http:"),SAMPLE.replace("https://","https://user@"),
            SAMPLE.replace("dev/","dev:443/"),SAMPLE.replace("dev/","dev.example/"),
            SAMPLE.replace("dev/","dev.evil.invalid/"),SAMPLE.replace("quota-test.",""),
            SAMPLE.replace("quota-test","-dash"),SAMPLE.replace("quota-test","host%2f"),
            SAMPLE.replace("quota-test","127.0.0.1"),SAMPLE.replace("dev/","dev/?foo=x")}){
            check(!Cloud.valid(bad),"foreign or malformed pairing URL");
            reject(()->new Cloud(bad),"malformed URL");
        }
        Cloud cloud=new Cloud(SAMPLE);
        String page=DashboardTests.doc("剩余 43%");
        String blob=fixture(page);
        check(cloud.page(blob).contains("剩余 43%"),"UTF-8 round trip");
        for(int index:new int[]{0,1,16,17,33,-1}){
            byte[] broken=Base64.getUrlDecoder().decode(blob);
            broken[index<0?broken.length-1:index]^=1;
            reject(()->cloud.page(encode(broken)),"modified version/IV/data/HMAC");
        }
        reject(()->new Cloud(SAMPLE.substring(0,SAMPLE.length()-1)+"Q").page(blob),"wrong pairing");
        reject(()->cloud.page(blob+"="),"padded data");
        reject(()->cloud.page(fixture(DashboardTests.doc("<script>alert(1)</script>"))),"active content");
        reject(()->cloud.page(fixture("not a Laniakea page")),"foreign documents");

        String valid=json(false,false,4,4,"ok",blob);
        for(String bad:new String[]{valid+"0","{}",valid.replace("\"done\":4","\"done\":\"4\""),
            valid.replace("\"done\":4","\"done\":4,\"done\":3"),valid.replace("\"done\":4","\"done\":-4"),
            valid.replace("false","0"),valid.replace("\"result\":\"ok\"","\"result\":\"bad\""),
            valid.replace(blob,""),valid.replace(String.valueOf(TS),"0"),valid.substring(0,valid.length()-1)}){
            reject(()->new Cloud.State(bad,true),"invalid state");
        }

        Mock stale=new Mock(valid);
        Cloud.State old=cloud.fetch(stale::start);
        stale.policy(false);
        check(!old.online&&!old.working()&&old.updatedAt==TS&&old.blob.equals(blob)&&old.summary().contains("离线"),
            "offline machine must retain last timestamp and quota");
        Mock offline=new Mock("");
        offline.status=409;
        check(cloud.refresh(offline::start)==null&&!offline.consumed,"offline refresh");
        offline.policy(true);
        Mock action=new Mock(json(true,false,5,4,"",null));
        action.status=202;
        Cloud.State pending=cloud.refresh(action::start);
        action.policy(true);
        check(pending.working()&&pending.intervalMs()<old.intervalMs(),"pending request");
        check(new Cloud.State(json(true,true,0,0,"",""),true).working(),"automatic collection");
        Cloud.State fresh=new Cloud.State(json(true,false,5,5,"partial",blob),true);
        check(!fresh.working()&&fresh.summary().contains("部分"),"completed with partial results");
        check(!new Cloud.State(json(false,true,9,8,"expired",blob),true).working(),"stale busy flag while offline");
        for(int code:new int[]{201,301,302,307,308,401,403,404,409,410,429,500,503}){
            Mock error=new Mock(valid);
            error.status=code;
            reject(()->cloud.fetch(error::start),"HTTP "+code);
            check(error.closed&&!error.consumed,"error response read");
        }
        Mock wrong=new Mock(valid);wrong.contentType="text/html";
        reject(()->cloud.fetch(wrong::start),"unexpected MIME");
        Mock huge=new Mock(valid);huge.bytes=1500000;
        reject(()->cloud.fetch(huge::start),"overlong response");
        System.out.println("OK  cloud pairing, request policy, offline cache, refresh lifecycle, strict JSON and tamper rejection");
        if(args.length>0){
            String seed=new String(Files.readAllBytes(Paths.get(args[0],"sample.seed")),StandardCharsets.UTF_8).trim();
            String data=new String(Files.readAllBytes(Paths.get(args[0],"sample.blob")),StandardCharsets.UTF_8).trim();
            byte[] html=Files.readAllBytes(Paths.get(args[0],"sample.html"));
            Cloud win=new Cloud(ROOT+"/#"+seed);
            check(Arrays.equals(win.open(data),html),"Windows payload byte mismatch");
            check(win.page(data).contains(Dashboard.MARK),"Windows HTML not supported");
            System.out.println("OK  Windows encrypt -> Android verify/decrypt -> HTML accepted, "+html.length+" bytes");
        }
    }
}
