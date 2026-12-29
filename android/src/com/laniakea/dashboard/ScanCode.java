package com.laniakea.dashboard;

import com.google.zxing.BinaryBitmap;
import com.google.zxing.DecodeHintType;
import com.google.zxing.LuminanceSource;
import com.google.zxing.PlanarYUVLuminanceSource;
import com.google.zxing.ReaderException;
import com.google.zxing.common.GlobalHistogramBinarizer;
import com.google.zxing.common.HybridBinarizer;
import com.google.zxing.qrcode.QRCodeReader;
import java.nio.ByteBuffer;
import java.util.Arrays;
import java.util.EnumMap;
import java.util.Map;

/** Multi-pass camera-independent QR decoder resilient to monitor glare, moire and distance. */
final class ScanCode {
    private static final Map<DecodeHintType, Object> HINTS = new EnumMap<>(DecodeHintType.class);
    static {
        HINTS.put(DecodeHintType.TRY_HARDER, Boolean.TRUE);
        HINTS.put(DecodeHintType.ALSO_INVERTED, Boolean.TRUE);
    }

    private final QRCodeReader reader = new QRCodeReader();
    private byte[] luminance = new byte[0];
    private byte[] halfBuf = new byte[0];
    private byte[] stretchBuf = new byte[0];

    static boolean accepts(String value) {
        return Cloud.validQuickLink(value);
    }

    private String tryDecode(LuminanceSource source) {
        try {
            return reader.decode(new BinaryBitmap(new HybridBinarizer(source)), HINTS).getText();
        } catch (ReaderException | RuntimeException ignored) {
            reader.reset();
        }
        try {
            return reader.decode(new BinaryBitmap(new GlobalHistogramBinarizer(source)), HINTS).getText();
        } catch (ReaderException | RuntimeException ignored) {
            reader.reset();
            return null;
        }
    }

    // 2x2 box average downsample: suppresses LCD monitor Moire interference and camera sensor noise.
    private String tryDownsampled(int side) {
        int half = side / 2;
        if (half < 160) return null;
        if (halfBuf.length != half * half) halfBuf = new byte[half * half];
        for (int y = 0; y < half; y++) {
            int r0 = (y * 2) * side, r1 = r0 + side, dst = y * half;
            for (int x = 0; x < half; x++) {
                int c = x * 2;
                int avg = ((luminance[r0 + c] & 255) + (luminance[r0 + c + 1] & 255) +
                           (luminance[r1 + c] & 255) + (luminance[r1 + c + 1] & 255)) >> 2;
                halfBuf[dst + x] = (byte) avg;
            }
        }
        return tryDecode(new PlanarYUVLuminanceSource(halfBuf, half, half, 0, 0, half, half, false));
    }

    // Auto-levels contrast stretch: rescues washed-out / overexposed monitor QR codes in dark rooms.
    private String tryContrastStretched(int side, int off, int crop) {
        int total = crop * crop;
        if (stretchBuf.length != total) stretchBuf = new byte[total];
        int min = 255, max = 0;
        for (int y = 0; y < crop; y++) {
            int src = (off + y) * side + off;
            for (int x = 0; x < crop; x++) {
                int v = luminance[src + x] & 255;
                if (v < min) min = v;
                if (v > max) max = v;
            }
        }
        int range = max - min;
        if (range < 18 || range > 210) return null;
        for (int y = 0; y < crop; y++) {
            int src = (off + y) * side + off, dst = y * crop;
            for (int x = 0; x < crop; x++) {
                int v = ((luminance[src + x] & 255) - min) * 255 / range;
                stretchBuf[dst + x] = (byte) (v < 0 ? 0 : Math.min(255, v));
            }
        }
        return tryDecode(new PlanarYUVLuminanceSource(stretchBuf, crop, crop, 0, 0, crop, crop, false));
    }

    String read(ByteBuffer y, int width, int height, int stride, int pixelStride) {
        int side = Math.min(width, height);
        if (y == null || side < 64 || side > 2160 || pixelStride != 1 || stride < width ||
            (long) (height - 1) * stride + width > y.remaining()) return null;
        if (luminance.length != side * side) luminance = new byte[side * side];
        ByteBuffer view = y.duplicate();
        int start = view.position() + (height - side) / 2 * stride + (width - side) / 2;
        try {
            for (int row = 0; row < side; row++) {
                view.position(start + row * stride);
                view.get(luminance, row * side, side);
            }
            // Pass 1: Full centered square with Hybrid + GlobalHistogram binarizers.
            PlanarYUVLuminanceSource full = new PlanarYUVLuminanceSource(
                luminance, side, side, 0, 0, side, side, false);
            String value = tryDecode(full);
            // Pass 2: 2x2 anti-Moire box-averaged square for glowing monitor screens.
            if (value == null && side >= 520) value = tryDownsampled(side);
            // Pass 3: Tighter center 68% crop helps when scanning smaller monitor QR codes from arm's length.
            int crop = side >= 360 ? side * 68 / 100 : side;
            int off = (side - crop) / 2;
            if (value == null && side >= 360) {
                PlanarYUVLuminanceSource inner = new PlanarYUVLuminanceSource(
                    luminance, side, side, off, off, crop, crop, false);
                value = tryDecode(inner);
            }
            // Pass 4: Auto-levels contrast stretch for glare / washed-out low-contrast frames.
            if (value == null) value = tryContrastStretched(side, off, crop);
            if (value == null) return null;
            return accepts(value) ? value : "";
        } finally {
            reader.reset();
            Arrays.fill(luminance, (byte) 0);
            if (halfBuf.length > 0) Arrays.fill(halfBuf, (byte) 0);
            if (stretchBuf.length > 0) Arrays.fill(stretchBuf, (byte) 0);
        }
    }
}
