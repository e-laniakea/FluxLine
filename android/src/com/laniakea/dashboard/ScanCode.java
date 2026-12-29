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
            // Pass 1 & 2: Full centered square with Hybrid + GlobalHistogram binarizers.
            PlanarYUVLuminanceSource full = new PlanarYUVLuminanceSource(
                luminance, side, side, 0, 0, side, side, false);
            String value = tryDecode(full);
            // Pass 3: Tighter center 68% crop helps when scanning smaller monitor QR codes from arm's length.
            if (value == null && side >= 360) {
                int crop = side * 68 / 100;
                int off = (side - crop) / 2;
                PlanarYUVLuminanceSource inner = new PlanarYUVLuminanceSource(
                    luminance, side, side, off, off, crop, crop, false);
                value = tryDecode(inner);
            }
            if (value == null) return null;
            return accepts(value) ? value : "";
        } finally {
            reader.reset();
            Arrays.fill(luminance, (byte) 0);
        }
    }
}
