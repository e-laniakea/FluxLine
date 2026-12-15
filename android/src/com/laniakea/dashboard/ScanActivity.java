package com.laniakea.dashboard;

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

/** Private Camera2 preview. Only a validated string returns to MainActivity. */
public final class ScanActivity extends Activity implements TextureView.SurfaceTextureListener,
        DisplayManager.DisplayListener {
    static final String PAIRING="pairing";
    static final int DENIED=RESULT_FIRST_USER,UNAVAILABLE=DENIED+1,TIMEOUT=DENIED+2,MANUAL=DENIED+3;
    private static final int CAMERA_REQUEST=19;
    private static final String GUIDE="将电脑上的配对码放在取景框内";
    private final Handler ui=new Handler(Looper.getMainLooper());
    private final Runnable resetHint=()->showHint(GUIDE,false);
    private final Runnable timeout=()->end(TIMEOUT,null);
    private TextView hint;
    private TextureView preview;
    private boolean resumed,requested,finished;
    private DisplayManager displays;
    private Session active;

    private int dp(int size){return Math.round(getResources().getDisplayMetrics().density*size);}
    private TextView text(String content,int sp,int color){
        TextView item=new TextView(this);
        item.setText(content);item.setTextSize(sp);item.setTextColor(color);
        item.setGravity(Gravity.CENTER);item.setPadding(dp(8),dp(6),dp(8),dp(6));
        return item;
    }

    @Override protected void onCreate(Bundle saved){
        super.onCreate(saved);
        requested=saved!=null&&saved.getBoolean("requested");
        getWindow().addFlags(WindowManager.LayoutParams.FLAG_SECURE|
                             WindowManager.LayoutParams.FLAG_KEEP_SCREEN_ON);
        getWindow().setStatusBarColor(0xff141516);
        getWindow().getDecorView().setSystemUiVisibility(0);
        displays=(DisplayManager)getSystemService(DISPLAY_SERVICE);
        LinearLayout root=new LinearLayout(this);
        root.setPadding(dp(14),dp(8),dp(14),dp(8));
        root.setOrientation(LinearLayout.VERTICAL);
        root.setBackgroundColor(0xff141516);
        TextView title=text("扫码配对",20,Color.WHITE);
        title.setTypeface(Typeface.DEFAULT_BOLD);
        root.addView(title,-1,-2);
        hint=text("正在准备相机…",15,0xffe0e1e4);
        root.addView(hint,-1,-2);
        FrameLayout area=new FrameLayout(this);
        root.addView(area,new LinearLayout.LayoutParams(-1,0,1));
        FrameLayout square=new FrameLayout(this){
            @Override protected void onMeasure(int w,int h){
                int side=Math.min(MeasureSpec.getSize(w),MeasureSpec.getSize(h));
                int spec=MeasureSpec.makeMeasureSpec(side,MeasureSpec.EXACTLY);
                super.onMeasure(spec,spec);
            }
        };
        area.addView(square,new FrameLayout.LayoutParams(-1,-1,Gravity.CENTER));
        preview=new TextureView(this);
        preview.setSurfaceTextureListener(this);
        square.setBackgroundColor(Color.BLACK);
        square.addView(preview,-1,-1);
        square.addView(new Corners(),-1,-1);
        root.addView(text("仅扫描自己的 Laniakea 配对码",13,0xffb7bac1),-1,-2);
        Button cancel=new Button(this,null,android.R.attr.borderlessButtonStyle);
        cancel.setText("改用手动配对");cancel.setTextColor(0xff8dd6ff);
        cancel.setOnClickListener(v->end(MANUAL,null));
        root.addView(cancel,-1,dp(48));
        setContentView(root);
    }
    private final class Corners extends View {
        private final Paint ink=new Paint(Paint.ANTI_ALIAS_FLAG);
        Corners(){
            super(ScanActivity.this);
            ink.setStrokeCap(Paint.Cap.ROUND);
            ink.setColor(0xff85d8ff);
            ink.setStrokeWidth(dp(3));
        }
        @Override protected void onDraw(Canvas c){
            int side=getWidth();
            float inset=side*.09f,len=side*.084f;
            int save=c.save();
            for(int i=0;i<4;i++){
                c.drawLine(inset,inset,inset+len,inset,ink);
                c.drawLine(inset,inset,inset,inset+len,ink);
                c.rotate(90,side/2f,side/2f);
            }
            c.restoreToCount(save);
        }
    }

    @Override protected void onSaveInstanceState(Bundle out){
        super.onSaveInstanceState(out);
        out.putBoolean("requested",requested);
    }
    @Override protected void onResume(){
        super.onResume();
        resumed=true;
        if(displays!=null)displays.registerDisplayListener(this,ui);
        if(checkSelfPermission(Manifest.permission.CAMERA)==PackageManager.PERMISSION_GRANTED)open();
        else if(!requested){
            requested=true;
            requestPermissions(new String[]{Manifest.permission.CAMERA},CAMERA_REQUEST);
        }else end(DENIED,null);
    }
    @Override public void onRequestPermissionsResult(int code,String[] permissions,int[] grants){
        super.onRequestPermissionsResult(code,permissions,grants);
        if(code!=CAMERA_REQUEST)return;
        if(grants.length==0||grants[0]!=PackageManager.PERMISSION_GRANTED)end(DENIED,null);
        else open();
    }
    @Override protected void onPause(){
        resumed=false;
        if(displays!=null)displays.unregisterDisplayListener(this);
        close();
        super.onPause();
    }
    @Override public void onSurfaceTextureAvailable(SurfaceTexture t,int w,int h){open();}
    @Override public boolean onSurfaceTextureDestroyed(SurfaceTexture t){close();return true;}
    @Override public void onSurfaceTextureSizeChanged(SurfaceTexture t,int w,int h){transform();}
    @Override public void onSurfaceTextureUpdated(SurfaceTexture t){}
    @Override public void onDisplayAdded(int id){}
    @Override public void onDisplayRemoved(int id){}
    @Override public void onDisplayChanged(int id){transform();}

    private void showHint(String value,boolean invalid){
        hint.setText(value);hint.setTextColor(invalid?0xffffcf81:0xffe0e1e4);
    }
    private void open(){
        if(!resumed||finished||active!=null||!preview.isAvailable()||
           checkSelfPermission(Manifest.permission.CAMERA)!=PackageManager.PERMISSION_GRANTED)return;
        active=new Session();
        ui.postDelayed(timeout,90000);
        try{active.open();}
        catch(CameraAccessException|RuntimeException badCamera){end(UNAVAILABLE,null);}
    }
    private void close(){
        ui.removeCallbacks(timeout);ui.removeCallbacks(resetHint);
        Session old=active;
        active=null;
        if(old!=null)old.release();
    }
    private void end(int result,String value){
        if(finished||isFinishing())return;
        finished=true;
        close();
        if(result==RESULT_OK)setResult(result,new Intent().putExtra(PAIRING,value));
        else setResult(result);
        finish();
    }
    // TextureView already rotates the sensor into natural display orientation.
    // Center-crop its long axis, then account for the current screen rotation.
    private void transform(){
        if(active==null||active.size==null||preview.getDisplay()==null)return;
        float cx=preview.getWidth()/2f,cy=preview.getHeight()/2f;
        float w=active.size.getWidth(),h=active.size.getHeight(),edge=Math.min(w,h);
        boolean swapped=active.sensorDegrees%180!=0;
        Matrix matrix=new Matrix();
        matrix.setScale((swapped?h:w)/edge,(swapped?w:h)/edge,cx,cy);
        matrix.postRotate(-90f*preview.getDisplay().getRotation(),cx,cy);
        preview.setTransform(matrix);
    }

    // Use matching PRIV and YUV preview sizes. Prefer a 720-pixel short edge.
    private Size choose(StreamConfigurationMap map){
        if(map==null)return null;
        Size[] a=map.getOutputSizes(SurfaceTexture.class);
        Size[] b=map.getOutputSizes(ImageFormat.YUV_420_888);
        if(a==null||b==null)return null;
        Size best=null;
        for(Size s:a){
            int major=Math.max(s.getWidth(),s.getHeight()),minor=Math.min(s.getWidth(),s.getHeight());
            if(major>1280||minor>720||!Arrays.asList(b).contains(s))continue;
            if(best==null||minor>Math.min(best.getWidth(),best.getHeight()))best=s;
        }
        return best;
    }

    // Camera lifecycle is serialized on the UI thread. Only the ImageReader and
    // detector run on the worker. Late framework callbacks cannot revive a session.
    private final class Session extends CameraDevice.StateCallback {
        private CameraDevice camera;
        private CameraCaptureSession capturing;
        private Surface surface;
        private Handler decoder;
        private HandlerThread worker;
        private ImageReader frames;
        private int focus=-1,sensorDegrees;
        private Size size;
        private final ScanCode reader=new ScanCode();
        private volatile boolean closed;
        private long nextFrame;

        void open()throws CameraAccessException{
            CameraManager manager=(CameraManager)getSystemService(CAMERA_SERVICE);
            String chosen=null;
            CameraCharacteristics info=null;
            for(String id:manager.getCameraIdList()){
                CameraCharacteristics c=manager.getCameraCharacteristics(id);
                Size candidate=choose(c.get(CameraCharacteristics.SCALER_STREAM_CONFIGURATION_MAP));
                if(candidate==null)continue;
                chosen=id;info=c;size=candidate;
                if(Integer.valueOf(CameraCharacteristics.LENS_FACING_BACK).equals(
                    c.get(CameraCharacteristics.LENS_FACING)))break;
            }
            if(info==null){end(UNAVAILABLE,null);return;}
            Integer angle=info.get(CameraCharacteristics.SENSOR_ORIENTATION);
            sensorDegrees=angle==null?0:angle;
            int[] modes=info.get(CameraCharacteristics.CONTROL_AF_AVAILABLE_MODES);
            if(modes!=null)for(int mode:modes){
                if(mode==CaptureRequest.CONTROL_AF_MODE_CONTINUOUS_PICTURE){focus=mode;break;}
                if(mode==CaptureRequest.CONTROL_AF_MODE_CONTINUOUS_VIDEO)focus=mode;
            }
            transform();
            SurfaceTexture t=preview.getSurfaceTexture();
            t.setDefaultBufferSize(size.getWidth(),size.getHeight());
            surface=new Surface(t);
            frames=ImageReader.newInstance(size.getWidth(),size.getHeight(),ImageFormat.YUV_420_888,3);
            worker=new HandlerThread("Laniakea-QR");
            worker.start();decoder=new Handler(worker.getLooper());
            frames.setOnImageAvailableListener(this::read,decoder);
            manager.openCamera(chosen,this,ui);
        }
        @Override public void onOpened(CameraDevice device){
            if(active!=this){device.close();return;}
            camera=device;
            try{
                device.createCaptureSession(Arrays.asList(surface,frames.getSurface()),
                    new CameraCaptureSession.StateCallback(){
                        @Override public void onConfigured(CameraCaptureSession session){
                            if(active!=Session.this){session.close();return;}
                            capturing=session;
                            try{
                                CaptureRequest.Builder request=device.createCaptureRequest(CameraDevice.TEMPLATE_PREVIEW);
                                if(focus!=-1)request.set(CaptureRequest.CONTROL_AF_MODE,focus);
                                request.addTarget(surface);
                                request.addTarget(frames.getSurface());
                                session.setRepeatingRequest(request.build(),null,ui);
                                showHint(GUIDE,false);
                            }catch(CameraAccessException|RuntimeException failure){end(UNAVAILABLE,null);}
                        }
                        @Override public void onConfigureFailed(CameraCaptureSession session){
                            session.close();
                            if(active==Session.this)end(UNAVAILABLE,null);
                        }
                    },ui);
            }catch(CameraAccessException|RuntimeException failure){end(UNAVAILABLE,null);}
        }
        @Override public void onDisconnected(CameraDevice device){
            if(camera!=device)device.close();
            if(active==this)end(UNAVAILABLE,null);
        }
        @Override public void onError(CameraDevice device,int error){onDisconnected(device);}

        private void read(ImageReader input){
            if(closed)return;
            String value;
            try(Image image=input.acquireLatestImage()){
                long now=SystemClock.elapsedRealtime();
                if(image==null||now<nextFrame)return;
                nextFrame=now+160;
                Image.Plane y=image.getPlanes()[0];
                value=reader.read(y.getBuffer(),image.getWidth(),image.getHeight(),
                                  y.getRowStride(),y.getPixelStride());
            }catch(RuntimeException unavailable){
                ui.post(()->{if(active==this)end(UNAVAILABLE,null);});return;
            }
            if(value==null||closed)return;
            ui.post(()->{
                if(active!=this||!resumed)return;
                if(!value.isEmpty())end(RESULT_OK,value);
                else {
                    showHint("请对准 Laniakea 生成的配对码",true);
                    ui.removeCallbacks(resetHint);
                    ui.postDelayed(resetHint,1700);
                }
            });
        }
        void release(){
            closed=true;
            if(capturing!=null)capturing.close();
            if(camera!=null)camera.close();
            if(surface!=null)surface.release();
            if(frames!=null){
                frames.setOnImageAvailableListener(null,null);
                // Close on the same queue as acquisition so that no plane is in use.
                if(decoder==null||!decoder.post(frames::close))frames.close();
            }
            if(worker!=null)worker.quitSafely();
        }
    }
}
