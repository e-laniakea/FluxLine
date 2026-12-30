using System;
using System.Security.Cryptography;
using System.Windows.Media;

namespace FluxLine {
    internal static class ShareQrTests {
        // Synthetic reference symbols decoded offline by OpenCV at 4 and 6 pixels/module.
        static void Verify(string address,string expected,int size=33){
            var image=ShareQr.Render(address);
            int n=image.PixelWidth,scale=n/(size+8);
            if(!image.IsFrozen||image.Format!=PixelFormats.Gray8||image.PixelHeight!=n||scale<1||n!=scale*(size+8))
                throw new Exception("Unexpected QR bitmap format");
            var pixels=new byte[n*n];
            image.CopyPixels(pixels,n,0);
            var modules=new byte[size*size];
            for(int y=0;y<n;y++){
                for(int x=0;x<n;x++){
                    int row=y/scale-4,col=x/scale-4;
                    byte value=pixels[y*n+x];
                    if(row<0||col<0||row>=size||col>=size){
                        if(value!=255)throw new Exception("QR margin must be white");
                        continue;
                    }
                    if(x%scale==0&&y%scale==0)modules[row*size+col]=value;
                    if(value!=modules[row*size+col])throw new Exception("Nonuniform QR module");
                }
            }
            using(var sha=SHA256.Create()){
                if(BitConverter.ToString(sha.ComputeHash(modules)).Replace("-","")!=expected)
                    throw new Exception("QR reference matrix mismatch");
            }
        }
        internal static void Run(){
            Verify("http://192.168.1.23:18667/0123456789abcdef0123456789abcdef/",
                "AFE2F27B365D6627F639F300C4F31A77B681C7BC75D05CA1FDB427CBE3FE3EE3");
            Verify("http://192.168.255.254:65535/00000000000000000000000000000000/",
                "B4BD140D5B6BD6331F099F84B428EA3617CAB44AE2DC6E8899AF7584E3EDDFCF");
            Verify("http://192.168.199.111:1234/"+new string('f',49)+"/",
                "7F9544970034AE6E7D26172E7DDB1F307F5A84CB8E7FEDDBE4D766FB01252A49");
            const string seed="Ab0123456789_xyzACDEFGHIJKLMNopQrStuvw-XX7b";
            const string suffix=".laniakea-cloud-account.workers.dev/#"+seed;
            string Sample(int length)=>"https://"+new string('l',length-8-suffix.Length)+suffix;
            Verify("https://lllllllll.team.workers.dev/#"+seed,
                "34AF8C0FF3B305D04C20C0CF3478F3304DF5CB5515038101268BDE0D4EB47A79",37);
            Verify("https://laniakea-sync-abcdef.user-name.workers.dev/#"+seed,
                "3369DE7B5FF6D27DC8F959C0A82DB0460A37A48EF54C3B6B39CD2706F0B9A018",37);
            Verify(Sample(106),"3E4EA02C5AE3DB9F5C65989F41A1296420D86D5AA4F27F64928EFB8AC18F7230",37);
            Verify(Sample(107),"BA33EE57E7E63CF52BD0F434499DD7449C7F462D73C75E03E1EE182446B3A04B",41);
            Verify(Sample(134),"DBBFCFE9311BAB471AA8601D2DD4411C1C231DA55B2165C201BCB34886E6BB84",41);
            Verify(Sample(135),"9A04E3F9970B9024682E38C0B0C6206E7596DB021DDC703D28CA697B445C88EB",45);
            Verify(Sample(140),"D3D531406510EDBB8A1E1B8FEFDEAF3B6875094E534307ECE4891D8FB3270B21",45);
            Verify("https://"+new string('q',60)+".laniakea-cloud-account-12345.workers.dev/#"+seed,
                "02837368F6B9DE0D684BDCA79C8F01BE54B75EF1D935DD9AC1B71B92D0B43800",45);
            // Version 8 (fine-grained github_pat_ ~168 chars) and Version 9 (max 230 chars) render valid square bitmaps.
            var v8=ShareQr.Render("https://e-laniakea.github.io/Laniakea/#gh=0123456789abcdef0123456789abcdef.github_pat_"+new string('b',82));
            if(!v8.IsFrozen||v8.PixelWidth!=(49+8)*5||v8.PixelHeight!=v8.PixelWidth)throw new Exception("Unexpected V8 QR size");
            var v9=ShareQr.Render(new string('x',ShareQr.MaxLength));
            if(!v9.IsFrozen||v9.PixelWidth!=(53+8)*5||v9.PixelHeight!=v9.PixelWidth)throw new Exception("Unexpected V9 QR size");
            foreach(string invalid in new[]{null,"","a b","中文",new string('x',ShareQr.MaxLength+1)}){
                try{ShareQr.Render(invalid);}
                catch(ArgumentException){continue;}
                throw new Exception("Invalid input encoded in QR");
            }
            Console.WriteLine("OK  offline QR reference matrices, quiet margin and capacity");
        }
    }
}
