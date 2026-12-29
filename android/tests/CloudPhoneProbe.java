package com.laniakea.dashboard;
import java.io.*;
import javax.net.ssl.HttpsURLConnection;

// Manual end-to-end acceptance check. Pairing information is streamed to stdin,
// never command-line parameters. Print status only, no URLs or quota data.
public final class CloudPhoneProbe {
    public static void main(String[] args) {
        try {
            BufferedReader pipe=new BufferedReader(new InputStreamReader(System.in, "UTF-8"));
            Cloud board=new Cloud(pipe.readLine());
            Dashboard.Open net=url->(HttpsURLConnection)url.openConnection();
            Cloud.State state=board.fetch(net);
            if (args.length>0&&"refresh".equals(args[0])&&state.online&&!state.working()) {
                state=board.refresh(net);
                System.out.println("requested="+(state.requested>state.done));
                return;
            }
            boolean valid=false;
            if (!state.blob.isEmpty()) {
                String html=board.page(state.blob);
                valid=html.contains(Dashboard.MARK)&&html.contains("<main ")&&html.contains("云端快照");
                if(!valid)throw new IOException();
            }
            System.out.println("online="+state.online+" busy="+state.busy+" page="+valid+
                " updatedAt="+state.updatedAt+" request="+state.requested+" done="+state.done+" result="+state.result);
        } catch(Exception ex) {
            System.err.println("Cloud phone test failed: "+ex.getClass().getSimpleName());
            System.exit(1);
        }
    }
}
