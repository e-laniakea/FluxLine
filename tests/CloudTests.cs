using System;
using System.IO;
using System.Text;
namespace Laniakea {
    internal static class CloudTests {
        internal static void Run(string dest,Snapshot fake){
            string seed=CloudKeys.B64(new byte[32]);
            var keys=new CloudKeys("https://sample.example.workers.dev",seed,new string('b',43));
            string html=SharePage.Render(fake,Sources.Google);
            var blob=keys.Seal(html);
            if(blob==keys.Seal(html)||blob.Contains("额度")||keys.Link.Contains(keys.Writer))
                throw new Exception("Cloud sealing or writer key leak");
            var utf8=new UTF8Encoding(false);
            foreach(var field in new[]{"seed","blob","html"})
                File.WriteAllText(Path.Combine(dest,"sample."+field),field=="seed"?seed:field=="html"?html:blob,utf8);
            foreach(var url in new[]{"https://example.com","http://app.dev.workers.dev","https://user@foo.test.workers.dev","https://dev.test.workers.dev/path"}){
                try{new CloudKeys(url,seed,new string('b',43));throw new Exception("Cloud URL");}catch(FormatException){}
            }
            // Raw square luma buffer for the Android scanner tests. These contain test values only.
            var image=ShareQr.Render("https://laniakea-0123456789ab.example.workers.dev/#"+seed);
            byte[] pixels=new byte[image.PixelWidth*image.PixelHeight];
            image.CopyPixels(pixels,image.PixelWidth,0);
            File.WriteAllBytes(Path.Combine(dest,"sample.qr"),pixels);
            Console.WriteLine("OK  cloud key separation, fresh IV, endpoint guard and test vector");
        }
    }
}
