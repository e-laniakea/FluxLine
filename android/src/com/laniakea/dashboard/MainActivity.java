package com.laniakea.dashboard;

import android.app.Activity;
import android.app.AlertDialog;
import android.content.*;
import android.content.res.Configuration;
import android.graphics.Typeface;
import android.graphics.drawable.GradientDrawable;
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

public final class MainActivity extends Activity {
    private static final int SCAN = 13;
    private static final String CLOUD="sealedCloud", CACHE="verifiedSnapshot", UPDATED="snapshotTime";
    private final Handler handler = new Handler(Looper.getMainLooper());
    private final ExecutorService io = Executors.newSingleThreadExecutor();
    private final Runnable tick = this::load;
    private Future<?> request;
    private boolean visible;
    private int generation;
    private SharedPreferences prefs;
    private String endpoint, lastPage;
    private boolean paired, permanent;
    private long updatedAt;
    private LinearLayout holder, otherMethods;
    private Button methodsButton;
    private EditText address;
    private TextView state;
    private Button refresh;
    private WebView page;
    private int bg, tile, text, muted, stroke, accent, alert;

    @Override public void onCreate(Bundle bundle) {
        super.onCreate(bundle);
        boolean dark = (getResources().getConfiguration().uiMode & Configuration.UI_MODE_NIGHT_MASK)
            == Configuration.UI_MODE_NIGHT_YES;
        bg = dark ? 0xff18181b : 0xfff5f5f7;
        tile = dark ? 0xff222226 : 0xffffffff;
        text = dark ? 0xfff4f4f5 : 0xff18181b;
        muted = dark ? 0xffa1a1aa : 0xff52525b;
        stroke = dark ? 0xff2d2d33 : 0xffe4e4e7;
        accent = dark ? 0xff38bdf8 : 0xff0284c7;
        alert = dark ? 0xfffbbf24 : 0xffd97706;
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE);
        prefs = getSharedPreferences("local",MODE_PRIVATE);
        holder = stack();
        holder.setBackgroundColor(bg);
        setContentView(holder);
        if(prefs.contains(CLOUD))restore();
        else {
            entry();
            if(bundle!=null&&bundle.getBoolean("methodsOpen"))setMethodsOpen(true);
        }
    }
    @Override protected void onSaveInstanceState(Bundle out) {
        super.onSaveInstanceState(out);
        out.putBoolean("methodsOpen",otherMethods!=null&&otherMethods.getVisibility()==View.VISIBLE);
    }
    private void restore(){
        holder.addView(header(),line(0,62));
        TextView wait=label("正在打开加密看板…",15,muted,false);
        wait.setGravity(Gravity.CENTER);
        holder.addView(wait,line(22,0));
        io.submit(()->{
            try{
                String saved=Pairing.open(prefs.getString(CLOUD,""));
                String blob=prefs.getString(CACHE,"");
                long at=prefs.getLong(UPDATED,0);
                String verified=null;
                if(!blob.isEmpty()&&at>0){
                    try{verified=encode(new Cloud(saved).page(blob));}
                    catch(Exception badCache){prefs.edit().remove(CACHE).remove(UPDATED).apply();}
                }
                String encoded=verified;
                handler.post(()->{
                    if(isFinishing()||isDestroyed())return;
                    display(saved,true);
                    if(encoded!=null){
                        updatedAt=at;
                        showPage(generation,encoded);
                        state.setText("正在重连 · 上次保存的额度\n"+stamp(at));
                    }
                });
            }catch(Exception failed){
                handler.post(()->{
                    if(isFinishing()||isDestroyed())return;
                    entry();
                    error("无法恢复加密配对，请解锁手机后重试，或重新扫码。");
                });
            }
        });
    }
    @Override public void onStart() {
        super.onStart(); visible=true;
        if(page!=null)load();
    }
    @Override public void onStop() {
        visible=false;
        cancel();
        if(page!=null)page.onPause();
        super.onStop();
    }
    @Override public void onDestroy() {
        cancel(); io.shutdownNow(); destroyPage(); super.onDestroy();
    }
    private void cancel() {
        generation++;
        handler.removeCallbacks(tick);
        if(request!=null) request.cancel(true);
        request=null;
    }
    private void destroyPage() {
        if(page!=null) {
            holder.removeView(page);
            page.stopLoading();
            page.destroy();
            page=null;
        }
    }
    private int px(int dp) {return Math.round(getResources().getDisplayMetrics().density*dp);}
    private LinearLayout stack() {
        LinearLayout s=new LinearLayout(this);
        s.setOrientation(LinearLayout.VERTICAL);
        return s;
    }
    private LinearLayout row() {
        LinearLayout r=new LinearLayout(this);
        r.setGravity(Gravity.CENTER_VERTICAL);
        return r;
    }
    private LinearLayout.LayoutParams line(int top,int height){
        LinearLayout.LayoutParams p=new LinearLayout.LayoutParams(-1,height==0?-2:px(height));
        p.topMargin=px(top);return p;
    }
    private GradientDrawable box(int color,boolean edge) {
        GradientDrawable d=new GradientDrawable();
        d.setColor(color);d.setCornerRadius(px(12));
        if(edge)d.setStroke(px(1),stroke);
        return d;
    }
    private TextView label(String value,int size,int color,boolean bold){
        TextView v=new TextView(this);
        v.setText(value);v.setTextSize(size);v.setTextColor(color);
        v.setLineSpacing(0,1.15f);
        v.setIncludeFontPadding(false);
        if(bold)v.setTypeface(Typeface.DEFAULT_BOLD);
        return v;
    }
    private Button button(String caption,boolean main,View.OnClickListener action) {
        Button b=new Button(this);
        b.setAllCaps(false);
        b.setText(caption);
        b.setTextSize(15);
        b.setGravity(Gravity.CENTER);
        b.setTextColor(main?bg:accent);
        b.setBackground(new android.graphics.drawable.RippleDrawable(
            android.content.res.ColorStateList.valueOf(0x24808080),box(main?accent:tile,!main),null));
        b.setOnClickListener(action);return b;
    }
    private Button barButton(String caption,View.OnClickListener action) {
        Button b=new Button(this,null,android.R.attr.borderlessButtonStyle);
        b.setText(caption);b.setTextColor(accent);b.setTextSize(14);
        b.setMinimumWidth(0);b.setMinWidth(0);b.setPadding(px(10),0,px(10),0);
        b.setOnClickListener(action);return b;
    }
    private LinearLayout header(){
        LinearLayout h=row();
        h.setPadding(px(17),0,px(8),0);
        ImageView mark=new ImageView(this);
        mark.setImageResource(R.drawable.icon);
        mark.setContentDescription(null);
        h.addView(mark,px(31),px(31));
        TextView name=label("Laniakea",19,text,true);
        name.setPadding(px(10),0,0,0);
        name.setSingleLine();
        name.setEllipsize(android.text.TextUtils.TruncateAt.END);
        h.addView(name,new LinearLayout.LayoutParams(0,-2,1));
        return h;
    }
    private void entry(){
        cancel();
        destroyPage();
        endpoint=lastPage=null;
        paired=permanent=false;
        updatedAt=0;
        refresh=null;
        holder.removeAllViews();
        ScrollView scroll=new ScrollView(this);
        scroll.setFillViewport(true);
        holder.addView(scroll,new LinearLayout.LayoutParams(-1,0,1));
        LinearLayout center=stack();
        center.setGravity(Gravity.CENTER);
        center.setPadding(px(23),px(24),px(23),px(38));
        scroll.addView(center,-1,-2);
        LinearLayout outer=new LinearLayout(this){
            @Override protected void onMeasure(int width,int height){
                int bounded=Math.min(MeasureSpec.getSize(width),px(420));
                super.onMeasure(MeasureSpec.makeMeasureSpec(bounded,MeasureSpec.EXACTLY),height);
            }
        };
        outer.setOrientation(LinearLayout.VERTICAL);
        outer.setGravity(Gravity.CENTER_HORIZONTAL);
        center.addView(outer,line(0,0));
        ImageView mark=new ImageView(this);
        mark.setImageResource(R.drawable.icon);
        mark.setImportantForAccessibility(View.IMPORTANT_FOR_ACCESSIBILITY_NO);
        outer.addView(mark,px(62),px(62));
        TextView name=label("Laniakea",26,text,true);
        name.setGravity(Gravity.CENTER);
        outer.addView(name,line(13,0));
        TextView guide=label("在电脑看板设置或托盘菜单选择「手机配对」",15,muted,false);
        guide.setGravity(Gravity.CENTER);
        outer.addView(guide,line(15,0));
        Button scan=button("扫码配对",true,v->{
            hideKeyboard();
            startActivityForResult(new Intent(this,ScanActivity.class),SCAN);
        });
        scan.setTypeface(Typeface.DEFAULT_BOLD);
        scan.setTextSize(17);
        scan.setMinHeight(px(54));
        outer.addView(scan,line(24,0));
        TextView note=label("配对后，打开应用就能查看最新额度。",13,muted,false);
        note.setGravity(Gravity.CENTER);
        outer.addView(note,line(12,0));
        state=label("",14,alert,false);
        state.setGravity(Gravity.CENTER);
        state.setAccessibilityLiveRegion(View.ACCESSIBILITY_LIVE_REGION_POLITE);
        state.setVisibility(View.GONE);
        outer.addView(state,line(10,0));
        methodsButton=barButton("手动配对",v->setMethodsOpen(otherMethods.getVisibility()!=View.VISIBLE));
        outer.addView(methodsButton,line(8,48));
        otherMethods=stack();
        otherMethods.setVisibility(View.GONE);
        outer.addView(otherMethods,line(3,0));
        LinearLayout card=stack();
        card.setBackground(box(tile,true));
        card.setPadding(px(16),px(18),px(16),px(16));
        otherMethods.addView(card,line(0,0));
        card.addView(label("粘贴云端配对链接",14,text,true),line(0,0));
        address=new EditText(this);
        address.setSingleLine(true);address.setHint("粘贴完整配对链接");
        address.setTextSize(15);address.setHintTextColor(muted);
        address.setTextColor(text);
        address.setBackground(box(bg,true));
        address.setPadding(px(13),0,px(13),0);
        address.setInputType(InputType.TYPE_CLASS_TEXT|InputType.TYPE_TEXT_VARIATION_PASSWORD|InputType.TYPE_TEXT_FLAG_NO_SUGGESTIONS);
        address.setSaveEnabled(false);
        address.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO);
        address.setImeOptions(EditorInfo.IME_ACTION_GO|EditorInfo.IME_FLAG_NO_PERSONALIZED_LEARNING);
        address.setOnEditorActionListener((v,action,e)->{
            if(action!=EditorInfo.IME_ACTION_GO)return false;
            connect();return true;
        });
        card.addView(address,line(11,50));
        card.addView(button("连接看板",false,v->connect()),line(14,50));
        card.addView(label("链接含配对密钥，请勿转发或分享。",13,muted,false),line(11,0));
    }
    private void setMethodsOpen(boolean expanded) {
        if(otherMethods==null)return;
        if(!expanded){
            hideKeyboard();
            address.clearFocus();
            address.setText("");
            state.setVisibility(View.GONE);
        }
        methodsButton.setText(expanded?"收起手动配对":"手动配对");
        otherMethods.setVisibility(expanded?View.VISIBLE:View.GONE);
    }
    private void error(String s) {
        state.setVisibility(View.VISIBLE);
        state.setTextColor(alert);
        state.setText(s);
    }
    private void connect() {
        String value=address.getText().toString().trim();
        if(!Cloud.valid(value)) {
            error("请粘贴完整的云端配对链接，并保留 # 后的密钥。");return;
        }
        hideKeyboard();
        address.setText("");
        display(value,false);
    }
    private void hideKeyboard(){
        InputMethodManager keyboard=(InputMethodManager)getSystemService(INPUT_METHOD_SERVICE);
        if(keyboard!=null)keyboard.hideSoftInputFromWindow(address.getWindowToken(),0);
    }
    @Override protected void onActivityResult(int code,int result,Intent data) {
        super.onActivityResult(code,result,data);
        if(code!=SCAN||address==null)return;
        if(result==RESULT_OK){
            String value=data==null?null:data.getStringExtra(ScanActivity.PAIRING);
            if(!ScanCode.accepts(value)){error("无效的配对码，请扫描电脑上的云端配对二维码。");return;}
            address.setText("");
            display(value,false);
        }else if(result==ScanActivity.MANUAL||result==ScanActivity.DENIED||
                 result==ScanActivity.UNAVAILABLE||result==ScanActivity.TIMEOUT){
            setMethodsOpen(true);
            if(result==ScanActivity.DENIED)error("未授权相机。可以在下方粘贴配对链接。");
            else if(result==ScanActivity.UNAVAILABLE)error("相机不可用，请重试或手动配对。");
            else if(result==ScanActivity.TIMEOUT)error("扫码超时，请靠近屏幕重试或手动配对。");
            else state.setVisibility(View.GONE);
        }
    }
    private void display(String url,boolean restored){
        cancel();destroyPage();
        endpoint=url;
        paired=permanent=restored;updatedAt=0;
        lastPage=null;
        address=null;otherMethods=null;methodsButton=null;
        holder.removeAllViews();
        LinearLayout bar=header();
        refresh=barButton("刷新",v->load(paired));
        refresh.setContentDescription("请求电脑重新查询额度");
        bar.addView(refresh,-2,px(48));
        bar.addView(barButton("断开",v->{
            new AlertDialog.Builder(this)
                .setTitle("断开配对？")
                .setMessage("断开后需要重新扫码才能查看额度。")
                .setNegativeButton("取消",null)
                .setPositiveButton("断开",(d,w)->{forget();entry();})
                .show();
        }),-2,px(48));
        holder.addView(bar,line(0,54));
        state=label("",12,muted,false);
        state.setPadding(px(18),px(2),px(18),px(12));
        holder.addView(state,line(0,0));
        page=new WebView(this);
        page.setBackgroundColor(bg);
        page.setSaveEnabled(false);
        page.setImportantForAutofill(View.IMPORTANT_FOR_AUTOFILL_NO_EXCLUDE_DESCENDANTS);
        WebSettings s=page.getSettings();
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
        page.setDownloadListener((u,a,d,t,n)->{});
        page.setWebViewClient(new WebViewClient() {
            @Override public boolean shouldOverrideUrlLoading(WebView view,WebResourceRequest req){return true;}
            @Override public WebResourceResponse shouldInterceptRequest(WebView view,WebResourceRequest req){
                if(req.isForMainFrame() && "data".equals(req.getUrl().getScheme()))return null;
                return new WebResourceResponse("text/plain","utf-8",new ByteArrayInputStream(new byte[0]));
            }
        });
        holder.addView(page,new LinearLayout.LayoutParams(-1,0,1));
        if(visible)load();
    }
    private void forget() {
        prefs.edit().remove("pairedEndpoint").remove(CLOUD).remove(CACHE).remove(UPDATED).apply();
        io.submit(Pairing::forget);
    }
    private static String encode(String html) {
        return Base64.encodeToString(html.getBytes(StandardCharsets.UTF_8),Base64.NO_WRAP);
    }
    private static String stamp(long at) {
        return at<=0?"暂时没有可用快照":"额度同步于 "+
            new SimpleDateFormat("MM/dd HH:mm",Locale.getDefault()).format(new Date(at));
    }
    private void load(){load(false);}
    private void load(boolean requestRefresh) {
        if(!visible||page==null||request!=null)return;
        handler.removeCallbacks(tick);
        int generationAtStart=++generation;
        String url=endpoint;
        if(refresh!=null)refresh.setEnabled(false);
        boolean savePair=!permanent;
        if(requestRefresh||lastPage==null){
            state.setTextColor(muted);
            state.setText(requestRefresh?"正在请求电脑重新查询…\n"+stamp(updatedAt):"正在连接云端看板…");
        }
        request=io.submit(()->loadCloud(generationAtStart,url,requestRefresh,savePair));
    }
    private void loadCloud(int id,String url,boolean refreshNow,boolean savePair){
        try{
            Cloud client=new Cloud(url);
            Dashboard.Open secure=target->(javax.net.ssl.HttpsURLConnection)target.openConnection();
            if(refreshNow)client.refresh(secure);
            Cloud.State next=client.fetch(secure);
            String encoded=next.blob.isEmpty()?null:encode(client.page(next.blob));
            String sealed=null;
            if(savePair){
                try{sealed=Pairing.seal(url);}
                catch(Exception unavailable){/* Keep the link in memory only. */}
            }
            String secret=sealed;
            handler.post(()->finishCloud(id,next,encoded,secret));
        }catch(Exception e){
            boolean revoked=e instanceof Cloud.InvalidPairing;
            String reason=revoked||e instanceof Dashboard.Error?e.getMessage():
                (refreshNow?"未能确认刷新结果，请检查手机网络":"暂时无法连接云端，请检查手机网络");
            handler.post(()->{
                if(!visible||generation!=id||page==null)return;
                request=null;
                if(revoked){forget();entry();error(reason);return;}
                refresh.setText(paired?"刷新":"重试");
                refresh.setEnabled(true);
                error(reason+" · 30 秒后重试"+(lastPage==null?"":"\n保留上次读数 · "+stamp(updatedAt)));
                handler.postDelayed(tick,30000);
            });
        }
    }
    private void finishCloud(int id,Cloud.State status,String encoded,String secret){
        if(!visible||generation!=id||page==null)return;
        request=null;
        boolean changed=updatedAt!=status.updatedAt || !java.util.Objects.equals(encoded,lastPage);
        if(secret!=null)permanent=true;
        if(permanent){
            if(changed||secret!=null){
                SharedPreferences.Editor edit=prefs.edit().remove("pairedEndpoint");
                if(secret!=null)edit.putString(CLOUD,secret);
                if(encoded==null)edit.remove(CACHE).remove(UPDATED);
                else edit.putString(CACHE,status.blob).putLong(UPDATED,status.updatedAt);
                edit.apply();
            }
        }
        paired=true;
        updatedAt=status.updatedAt;
        if(encoded==null&&lastPage!=null){
            lastPage=null;page.loadData("","text/html; charset=utf-8","utf-8");
        } else if(encoded!=null)showPage(id,encoded);
        refresh.setText(status.working()?"刷新中":"刷新");
        refresh.setEnabled(!status.working());
        state.setTextColor(status.online?muted:alert);
        state.setText(status.summary()+" · 云端同步\n"+stamp(updatedAt)+
            (permanent?"":"\n无法使用安全存储，此次配对仅在本次打开时有效。"));
        handler.postDelayed(tick,status.intervalMs());
    }
    private void showPage(int id,String encoded){
        if(encoded.equals(lastPage))return;
        int sy=page.getScrollY();
        lastPage=encoded;
        page.loadData(encoded,"text/html; charset=utf-8","base64");
        if(sy!=0)page.postDelayed(()->{
            if(generation==id&&page!=null)page.scrollTo(0,sy);
        },250);
    }
}
