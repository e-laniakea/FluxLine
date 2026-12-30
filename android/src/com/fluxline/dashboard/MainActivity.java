package com.fluxline.dashboard;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.*;
import android.content.res.Configuration;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
import android.net.Uri;
import android.os.*;
import android.text.InputType;
import android.util.Base64;
import android.view.*;
import android.view.inputmethod.*;
import android.webkit.*;
import android.widget.*;
import java.io.*;
import java.nio.charset.StandardCharsets;
import java.text.SimpleDateFormat;
import java.util.Date;
import java.util.Locale;
import java.util.concurrent.*;
import java.util.concurrent.atomic.AtomicReference;

public final class MainActivity extends Activity {
    private static final int SCAN = 13;
    private static final String CRED = "sealedGitHub", CACHE = "verifiedHtml", UPDATED = "snapshotTime";
    private static final String DEV_CODE = "devCode", DEV_USER = "devUser", DEV_URI = "devUri",
        DEV_INT = "devInt", DEV_END = "devEnd", DEV_TOK = "devTok";

    private final Handler handler = new Handler(Looper.getMainLooper());
    private final ExecutorService io = Executors.newSingleThreadExecutor();
    private final ExecutorService deviceIo = Executors.newCachedThreadPool();
    private final AtomicReference<java.net.HttpURLConnection> activeDeviceConn = new AtomicReference<>();
    private final Runnable tick = this::load;
    private final Runnable deviceTick = () -> pollPendingDevice(false);

    private Future<?> request;
    private Future<?> deviceRequest;
    private boolean visible;
    private int generation;
    private int deviceGen;
    private SharedPreferences prefs;
    private Cloud client;
    private String lastPage, lastEtag;
    private boolean permanent;
    private long updatedAt;

    // Pending GitHub Device Flow state (survives browser switch & OS Activity recreation).
    private String pendingDeviceCode, pendingUserCode, pendingUri, pendingGrantedToken;
    private int pendingIntervalSec;
    private long pendingDeadlineMs;

    private LinearLayout holder;
    private EditText tokenInput;
    private TextView state;
    private Button refresh;
    private WebView page;
    private int bg, tile, inputBg, text, muted, stroke, accent, accentInk, alert;

    @Override public void onCreate(Bundle bundle) {
        super.onCreate(bundle);
        boolean dark = (getResources().getConfiguration().uiMode & Configuration.UI_MODE_NIGHT_MASK)
            == Configuration.UI_MODE_NIGHT_YES;
        bg = dark ? 0xff12141a : 0xfff5f6f8;
        tile = dark ? 0xff1a1d25 : 0xffffffff;
        inputBg = dark ? 0xff16181f : 0xfff1f3f7;
        text = dark ? 0xfff4f5f8 : 0xff111318;
        muted = dark ? 0xff9aa2b2 : 0xff525866;
        stroke = dark ? 0xff282d3a : 0xffe5e7eb;
        accent = dark ? 0xffe5e7eb : 0xff181b22;
        accentInk = dark ? 0xff12141a : 0xffffffff;
        alert = dark ? 0xfff59e0b : 0xffd97706;
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE);
        prefs = getSharedPreferences("local", MODE_PRIVATE);
        loadPendingDevice();

        holder = stack();
        holder.setBackgroundColor(bg);
        holder.setOnApplyWindowInsetsListener((v, insets) -> {
            if (Build.VERSION.SDK_INT >= 30) {
                android.graphics.Insets bars = insets.getInsets(
                    WindowInsets.Type.systemBars() | WindowInsets.Type.displayCutout());
                v.setPadding(bars.left, bars.top, bars.right, bars.bottom);
            } else {
                v.setPadding(insets.getSystemWindowInsetLeft(), insets.getSystemWindowInsetTop(),
                    insets.getSystemWindowInsetRight(), insets.getSystemWindowInsetBottom());
            }
            return insets;
        });
        setContentView(holder);
        holder.requestApplyInsets();

