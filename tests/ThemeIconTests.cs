using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace Laniakea {
    internal static class ThemeIconTests {
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern bool DrawIconEx(IntPtr dc,int x,int y,IntPtr icon,int width,int height,int frame,IntPtr flicker,int flags);

        [System.Runtime.InteropServices.DllImport("gdi32.dll")]
        static extern IntPtr CreateSolidBrush(int color);
        [System.Runtime.InteropServices.DllImport("gdi32.dll")]
        static extern bool DeleteObject(IntPtr brush);
        [System.Runtime.InteropServices.DllImport("user32.dll")]
        static extern int FillRect(IntPtr dc,ref Rectangle bounds,IntPtr brush);
        static void CheckCompositing(Icon icon,bool dark,Color paper,string destination){
            int n=icon.Width;
            using(var surface=new Bitmap(n+16,n+16,PixelFormat.Format32bppRgb)){
                using(var g=Graphics.FromImage(surface)){
                    g.Clear(paper);
                    var handle=g.GetHdc();
                    try{
                        // The scratch HDC returned by GDI+ is write-only. Fill it
                        // explicitly before the alpha-blended Win32 drawing call.
                        var brush=CreateSolidBrush(ColorTranslator.ToWin32(paper));
                        var area=new Rectangle(0,0,n+16,n+16);
                        try{if(FillRect(handle,ref area,brush)==0)throw new Exception("Native fill failed");}
                        finally{DeleteObject(brush);}
                        if(!DrawIconEx(handle,8,8,icon.Handle,n,n,0,IntPtr.Zero,3))
                            throw new Exception("Native draw failed");
                    }finally{g.ReleaseHdc(handle);}
                }
                int ink=0;
                using(var reference=ThemeIcon.Render(n,dark,false))
                for(int x=0;x<n;x++)for(int y=0;y<n;y++){
                    var actual=surface.GetPixel(x+8,y+8);
                    var src=reference.GetPixel(x,y);
                    int Mix(int front,int back)=>(front*src.A+back*(255-src.A)+127)/255;
                    if(Math.Abs(actual.R-Mix(src.R,paper.R))>2||Math.Abs(actual.G-Mix(src.G,paper.G))>2||
                        Math.Abs(actual.B-Mix(src.B,paper.B))>2)
                        throw new Exception("Unexpected edge color at "+n+"px ("+x+","+y+"): "+src+" over "+paper+" produced "+actual);
                    if(actual.ToArgb()==paper.ToArgb())continue;
                    if((Math.Min(x,n-x-1)<n/6&&Math.Min(y,n-y-1)<n/6) || (x==n/2&&y==n/2))
                        throw new Exception("Native icon obscured the taskbar, size "+n);
                    ink++;
                }
                if(ink<n*n/8||ink>n*n/2)throw new Exception("Unexpected shape coverage "+ink+" at "+n);
                if(destination!=null)surface.Save(destination,ImageFormat.Png);
            }
        }
        public static void Run(string dest){
            foreach(int n in new[]{16,20,24,28,32,40,48,64})
            foreach(string mode in new[]{"light","dark","contrast"}){
                bool contrast=mode=="contrast",dark=mode=="dark";
                using(var icon=ThemeIcon.Create(n,dark,contrast))
                using(var wrapper=Icon.FromHandle(icon.Handle))
                using(var image=wrapper.ToBitmap()){
                    if(image.Width!=n||image.Height!=n||image.GetPixel(0,0).A!=0||image.GetPixel(n/2,n/2).A!=0)
                        throw new Exception("Invalid "+mode+" tray background at "+n);
                    if(!contrast){
                        CheckCompositing(icon,dark,dark?Color.FromArgb(47,34,32):Color.FromArgb(240,240,240),
                            n==20?Path.Combine(dest,"taskbar-"+mode+".png"):null);
                        CheckCompositing(icon,dark,Color.FromArgb(33,33,33),null);
                    }
                    bool violet=false,lit=false,ink=false,soft=false;
                    for(int x=0;x<n;x++)for(int y=0;y<n;y++){
                        var c=image.GetPixel(x,y);
                        if(c.A==0)continue;
                        if(c.A<255)soft=true;
                        if(c.B>c.G+55&&c.B>c.R+40&&c.R<149)violet=true;
                        if(dark?c.R>165&&c.G>165&&c.B>165:c.R>=145&&c.B>c.G+60)lit=true;
                        if(c.ToArgb()==SystemColors.WindowText.ToArgb())ink=true;
                    }
                    if(!soft||(contrast?!ink:!violet||!lit))throw new Exception("Missing "+mode+" tray facets at "+n);
                    if(n==64||n==20)
                        image.Save(Path.Combine(dest,"icon-"+mode+(n==20?"20":"")+".png"),ImageFormat.Png);
                }
            }
            Console.WriteLine("OK  transparent tray icons in three themes at eight sizes, native DrawIconEx compositing");
        }
    }
}
