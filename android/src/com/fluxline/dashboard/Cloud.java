package com.fluxline.dashboard;

import java.io.*;
import java.net.HttpURLConnection;
import java.net.URL;
import java.net.URLEncoder;
import java.nio.charset.StandardCharsets;
import java.util.*;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

/** GitHub Private Gist sync client (OAuth Device Flow + Gist Token + Quick-Link). */
final class Cloud {
    // Public GitHub OAuth App Client ID (Device Flow enabled, no client secret).
    static final String OAUTH_CLIENT_ID = "Ov23liGxDYJhtHkHdnl7";
    static final String TOKEN_CREATE_URL = "https://github.com/settings/tokens/new?scopes=gist&description=FluxLine-Sync";
    static final String GIST_FILE = "fluxline-sync.json";
    static final long HEARTBEAT_ONLINE_MS = 10L * 60L * 1000L;
    static final long REFRESH_THROTTLE_MS = 60L * 1000L;
    static String apiBase = "https://api.github.com";
    static String webBase = "https://github.com";

    private static final int MAX_RESPONSE = 1600 * 1024;
    private static final Pattern TOKEN_RE = Pattern.compile("[A-Za-z0-9_]{20,255}");
    private static final Pattern GIST_RE = Pattern.compile("[A-Za-z0-9]{16,64}");
    private static final Pattern USER_RE = Pattern.compile("[A-Za-z0-9](?:[A-Za-z0-9-]{0,37}[A-Za-z0-9])?");
    private static final Pattern QUICK_LINK = Pattern.compile(
        "(?:https://[^#\\s]+#gh=|(?:fluxline|laniakea)-gh://)([A-Za-z0-9]{16,64})\\.([A-Za-z0-9_]{20,255})");

    final String token, gistId, user;

    static boolean validToken(String s) {
        return s != null && TOKEN_RE.matcher(s).matches();
    }
    static boolean validGistId(String s) {
        return s != null && GIST_RE.matcher(s).matches();
    }
    static boolean validUser(String s) {
        return s != null && USER_RE.matcher(s).matches();
    }
    static boolean validQuickLink(String s) {
        return s != null && s.length() <= 420 && QUICK_LINK.matcher(s).matches();
    }
    static boolean validStored(String s) {
        if (s == null || s.length() > 512) return false;
        String[] parts = s.split("\n", -1);
        return parts.length == 3 && validToken(parts[0]) && validGistId(parts[1]) && validUser(parts[2]);
    }

    static final class ParsedInput {
        final String token, gistId;
        ParsedInput(String token, String gistId) { this.token = token; this.gistId = gistId; }
    }

    static ParsedInput parseInput(String raw) throws IOException {
        if (raw == null) throw new Dashboard.Error("请输入 GitHub 同步口令或粘贴快捷链接");
        String s = raw.trim();
        Matcher m = QUICK_LINK.matcher(s);
        if (m.matches()) return new ParsedInput(m.group(2), m.group(1));
        if (validToken(s)) return new ParsedInput(s, "");
        throw new Dashboard.Error("格式无效：请粘贴 GitHub Token（含 gist 权限）或电脑生成的快捷链接");
    }

    Cloud(String token, String gistId, String user) throws IOException {
        if (!validToken(token) || !validGistId(gistId) || !validUser(user))
            throw new Dashboard.Error("GitHub 同步凭据格式异常");
        this.token = token;
        this.gistId = gistId;
        this.user = user;
    }

    String serialize() { return token + "\n" + gistId + "\n" + user; }

    static Cloud deserialize(String saved) throws IOException {
        if (!validStored(saved)) throw new Dashboard.Error("本地凭据已损坏，请重新登录 GitHub");
        String[] p = saved.split("\n", -1);
        return new Cloud(p[0], p[1], p[2]);
    }

    static final class InvalidPairing extends IOException {
        InvalidPairing(String msg) { super(msg); }
    }

