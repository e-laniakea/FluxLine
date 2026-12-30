package com.fluxline.dashboard;

import java.io.*;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;
import java.nio.file.Paths;
import java.util.*;

public final class CloudTests {
    private static final String TOKEN = "gho_aaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaaa";
    private static final String GIST_ID = "0123456789abcdef0123456789abcdef";
    private static final String USER = "e-laniakea";
    private static final String LINK = "https://e-laniakea.github.io/Laniakea/#gh=" + GIST_ID + "." + TOKEN;

    private static void check(boolean valid, String reason) {
        if (!valid) throw new AssertionError(reason);
    }
    interface Try { void run() throws Exception; }
    static void reject(Try action, String reason) throws Exception {
        try { action.run(); throw new AssertionError("Accepted " + reason); }
        catch (IOException expected) {}
    }

    static class Mock extends HttpURLConnection {
        int status = 200;
        String method = "GET", response = "{}", etag = "\"v1\"";
        boolean closed;
        final ByteArrayOutputStream payload = new ByteArrayOutputStream();
        Mock(URL url, int status, String response, String etag) {
            super(url); this.status = status; this.response = response; this.etag = etag;
        }
        @Override public void setRequestMethod(String m) { this.method = m; }
        @Override public String getRequestMethod() { return method; }
        @Override public int getResponseCode() { return status; }
        @Override public String getHeaderField(String name) { return "ETag".equalsIgnoreCase(name) ? etag : null; }
        @Override public void disconnect() { closed = true; }
        @Override public boolean usingProxy() { return false; }
        @Override public void connect() {}
        @Override public OutputStream getOutputStream() { return payload; }
        @Override public InputStream getInputStream() {
            return new ByteArrayInputStream(response.getBytes(StandardCharsets.UTF_8));
        }
        @Override public InputStream getErrorStream() {
            return new ByteArrayInputStream(response.getBytes(StandardCharsets.UTF_8));
        }
    }

    static String gistEnvelope(boolean online, boolean busy, long updatedAt, long heartbeatAt,
                               long requested, long done, String result, String html) {
        String inner = "{"
            + "\"v\":2,\"online\":" + online + ",\"busy\":" + busy
            + ",\"updatedAt\":" + updatedAt + ",\"heartbeatAt\":" + heartbeatAt
            + ",\"requested\":" + requested + ",\"done\":" + done
            + ",\"result\":" + Cloud.Json.quote(result)
            + ",\"html\":" + Cloud.Json.quote(html) + "}";
        return "{\"id\":" + Cloud.Json.quote(GIST_ID)
            + ",\"files\":{\"fluxline-sync.json\":{\"content\":" + Cloud.Json.quote(inner) + "}}}";
    }

