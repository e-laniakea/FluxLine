package com.laniakea.dashboard;

import java.io.*;
import java.net.*;
import java.nio.ByteBuffer;
import java.nio.charset.StandardCharsets;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

// The viewer handles only the static HTML format exported by the companion.
// No WebView receives the LAN URL, so no token is embedded in its history.
final class Dashboard {
    static final int MAX_BYTES = 1024 * 1024;
    static final String MARK = "<meta name=\"application-name\" content=\"Laniakea\">";
    static final String REFRESH = "<meta http-equiv=\"refresh\" content=\"60\">";
    private static final String IP = "(0|[1-9][0-9]{0,2})";
    private static final Pattern ADDRESS = Pattern.compile(
        "http://" + IP + "\\." + IP + "\\." + IP + "\\." + IP + ":([1-9][0-9]{0,4})/[0-9a-f]{32}/");
    private static final Pattern BAD_TAG = Pattern.compile(
        "<\\s*(?:base|script|iframe|frame|object|embed|applet|audio|video|form|input|link|source|picture|textarea)\\b"
        + "|<\\s*meta\\b[^>]*?http-equiv\\s*=\\s*['\"]?\\s*(?:refresh|set-cookie)",Pattern.CASE_INSENSITIVE);
    private static final Pattern HEAD = Pattern.compile("<head\\s*>", Pattern.CASE_INSENSITIVE);
    // The Android toolbar already carries the heading, mode and live sync time.
    // Ignore changes in the generated-at stamp so open <details> remain open
    // across automatic checks when the quota readings are unchanged.
    private static final Pattern LIVE_STAMP = Pattern.compile(
        "<div class='meta line'><span>额度看板</span><span>页面更新 [0-9/: ]{16}</span></div>");
    private static final String POLICY = "<meta http-equiv=\"Content-Security-Policy\" content=\""
        + "default-src 'none'; style-src 'unsafe-inline'; img-src data:; form-action 'none'; base-uri 'none'; frame-src 'none'\">";

    static boolean valid(String value) {
        if(value == null || value.length() > 80) return false;
        Matcher m = ADDRESS.matcher(value);
        if(!m.matches()) return false;
        int a = Integer.parseInt(m.group(1)), b = Integer.parseInt(m.group(2)),
            c = Integer.parseInt(m.group(3)), d = Integer.parseInt(m.group(4));
        return b < 256 && c < 256 && d < 256 && Integer.parseInt(m.group(5)) <= 65535 &&
            (a == 10 || (a == 172 && b >= 16 && b <= 31) || (a == 192 && b == 168));
    }

    static final class Error extends IOException {
        final String hint;
        Error(String message) { super(message); hint = message; }
    }
    interface Open { HttpURLConnection get(URL url) throws IOException; }

    static String fetch(String address, Open connector) throws IOException {
        if(!valid(address)) throw new Error("请粘贴电脑生成的完整局域网地址");
        HttpURLConnection h = connector.get(new URL(address));
        try {
            h.setConnectTimeout(5000);
            h.setReadTimeout(6000);
            h.setUseCaches(false);
            h.setInstanceFollowRedirects(false);
            h.setRequestMethod("GET");
            h.setRequestProperty("Accept", "text/html");
            h.setRequestProperty("Accept-Encoding", "identity");
            h.setRequestProperty("Cache-Control", "no-store");
            int status = h.getResponseCode();
            if(status != 200) throw new Error("地址已失效或无法访问，请核对电脑上的分享地址");
            String type = h.getContentType();
            if(type == null || !type.split(";", 2)[0].trim().equalsIgnoreCase("text/html"))
                throw new Error("电脑没有返回看板页面");
            if(h.getContentLengthLong() > MAX_BYTES) throw new Error("页面超过 1 MB");
            try(InputStream input = h.getInputStream()) { return LIVE_STAMP.matcher(read(input)).replaceFirst(""); }
        } finally { h.disconnect(); }
    }

    static String readUtf8(InputStream stream,int limit) throws IOException {
        if(stream == null) throw new Error("无法读取文件");
        long started = System.nanoTime();
        ByteArrayOutputStream bytes = new ByteArrayOutputStream(65536);
        byte[] temp = new byte[8192];
        for(int n; (n = stream.read(temp)) != -1; ) {
            if(Thread.currentThread().isInterrupted() || System.nanoTime()-started > 12000000000L)
                throw new IOException("timeout");
            if(bytes.size()+n > limit) throw new Error("数据超过安全大小限制");
            bytes.write(temp,0,n);
        }
        return StandardCharsets.UTF_8.newDecoder().decode(ByteBuffer.wrap(bytes.toByteArray())).toString();
    }
    static String read(InputStream stream) throws IOException {
        String html=readUtf8(stream,MAX_BYTES);
        if(html.startsWith("\ufeff")) html = html.substring(1);
        html = html.replace(REFRESH, "");
        Matcher head = HEAD.matcher(html);
        if(!html.contains(MARK) || !head.find() || BAD_TAG.matcher(html).find())
            throw new Error("仅支持 Laniakea 导出的只读 HTML 看板");
        return html.substring(0,head.end()) + POLICY
            + "<style>.wrap>header{display:none!important}.wrap{padding-top:10px!important}</style>"
            + html.substring(head.end());
    }
}
