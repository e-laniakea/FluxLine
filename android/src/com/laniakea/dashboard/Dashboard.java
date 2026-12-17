package com.laniakea.dashboard;

import java.io.*;
import java.net.*;
import java.nio.ByteBuffer;
import java.nio.charset.StandardCharsets;
import java.util.regex.Matcher;
import java.util.regex.Pattern;

// The viewer handles only the static HTML format verified from encrypted cloud payloads.
final class Dashboard {
    static final int MAX_BYTES = 1024 * 1024;
    static final String MARK = "<meta name=\"application-name\" content=\"Laniakea\">";
    private static final Pattern BAD_TAG = Pattern.compile(
        "<\\s*(?:base|script|iframe|frame|object|embed|applet|audio|video|form|input|link|source|picture|textarea)\\b"
        + "|<\\s*meta\\b[^>]*?http-equiv\\s*=\\s*['\"]?\\s*(?:refresh|set-cookie)",Pattern.CASE_INSENSITIVE);
    private static final Pattern HEAD = Pattern.compile("<head\\s*>", Pattern.CASE_INSENSITIVE);
    private static final String POLICY = "<meta http-equiv=\"Content-Security-Policy\" content=\""
        + "default-src 'none'; style-src 'unsafe-inline'; img-src data:; form-action 'none'; base-uri 'none'; frame-src 'none'\">";

    static final class Error extends IOException {
        final String hint;
        Error(String message) { super(message); hint = message; }
    }
    interface Open { HttpURLConnection get(URL url) throws IOException; }

    static String readUtf8(InputStream stream,int limit) throws IOException {
        if(stream == null) throw new Error("无法读取快照");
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
        Matcher head = HEAD.matcher(html);
        if(!html.contains(MARK) || !head.find() || BAD_TAG.matcher(html).find())
            throw new Error("仅支持 Laniakea 云端只读 HTML 看板");
        return html.substring(0,head.end()) + POLICY
            + "<style>.wrap>header{display:none!important}.wrap{padding-top:10px!important}</style>"
            + html.substring(head.end());
    }
}
