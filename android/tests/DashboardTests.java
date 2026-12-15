package com.laniakea.dashboard;
import java.io.*;
import java.net.*;
import java.nio.charset.StandardCharsets;

public final class DashboardTests {
    static final String SAMPLE="http://192.168.1.17:18667/0123456789abcdef0123456789abcdef/";
    static String doc(String body){
        return "<!doctype html><html lang='zh'><head><meta charset='utf-8'>"+Dashboard.MARK+
        Dashboard.REFRESH+"<title>Laniakea</title></head><body>"+body+"</body></html>";
    }
    static void check(boolean ok,String reason){if(!ok)throw new AssertionError(reason);}
    static String read(String html)throws IOException{
        return Dashboard.read(new ByteArrayInputStream(html.getBytes(StandardCharsets.UTF_8)));
    }
    static final class Mock extends HttpURLConnection {
        int code=200;
        boolean closed,read;
        String contentType="text/html; charset=utf-8";
        Mock() throws Exception{super(new URL(SAMPLE));}
        @Override public int getResponseCode(){return code;}
        @Override public void disconnect(){closed=true;}
        @Override public boolean usingProxy(){return false;}
        @Override public void connect(){}
        @Override public String getContentType(){return contentType;}
        @Override public long getContentLengthLong(){return -1;}
        @Override public InputStream getInputStream(){
            read=true;
            return new ByteArrayInputStream(doc("<div class='meta line'><span>额度看板</span><span>页面更新 2026/12/15 09:00</span></div>已用 48%").getBytes(StandardCharsets.UTF_8));
        }
    }
    public static void main(String[] args)throws Exception{
        for(String ip:new String[]{"10.0.0.1","10.255.255.254","172.16.1.1","172.31.255.1","192.168.1.1"}) {
            String endpoint=SAMPLE.replace("192.168.1.17",ip);
            check(Dashboard.valid(endpoint),ip);
        }
        for(String ip:new String[]{"192.169.1.1","172.15.0.1","172.32.1.1","10.0.0.256",
            "127.0.0.1","::1","192.168.01.4","192.168.1.17.example","user@192.168.1.17",
            "1.2.3.4","[::ffff:192.168.1.17]","169.254.0.9","2130706433","localhost"}){
            check(!Dashboard.valid(SAMPLE.replace("192.168.1.17",ip)),ip);
        }
        for(String bad:new String[]{null,"", SAMPLE+"/",SAMPLE+"x",SAMPLE+"?id=1",SAMPLE+"#abc",
            SAMPLE.replace(":18667",":0"),SAMPLE.replace(":18667",":65536"),SAMPLE.replace(":18667",":01867"),
            SAMPLE.replace("http:","https:"),SAMPLE.replace("abc","ABC"),SAMPLE.substring(0,SAMPLE.length()-1),
            SAMPLE+"\n",SAMPLE.replace("abc","a%2fb"),SAMPLE.replace("abc","..")}){
            check(!Dashboard.valid(bad),"accepted invalid URL");
            try{Dashboard.fetch(bad,u->{throw new AssertionError("unvalidated URL passed to connector");});throw new AssertionError();}
            catch(IOException expected){}
        }
        for(String reject:new String[]{"<html></html>",doc("<script>bad</script>"),doc("<iframe src='evil'>"),
              doc("<meta http-equiv=refresh content='0'>"),doc("<form>"),doc("<base href='evil'>")}){
            try{read(reject);throw new AssertionError("unexpected HTML");}catch(IOException expected){}
        }
        try{Dashboard.read(new ByteArrayInputStream(new byte[Dashboard.MAX_BYTES+1]));throw new AssertionError("oversize");}
        catch(IOException expected){}
        try{Dashboard.read(new ByteArrayInputStream(new byte[]{-128}));throw new AssertionError("bad encoding");}
        catch(IOException expected){}
        Mock ok=new Mock();
        String html=Dashboard.fetch(SAMPLE,url->ok);
        check(html.contains("已用 48%")&&html.contains("Content-Security-Policy")&&!html.contains(Dashboard.REFRESH),"page");
        check(!html.contains("页面更新")&&html.contains(".wrap>header"),"duplicate toolbar or timestamp");
        check(ok.closed&&!ok.getInstanceFollowRedirects()&&!ok.getUseCaches()&&ok.getReadTimeout()>0,"network policy");
        for(int status:new int[]{201,301,302,307,401,404,500,200}){
            Mock rejected=new Mock();
            rejected.code=status;
            if(status==200)rejected.contentType="application/javascript";
            try{Dashboard.fetch(SAMPLE,url->rejected);throw new AssertionError("response accepted");}catch(IOException expected){}
            check(!rejected.read&&rejected.closed,"response not aborted");
        }
        for(String filename:args){
            try(FileInputStream stream=new FileInputStream(filename)){
                String real=Dashboard.read(stream);
                check(real.contains(Dashboard.MARK)&&!real.contains(Dashboard.REFRESH),"real dashboard");
                System.out.println("OK  companion HTML compatibility, "+real.length()+" chars");
            }
        }
        System.out.println("OK  private IPv4, port, path, scheme, redirect rejection, HTML format, MIME, size, CSP, UTF-8, timeout");
    }
}
