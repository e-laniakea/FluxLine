using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;

namespace Laniakea {
    // The same vector silhouette feeds the tray, the compiled ICO and extension.
    // Keep this file compatible with Windows PowerShell 5's C# compiler.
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

        internal static Bitmap Render(int size,bool dark,bool highContrast) {
            return Render(size,dark,highContrast,0);
        }

        internal static Bitmap Render(int size,bool dark,bool highContrast,int alertLevel) {
            var fold=highContrast?SystemColors.WindowText:dark?Color.FromArgb(141,93,246):Color.FromArgb(88,44,192);
            var face=highContrast?SystemColors.WindowText:dark?Color.FromArgb(241,244,255):Color.FromArgb(152,122,232);
            var badge=highContrast?SystemColors.Highlight:
                alertLevel>=2?(dark?Color.FromArgb(248,113,113):Color.FromArgb(220,38,38)):
                (dark?Color.FromArgb(251,191,36):Color.FromArgb(217,119,6));
            var ring=dark?Color.FromArgb(24,24,27):Color.FromArgb(245,245,247);
            bool showDot=alertLevel>0;
            // At notification-area sizes, slightly widen the folds and use more
            // of the square. Leave the center and all five gaps unpainted.
            double small=Math.Max(0,Math.Min(1,(40.0-size)/20.0));
            double tip=.451+.031*small, shoulder=.160+.009*small;
            double halfWidth=.096+.017*small, center=.090+.007*small;
            double cy=.5+tip*(1-Math.Cos(Math.PI/5))/2;
            double bx=0.78, by=0.78, br=0.195, brRing=0.255;
            int ss=size<=64?12:size<=256?6:3;
            var sin=new double[5];
            var cos=new double[5];
            for(int k=0;k<5;k++){
                double angle=k*(2*Math.PI/5);
                sin[k]=Math.Sin(angle);cos[k]=Math.Cos(angle);
            }
            var output=new Bitmap(size,size,PixelFormat.Format32bppArgb);
            for(int y=0;y<size;y++)for(int x=0;x<size;x++){
                int left=0,right=0,dot=0,halo=0;
                for(int j=0;j<ss;j++)for(int i=0;i<ss;i++){
                    double sx=(x+(i+.5)/ss)/size, sy=(y+(j+.5)/ss)/size;
                    if(showDot){
                        double dx=sx-bx, dy=sy-by, d2=dx*dx+dy*dy;
                        if(d2<=br*br){dot++;continue;}
                        if(d2<=brRing*brRing){halo++;continue;}
                    }
                    double u=sx-.5, v=sy-cy;
                    for(int k=0;k<5;k++){
                        double h=sin[k]*u-cos[k]*v;
                        if(h<center||h>tip)continue;
                        double w=cos[k]*u+sin[k]*v;
                        double t=Math.Abs(w)/halfWidth;
                        if(h<center+t*(shoulder-center)||h>tip-t*(tip-shoulder))continue;
                        if(w<0)left++;else right++;
                        break;
                    }
                }
                // Straight alpha: average only covered samples, never a black
                // or white matte. Partial edge pixels blend into the taskbar.
                int n=left+right+dot+halo;
                if(n==0)continue;
                int total=ss*ss;
                int alpha=(n*255+total/2)/total;
                int r=(left*face.R+right*fold.R+dot*badge.R+halo*ring.R+n/2)/n;
                int g=(left*face.G+right*fold.G+dot*badge.G+halo*ring.G+n/2)/n;
                int b=(left*face.B+right*fold.B+dot*badge.B+halo*ring.B+n/2)/n;
                output.SetPixel(x,y,Color.FromArgb(alpha,r,g,b));
            }
            return output;
        }
    }
}
