package com.fluxline.dashboard;

import android.Manifest;
import android.app.Activity;
import android.content.Intent;
import android.content.pm.PackageManager;
import android.graphics.*;
import android.hardware.camera2.*;
import android.hardware.camera2.params.StreamConfigurationMap;
import android.hardware.display.DisplayManager;
import android.media.Image;
import android.media.ImageReader;
import android.os.*;
import android.util.Size;
import android.view.*;
import android.widget.*;
import java.util.Arrays;

/** Private Camera2 preview with autofocus selection, tap-to-focus, 1080p YUV decode and edge-to-edge insets. */
public final class ScanActivity extends Activity implements TextureView.SurfaceTextureListener,
        DisplayManager.DisplayListener {
    static final String PAIRING = "pairing";
    static final int DENIED = RESULT_FIRST_USER, UNAVAILABLE = DENIED + 1, TIMEOUT = DENIED + 2, MANUAL = DENIED + 3;
    private static final int CAMERA_REQUEST = 19;
    private static final String GUIDE = "将电脑「手机同步」二维码放在框内（轻点画面可对焦）";
    private final Handler ui = new Handler(Looper.getMainLooper());
    private final Runnable resetHint = () -> showHint(GUIDE, false);
    private final Runnable timeout = () -> end(TIMEOUT, null);
    private final Runnable autoRefocus = this::refocus;
    private TextView hint;
    private TextureView preview;
    private boolean resumed, requested, finished;
    private DisplayManager displays;
    private Session active;

    private void refocus() {
        if (active != null && resumed && !finished) active.triggerFocus(false);
    }

    private int dp(int size) { return Math.round(getResources().getDisplayMetrics().density * size); }
    private TextView text(String content, int sp, int color) {
        TextView item = new TextView(this);
        item.setText(content); item.setTextSize(sp); item.setTextColor(color);
        item.setGravity(Gravity.CENTER); item.setPadding(dp(8), dp(6), dp(8), dp(6));
        return item;
    }

    @Override protected void onCreate(Bundle saved) {
        super.onCreate(saved);
        requested = saved != null && saved.getBoolean("requested");
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE |
                             WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        getWindow().setStatusBarColor(0xff12141a);
        getWindow().setNavigationBarColor(0xff12141a);
        displays = (DisplayManager) getSystemService(DISPLAY_SERVICE);
        LinearLayout root = new LinearLayout(this);
        root.setOrientation(LinearLayout.VERTICAL);
        root.setBackgroundColor(0xff12141a);
        root.setOnApplyWindowInsetsListener((v, insets) -> {
            int pad = dp(14);
            if (Build.VERSION.SDK_INT >= 30) {
                Insets bars = insets.getInsets(WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout());
                v.setPadding(bars.left + pad, bars.top + dp(10), bars.right + pad, bars.bottom + dp(10));
            } else {
                v.setPadding(insets.getSystemWindowInsetLeft() + pad, insets.getSystemWindowInsetTop() + dp(10),
                    insets.getSystemWindowInsetRight() + pad, insets.getSystemWindowInsetBottom() + dp(10));
            }
            return insets;
        });

        TextView title = text("扫码快速连接", 20, Color.WHITE);
        title.setTypeface(Typeface.DEFAULT_BOLD);
        root.addView(title, -1, -2);
        hint = text("正在准备相机…", 14, 0xffd0d5df);
        root.addView(hint, -1, -2);

        FrameLayout area = new FrameLayout(this);
        root.addView(area, new LinearLayout.LayoutParams(-1, 0, 1));
        FrameLayout square = new FrameLayout(this) {
            @Override protected void onMeasure(int w, int h) {
                int side = Math.min(MeasureSpec.getSize(w), MeasureSpec.getSize(h));
                int spec = MeasureSpec.makeMeasureSpec(side, MeasureSpec.EXACTLY);
                super.onMeasure(spec, spec);
            }
        };
        area.addView(square, new FrameLayout.LayoutParams(-1, -1, Gravity.CENTER));
        preview = new TextureView(this);
        preview.setSurfaceTextureListener(this);
        square.setBackgroundColor(Color.BLACK);
        square.addView(preview, -1, -1);
        square.addView(new Corners(), -1, -1);
        square.setOnClickListener(v -> { if (active != null) active.triggerFocus(true); });

        root.addView(text("仅扫描电脑端 FluxLine 1.0+ 生成的同步二维码", 12, 0xff9aa2b2), -1, -2);
        Button cancel = new Button(this, null, android.R.attr.borderlessButtonStyle);
        cancel.setText("返回改用一键登录或口令"); cancel.setTextColor(0xff7dd3fc);
        cancel.setOnClickListener(v -> end(MANUAL, null));
        root.addView(cancel, -1, dp(48));
        setContentView(root);
        root.requestApplyInsets();
    }

    private final class Corners extends View {
        private final Paint ink = new Paint(Paint.ANTI_ALIAS_FLAG);
        Corners() {
            super(ScanActivity.this);
            ink.setStrokeCap(Paint.Cap.ROUND);
            ink.setColor(0xff38bdf8);
            ink.setStrokeWidth(dp(3));
        }
        @Override protected void onDraw(Canvas c) {
            int side = getWidth();
            float inset = side * .09f, len = side * .084f;
            int save = c.save();
            for (int i = 0; i < 4; i++) {
                c.drawLine(inset, inset, inset + len, inset, ink);
                c.drawLine(inset, inset, inset, inset + len, ink);
                c.rotate(90, side / 2f, side / 2f);
            }
            c.restoreToCount(save);
        }
    }

    @Override protected void onSaveInstanceState(Bundle out) {
        super.onSaveInstanceState(out);
        out.putBoolean("requested", requested);
    }
    @Override protected void onResume() {
        super.onResume();
        resumed = true;
        if (displays != null) displays.registerDisplayListener(this, ui);
        if (checkSelfPermission(Manifest.permission.CAMERA) == PackageManager.PERMISSION_GRANTED) open();
        else if (!requested) {
            requested = true;
            requestPermissions(new String[]{Manifest.permission.CAMERA}, CAMERA_REQUEST);
        } else end(DENIED, null);
    }
    @Override public void onRequestPermissionsResult(int code, String[] permissions, int[] grants) {
        super.onRequestPermissionsResult(code, permissions, grants);
        if (code != CAMERA_REQUEST) return;
        if (grants.length == 0 || grants[0] != PackageManager.PERMISSION_GRANTED) end(DENIED, null);
        else open();
    }
    @Override protected void onPause() {
        resumed = false;
        if (displays != null) displays.unregisterDisplayListener(this);
        close();
        super.onPause();
    }
    @Override public void onSurfaceTextureAvailable(SurfaceTexture t, int w, int h) { open(); }
    @Override public boolean onSurfaceTextureDestroyed(SurfaceTexture t) { close(); return true; }
    @Override public void onSurfaceTextureSizeChanged(SurfaceTexture t, int w, int h) { transform(); }
    @Override public void onSurfaceTextureUpdated(SurfaceTexture t) {}
    @Override public void onDisplayAdded(int id) {}
    @Override public void onDisplayRemoved(int id) {}
    @Override public void onDisplayChanged(int id) { transform(); }

    private void showHint(String value, boolean invalid) {
        hint.setText(value); hint.setTextColor(invalid ? 0xfffbbf24 : 0xffd0d5df);
    }
    private void open() {
        if (!resumed || finished || active != null || !preview.isAvailable() ||
            checkSelfPermission(Manifest.permission.CAMERA) != PackageManager.PERMISSION_GRANTED) return;
        active = new Session();
        ui.postDelayed(timeout, 90000);
        try { active.open(); }
        catch (CameraAccessException | RuntimeException badCamera) { end(UNAVAILABLE, null); }
    }
    private void close() {
        ui.removeCallbacks(timeout); ui.removeCallbacks(resetHint); ui.removeCallbacks(autoRefocus);
        Session old = active;
        active = null;
        if (old != null) old.release();
    }
    private void end(int result, String value) {
        if (finished || isFinishing()) return;
        finished = true;
        close();
        if (result == RESULT_OK) setResult(result, new Intent().putExtra(PAIRING, value));
        else setResult(result);
        finish();
    }

    private void transform() {
        if (active == null || active.size == null || preview.getDisplay() == null) return;
        float cx = preview.getWidth() / 2f, cy = preview.getHeight() / 2f;
        float w = active.size.getWidth(), h = active.size.getHeight(), edge = Math.min(w, h);
        boolean swapped = active.sensorDegrees % 180 != 0;
        Matrix matrix = new Matrix();
        matrix.setScale((swapped ? h : w) / edge, (swapped ? w : h) / edge, cx, cy);
        matrix.postRotate(-90f * preview.getDisplay().getRotation(), cx, cy);
        preview.setTransform(matrix);
    }

    // Prefer crisp 1080p (short edge up to 1080px, major up to 1920px), falling back to smallest common size on exotic HALs.
    private Size choose(StreamConfigurationMap map) {
        if (map == null) return null;
        Size[] a = map.getOutputSizes(SurfaceTexture.class);
        Size[] b = map.getOutputSizes(ImageFormat.YUV_420_888);
        if (a == null || b == null) return null;
        Size best = null, fallback = null;
        for (Size s : a) {
            if (!Arrays.asList(b).contains(s)) continue;
            int major = Math.max(s.getWidth(), s.getHeight()), minor = Math.min(s.getWidth(), s.getHeight());
            if (minor >= 240 && (fallback == null || minor < Math.min(fallback.getWidth(), fallback.getHeight())))
                fallback = s;
            if (major > 1920 || minor > 1080) continue;
            if (best == null || minor > Math.min(best.getWidth(), best.getHeight())) best = s;
        }
        return best != null ? best : fallback;
    }

    private static int bestAfMode(CameraCharacteristics info) {
        int[] modes = info.get(CameraCharacteristics.CONTROL_AF_AVAILABLE_MODES);
        if (modes == null) return -1;
        for (int m : modes) if (m == CaptureRequest.CONTROL_AF_MODE_CONTINUOUS_PICTURE) return m;
        for (int m : modes) if (m == CaptureRequest.CONTROL_AF_MODE_CONTINUOUS_VIDEO) return m;
        for (int m : modes) if (m == CaptureRequest.CONTROL_AF_MODE_AUTO) return m;
        return -1;
    }

    private final class Session extends CameraDevice.StateCallback {
        private CameraDevice camera;
        private CameraCaptureSession capturing;
        private Surface surface;
        private Handler decoder;
        private HandlerThread worker;
        private ImageReader frames;
        private int focus = -1, sensorDegrees;
        private Size size;
        private final ScanCode reader = new ScanCode();
        private volatile boolean closed;
        private long nextFrame;

        void open() throws CameraAccessException {
            CameraManager manager = (CameraManager) getSystemService(CAMERA_SERVICE);
            String chosen = null;
            CameraCharacteristics info = null;
            int bestScore = -1;
            for (String id : manager.getCameraIdList()) {
                CameraCharacteristics c = manager.getCameraCharacteristics(id);
                Size candidate = choose(c.get(CameraCharacteristics.SCALER_STREAM_CONFIGURATION_MAP));
                if (candidate == null) continue;
                boolean back = Integer.valueOf(CameraCharacteristics.LENS_FACING_BACK).equals(c.get(CameraCharacteristics.LENS_FACING));
                int af = bestAfMode(c);
                Float minFocus = c.get(CameraCharacteristics.LENS_INFO_MINIMUM_FOCUS_DISTANCE);
                boolean hasRealAf = af >= 0 && (minFocus == null || minFocus > 0f);
                int score = (back ? 10 : 0) + (hasRealAf ? 6 : (af >= 0 ? 2 : 0));
                if (score > bestScore) {
                    bestScore = score; chosen = id; info = c; size = candidate; focus = af;
                }
            }
            if (info == null) { end(UNAVAILABLE, null); return; }
            Integer angle = info.get(CameraCharacteristics.SENSOR_ORIENTATION);
            sensorDegrees = angle == null ? 0 : angle;
            transform();
            SurfaceTexture t = preview.getSurfaceTexture();
            t.setDefaultBufferSize(size.getWidth(), size.getHeight());
            surface = new Surface(t);
            frames = ImageReader.newInstance(size.getWidth(), size.getHeight(), ImageFormat.YUV_420_888, 3);
            worker = new HandlerThread("FluxLine-QR");
            worker.start(); decoder = new Handler(worker.getLooper());
            frames.setOnImageAvailableListener(this::read, decoder);
            manager.openCamera(chosen, this, ui);
        }

        void triggerFocus(boolean showBanner) {
            if (camera == null || capturing == null || closed || focus == -1) return;
            try {
                CaptureRequest.Builder req = camera.createCaptureRequest(CameraDevice.TEMPLATE_PREVIEW);
                req.addTarget(surface);
                req.addTarget(frames.getSurface());
                req.set(CaptureRequest.CONTROL_AF_MODE, CaptureRequest.CONTROL_AF_MODE_AUTO);
                req.set(CaptureRequest.CONTROL_AF_TRIGGER, CaptureRequest.CONTROL_AF_TRIGGER_START);
                capturing.capture(req.build(), null, ui);
                if (showBanner) {
                    showHint("正在重新对焦…", false);
                    ui.removeCallbacks(resetHint);
                    ui.postDelayed(resetHint, 1200);
                }
                ui.removeCallbacks(autoRefocus);
                ui.postDelayed(autoRefocus, 3500);
            } catch (CameraAccessException | RuntimeException ignored) {}
        }

        @Override public void onOpened(CameraDevice device) {
            if (active != this) { device.close(); return; }
            camera = device;
            try {
                device.createCaptureSession(Arrays.asList(surface, frames.getSurface()),
                    new CameraCaptureSession.StateCallback() {
                        @Override public void onConfigured(CameraCaptureSession session) {
                            if (active != Session.this) { session.close(); return; }
                            capturing = session;
                            try {
                                CaptureRequest.Builder request = device.createCaptureRequest(CameraDevice.TEMPLATE_PREVIEW);
                                if (focus != -1) request.set(CaptureRequest.CONTROL_AF_MODE, focus);
                                request.addTarget(surface);
                                request.addTarget(frames.getSurface());
                                session.setRepeatingRequest(request.build(), null, ui);
                                showHint(GUIDE, false);
                                if (focus != -1) {
                                    ui.removeCallbacks(autoRefocus);
                                    ui.postDelayed(autoRefocus, 3500);
                                }
                            } catch (CameraAccessException | RuntimeException failure) { end(UNAVAILABLE, null); }
                        }
                        @Override public void onConfigureFailed(CameraCaptureSession session) {
                            session.close();
                            if (active == Session.this) end(UNAVAILABLE, null);
                        }
                    }, ui);
            } catch (CameraAccessException | RuntimeException failure) { end(UNAVAILABLE, null); }
        }
        @Override public void onDisconnected(CameraDevice device) {
            if (camera != device) device.close();
            if (active == this) end(UNAVAILABLE, null);
        }
        @Override public void onError(CameraDevice device, int error) { onDisconnected(device); }

        private void read(ImageReader input) {
            if (closed) return;
            String value;
            try (Image image = input.acquireLatestImage()) {
                long now = SystemClock.elapsedRealtime();
                if (image == null || now < nextFrame) return;
                nextFrame = now + 150;
                Image.Plane y = image.getPlanes()[0];
                value = reader.read(y.getBuffer(), image.getWidth(), image.getHeight(),
                                    y.getRowStride(), y.getPixelStride());
            } catch (RuntimeException unavailable) {
                ui.post(() -> { if (active == this) end(UNAVAILABLE, null); });
                return;
            }
            if (value == null || closed) return;
            ui.post(() -> {
                if (active != this || !resumed) return;
                if (!value.isEmpty()) end(RESULT_OK, value);
                else {
                    showHint("二维码不匹配：请确认电脑为 FluxLine 1.0+ 并打开「手机同步」", true);
                    ui.removeCallbacks(resetHint);
                    ui.postDelayed(resetHint, 2200);
                }
            });
        }

        void release() {
            closed = true;
            if (capturing != null) capturing.close();
            if (camera != null) camera.close();
            if (surface != null) surface.release();
            if (frames != null) {
                frames.setOnImageAvailableListener(null, null);
                if (decoder == null || !decoder.post(frames::close)) frames.close();
            }
            if (worker != null) worker.quitSafely();
        }
    }
}
