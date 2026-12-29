using System;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace Laniakea {
    // Encode locally. The fragment of a cloud pairing URL is a private key.
    // Select the smallest supported symbol so mobile cameras have large modules.
    internal sealed class ShareQr {
        internal const int MaxLength=230;
        const int Margin=4;
        readonly int Version, Size, Data, Blocks, Parity, Scale;
        // Version, number of equal blocks, data and Reed-Solomon bytes per block at level L (ISO/IEC 18004).
        // Supports both OAuth gho_ quick-links (~115 chars, Version 6) and fine-grained github_pat_ (~168 chars, Version 8).
        static readonly ShareQr[] Profiles={
            new ShareQr(4,1,80,20,6),  new ShareQr(5,1,108,26,6),
            new ShareQr(6,2,68,18,6),  new ShareQr(7,2,78,20,5),
            new ShareQr(8,2,97,24,5),  new ShareQr(9,2,116,30,5)
        };
        ShareQr(int version,int blocks,int data,int parity,int scale){
            Version=version;
            Size=17+4*version;
            Data=data*blocks;
            Blocks=blocks;
            Parity=parity;
            Scale=scale;
        }
        internal static BitmapSource Render(string address){
            if(!string.IsNullOrEmpty(address))
                foreach(var profile in Profiles)
                    if(address.Length<=profile.Data-2)return profile.Build(address);
            throw new ArgumentOutOfRangeException(nameof(address));
        }
        BitmapSource Build(string address){
            var bytes=Encode(address);
            bool?[,] pattern=new bool?[Size,Size];
            DrawFunctions(pattern);
            bool[,] best=null;
            int minimum=int.MaxValue;
            for(int mask=0;mask<8;mask++){
                Format(pattern,mask);
                var symbol=Place(pattern,bytes,mask);
                int score=Penalty(symbol);
                if(score<minimum){minimum=score;best=symbol;}
            }
            int width=(Size+2*Margin)*Scale;
            var pixels=new byte[width*width];
            for(int row=0;row<width;row++){
                int y=row/Scale-Margin;
                for(int col=0;col<width;col++){
                    int x=col/Scale-Margin;
                    bool ink=y>=0&&x>=0&&y<Size&&x<Size&&best[y,x];
                    pixels[row*width+col]=(byte)(ink?0:255);
                }
            }
            var image=BitmapSource.Create(width,width,96,96,PixelFormats.Gray8,null,pixels,width);
            image.Freeze();
            return image;
        }

        // GF(256) with primitive polynomial x^8+x^4+x^3+x^2+1.
        static int Multiply(int a,int b){
            int product=0;
            for(;b!=0;b>>=1){
                if((b&1)!=0)product^=a;
                a<<=1;
                if(a>=256)a^=0x11D;
            }
            return product;
        }
        byte[] Encode(string address){
            var data=new byte[Data];
            int bits=0;
            void Put(int value,int n){
                for(int shift=n-1;shift>=0;shift--,bits++)
                    data[bits/8]|=(byte)(((value>>shift)&1)<<(7-bits%8));
            }
            Put(4,4); // Byte mode, 8-bit length for versions 1 through 9.
            Put(address.Length,8);
            foreach(char c in address){
                if(c<33||c>126)throw new ArgumentException("需要 ASCII 网址",nameof(address));
                Put(c,8);
            }
            Put(0,4);
            for(int i=bits/8;i<Data;i++)data[i]=(byte)(((i-address.Length)&1)==0?0xEC:0x11);

            var generator=new int[Parity+1];
            generator[0]=1;
            for(int i=0,root=1;i<Parity;i++,root=Multiply(root,2))
                for(int j=i+1;j>0;j--)generator[j]^=Multiply(generator[j-1],root);
            // Split into equal blocks, then interleave the data and parity columns.
            var bytes=new byte[Data+Parity*Blocks];
            int count=Data/Blocks;
            for(int block=0;block<Blocks;block++){
                var parity=new byte[Parity];
                for(int i=0;i<count;i++){
                    byte value=data[block*count+i];
                    bytes[i*Blocks+block]=value;
                    int lead=value^parity[0];
                    for(int j=0;j<Parity;j++){
                        int next=j==Parity-1?0:parity[j+1];
                        parity[j]=(byte)(next^Multiply(lead,generator[j+1]));
                    }
                }
                for(int j=0;j<Parity;j++)bytes[Data+j*Blocks+block]=parity[j];
            }
            return bytes;
        }

        void DrawFunctions(bool?[,] map){
            void Finder(int y,int x){
                for(int r=Math.Max(0,y-4);r<=Math.Min(Size-1,y+4);r++)
                    for(int c=Math.Max(0,x-4);c<=Math.Min(Size-1,x+4);c++){
                        int d=Math.Max(Math.Abs(r-y),Math.Abs(c-x));
                        map[r,c]=d==3||d<=1;
                    }
            }
            Finder(3,3);Finder(3,Size-4);Finder(Size-4,3);
            for(int i=8;i<Size-8;i++)map[i,6]=map[6,i]=(i&1)==0;
            // The three finder corners take precedence over alignment marks.
            int[] centers=Version>=7?new[]{6,(Size-13)/2+6,Size-7}:new[]{6,Size-7};
            foreach(int row in centers)foreach(int col in centers){
                if((row==6&&(col==6||col==Size-7))||(row==Size-7&&col==6))continue;
                for(int y=-2;y<=2;y++)
                    for(int x=-2;x<=2;x++)
                        map[row+y,col+x]=Math.Max(Math.Abs(x),Math.Abs(y))!=1;
            }
            if(Version>=7){
                // 18-bit BCH(18,6) version information (generator 0x1F25) for versions 7..9.
                int rem=Version<<12;
                for(int i=17;i>=12;i--)
                    if((rem&(1<<i))!=0)rem^=0x1F25<<(i-12);
                int versionBits=(Version<<12)|rem;
                for(int i=0;i<18;i++){
                    int a=Size-11+i%3,b=i/3;
                    map[a,b]=map[b,a]=(versionBits&(1<<i))!=0;
                }
            }
            map[Size-8,8]=true;
        }
        void Format(bool?[,] map,int mask){
            int data=8|mask; // L = 01
            int remainder=data<<10;
            for(int i=14;i>=10;i--)
                if((remainder&(1<<i))!=0)remainder^=0x537<<(i-10);
            int value=((data<<10)|remainder)^0x5412;
            bool Bit(int index)=>(value&(1<<index))!=0;
            for(int i=0;i<6;i++)map[i,8]=Bit(i);
            map[7,8]=Bit(6);map[8,8]=Bit(7);map[8,7]=Bit(8);
            for(int i=9;i<15;i++)map[8,14-i]=Bit(i);
            for(int i=0;i<8;i++)map[8,Size-1-i]=Bit(i);
            for(int i=8;i<15;i++)map[Size-15+i,8]=Bit(i);
        }
        static bool Mask(int id,int y,int x){
            int p=y*x;
            switch(id){
                case 0:return (y+x)%2==0;
                case 1:return y%2==0;
                case 2:return x%3==0;
                case 3:return (y+x)%3==0;
                case 4:return (y/2+x/3)%2==0;
                case 5:return p%2+p%3==0;
                case 6:return (p%2+p%3)%2==0;
                default:return ((y+x)%2+p%3)%2==0;
            }
        }
        bool[,] Place(bool?[,] pattern,byte[] bytes,int mask){
            var grid=new bool[Size,Size];
            int bit=0;
            bool up=true;
            for(int col=Size-1;col>0;col-=2,up=!up){
                if(col==6)col--; // Skip the vertical timing pattern.
                for(int j=0;j<Size;j++){
                    int y=up?Size-1-j:j;
                    for(int x=col;x>=col-1;x--){
                        if(pattern[y,x].HasValue)continue;
                        bool ink=bit<bytes.Length*8&&(bytes[bit/8]&(128>>(bit%8)))!=0;
                        grid[y,x]=ink^Mask(mask,y,x);
                        bit++;
                    }
                }
            }
            for(int i=0;i<Size;i++)
                for(int j=0;j<Size;j++)
                    if(pattern[i,j].HasValue)grid[i,j]=pattern[i,j].Value;
            return grid;
        }
        int Penalty(bool[,] grid){
            int score=0,dark=0;
            for(int i=0;i<Size;i++){
                for(int dir=0;dir<2;dir++){
                    int window=0,run=0;
                    bool last=false;
                    // Include the white outer margin when checking finder lookalikes.
                    for(int j=0;j<Size+Margin;j++){
                        bool bit=j<Size&&(dir==0?grid[i,j]:grid[j,i]);
                        run=bit==last?run+1:1;
                        last=bit;
                        if(j<Size&&run>=5)score+=run==5?3:1;
                        // Avoid 1:1:3:1:1 finder lookalikes next to four white modules.
                        window=((window<<1)|(bit?1:0))&0x7FF;
                        if(window==0x05D||window==0x5D0)score+=40;
                    }
                }
                for(int j=0;j<Size;j++){
                    bool b=grid[i,j];
                    if(b)dark++;
                    if(i>0&&j>0&&b==grid[i-1,j]&&b==grid[i,j-1]&&b==grid[i-1,j-1])score+=3;
                }
            }
            return score+10*(Math.Abs(20*dark-10*Size*Size)/(Size*Size));
        }
    }
}