    public static void main(String[] args) throws Exception {
        check(Cloud.validToken(TOKEN), "valid token");
        check(Cloud.validGistId(GIST_ID), "valid gist id");
        check(Cloud.validQuickLink(LINK), "valid quick link");
        check(Cloud.validQuickLink("fluxline-gh://" + GIST_ID + "." + TOKEN), "valid custom scheme");
        for (String bad : new String[]{null, "", "short", "http://example.com/#gh=" + GIST_ID + "." + TOKEN, "has space"}) {
            check(!Cloud.validQuickLink(bad), "rejected bad link: " + bad);
        }
        Cloud.ParsedInput parsed = Cloud.parseInput(LINK);
        check(parsed.token.equals(TOKEN) && parsed.gistId.equals(GIST_ID), "parsed quick link");
        Cloud.ParsedInput rawTok = Cloud.parseInput(TOKEN);
        check(rawTok.token.equals(TOKEN) && rawTok.gistId.isEmpty(), "parsed raw token");

        Cloud c = new Cloud(TOKEN, GIST_ID, USER);
        Cloud roundtrip = Cloud.deserialize(c.serialize());
        check(roundtrip.token.equals(TOKEN) && roundtrip.gistId.equals(GIST_ID) && roundtrip.user.equals(USER), "serialize roundtrip");

        // Test connect (user + auto-discover gist)
        List<Mock> seen = new ArrayList<>();
        Dashboard.Open connectOpen = url -> {
            String path = url.getPath();
            Mock m;
            if ("/user".equals(path)) m = new Mock(url, 200, "{\"login\":\"e-laniakea\"}", "");
            else if ("/gists".equals(path))
                m = new Mock(url, 200, "[{\"id\":\"" + GIST_ID + "\",\"files\":{\"fluxline-sync.json\":{}}}]", "");
            else m = new Mock(url, 404, "{}", "");
            seen.add(m);
            return m;
        };
        Cloud auto = Cloud.connect(connectOpen, TOKEN, "");
        check(auto.user.equals(USER) && auto.gistId.equals(GIST_ID), "auto-discovered gist");
        check(seen.size() == 2 && seen.get(0).closed && seen.get(1).closed, "connections closed");

        // Test fetch + ETag 304 + remote refresh PATCH + XSS rejection
        long now = System.currentTimeMillis();
        String page = DashboardTests.doc("剩余 36%");
        String env = gistEnvelope(true, false, now - 5000, now - 1000, 0, 0, "ok", page);
        Cloud.State st = auto.fetch(url -> new Mock(url, 200, env, "\"e1\""), null);
        check(!st.notModified && st.online && !st.working() && st.etag.equals("\"e1\""), "online state");
        check(auto.page(st.html).contains("剩余 36%"), "sanitized html render");

        Cloud.State cached = auto.fetch(url -> new Mock(url, 304, "", "\"e1\""), "\"e1\"");
        check(cached.notModified && cached.etag.equals("\"e1\""), "ETag 304 notModified");

        // Stale heartbeat marks PC offline
        String staleEnv = gistEnvelope(true, true, now - 900000, now - 900000, 0, 0, "ok", page);
        Cloud.State offline = auto.fetch(url -> new Mock(url, 200, staleEnv, "\"e2\""), null);
        check(!offline.online && !offline.working() && offline.summary().contains("离线"), "heartbeat expiry");

        // Remote refresh triggers PATCH with requested > 0
        final Mock[] patchMock = new Mock[1];
        Cloud.State afterRefresh = auto.refresh(url -> {
            Mock m = new Mock(url, 200, env, "\"e3\"") {
                @Override public void setRequestMethod(String meth) {
                    super.setRequestMethod(meth);
                    if ("PATCH".equals(meth)) {
                        patchMock[0] = this;
                        this.response = gistEnvelope(true, false, now - 5000, now - 1000, now + 1000, 0, "ok", page);
                    }
                }
            };
            return m;
        });
        check(patchMock[0] != null && "PATCH".equals(patchMock[0].method), "PATCH issued on refresh");
        check(patchMock[0].payload.toString("UTF-8").contains("requested"), "PATCH carries requested timestamp");
        check(afterRefresh.working() && afterRefresh.intervalMs() < 30000, "working after refresh request");

        // Auth failure raises InvalidPairing
        reject(() -> auto.fetch(url -> new Mock(url, 401, "{}", ""), null), "401 unauthorized");
        reject(() -> auto.page(DashboardTests.doc("<script>alert(1)</script>")), "active XSS script");

        // Device Flow request + single-shot poll lifecycle test (pending -> slow_down -> token)
        Cloud.DeviceCode dc = Cloud.requestDeviceCode(
            url -> new Mock(url, 200, "{\"device_code\":\"d1\",\"user_code\":\"WXYZ-1234\",\"verification_uri\":\"https://github.com/login/device\",\"interval\":5,\"expires_in\":900}", ""),
            "Ov23Test");
        check("WXYZ-1234".equals(dc.userCode), "device flow user code");
        Cloud.DevicePoll p1 = Cloud.pollDeviceOnce(url -> new Mock(url, 200, "{\"error\":\"authorization_pending\"}", ""), "Ov23Test", "d1");
        check(p1.pending && !p1.slowDown && p1.token.isEmpty(), "device flow pending");
        Cloud.DevicePoll p2 = Cloud.pollDeviceOnce(url -> new Mock(url, 200, "{\"error\":\"slow_down\"}", ""), "Ov23Test", "d1");
        check(p2.pending && p2.slowDown, "device flow slow_down");
        Cloud.DevicePoll p3 = Cloud.pollDeviceOnce(url -> new Mock(url, 200, "{\"access_token\":\"" + TOKEN + "\"}", ""), "Ov23Test", "d1");
        check(!p3.pending && TOKEN.equals(p3.token), "device flow granted token");

        // Auto-create gist when phone logs in before PC
        Cloud autoCreated = Cloud.connect(url -> {
            String path = url.getPath();
            if ("/user".equals(path)) return new Mock(url, 200, "{\"login\":\"e-laniakea\"}", "");
            if ("/gists".equals(path)) {
                return new Mock(url, 200, "[]", "") {
                    @Override public void setRequestMethod(String m) {
                        super.setRequestMethod(m);
                        if ("POST".equals(m)) { this.status = 201; this.response = "{\"id\":\"" + GIST_ID + "\"}"; }
                    }
                };
            }
            return new Mock(url, 404, "{}", "");
        }, TOKEN, "");
        check(GIST_ID.equals(autoCreated.gistId), "phone auto-created gist before PC login");

        System.out.println("OK  GitHub Gist connect, ETag 304, PATCH refresh, Device Flow, offline expiry and XSS guard");
        if (args.length > 0) {
            byte[] winHtml = Files.readAllBytes(Paths.get(args[0], "sample.html"));
            String rendered = auto.page(new String(winHtml, StandardCharsets.UTF_8));
            check(rendered.contains(Dashboard.MARK), "Windows SharePage HTML compatible");
            System.out.println("OK  Windows SharePage HTML -> Android WebView sanitizer, " + winHtml.length + " bytes");
        }
    }
}
