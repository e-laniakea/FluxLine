package com.fluxline.dashboard;
import java.io.*;
import java.nio.charset.StandardCharsets;

public final class DashboardTests {
    static String doc(String body){
        return "<!doctype html><html lang='zh'><head><meta charset='utf-8'>"+Dashboard.MARK+
        "<title>FluxLine</title></head><body>"+body+"</body></html>";
    }
    static void check(boolean ok,String reason){if(!ok)throw new AssertionError(reason);}
    static String read(String html)throws IOException{
        return Dashboard.read(new ByteArrayInputStream(html.getBytes(StandardCharsets.UTF_8)));
    }
    public static void main(String[] args)throws Exception{
        for(String reject:new String[]{"<html></html>",doc("<script>bad</script>"),doc("<iframe src='evil'>"),
              doc("<meta http-equiv=refresh content='0'>"),doc("<form>"),doc("<base href='evil'>")}){
            try{read(reject);throw new AssertionError("unexpected HTML");}catch(IOException expected){}
        }
        try{Dashboard.read(new ByteArrayInputStream(new byte[Dashboard.MAX_BYTES+1]));throw new AssertionError("oversize");}
        catch(IOException expected){}
        try{Dashboard.read(new ByteArrayInputStream(new byte[]{-128}));throw new AssertionError("bad encoding");}
        catch(IOException expected){}
        String valid=read(doc("剩余 48%"));
        check(valid.contains("剩余 48%")&&valid.contains("Content-Security-Policy")&&valid.contains(".wrap>header"),"HTML sanitizer");
        for(String filename:args){
            try(FileInputStream stream=new FileInputStream(filename)){
                String real=Dashboard.read(stream);
                check(real.contains(Dashboard.MARK),"real dashboard");
                System.out.println("OK  cloud HTML compatibility, "+real.length()+" chars");
            }
        }
        System.out.println("OK  HTML format, size, CSP, UTF-8");
    }
}