    static final class DeviceCode {
        final String deviceCode, userCode, verificationUri;
        final int intervalSec, expiresInSec;
        DeviceCode(String dc, String uc, String uri, int interval, int expires) {
            deviceCode = dc; userCode = uc; verificationUri = uri;
            intervalSec = Math.max(5, interval); expiresInSec = Math.max(60, expires);
        }
    }

    static final class State {
        final boolean notModified, online, busy;
        final long updatedAt, heartbeatAt, requested, done;
        final String result, html, etag;

        static State unchanged(String etag) {
            return new State(true, false, false, 0, 0, 0, 0, "", "", etag == null ? "" : etag);
        }

        State(boolean notModified, boolean online, boolean busy, long updatedAt, long heartbeatAt,
              long requested, long done, String result, String html, String etag) {
            this.notModified = notModified;
            this.online = online;
            this.busy = busy;
            this.updatedAt = updatedAt;
            this.heartbeatAt = heartbeatAt;
            this.requested = requested;
            this.done = done;
            this.result = result == null ? "" : result;
            this.html = html == null ? "" : html;
            this.etag = etag == null ? "" : etag;
        }

        boolean working() { return online && (busy || requested > done); }
        int intervalMs() { return working() ? 8000 : 30000; }

        String summary() {
            if (!online) return "电脑离线";
            if (busy) return "电脑正在查询";
            if (requested > done) return "已请求刷新，等待电脑响应";
            if ("partial".equals(result)) return "电脑在线 · 部分项目未更新";
            if ("failed".equals(result)) return "电脑在线 · 上次查询失败";
            return "电脑在线";
        }
    }

    private static final class RawReply {
        final int status;
        final String body, etag;
        RawReply(int status, String body, String etag) {
            this.status = status; this.body = body; this.etag = etag == null ? "" : etag;
        }
    }

    private static RawReply send(Dashboard.Open open, String method, String url, String bearer,
                                 String contentType, String body, String ifNoneMatch) throws IOException {
        HttpURLConnection conn = open.get(new URL(url));
        conn.setInstanceFollowRedirects(false);
        conn.setUseCaches(false);
        conn.setConnectTimeout(12000);
        conn.setReadTimeout(15000);
        conn.setRequestMethod(method);
        boolean webOAuth = url.startsWith(webBase);
        conn.setRequestProperty("Accept", webOAuth ? "application/json" : "application/vnd.github+json");
        if (!webOAuth) conn.setRequestProperty("X-GitHub-Api-Version", "2022-11-28");
        conn.setRequestProperty("User-Agent", "FluxLine-Android/1.0.0");
        if (bearer != null && !bearer.isEmpty())
            conn.setRequestProperty("Authorization", "Bearer " + bearer);
        if (ifNoneMatch != null && !ifNoneMatch.isEmpty())
            conn.setRequestProperty("If-None-Match", ifNoneMatch);
        try {
            if (body != null) {
                byte[] bytes = body.getBytes(StandardCharsets.UTF_8);
                conn.setDoOutput(true);
                conn.setRequestProperty("Content-Type", contentType);
                conn.setFixedLengthStreamingMode(bytes.length);
                try (OutputStream out = conn.getOutputStream()) { out.write(bytes); }
            }
            int code = conn.getResponseCode();
            String etag = conn.getHeaderField("ETag");
            if (code == 304) return new RawReply(304, "", etag);
            long len = conn.getContentLengthLong();
            if (len > MAX_RESPONSE) throw new Dashboard.Error("响应超过安全大小限制");
            InputStream stream = code >= 200 && code < 300 ? conn.getInputStream() : conn.getErrorStream();
            String text = stream == null ? "" : Dashboard.readUtf8(stream, MAX_RESPONSE);
            return new RawReply(code, text, etag);
        } finally {
            conn.disconnect();
        }
    }

