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
            int n=Math.Max(16,Math.Min(256,pixels));
            using(var image=Render(n,dark,highContrast))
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
            var fold=highContrast?SystemColors.WindowText:dark?Color.FromArgb(141,93,246):Color.FromArgb(88,44,192);
            var face=highContrast?SystemColors.WindowText:dark?Color.FromArgb(241,244,255):Color.FromArgb(152,122,232);
            // At notification-area sizes, slightly widen the folds and use more
            // of the square. Leave the center and all five gaps unpainted.
            double small=Math.Max(0,Math.Min(1,(40.0-size)/20.0));
            double tip=.451+.031*small, shoulder=.160+.009*small;
            double halfWidth=.096+.017*small, center=.090+.007*small;
            double cy=.5+tip*(1-Math.Cos(Math.PI/5))/2;
            int ss=size<=64?12:size<=256?6:3;
            var sin=new double[5];
            var cos=new double[5];
            for(int k=0;k<5;k++){
                double angle=k*(2*Math.PI/5);
                sin[k]=Math.Sin(angle);cos[k]=Math.Cos(angle);
            }
            var output=new Bitmap(size,size,PixelFormat.Format32bppArgb);
            for(int y=0;y<size;y++)for(int x=0;x<size;x++){
                int left=0,right=0;
                for(int j=0;j<ss;j++)for(int i=0;i<ss;i++){
                    double u=(x+(i+.5)/ss)/size-.5, v=(y+(j+.5)/ss)/size-cy;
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
                int n=left+right;
                if(n==0)continue;
                output.SetPixel(x,y,Color.FromArgb((n*255+ss*ss/2)/(ss*ss),
                    (left*face.R+right*fold.R+n/2)/n,
                    (left*face.G+right*fold.G+n/2)/n,
                    (left*face.B+right*fold.B+n/2)/n));
            }
            return output;
        }
    }
}
