using System;
using System.IO;
using System.Linq;
using System.Text;

namespace Laniakea {
    // A single portable EXE includes the complete unpacked extension. Chrome
    // remembers its directory, so keep the same path across patch upgrades.
    internal static class ExtensionBundle {
        static readonly string[] Files={"star20.png","star64.png","star128.png","read-page.js","grant-page.js",
            "worker.js","popup.css","popup.js","popup.html","manifest.json"};

        static byte[] Read(string name){
            using(var stream=typeof(ExtensionBundle).Assembly.GetManifestResourceStream("browser."+name))
            using(var copy=new MemoryStream()){
                if(stream==null||stream.Length<=0||stream.Length>1048576)throw new InvalidDataException();
                stream.CopyTo(copy);
                return copy.ToArray();
            }
        }
        internal static bool Valid(){
            if(!Files.All(name=>Read(name).Length>0))return false;
            var d=J.Parse(Encoding.UTF8.GetString(Read("manifest.json")).TrimStart('\uFEFF'));
            return J.Int(d,"manifest_version")==3&&J.Str(d,"version")==LocalRelease.Current.ToString(3)
                &&J.Str(J.Obj(d,"background"),"service_worker")=="worker.js";
        }
        static bool Equal(string path,byte[] data){
            var f=new FileInfo(path);
            return f.Exists&&(f.Attributes&FileAttributes.ReparsePoint)==0&&f.Length==data.Length&&
                data.SequenceEqual(File.ReadAllBytes(path));
        }
        internal static bool Matches(string folder)=>Directory.Exists(folder)&&Files.All(name=>Equal(Path.Combine(folder,name),Read(name)));

        internal static string Extract(string root){
            if(!Valid())throw new IOException("缺少插件资源");
            var folder=Path.Combine(root,"browser");
            foreach(string directory in new[]{root,folder}){
                if((Directory.CreateDirectory(directory).Attributes&FileAttributes.ReparsePoint)!=0)
                    throw new IOException("插件目录不能是重定向路径");
            }
            foreach(string name in Files){
                var path=Path.Combine(folder,name);
                var bytes=Read(name);
                if(Equal(path,bytes))continue;
                if(File.Exists(path)&&(File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                    throw new IOException("插件文件不能是链接");
                var tmp=Path.Combine(folder,Guid.NewGuid().ToString("N")+".tmp");
                try{
                    using(var file=new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                        file.Write(bytes,0,bytes.Length);
                    if(File.Exists(path))File.Replace(tmp,path,null);else File.Move(tmp,path);
                }finally{if(File.Exists(tmp))File.Delete(tmp);}
            }
            if(!Matches(folder))throw new IOException("插件校验失败");
            return folder;
        }
    }
}