    static DeviceCode requestDeviceCode(Dashboard.Open open, String clientId) throws IOException {
        if (clientId == null || clientId.trim().isEmpty())
            throw new Dashboard.Error("尚未配置 GitHub OAuth Client ID");
        String form = "client_id=" + URLEncoder.encode(clientId.trim(), "UTF-8") + "&scope=gist";
        RawReply r = send(open, "POST", webBase + "/login/device/code", null,
            "application/x-www-form-urlencoded", form, null);
        if (r.status != 200) throw new Dashboard.Error("无法获取 GitHub 授权码 (" + r.status + ")");
        Map<String, Object> map = Json.object(r.body);
        String dc = Json.str(map, "device_code"), uc = Json.str(map, "user_code"), uri = Json.str(map, "verification_uri");
        if (dc.isEmpty() || uc.isEmpty() || uri.isEmpty())
            throw new Dashboard.Error("GitHub 授权码响应异常");
        return new DeviceCode(dc, uc, uri, (int) Json.num(map, "interval", 5), (int) Json.num(map, "expires_in", 900));
    }

    static final class DevicePoll {
        final String token, error;
        final boolean pending, slowDown;
        DevicePoll(String token, boolean pending, boolean slowDown, String error) {
            this.token = token == null ? "" : token;
            this.pending = pending;
            this.slowDown = slowDown;
            this.error = error == null ? "" : error;
        }
    }

    static DevicePoll pollDeviceOnce(Dashboard.Open open, String clientId, String deviceCode) throws IOException {
        String form = "client_id=" + URLEncoder.encode(clientId.trim(), "UTF-8")
            + "&device_code=" + URLEncoder.encode(deviceCode, "UTF-8")
            + "&grant_type=" + URLEncoder.encode("urn:ietf:params:oauth:grant-type:device_code", "UTF-8");
        RawReply r = send(open, "POST", webBase + "/login/oauth/access_token", null,
            "application/x-www-form-urlencoded", form, null);
        if (r.status != 200) throw new Dashboard.Error("GitHub 授权检查失败 (" + r.status + ")");
        Map<String, Object> map = Json.object(r.body);
        String tok = Json.str(map, "access_token");
        if (validToken(tok)) return new DevicePoll(tok, false, false, "");
        String err = Json.str(map, "error");
        if ("authorization_pending".equals(err)) return new DevicePoll("", true, false, "");
        if ("slow_down".equals(err)) return new DevicePoll("", true, true, "");
        if ("access_denied".equals(err)) return new DevicePoll("", false, false, "已取消 GitHub 授权");
        if ("expired_token".equals(err)) return new DevicePoll("", false, false, "授权码已过期，请重新点击一键登录");
        return new DevicePoll("", false, false, "GitHub 登录失败：" + (err.isEmpty() ? "未知错误" : err));
    }

    static String pollDeviceToken(Dashboard.Open open, String clientId, DeviceCode code) throws IOException {
        int delaySec = code.intervalSec;
        long deadline = System.currentTimeMillis() + code.expiresInSec * 1000L;
        while (System.currentTimeMillis() < deadline) {
            try { Thread.sleep(delaySec * 1000L); }
            catch (InterruptedException e) { Thread.currentThread().interrupt(); throw new IOException("cancelled"); }
            DevicePoll p = pollDeviceOnce(open, clientId, code.deviceCode);
            if (!p.token.isEmpty()) return p.token;
            if (p.pending) { if (p.slowDown) delaySec += 5; continue; }
            throw new Dashboard.Error(p.error);
        }
        throw new Dashboard.Error("授权超时，请重新登录");
    }

