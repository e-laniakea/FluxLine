package com.fluxline.dashboard;

import com.google.zxing.BarcodeFormat;
import com.google.zxing.common.BitMatrix;
import com.google.zxing.qrcode.QRCodeWriter;
import java.nio.ByteBuffer;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Path;
import java.nio.file.Paths;
import java.util.Arrays;

public final class ScanCodeTests {
    private static final String LINK = "https://e-laniakea.github.io/FluxLine/#gh=0123456789abcdef0123456789abcdef.gho_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static final String LAN = "http://192.168.1.23:18667/0123456789abcdef0123456789abcdef/";
    private static final ScanCode decoder = new ScanCode();

    private static void check(boolean condition, String message) {
        if (!condition) throw new AssertionError(message);
    }

    private static byte[] qr(String value) throws Exception {
        BitMatrix raw = new QRCodeWriter().encode(value, BarcodeFormat.QR_CODE, 0, 0);
        int scale = 6, w = raw.getWidth() * scale, h = raw.getHeight() * scale;
        byte[] square = new byte[w * h];
        for (int y = 0; y < h; ++y)
            for (int x = 0; x < w; ++x)
                square[y * w + x] = (byte) (raw.get(x / scale, y / scale) ? 0 : 255);
        return square;
    }

    private static void scan(byte[] image, String expected) {
        int side = (int) Math.sqrt(image.length);
        check(side * side == image.length, "bad test image");
        for (int i = 0; i < 4; i++) {
            int w = side + (i % 2 == 0 ? 138 : 0), h = side + (i % 2 == 0 ? 0 : 138), stride = w + 28;
            int base = 15;
            ByteBuffer bytes = ByteBuffer.allocateDirect(base + stride * (h - 1) + w);
            bytes.position(base);
            byte[] rotated = new byte[image.length];
            for (int y = 0; y < side; ++y)
                for (int x = 0; x < side; ++x) {
                    byte p = image[y * side + x];
                    rotated[x * side + (side - 1 - y)] = p;
                    bytes.put(base + (y + (h - side) / 2) * stride + x + (w - side) / 2, (byte) ((p & 255) * 3 / 5 + 38));
                }
            String value = decoder.read(bytes.asReadOnlyBuffer(), w, h, stride, 1);
            check(expected.equals(value), "camera-frame decode failed at rotation " + i + " got=" + value + " accepts=" + ScanCode.accepts(expected));
            check(bytes.position() == base, "changed original plane position");
            image = rotated;
        }
    }

    public static void main(String[] args) throws Exception {
        check(!ScanCode.accepts(null), "null");
        for (String s : new String[]{"", "https://example.org", "http://e-laniakea.github.io/#gh=short.tok",
            " " + LINK, LINK + "\n", LAN, "javascript:alert(1)"})
            check(!ScanCode.accepts(s), "unexpectedly accepted a non-pairing code");
        scan(qr(LINK), LINK);
        // Simulate a small monitor QR sitting inside a bright/dark 1080x1080 camera frame (Pass 3 center crop).
        byte[] smallQr = qr(LINK);
        int qSide = (int) Math.sqrt(smallQr.length);
        int frameW = 1080, frameH = 1080;
        byte[] bigFrame = new byte[frameW * frameH];
        Arrays.fill(bigFrame, (byte) 32);
        int ox = (frameW - qSide) / 2, oy = (frameH - qSide) / 2;
        for (int y = 0; y < qSide; y++)
            for (int x = 0; x < qSide; x++)
                bigFrame[(oy + y) * frameW + (ox + x)] = smallQr[y * qSide + x];
        check(LINK.equals(decoder.read(ByteBuffer.wrap(bigFrame), frameW, frameH, frameW, 1)), "small monitor QR in 1080p frame failed");

        // Simulate LCD subpixel Moire checkerboard interference on a glowing monitor (Pass 2 anti-Moire 2x2 box average).
        byte[] moireFrame = new byte[frameW * frameH];
        Arrays.fill(moireFrame, (byte) 40);
        int mScale = 2;
        int mSide = qSide * mScale;
        int mox = (frameW - mSide) / 2, moy = (frameH - mSide) / 2;
        for (int y = 0; y < mSide; y++) {
            for (int x = 0; x < mSide; x++) {
                int baseVal = smallQr[(y / mScale) * qSide + (x / mScale)] & 255;
                int wave = ((x ^ y) & 1) == 0 ? 48 : -48;
                int v = Math.max(0, Math.min(255, baseVal + wave));
                moireFrame[(moy + y) * frameW + (mox + x)] = (byte) v;
            }
        }
        check(LINK.equals(decoder.read(ByteBuffer.wrap(moireFrame), frameW, frameH, frameW, 1)), "Moire interference monitor QR failed");

        // Simulate washed-out / overexposed bright monitor QR (low contrast [190..236] in center) -> Pass 4 auto-levels stretch.
        byte[] glareFrame = new byte[frameW * frameH];
        Arrays.fill(glareFrame, (byte) 215);
        for (int y = 0; y < qSide; y++) {
            for (int x = 0; x < qSide; x++) {
                int p = smallQr[y * qSide + x] & 255;
                glareFrame[(oy + y) * frameW + (ox + x)] = (byte) (p < 128 ? 190 : 236);
            }
        }
        check(LINK.equals(decoder.read(ByteBuffer.wrap(glareFrame), frameW, frameH, frameW, 1)), "low-contrast overexposed glare QR failed");

        scan(qr(LAN), "");
        scan(qr("https://example.org/"), "");
        byte[] blank = new byte[100 * 100];
        Arrays.fill(blank, (byte) 140);
        check(decoder.read(ByteBuffer.wrap(blank), 100, 100, 100, 1) == null, "blank");
        check(decoder.read(ByteBuffer.wrap(blank), 100, 101, 100, 1) == null, "short buffer");
        check(decoder.read(ByteBuffer.wrap(blank), 100, 100, 100, 2) == null, "wrong plane");
        check(decoder.read(ByteBuffer.wrap(blank), 100, 100, 98, 1) == null, "bad stride");
        System.out.println("OK  Camera QR rotation, Moire anti-aliasing, glare contrast stretch, padded planes and validation");
        if (args.length > 0) {
            Path folder = Paths.get(args[0]);
            for (String[] pair : new String[][]{{"sample.qr", "sample.link", "OAuth V6"}, {"sample-pat.qr", "sample-pat.link", "Fine-grained PAT V8"}}) {
                Path qrFile = folder.resolve(pair[0]);
                Path linkFile = folder.resolve(pair[1]);
                if (Files.exists(qrFile) && Files.exists(linkFile)) {
                    String expected = new String(Files.readAllBytes(linkFile), StandardCharsets.UTF_8).trim();
                    scan(Files.readAllBytes(qrFile), expected);
                    System.out.println("OK  Windows ShareQr (" + pair[2] + ") -> Android camera decoder in 4 orientations");
                }
            }
        }
    }
}
