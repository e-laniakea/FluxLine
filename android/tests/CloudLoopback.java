package com.laniakea.dashboard;

import java.io.File;
import java.net.*;
import java.nio.charset.StandardCharsets;
import java.nio.file.Files;

/** JVM-only connector. The APK never permits plaintext cloud endpoints. */
public final class CloudLoopback {
    static void expect(boolean good,String what){
        if(!good)throw new AssertionError(what);
    }
    public static void main(String[] args) throws Exception {
        String seed=new String(Files.readAllBytes(new File(args[0],"sample.seed").toPath()),StandardCharsets.UTF_8).trim();
        int port=Integer.parseInt(args[1]);
        String phase=args[2];
        Cloud cloud=new Cloud("https://quota-test.mock.workers.dev/#"+seed);
        Dashboard.Open loopback=target->{
            expect(target.getRef()==null && target.getQuery()==null && "https".equals(target.getProtocol()),"target");
            URL local=new URL("http","127.0.0.1",port,target.getPath());
            return (HttpURLConnection)local.openConnection(Proxy.NO_PROXY);
        };
        Cloud.State state=cloud.fetch(loopback);
        if("empty".equals(phase)) {
            expect(state.blob.isEmpty()&&!state.online&&state.updatedAt==0,"clean database");
        } else {
            expect(state.updatedAt>0 && !state.blob.isEmpty() && cloud.page(state.blob).contains(Dashboard.MARK),
                "decrypt and display authenticated snapshot");
            if("online".equals(phase)){
                expect(state.online&&!state.working(),"online");
                Cloud.State requested=cloud.refresh(loopback);
                expect(requested!=null && requested.requested>requested.done && requested.working(),"queued refresh");
                Cloud.State second=cloud.refresh(loopback);
                expect(second.requested==requested.requested,"merge duplicate refresh");
                expect(cloud.fetch(loopback).working(),"visible pending state");
            } else if ("busy".equals(phase)){
                expect(state.busy && state.working(),"desktop busy");
            } else if("done".equals(phase)){
                expect(!state.working()&&state.done>0&&state.requested==state.done&&"ok".equals(state.result),"refresh acknowledged");
                try{
                    cloud.refresh(loopback);throw new AssertionError("expected rate limit");
                }catch(Dashboard.Error e){
                    expect(e.getMessage().contains("频繁"),"rate limit hint");
                }
            } else if("offline".equals(phase)){
                expect(!state.online && !state.working() && cloud.refresh(loopback)==null,"offline refresh");
                Cloud.State old=cloud.fetch(loopback);
                expect(state.updatedAt==old.updatedAt && state.blob.equals(old.blob),"offline persistence");
            } else throw new AssertionError("unknown test phase");
        }
        System.out.println("OK  Android JVM + local Worker: "+phase);
    }
}