    static Cloud connect(Dashboard.Open open, String token, String preferredGistId) throws IOException {
        if (!validToken(token)) throw new Dashboard.Error("GitHub 口令格式无效");
        RawReply u = send(open, "GET", apiBase + "/user", token, null, null, null);
        if (u.status == 401 || u.status == 403)
            throw new InvalidPairing("GitHub 口令无效或缺少 gist 权限，请重新登录。");
        if (u.status != 200) throw new Dashboard.Error("无法连接 GitHub (" + u.status + ")");
        String login = Json.str(Json.object(u.body), "login");
        if (!validUser(login)) throw new Dashboard.Error("无法读取 GitHub 用户名");

        String found = "";
        if (validGistId(preferredGistId)) {
            RawReply check = send(open, "GET", apiBase + "/gists/" + preferredGistId, token, null, null, null);
            if (check.status == 200 && Json.obj(Json.object(check.body), "files").containsKey(GIST_FILE))
                found = preferredGistId;
        }
        if (found.isEmpty()) {
            RawReply list = send(open, "GET", apiBase + "/gists?per_page=100", token, null, null, null);
            if (list.status == 401 || list.status == 403)
                throw new InvalidPairing("口令缺少 gist 权限，请勾选 gist 后重试。");
            if (list.status != 200) throw new Dashboard.Error("无法读取 GitHub Gist 列表");
            for (Object item : Json.array(list.body)) {
                if (!(item instanceof Map)) continue;
                @SuppressWarnings("unchecked")
                Map<String, Object> g = (Map<String, Object>) item;
                if (Json.obj(g, "files").containsKey(GIST_FILE)) {
                    String id = Json.str(g, "id");
                    if (validGistId(id)) { found = id; break; }
                }
            }
        }
        if (found.isEmpty()) {
            long now = System.currentTimeMillis();
            String init = "{\"v\":2,\"online\":false,\"busy\":false,\"updatedAt\":0,\"heartbeatAt\":" + now
                + ",\"requested\":0,\"done\":0,\"result\":\"\",\"html\":\"\"}";
            String createBody = "{\"description\":\"FluxLine Quota Sync\",\"public\":false,\"files\":{"
                + Json.quote(GIST_FILE) + ":{\"content\":" + Json.quote(init) + "}}}";
            RawReply created = send(open, "POST", apiBase + "/gists", token, "application/json", createBody, null);
            if (created.status == 401 || created.status == 403)
                throw new InvalidPairing("口令缺少创建 Gist 权限，请勾选 gist 后重试。");
            if (created.status != 201 && created.status != 200)
                throw new Dashboard.Error("初始化云端同步空间失败 (" + created.status + ")");
            found = Json.str(Json.object(created.body), "id");
        }
        return new Cloud(token, found, login);
    }

    private State parseGist(String body, String etag, long now) throws IOException {
        Map<String, Object> root = Json.object(body);
        Map<String, Object> file = Json.obj(Json.obj(root, "files"), GIST_FILE);
        String content = Json.str(file, "content");
        if (content.isEmpty()) return new State(false, false, false, 0, 0, 0, 0, "", "", etag);
        Map<String, Object> s = Json.object(content);
        long updatedAt = Json.num(s, "updatedAt", 0);
        long heartbeatAt = Json.num(s, "heartbeatAt", 0);
        long requested = Json.num(s, "requested", 0);
        long done = Json.num(s, "done", 0);
        boolean rawOnline = Json.bool(s, "online");
        boolean freshHeartbeat = heartbeatAt > 0 && (now - heartbeatAt) <= HEARTBEAT_ONLINE_MS;
        boolean online = rawOnline && freshHeartbeat;
        boolean busy = online && Json.bool(s, "busy");
        String result = Json.str(s, "result");
        String html = Json.str(s, "html");
        return new State(false, online, busy, updatedAt, heartbeatAt, requested, done, result, html, etag);
    }

    State fetch(Dashboard.Open open, String etag) throws IOException {
        RawReply r = send(open, "GET", apiBase + "/gists/" + gistId, token, null, null, etag);
        if (r.status == 304) return State.unchanged(etag);
        if (r.status == 401 || r.status == 403)
            throw new InvalidPairing("GitHub 登录已失效，请重新登录。");
        if (r.status == 404)
            throw new InvalidPairing("云端同步 Gist 已被删除，请在电脑端重新开启同步。");
        if (r.status != 200) throw new Dashboard.Error("读取云端状态失败 (" + r.status + ")");
        return parseGist(r.body, r.etag, System.currentTimeMillis());
    }

