package com.laniakea.dashboard;

import com.google.zxing.BinaryBitmap;
import com.google.zxing.DecodeHintType;
import com.google.zxing.PlanarYUVLuminanceSource;
import com.google.zxing.ReaderException;
import com.google.zxing.common.HybridBinarizer;
import com.google.zxing.qrcode.QRCodeReader;
import java.nio.ByteBuffer;
import java.util.Arrays;
import java.util.Collections;
import java.util.regex.Pattern;

/** Camera-independent pairing decoder. No intent, network or storage access. */
final class ScanCode {
    private static final Pattern WORKER = Pattern.compile("https://laniakea-[0-9a-f]{12}\\.");
    private final QRCodeReader reader = new QRCodeReader();
    private byte[] luminance = new byte[0];

    static boolean accepts(String value) {
        return Dashboard.valid(value) || (Cloud.valid(value) && WORKER.matcher(value).lookingAt());
    }

    // Android YUV_420_888 plane 0 is 8-bit luminance. Allow row padding, including
    // a shorter last row. Match the square, center-cropped camera preview.
    // null = no code, empty string = unrelated QR, otherwise the exact pairing.
    String read(ByteBuffer y, int width, int height, int stride, int pixelStride) {
        int side = Math.min(width,height);
        if(y==null || side<64 || side>1920 || pixelStride!=1 || stride<width ||
           (long)(height-1)*stride+width>y.remaining())return null;
        if(luminance.length!=side*side)luminance=new byte[side*side];
        ByteBuffer view=y.duplicate();
        int start=view.position()+(height-side)/2*stride+(width-side)/2;
        try {
            for(int row=0;row<side;row++){
                view.position(start+row*stride);
                view.get(luminance,row*side,side);
            }
            PlanarYUVLuminanceSource source=new PlanarYUVLuminanceSource(
                luminance,side,side,0,0,side,side,false);
            BinaryBitmap image=new BinaryBitmap(new HybridBinarizer(source));
            String value=reader.decode(image,Collections.singletonMap(DecodeHintType.TRY_HARDER,true)).getText();
            return accepts(value)?value:"";
        } catch(ReaderException|RuntimeException unreadable) {
            return null;
        } finally {
            reader.reset();
            Arrays.fill(luminance,(byte)0);
        }
    }
}