        if (prefs.contains(CRED)) restore();
        else if (hasPendingDevice()) showDeviceWaiting();
        else entry();
    }

    private void loadPendingDevice() {
        long end = prefs.getLong(DEV_END, 0);
        String dc = prefs.getString(DEV_CODE, "");
        String uc = prefs.getString(DEV_USER, "");
        String uri = prefs.getString(DEV_URI, "");
        String tok = prefs.getString(DEV_TOK, "");
        int interval = prefs.getInt(DEV_INT, 5);
        if (!dc.isEmpty() && !uc.isEmpty() && end > System.currentTimeMillis()) {
            pendingDeviceCode = dc; pendingUserCode = uc; pendingUri = uri;
            pendingGrantedToken = Cloud.validToken(tok) ? tok : null;
            pendingIntervalSec = Math.max(5, interval); pendingDeadlineMs = end;
        } else {
            clearPendingDevice();
        }
    }

    private void savePendingDevice(Cloud.DeviceCode code) {
        pendingDeviceCode = code.deviceCode;
        pendingUserCode = code.userCode;
        pendingUri = code.verificationUri;
        pendingGrantedToken = null;
        pendingIntervalSec = Math.max(5, code.intervalSec);
        pendingDeadlineMs = System.currentTimeMillis() + code.expiresInSec * 1000L;
        prefs.edit()
            .putString(DEV_CODE, pendingDeviceCode)
            .putString(DEV_USER, pendingUserCode)
            .putString(DEV_URI, pendingUri)
            .remove(DEV_TOK)
            .putInt(DEV_INT, pendingIntervalSec)
            .putLong(DEV_END, pendingDeadlineMs)
            .apply();
    }

    private void abortDeviceFlight() {
        deviceGen++;
        handler.removeCallbacks(deviceTick);
        if (deviceRequest != null) { deviceRequest.cancel(true); deviceRequest = null; }
        java.net.HttpURLConnection old = activeDeviceConn.getAndSet(null);
        if (old != null) {
            try { deviceIo.submit(() -> { try { old.disconnect(); } catch (Exception ignored) {} }); }
            catch (RejectedExecutionException ignored) {}
        }
    }

    private void clearPendingDevice() {
        abortDeviceFlight();
        pendingDeviceCode = pendingUserCode = pendingUri = pendingGrantedToken = null;
        pendingDeadlineMs = 0;
        if (prefs != null) {
            prefs.edit().remove(DEV_CODE).remove(DEV_USER).remove(DEV_URI)
                .remove(DEV_INT).remove(DEV_END).remove(DEV_TOK).apply();
        }
    }

    private boolean hasPendingDevice() {
        return pendingDeviceCode != null && pendingDeadlineMs > System.currentTimeMillis();
    }

    private static String describeNetworkError(Exception e, String fallback) {
        if (e instanceof Dashboard.Error || e instanceof Cloud.InvalidPairing) return e.getMessage();
        if (e instanceof java.net.UnknownHostException) return "无法解析 GitHub 域名，请检查手机网络或代理";
        if (e instanceof java.net.SocketTimeoutException) return "连接 GitHub 超时，请检查网络或代理后重试";
        if (e instanceof javax.net.ssl.SSLException) return "GitHub 安全连接（SSL/TLS）失败，请检查系统时间或代理";
        if (e instanceof java.net.ConnectException) return "无法连接 GitHub 服务器，请检查网络或代理";
        return fallback;
    }

    private void restore() {
        holder.addView(header(""), line(0, 60));
        TextView wait = label("正在打开 GitHub 同步看板…", 15, muted, false);
        wait.setGravity(Gravity.CENTER);
        holder.addView(wait, line(22, 0));
        io.submit(() -> {
            try {
                Cloud restored = Cloud.deserialize(Pairing.open(prefs.getString(CRED, "")));
                String cachedHtml = prefs.getString(CACHE, "");
                long at = prefs.getLong(UPDATED, 0);
                String verified = null;
                if (!cachedHtml.isEmpty() && at > 0) {
                    try { verified = encode(restored.page(cachedHtml)); }
                    catch (Exception badCache) { prefs.edit().remove(CACHE).remove(UPDATED).apply(); }
                }
                String encoded = verified;
                handler.post(() -> {
                    if (isFinishing() || isDestroyed()) return;
                    display(restored, true);
                    if (encoded != null) {
                        updatedAt = at;
                        showPage(generation, encoded);
                        state.setText("正在同步 · 上次保存的额度\n" + stamp(at));
                    }
                });
            } catch (Exception failed) {
                handler.post(() -> {
                    if (isFinishing() || isDestroyed()) return;
                    entry();
                    error("无法恢复本地登录状态，请解锁手机后重试或重新登录 GitHub。");
                });
            }
        });
    }

    @Override public void onStart() {
        super.onStart();
        visible = true;
        if (page != null && client != null) load();
        else if (hasPendingDevice()) pollPendingDevice(true);
    }

    @Override public void onStop() {
        visible = false;
        // Abort any in-flight poll socket (which Android may freeze while browser is foreground),
        // while PRESERVING pendingDeviceCode in SharedPreferences so onStart() polls cleanly at 0ms!
        abortDeviceFlight();
        cancel();
        if (page != null) page.onPause();
        super.onStop();
    }

    @Override public void onDestroy() {
        abortDeviceFlight();
        cancel();
        io.shutdownNow();
        deviceIo.shutdownNow();
        destroyPage();
        super.onDestroy();
    }

    private void cancel() {
        generation++;
        handler.removeCallbacks(tick);
        if (request != null) request.cancel(true);
        request = null;
    }

    private void destroyPage() {
        if (page != null) {
            holder.removeView(page);
            page.stopLoading();
            page.destroy();
            page = null;
        }
    }

    private int px(int dp) { return Math.round(getResources().getDisplayMetrics().density * dp); }
    private LinearLayout stack() {
        LinearLayout s = new LinearLayout(this);
        s.setOrientation(LinearLayout.VERTICAL);
        return s;
    }
    private LinearLayout row() {
        LinearLayout r = new LinearLayout(this);
        r.setGravity(Gravity.CENTER_VERTICAL);
        return r;
    }
    private LinearLayout.LayoutParams line(int top, int height) {
        LinearLayout.LayoutParams p = new LinearLayout.LayoutParams(-1, height == 0 ? -2 : px(height));
        p.topMargin = px(top);
        return p;
    }
    private GradientDrawable box(int color, int radiusDp, boolean edge) {
        GradientDrawable d = new GradientDrawable();
        d.setColor(color);
        d.setCornerRadius(px(radiusDp));
        if (edge) d.setStroke(px(1), stroke);
        return d;
    }
    private TextView label(String value, int size, int color, boolean bold) {
        TextView v = new TextView(this);
        v.setText(value);
        v.setTextSize(size);
        v.setTextColor(color);
        v.setLineSpacing(0, 1.25f);
        v.setIncludeFontPadding(false);
        if (bold) v.setTypeface(Typeface.DEFAULT_BOLD);
        return v;
    }
    private Button button(String caption, boolean primary, View.OnClickListener action) {
        Button b = new Button(this);
        b.setAllCaps(false);
        b.setText(caption);
        b.setTextSize(15);
        b.setGravity(Gravity.CENTER);
        if (primary) b.setTypeface(Typeface.DEFAULT_BOLD);
        b.setTextColor(primary ? accentInk : text);
        b.setBackground(new android.graphics.drawable.RippleDrawable(
            android.content.res.ColorStateList.valueOf(0x24808080),
            box(primary ? accent : tile, 12, !primary), null));
        b.setOnClickListener(action);
        return b;
    }
    private Button barButton(String caption, View.OnClickListener action) {
        Button b = new Button(this, null, android.R.attr.borderlessButtonStyle);
        b.setAllCaps(false);
        b.setText(caption);
        b.setTextColor(text);
        b.setTextSize(14);
        b.setMinimumWidth(0);
        b.setMinWidth(0);
        b.setPadding(px(10), 0, px(10), 0);
        b.setOnClickListener(action);
        return b;
    }

    private LinearLayout header(String user) {
        LinearLayout h = row();
        h.setPadding(px(16), px(6), px(8), px(2));
        ImageView mark = new ImageView(this);
        mark.setImageResource(R.drawable.icon);
        mark.setContentDescription(null);
        h.addView(mark, px(30), px(30));
        LinearLayout titles = stack();
        titles.setPadding(px(10), 0, 0, 0);
        TextView name = label("FluxLine", 18, text, true);
        name.setSingleLine();
        titles.addView(name);
        if (user != null && !user.isEmpty()) {
            TextView badge = label("@" + user, 11, muted, false);
            badge.setSingleLine();
            titles.addView(badge);
        }
        h.addView(titles, new LinearLayout.LayoutParams(0, -2, 1));
        return h;
    }

    private LinearLayout centeredFrame() {
        holder.removeAllViews();
        ScrollView scroll = new ScrollView(this);
        scroll.setFillViewport(true);
        holder.addView(scroll, new LinearLayout.LayoutParams(-1, 0, 1));
        LinearLayout center = stack();
        center.setGravity(Gravity.CENTER);
        center.setPadding(px(22), px(28), px(22), px(34));
        scroll.addView(center, -1, -2);
        LinearLayout outer = new LinearLayout(this) {
            @Override protected void onMeasure(int width, int height) {
                int bounded = Math.min(MeasureSpec.getSize(width), px(420));
                super.onMeasure(MeasureSpec.makeMeasureSpec(bounded, MeasureSpec.EXACTLY), height);
            }
        };
        outer.setOrientation(LinearLayout.VERTICAL);
        outer.setGravity(Gravity.CENTER_HORIZONTAL);
        center.addView(outer, line(0, 0));
        ImageView mark = new ImageView(this);
        mark.setImageResource(R.drawable.icon);
        mark.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
        outer.addView(mark, px(64), px(64));
        TextView name = label("FluxLine", 26, text, true);
        name.setGravity(Gravity.CENTER);
        outer.addView(name, line(14, 0));
        return outer;
    }

    private void entry() {
        cancel();
        destroyPage();
        client = null;
        lastPage = lastEtag = null;
        permanent = false;
        updatedAt = 0;
        refresh = null;

        LinearLayout outer = centeredFrame();
        TextView guide = label("登录同一 GitHub 账号即可自动同步电脑端 AI 额度\n无需部署服务器", 14, muted, false);
        guide.setGravity(Gravity.CENTER);
        outer.addView(guide, line(10, 0));

        state = label("", 13, alert, false);
        state.setGravity(Gravity.CENTER);
        state.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        state.setVisibility(View.GONE);
        outer.addView(state, line(14, 0));

        if (!Cloud.OAUTH_CLIENT_ID.isEmpty()) {
            Button oauth = button("使用 GitHub 一键登录", true, v -> startDeviceLogin());
            oauth.setMinHeight(px(52));
            outer.addView(oauth, line(20, 0));
        }

        LinearLayout card = stack();
        card.setBackground(box(tile, 16, true));
        card.setPadding(px(16), px(18), px(16), px(16));
        outer.addView(card, line(18, 0));

        card.addView(label("GitHub 同步口令或快捷链接", 14, text, true), line(0, 0));
        card.addView(label("支持粘贴 GitHub Token（仅需 gist 权限）或电脑端复制的快捷链接。", 12, muted, false), line(6, 0));

        tokenInput = new EditText(this);
        tokenInput.setSingleLine(true);
        tokenInput.setHint("ghp_... / github_pat_... 或快捷链接");
        tokenInput.setTextSize(14);
        tokenInput.setHintTextColor(muted);
        tokenInput.setTextColor(text);
        tokenInput.setBackground(box(inputBg, 10, true));
        tokenInput.setPadding(px(13), 0, px(13), 0);
        tokenInput.setInputType(InputType.TYPE_CLASS_TEXT | InputType.TYPE_TEXT_VARIATION_PASSWORD | InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS);
        tokenInput.setSaveEnabled(false);
        tokenInput.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO);
        tokenInput.setImeOptions(EditorInfo.IME_ACTION_GO | EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING);
        tokenInput.setOnEditorActionListener((v, action, e) -> {
            if (action != EditorInfo.IME_ACTION_GO) return false;
            connectFromInput();
            return true;
        });
        card.addView(tokenInput, line(12, 48));

        Button submit = button("登录并同步", Cloud.OAUTH_CLIENT_ID.isEmpty(), v -> connectFromInput());
        card.addView(submit, line(12, 48));

        Button gen = button("去 GitHub 生成仅限 Gist 口令", false, v -> {
            try { startActivity(new Intent(Intent.ACTION_VIEW, Uri.parse(Cloud.TOKEN_CREATE_URL))); }
            catch (Exception ignored) { error("无法打开浏览器，请手动访问 GitHub 设置生成 gist 令牌。"); }
        });
        card.addView(gen, line(10, 44));

        Button scan = button("扫电脑二维码快速连接", false, v -> {
            hideKeyboard();
            startActivityForResult(new Intent(this, ScanActivity.class), SCAN);
        });
        outer.addView(scan, line(14, 48));

        TextView foot = label("凭据仅保存在本机 Android Keystore 硬件加密区，绝不上传至第三方。", 12, muted, false);
        foot.setGravity(Gravity.CENTER);
        outer.addView(foot, line(16, 0));
    }

    private void showDeviceWaiting() {
        tokenInput = null;
        LinearLayout outer = centeredFrame();
        TextView subtitle = label("在浏览器输入下方 8 位验证码并点击确认授权\n完成后切回本应用将自动登录", 14, muted, false);
        subtitle.setGravity(Gravity.CENTER);
        outer.addView(subtitle, line(10, 0));

        LinearLayout card = stack();
        card.setBackground(box(tile, 16, true));
        card.setPadding(px(18), px(20), px(18), px(18));
        card.setGravity(Gravity.CENTER_HORIZONTAL);
        outer.addView(card, line(20, 0));

        TextView codeView = label(pendingUserCode == null ? "" : pendingUserCode, 30, text, true);
        codeView.setGravity(Gravity.CENTER);
        codeView.setLetterSpacing(0.08f);
        card.addView(codeView, line(0, 0));

        state = label("授权码已复制 · 正在等待 GitHub 确认…", 13, muted, false);
        state.setGravity(Gravity.CENTER);
        state.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        card.addView(state, line(10, 0));

        Button checkNow = button("我已完成授权，立即检查", true, v -> pollPendingDevice(true));
        card.addView(checkNow, line(18, 48));

        Button openBrowser = button("复制验证码并打开 GitHub 授权页", false, v -> {
            copyCode(pendingUserCode);
            openAuthBrowser(pendingUri);
        });
        card.addView(openBrowser, line(10, 46));

        Button cancelBtn = barButton("取消并返回", v -> {
            clearPendingDevice();
            entry();
        });
        outer.addView(cancelBtn, line(12, 46));
    }

    private void copyCode(String code) {
        if (code == null || code.isEmpty()) return;
        ClipboardManager cm = (ClipboardManager) getSystemService(CLIPBOARD_SERVICE);
        if (cm != null) cm.setPrimaryClip(ClipData.newPlainText("GitHub Code", code));
    }

    private void openAuthBrowser(String uri) {
        String target = (uri == null || uri.isEmpty()) ? "https://github.com/login/device" : uri;
        try { startActivity(new Intent(Intent.ACTION_VIEW, Uri.parse(target))); }
        catch (Exception ignored) { error("无法自动打开浏览器，请手动访问 " + target); }
    }

    private void startDeviceLogin() {
        if (deviceRequest != null) return;
        int gen = ++deviceGen;
        state.setVisibility(View.VISIBLE);
        state.setTextColor(muted);
        state.setText("正在向 GitHub 请求授权码…");
        deviceRequest = deviceIo.submit(() -> {
            try {
                Cloud.DeviceCode code = Cloud.requestDeviceCode(this::openDeviceUrl, Cloud.OAUTH_CLIENT_ID);
                handler.post(() -> {
                    if (gen != deviceGen) return;
                    deviceRequest = null;
                    if (isFinishing() || isDestroyed()) return;
                    savePendingDevice(code);
                    copyCode(code.userCode);
                    showDeviceWaiting();
                    openAuthBrowser(code.verificationUri);
                    handler.postDelayed(deviceTick, pendingIntervalSec * 1000L);
                });
            } catch (Exception e) {
                handler.post(() -> {
                    if (gen != deviceGen) return;
                    deviceRequest = null;
                    if (isFinishing() || isDestroyed()) return;
                    error(describeNetworkError(e, "无法连接 GitHub，请检查手机网络或代理后重试。"));
                });
            } finally {
                activeDeviceConn.set(null);
            }
        });
    }

    private void pollPendingDevice(boolean manualOrResume) {
        if (!hasPendingDevice()) {
            clearPendingDevice();
            if (page == null) { entry(); error("授权码已过期，请重新点击一键登录。"); }
            return;
        }
        if (deviceRequest != null) {
            if (!manualOrResume) return;
            // User explicitly tapped "check now" or returned from browser: abort any stale flight immediately.
            abortDeviceFlight();
        }
        handler.removeCallbacks(deviceTick);
        int gen = ++deviceGen;
        String dc = pendingDeviceCode;
        String savedTok = pendingGrantedToken;
        if (manualOrResume && state != null) {
            state.setVisibility(View.VISIBLE);
            state.setTextColor(muted);
            state.setText("正在向 GitHub 确认授权结果…");
        }
        deviceRequest = deviceIo.submit(() -> {
            try {
                Dashboard.Open open = this::openDeviceUrl;
                String grantedToken = savedTok;
                if (grantedToken == null || grantedToken.isEmpty()) {
                    Cloud.DevicePoll poll = Cloud.pollDeviceOnce(open, Cloud.OAUTH_CLIENT_ID, dc);
                    if (!poll.token.isEmpty()) {
                        grantedToken = poll.token;
                        // Persist token immediately so a transient error in Cloud.connect() never wastes the consumed device_code.
                        pendingGrantedToken = grantedToken;
                        prefs.edit().putString(DEV_TOK, grantedToken).apply();
                    } else {
                        handler.post(() -> {
                            if (gen != deviceGen) return;
                            deviceRequest = null;
                            if (isFinishing() || isDestroyed() || !hasPendingDevice()) return;
                            if (poll.pending) {
                                if (poll.slowDown) {
                                    pendingIntervalSec += 5;
                                    prefs.edit().putInt(DEV_INT, pendingIntervalSec).apply();
                                }
                                if (state != null) {
                                    state.setTextColor(muted);
                                    state.setText("等待你在浏览器确认授权…（" + pendingIntervalSec + " 秒后自动重试）");
                                }
                                if (visible) handler.postDelayed(deviceTick, pendingIntervalSec * 1000L);
                            } else {
                                clearPendingDevice();
                                entry();
                                error(poll.error);
                            }
                        });
                        return;
                    }
                }
                Cloud connected = Cloud.connect(open, grantedToken, "");
                String sealed = sealQuietly(connected);
                handler.post(() -> {
                    if (gen != deviceGen) return;
                    deviceRequest = null;
                    clearPendingDevice();
                    if (isFinishing() || isDestroyed()) return;
                    saveAndShow(connected, sealed);
                });
            } catch (Exception e) {
                handler.post(() -> {
                    if (gen != deviceGen) return;
                    deviceRequest = null;
                    if (isFinishing() || isDestroyed()) return;
                    if (e instanceof Cloud.InvalidPairing) {
                        clearPendingDevice();
                        entry();
                        error(e.getMessage());
                        return;
                    }
                    if (state != null) {
                        state.setTextColor(alert);
                        state.setText(describeNetworkError(e, "暂时无法连接 GitHub，正在重试…"));
                    }
                    if (visible && hasPendingDevice()) {
                        handler.postDelayed(deviceTick, Math.max(5, pendingIntervalSec) * 1000L);
                    }
                });
            } finally {
                activeDeviceConn.set(null);
            }
        });
    }

    private void connectFromInput() {
        if (tokenInput == null || request != null) return;
        String raw = tokenInput.getText().toString().trim();
        Cloud.ParsedInput parsed;
        try { parsed = Cloud.parseInput(raw); }
        catch (IOException e) { error(e.getMessage()); return; }
        hideKeyboard();
        tokenInput.setText("");
        connectAsync(parsed.token, parsed.gistId);
    }

    private void connectAsync(String token, String preferredGistId) {
        int id = ++generation;
        state.setVisibility(View.VISIBLE);
        state.setTextColor(muted);
        state.setText("正在登录 GitHub 并定位同步数据…");
        request = io.submit(() -> {
            try {
                Cloud connected = Cloud.connect(this::openUrl, token, preferredGistId);
                String sealed = sealQuietly(connected);
                handler.post(() -> {
                    if (generation != id || isFinishing() || isDestroyed()) return;
                    request = null;
                    saveAndShow(connected, sealed);
                });
            } catch (Exception e) {
                handler.post(() -> {
                    if (generation != id) return;
                    request = null;
                    error(describeNetworkError(e, "无法连接 GitHub，请检查手机网络或代理。"));
                });
            }
        });
    }

    private static String sealQuietly(Cloud c) {
        try { return Pairing.seal(c.serialize()); }
        catch (Exception ignored) { return null; }
    }

    private void saveAndShow(Cloud connected, String sealed) {
        if (sealed != null) {
            prefs.edit().putString(CRED, sealed).remove(CACHE).remove(UPDATED).apply();
        }
        display(connected, sealed != null);
    }

    private void error(String s) {
        if (state == null) return;
        state.setVisibility(View.VISIBLE);
        state.setTextColor(alert);
        state.setText(s);
    }

    private void hideKeyboard() {
        if (tokenInput == null) return;
        InputMethodManager keyboard = (InputMethodManager) getSystemService(INPUT_METHOD_SERVICE);
        if (keyboard != null) keyboard.hideSoftInputFromWindow(tokenInput.getWindowToken(), 0);
    }

    @Override protected void onActivityResult(int code, int result, Intent data) {
        super.onActivityResult(code, result, data);
        if (code != SCAN) return;
        if (state == null) { clearPendingDevice(); entry(); }
        if (result == RESULT_OK) {
            String value = data == null ? null : data.getStringExtra(ScanActivity.PAIRING);
            if (!ScanCode.accepts(value)) {
                error("无效的二维码，请扫描电脑端「手机同步」页面中的二维码。");
                return;
            }
            try {
                Cloud.ParsedInput parsed = Cloud.parseInput(value);
                clearPendingDevice();
                if (tokenInput != null) tokenInput.setText("");
                connectAsync(parsed.token, parsed.gistId);
            } catch (IOException e) { error(e.getMessage()); }
        } else if (result == ScanActivity.DENIED) {
            error("未授权相机权限，可在上方使用一键登录或粘贴同步口令。");
        } else if (result == ScanActivity.UNAVAILABLE) {
            error("相机不可用，请重试或改用一键登录。");
        } else if (result == ScanActivity.TIMEOUT) {
            error("扫码超时，请靠近屏幕重试或改用一键登录。");
        }
    }

    private java.net.HttpURLConnection openUrl(java.net.URL target) throws IOException {
        return (java.net.HttpURLConnection) target.openConnection();
    }

    private java.net.HttpURLConnection openDeviceUrl(java.net.URL target) throws IOException {
        java.net.HttpURLConnection conn = (java.net.HttpURLConnection) target.openConnection();
        activeDeviceConn.set(conn);
        return conn;
    }

    private void display(Cloud active, boolean savedPermanent) {
        cancel();
        clearPendingDevice();
        destroyPage();
        client = active;
        permanent = savedPermanent;
        updatedAt = 0;
        lastPage = lastEtag = null;
        tokenInput = null;
        holder.removeAllViews();

        LinearLayout bar = header(active.user);
        refresh = barButton("刷新", v -> load(true));
        refresh.setContentDescription("请求电脑重新查询额度");
        bar.addView(refresh, -2, px(44));
        bar.addView(barButton("退出", v -> {
            new AlertDialog.Builder(this)
                .setTitle("退出 GitHub 同步？")
                .setMessage("退出后将清除本机加密凭据与本地缓存，重新登录同一 GitHub 账号即可恢复。")
                .setNegativeButton("取消", null)
                .setPositiveButton("退出", (d, w) -> { forget(); entry(); })
                .show();
        }), -2, px(44));
        holder.addView(bar, line(0, 56));

        state = label("", 12, muted, false);
        state.setPadding(px(16), px(2), px(16), px(10));
        holder.addView(state, line(0, 0));

        page = new WebView(this);
        page.setBackgroundColor(bg);
        page.setSaveEnabled(false);
        page.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO_EXCLUDE_DESCENDANTS);
        WebSettings s = page.getSettings();
        s.setJavaScriptEnabled(false);
        s.setAllowFileAccess(false);
        s.setAllowContentAccess(false);
        s.setGeolocationEnabled(false);
        s.setBlockNetworkLoads(true);
        s.setBlockNetworkImage(true);
        s.setCacheMode(WebSettings.LOAD_NO_CACHE);
        s.setDomStorageEnabled(false);
        s.setSupportMultipleWindows(false);
        s.setAllowFileAccessFromFileURLs(false);
        s.setAllowUniversalAccessFromFileURLs(false);
        s.setJavaScriptCanOpenWindowsAutomatically(false);
        if (Build.VERSION.SDK_INT >= 33) s.setAlgorithmicDarkeningAllowed(true);
        page.onResume();
        page.setDownloadListener((u, a, d, t, n) -> {});
        page.setWebViewClient(new WebViewClient() {
            @Override public boolean shouldOverrideUrlLoading(WebView view, WebResourceRequest req) { return true; }
            @Override public WebResourceResponse shouldInterceptRequest(WebView view, WebResourceRequest req) {
                if (req.isForMainFrame() && "data".equals(req.getUrl().getScheme())) return null;
                return new WebResourceResponse("text/plain", "utf-8", new ByteArrayInputStream(new byte[0]));
            }
        });
        holder.addView(page, new LinearLayout.LayoutParams(-1, 0, 1));
        if (visible) load();
    }

    private void forget() {
        clearPendingDevice();
        prefs.edit().remove("pairedEndpoint").remove("sealedCloud").remove(CRED).remove(CACHE).remove(UPDATED).apply();
        io.submit(Pairing::forget);
    }

    private static String encode(String html) {
        return Base64.encodeToString(html.getBytes(StandardCharsets.UTF_8), Base64.NO_WRAP);
    }

    private static String stamp(long at) {
        return at <= 0 ? "等待电脑上传首批快照" : "额度同步于 " +
            new SimpleDateFormat("MM/dd HH:mm", Locale.getDefault()).format(new Date(at));
    }

    private void load() { load(false); }

    private void load(boolean requestRefresh) {
        if (!visible || page == null || client == null || request != null) return;
        handler.removeCallbacks(tick);
        int id = ++generation;
        Cloud active = client;
        String etag = requestRefresh ? null : lastEtag;
        if (refresh != null) refresh.setEnabled(false);
        if (requestRefresh || lastPage == null) {
            state.setTextColor(muted);
            state.setText(requestRefresh ? "正在请求电脑重新查询…\n" + stamp(updatedAt) : "正在从 GitHub 同步最新额度…");
        }
        request = io.submit(() -> loadCloud(id, active, requestRefresh, etag));
    }

    private void loadCloud(int id, Cloud active, boolean refreshNow, String etag) {
        try {
            Cloud.State next = refreshNow ? active.refresh(this::openUrl) : active.fetch(this::openUrl, etag);
            String encoded = (!next.notModified && !next.html.isEmpty()) ? encode(active.page(next.html)) : null;
            handler.post(() -> finishCloud(id, next, encoded));
        } catch (Exception e) {
            boolean revoked = e instanceof Cloud.InvalidPairing;
            String reason = (revoked || e instanceof Dashboard.Error) ? e.getMessage() :
                (refreshNow ? "未能确认刷新请求，请检查网络" : "暂时无法连接 GitHub，请检查手机网络");
            handler.post(() -> {
                if (!visible || generation != id || page == null) return;
                request = null;
                if (revoked) { forget(); entry(); error(reason); return; }
                refresh.setText("刷新");
                refresh.setEnabled(true);
                error(reason + " · 30 秒后重试" + (lastPage == null ? "" : "\n保留上次读数 · " + stamp(updatedAt)));
                handler.postDelayed(tick, 30000);
            });
        }
    }

    private void finishCloud(int id, Cloud.State status, String encoded) {
        if (!visible || generation != id || page == null) return;
        request = null;
        if (status.notModified) {
            refresh.setEnabled(true);
            handler.postDelayed(tick, 30000);
            return;
        }
        if (!status.etag.isEmpty()) lastEtag = status.etag;
        boolean changed = updatedAt != status.updatedAt || !java.util.Objects.equals(encoded, lastPage);
        if (permanent && changed) {
            SharedPreferences.Editor edit = prefs.edit();
            if (encoded == null) edit.remove(CACHE).remove(UPDATED);
            else edit.putString(CACHE, status.html).putLong(UPDATED, status.updatedAt);
            edit.apply();
        }
        updatedAt = status.updatedAt;
        if (encoded == null && lastPage != null) {
            lastPage = null;
            page.loadData("", "text/html; charset=utf-8", "utf-8");
        } else if (encoded != null) {
            showPage(id, encoded);
        }
        refresh.setText(status.working() ? "刷新中" : "刷新");
        refresh.setEnabled(!status.working());
        state.setTextColor(status.online ? muted : alert);
        state.setText(status.summary() + " · GitHub 同步\n" + stamp(updatedAt) +
            (permanent ? "" : "\n无法使用安全存储，本次登录仅在当前会话有效。"));
        handler.postDelayed(tick, status.intervalMs());
    }

    private void showPage(int id, String encoded) {
        if (encoded.equals(lastPage)) return;
        int sy = page.getScrollY();
        lastPage = encoded;
        page.loadData(encoded, "text/html; charset=utf-8", "base64");
        if (sy != 0) page.postDelayed(() -> {
            if (generation == id && page != null) page.scrollTo(0, sy);
        }, 250);
    }
}