    State refresh(Dashboard.Open open) throws IOException {
        State current = fetch(open, null);
        if (!current.online) return current;
        long now = System.currentTimeMillis();
        if (current.requested > 0 && now - current.requested < REFRESH_THROTTLE_MS)
            return current;
        long reqId = Math.max(now, Math.max(current.requested, current.done) + 1);
        String nextContent = "{"
            + "\"v\":2,"
            + "\"online\":" + current.online + ","
            + "\"busy\":" + current.busy + ","
            + "\"updatedAt\":" + current.updatedAt + ","
            + "\"heartbeatAt\":" + current.heartbeatAt + ","
            + "\"requested\":" + reqId + ","
            + "\"done\":" + current.done + ","
            + "\"result\":" + Json.quote(current.result) + ","
            + "\"html\":" + Json.quote(current.html)
            + "}";
        String patch = "{\"files\":{" + Json.quote(GIST_FILE) + ":{\"content\":" + Json.quote(nextContent) + "}}}";
        RawReply r = send(open, "PATCH", apiBase + "/gists/" + gistId, token, "application/json", patch, null);
        if (r.status == 401 || r.status == 403)
            throw new InvalidPairing("GitHub 登录已失效，请重新登录。");
        if (r.status != 200) throw new Dashboard.Error("发送刷新请求失败 (" + r.status + ")");
        return parseGist(r.body, r.etag, System.currentTimeMillis());
    }

    String page(String html) throws IOException {
        return Dashboard.read(new ByteArrayInputStream(html.getBytes(StandardCharsets.UTF_8)));
    }

    /** Minimal zero-dependency RFC 8259 JSON parser/serializer (works on desktop JDK & Android). */
    static final class Json {
        private final String s;
        private int p;
        private Json(String s) { this.s = s; }

        static Map<String, Object> object(String text) throws IOException {
            Object v = parse(text);
            if (!(v instanceof Map)) throw new Dashboard.Error("云端 JSON 格式异常");
            @SuppressWarnings("unchecked") Map<String, Object> m = (Map<String, Object>) v;
            return m;
        }
        static List<Object> array(String text) throws IOException {
            Object v = parse(text);
            if (!(v instanceof List)) throw new Dashboard.Error("云端列表格式异常");
            @SuppressWarnings("unchecked") List<Object> a = (List<Object>) v;
            return a;
        }
        static Object parse(String text) throws IOException {
            if (text == null) throw new Dashboard.Error("空响应");
            Json j = new Json(text);
            Object v = j.value();
            j.ws();
            if (j.p != j.s.length()) throw new Dashboard.Error("JSON 尾部存在多余内容");
            return v;
        }
        static String str(Map<String, Object> m, String k) {
            Object v = m.get(k);
            return v instanceof String ? (String) v : "";
        }
        static boolean bool(Map<String, Object> m, String k) {
            Object v = m.get(k);
            return Boolean.TRUE.equals(v);
        }
        static long num(Map<String, Object> m, String k, long def) {
            Object v = m.get(k);
            return v instanceof Number ? ((Number) v).longValue() : def;
        }
        @SuppressWarnings("unchecked")
        static Map<String, Object> obj(Map<String, Object> m, String k) {
            Object v = m.get(k);
            return v instanceof Map ? (Map<String, Object>) v : Collections.emptyMap();
        }
        static String quote(String raw) {
            if (raw == null) return "\"\"";
            StringBuilder sb = new StringBuilder(raw.length() + 16);
            sb.append('"');
            for (int i = 0; i < raw.length(); i++) {
                char c = raw.charAt(i);
                switch (c) {
                    case '"': sb.append("\\\""); break;
                    case '\\': sb.append("\\\\"); break;
                    case '\b': sb.append("\\b"); break;
                    case '\f': sb.append("\\f"); break;
                    case '\n': sb.append("\\n"); break;
                    case '\r': sb.append("\\r"); break;
                    case '\t': sb.append("\\t"); break;
                    default:
                        if (c < 0x20) sb.append(String.format(Locale.US, "\\u%04x", (int) c));
                        else sb.append(c);
                }
            }
            sb.append('"');
            return sb.toString();
        }

