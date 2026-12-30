using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace FluxLine {
    // Procedural #29 Prism Offset Star renderer feeding the tray, compiled ICO and Android icon.
    // Keep this file compatible with Windows PowerShell 5's C# 5 compiler.
    internal static class ThemeIcon {
        // GetHicon premultiplies the edges, and DrawIconEx would do it again.
        // Supply straight-alpha 32-bit icon data directly to the Windows loader.
        internal static Icon Create(int pixels,bool dark,bool highContrast){
            return Create(pixels,dark,highContrast,0);
        }

        internal static Icon Create(int pixels,bool dark,bool highContrast,int alertLevel){
            int n=Math.Max(16,Math.Min(256,pixels));
            using(var image=Render(n,dark,highContrast,alertLevel))
            using(var stream=new MemoryStream()){
                WriteIcon(stream,new[]{n},new[]{Dib(image)});
                stream.Position=0;
                return new Icon(stream,n,n);
            }
        }

        internal static byte[] Dib(Bitmap bmp){
            int n=bmp.Width;
            using(var stream=new MemoryStream()){
                // BITMAPINFOHEADER: the height covers both XOR and AND planes.
                using (var writer = new BinaryWriter(stream)) {
                    writer.Write(40);
                    writer.Write(n);
                    writer.Write(2 * n);
                    writer.Write((ushort)1);
                    writer.Write((ushort)32);
                    writer.Write(0);
                    writer.Write(4 * n * n);
                    writer.Write(new byte[16]);
                    // Straight BGRA, with a 1-bit AND mask for fully clear pixels.
                    int stride=((n+31)/32)*4;
                    var mask=new byte[stride*n];
                    for(int y=n-1;y>=0;y--)
                        for(int x=0;x<n;x++){
                            Color c=bmp.GetPixel(x,y);
                            writer.Write(c.ToArgb());
                            if(c.A==0)mask[(n-y-1)*stride+x/8]|=(byte)(128>>(x%8));
                        }
                    writer.Write(mask);
                }
                return stream.ToArray();
            }
        }

        internal static void WriteIcon(Stream file,int[] sizes,byte[][] frames){
            using(var writer=new BinaryWriter(file,System.Text.Encoding.UTF8,true)){
                writer.Write((ushort)0);
                writer.Write((ushort)1);
                writer.Write((ushort)frames.Length);
                int offset = 6 + 16 * frames.Length;
                for (int i = 0; i < frames.Length; i++) {
                    byte dim = (byte)(sizes[i] == 256 ? 0 : sizes[i]);
                    writer.Write(dim);
                    writer.Write(dim);
                    writer.Write((ushort)0);
                    writer.Write((ushort)1);
                    writer.Write((ushort)32);
                    writer.Write(frames[i].Length);
                    writer.Write(offset);
                    offset += frames[i].Length;
                }
                foreach (byte[] frame in frames) writer.Write(frame);
            }
        }

        // Exact signed distance to an upright 5-pointed star via polar 72-deg sector folding (negative inside).
        static double SdStar5(double px,double py,double rOut,double rIn){
            const double sector = 2.0 * Math.PI / 5.0; // 72 deg
            const double sin36 = 0.587785252292;
            const double cos36 = 0.809016994375;
            double rad=Math.Sqrt(px*px+py*py);
            double a=Math.Atan2(px,-py)%sector;
            if(a<0.0)a+=sector;
            if(a>sector*0.5)a=sector-a;
            double wx=rad*Math.Sin(a), wy=rad*Math.Cos(a);
            double bx=rIn*sin36, by=rIn*cos36;
            double abx=bx, aby=by-rOut;
            double apx=wx, apy=wy-rOut;
            double t=(apx*abx+apy*aby)/(abx*abx+aby*aby);
            if(t<0.0)t=0.0;
            else if(t>1.0)t=1.0;
            double dx=apx-abx*t, dy=apy-aby*t;
            double dist=Math.Sqrt(dx*dx+dy*dy);
            return (abx*apy-aby*apx)>=0.0?dist:-dist;
        }

        static double SdRoundBox(double px,double py,double bx,double by,double rad){
            double qx=Math.Abs(px)-bx, qy=Math.Abs(py)-by;
            double ox=qx>0.0?qx:0.0, oy=qy>0.0?qy:0.0;
            double outside=Math.Sqrt(ox*ox+oy*oy);
            double inside=Math.Min(Math.Max(qx,qy),0.0);
            return outside+inside-rad;
        }

        internal static Bitmap Render(int size,bool dark,bool highContrast){
            return Render(size,dark,highContrast,0);
        }

        internal static Bitmap Render(int size,bool dark,bool highContrast,int alertLevel){
            var front=highContrast?SystemColors.WindowText:dark?Color.FromArgb(248,250,252):Color.FromArgb(24,24,27);
            var back=highContrast?SystemColors.WindowText:Color.FromArgb(56,189,248);
            double backAlpha=highContrast?0.42:dark?0.58:0.72;
            var badge=highContrast?SystemColors.Highlight:
                alertLevel>=2?(dark?Color.FromArgb(248,113,113):Color.FromArgb(220,38,38)):
                (dark?Color.FromArgb(251,191,36):Color.FromArgb(217,119,6));
            var ring=dark?Color.FromArgb(24,24,27):Color.FromArgb(245,245,247);
            bool showDot=alertLevel>0;

            // Slightly enlarge the silhouette at 16-24px notification-area sizes while keeping clean corner margins.
            double small=Math.Max(0.0,Math.Min(1.0,(40.0-size)/20.0));
            double scale=1.0+0.06*small;
            double rOut=0.335*scale, rIn=0.140*scale, round=0.025*scale;
            double fcx=0.50-0.048*scale, fcy=0.525+0.024*scale;
            double bcx=0.50+0.048*scale, bcy=0.525-0.024*scale;
            double bx=0.78, by=0.78, br=0.195, brRing=0.255;
            int ss=size<=64?12:size<=256?6:3;
            int total=ss*ss;

            var output=new Bitmap(size,size,PixelFormat.Format32bppArgb);
            for(int y=0;y<size;y++)for(int x=0;x<size;x++){
                double sumR=0, sumG=0, sumB=0, sumA=0;
                for(int j=0;j<ss;j++)for(int i=0;i<ss;i++){
                    double sx=(x+(i+0.5)/ss)/size, sy=(y+(j+0.5)/ss)/size;
                    double sr=0, sg=0, sb=0, sa=0;
                    if(showDot){
                        double dx=sx-bx, dy=sy-by, d2=dx*dx+dy*dy;
                        if(d2<=br*br){sr=badge.R;sg=badge.G;sb=badge.B;sa=1.0;}
                        else if(d2<=brRing*brRing){sr=ring.R;sg=ring.G;sb=ring.B;sa=1.0;}
                    }
                    if(sa==0.0){
                        if(SdStar5(sx-fcx,sy-fcy,rOut,rIn)<=round){
                            sr=front.R;sg=front.G;sb=front.B;sa=1.0;
                        }else if(SdStar5(sx-bcx,sy-bcy,rOut,rIn)<=round){
                            sr=back.R;sg=back.G;sb=back.B;sa=backAlpha;
                        }
                    }
                    if(sa>0.0){
                        sumR+=sr*sa;sumG+=sg*sa;sumB+=sb*sa;sumA+=sa;
                    }
                }
                if(sumA<=0.0001)continue;
                int a=(int)Math.Round(sumA/total*255.0);
                if(a<=0)continue;
                if(a>255)a=255;
                int cr=Math.Min(255,(int)Math.Round(sumR/sumA));
                int cg=Math.Min(255,(int)Math.Round(sumG/sumA));
                int cb=Math.Min(255,(int)Math.Round(sumB/sumA));
                output.SetPixel(x,y,Color.FromArgb(a,cr,cg,cb));
            }
            return output;
        }

        // Matte obsidian squircle launcher icon for Android (consistent across light & dark wallpapers).
        internal static Bitmap RenderBadge(int size){
            int ss=size<=128?6:3;
            int total=ss*ss;
            double rOut=0.265, rIn=0.112, round=0.020;
            double fcx=0.46, fcy=0.535, bcx=0.54, bcy=0.495;
            var output=new Bitmap(size,size,PixelFormat.Format32bppArgb);
            for(int y=0;y<size;y++)for(int x=0;x<size;x++){
                double sumR=0, sumG=0, sumB=0, sumA=0;
                for(int j=0;j<ss;j++)for(int i=0;i<ss;i++){
                    double sx=(x+(i+0.5)/ss)/size, sy=(y+(j+0.5)/ss)/size;
                    double boxD=SdRoundBox(sx-0.5,sy-0.5,0.23,0.23,0.21);
                    if(boxD>0.0)continue;
                    double t=Math.Max(0.0,Math.Min(1.0,(sx+sy)*0.5));
                    double br=36.0*(1.0-t)+18.0*t;
                    double bg=36.0*(1.0-t)+18.0*t;
                    double bb=44.0*(1.0-t)+23.0*t;
                    if(boxD>-0.016){
                        double rim=0.24*(1.0-sy)+0.06;
                        br=br*(1.0-rim)+255.0*rim;
                        bg=bg*(1.0-rim)+255.0*rim;
                        bb=bb*(1.0-rim)+255.0*rim;
                    }
                    double sr=br, sg=bg, sb=bb;
                    if(SdStar5(sx-fcx,sy-fcy,rOut,rIn)<=round){
                        sr=248.0;sg=250.0;sb=252.0;
                    }else if(SdStar5(sx-bcx,sy-bcy,rOut,rIn)<=round){
                        double ba=0.64;
                        sr=56.0*ba+br*(1.0-ba);
                        sg=189.0*ba+bg*(1.0-ba);
                        sb=248.0*ba+bb*(1.0-ba);
                    }
                    sumR+=sr;sumG+=sg;sumB+=sb;sumA+=1.0;
                }
                if(sumA<=0.0001)continue;
                int a=(int)Math.Round(sumA/total*255.0);
                if(a>255)a=255;
                output.SetPixel(x,y,Color.FromArgb(a,
                    Math.Min(255,(int)Math.Round(sumR/sumA)),
                    Math.Min(255,(int)Math.Round(sumG/sumA)),
                    Math.Min(255,(int)Math.Round(sumB/sumA))));
            }
            return output;
        }
    }
}
