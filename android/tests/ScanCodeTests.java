package com.laniakea.dashboard;

import com.google.zxing.BarcodeFormat;
import com.google.zxing.common.BitMatrix;
import com.google.zxing.qrcode.QRCodeWriter;
import java.nio.ByteBuffer;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.util.Arrays;

public final class ScanCodeTests {
    private static final String CLOUD="https://laniakea-0123456789ab.example.workers.dev/#AAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAAA";
    private static final String LAN="http://192.168.1.23:18667/0123456789abcdef0123456789abcdef/";
    private static final ScanCode decoder=new ScanCode();

    private static void check(boolean condition,String message) {
        if(!condition)throw new AssertionError(message);
    }

    private static byte[] qr(String value)throws Exception {
        BitMatrix data=new QRCodeWriter().encode(value,BarcodeFormat.QR_CODE,303,303);
        byte[] square=new byte[data.getWidth()*data.getHeight()];
        for(int y=0;y<data.getHeight();++y)for(int x=0;x<data.getWidth();++x)
            square[y*data.getWidth()+x]=(byte)(data.get(x,y)?0:255);
        return square;
    }

    private static void scan(byte[] image,String expected) {
        int side=(int)Math.sqrt(image.length);
        check(side*side==image.length,"bad test image");
        for(int i=0;i<4;i++){
            int w=side+(i%2==0?138:0),h=side+(i%2==0?0:138),stride=w+28;
            int base=15;
            // Last row has no trailing padding. Android may expose a direct ByteBuffer
            // with a nonzero initial position. Vary rotation, contrast and orientation.
            ByteBuffer bytes=ByteBuffer.allocateDirect(base+stride*(h-1)+w);
            bytes.position(base);
            byte[] rotated=new byte[image.length];
            for(int y=0;y<side;++y)for(int x=0;x<side;++x){
                byte p=image[y*side+x];
                rotated[x*side+(side-1-y)]=p;
                bytes.put(base+(y+(h-side)/2)*stride+x+(w-side)/2,(byte)((p&255)*3/5+38));
            }
            String value=decoder.read(bytes.asReadOnlyBuffer(),w,h,stride,1);
            check(expected.equals(value),"camera-frame decode failed at rotation "+i);
            check(bytes.position()==base,"changed original plane position");
            image=rotated;
        }
    }

    public static void main(String[] args)throws Exception{
        check(!ScanCode.accepts(null),"null");
        for(String s:new String[]{"","https://example.org","https://x.y.workers.dev/#"+CLOUD.substring(CLOUD.indexOf('#')+1),
            CLOUD.replace("0123456789ab","0123456789ag"), CLOUD.replace("https://","http://"),
            CLOUD.replace(".dev/",".dev.evil/"),CLOUD.replace(".dev/",".dev:443/"),
            CLOUD.replace("https://","https://name@"),CLOUD.replace("/#","/?k=#"),
            " "+CLOUD, CLOUD+"\n", CLOUD+"x", CLOUD.substring(0,CLOUD.length()-1),
            LAN.replace("192.168","127.0"),LAN.replace("192.168","8.8"),LAN+"?id=x","javascript:alert(1)"})
            check(!ScanCode.accepts(s),"unexpectedly accepted a non-pairing code");
        scan(qr(CLOUD),CLOUD);
        scan(qr(LAN),LAN);
        scan(qr("https://example.org/"),"");
        scan(qr(CLOUD.replace("laniakea","arbitrary")),"");
        byte[] blank=new byte[100*100];
        Arrays.fill(blank,(byte)140);
        check(decoder.read(ByteBuffer.wrap(blank),100,100,100,1)==null,"blank");
        check(decoder.read(ByteBuffer.wrap(blank),100,101,100,1)==null,"short buffer");
        check(decoder.read(ByteBuffer.wrap(blank),100,100,100,2)==null,"wrong plane");
        check(decoder.read(ByteBuffer.wrap(blank),100,100,98,1)==null,"bad stride");
        System.out.println("OK  Camera QR rotation, padded planes, lookalikes, private LAN and malformed input");
        if(args.length>0){
            Path folder=Paths.get(args[0]);
            Path cloud=folder.resolve("sample.qr"), lan=folder.resolve("sample-lan.qr");
            if(Files.exists(cloud)||Files.exists(lan)){
                scan(Files.readAllBytes(cloud),CLOUD);
                scan(Files.readAllBytes(lan),LAN);
                System.out.println("OK  Windows ShareQr -> Android camera decoder, cloud + LAN in 4 orientations");
            }
        }
    }
}