        private void ws() {
            while (p < s.length()) {
                char c = s.charAt(p);
                if (c == ' ' || c == '\t' || c == '\r' || c == '\n') p++;
                else break;
            }
        }
        private Object value() throws IOException {
            ws();
            if (p >= s.length()) throw new Dashboard.Error("JSON 提前结束");
            char c = s.charAt(p);
            if (c == '{') return readObject();
            if (c == '[') return readArray();
            if (c == '"') return readString();
            if (c == 't' && s.startsWith("true", p)) { p += 4; return Boolean.TRUE; }
            if (c == 'f' && s.startsWith("false", p)) { p += 5; return Boolean.FALSE; }
            if (c == 'n' && s.startsWith("null", p)) { p += 4; return null; }
            if (c == '-' || (c >= '0' && c <= '9')) return readNumber();
            throw new Dashboard.Error("无效 JSON 字符");
        }
        private Map<String, Object> readObject() throws IOException {
            p++; ws();
            Map<String, Object> m = new HashMap<>();
            if (p < s.length() && s.charAt(p) == '}') { p++; return m; }
            for (;;) {
                ws();
                if (p >= s.length() || s.charAt(p) != '"') throw new Dashboard.Error("缺少键名");
                String k = readString();
                ws();
                if (p >= s.length() || s.charAt(p) != ':') throw new Dashboard.Error("缺少冒号");
                p++;
                m.put(k, value());
                ws();
                if (p >= s.length()) throw new Dashboard.Error("对象未闭合");
                char next = s.charAt(p++);
                if (next == '}') return m;
                if (next != ',') throw new Dashboard.Error("对象缺少逗号");
            }
        }
        private List<Object> readArray() throws IOException {
            p++; ws();
            List<Object> list = new ArrayList<>();
            if (p < s.length() && s.charAt(p) == ']') { p++; return list; }
            for (;;) {
                list.add(value());
                ws();
                if (p >= s.length()) throw new Dashboard.Error("数组未闭合");
                char next = s.charAt(p++);
                if (next == ']') return list;
                if (next != ',') throw new Dashboard.Error("数组缺少逗号");
            }
        }
        private String readString() throws IOException {
            p++;
            StringBuilder sb = new StringBuilder();
            while (p < s.length()) {
                char c = s.charAt(p++);
                if (c == '"') return sb.toString();
                if (c == '\\') {
                    if (p >= s.length()) throw new Dashboard.Error("转义截断");
                    char e = s.charAt(p++);
                    switch (e) {
                        case '"': case '\\': case '/': sb.append(e); break;
                        case 'b': sb.append('\b'); break;
                        case 'f': sb.append('\f'); break;
                        case 'n': sb.append('\n'); break;
                        case 'r': sb.append('\r'); break;
                        case 't': sb.append('\t'); break;
                        case 'u':
                            if (p + 4 > s.length()) throw new Dashboard.Error("Unicode 转义无效");
                            sb.append((char) Integer.parseInt(s.substring(p, p + 4), 16));
                            p += 4;
                            break;
                        default: throw new Dashboard.Error("未知转义");
                    }
                } else {
                    sb.append(c);
                }
            }
            throw new Dashboard.Error("字符串未闭合");
        }
        private Number readNumber() throws IOException {
            int start = p;
            if (s.charAt(p) == '-') p++;
            while (p < s.length() && s.charAt(p) >= '0' && s.charAt(p) <= '9') p++;
            boolean frac = false;
            if (p < s.length() && s.charAt(p) == '.') {
                frac = true; p++;
                while (p < s.length() && s.charAt(p) >= '0' && s.charAt(p) <= '9') p++;
            }
            if (p < s.length() && (s.charAt(p) == 'e' || s.charAt(p) == 'E')) {
                frac = true; p++;
                if (p < s.length() && (s.charAt(p) == '+' || s.charAt(p) == '-')) p++;
                while (p < s.length() && s.charAt(p) >= '0' && s.charAt(p) <= '9') p++;
            }
            String token = s.substring(start, p);
            try { return frac ? (Number) Double.parseDouble(token) : Long.parseLong(token); }
            catch (NumberFormatException e) { throw new Dashboard.Error("数字格式异常"); }
        }
    }
}
