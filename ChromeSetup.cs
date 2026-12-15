using Microsoft.Win32;
using System;
using System.IO;
using System.Linq;
using System.Reflection;
using D=System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea {
    internal static partial class ChromeSetup {
        internal const string Origin="chrome-extension://cmgmaapjdjcienplknakchcdagimpenp/";
        internal const string HostName="app.laniakea.quota.v36";
        const string Key=@"Software\Google\Chrome\NativeMessagingHosts\"+HostName;
        internal static bool IsCaller(string[] args)=>args.Length>0&&args[0]==Origin;
        internal static string Config(string exe)=>J.Json(new D{
            ["name"]=HostName,["description"]="Laniakea local quota bridge",
            ["path"]=exe,["type"]="stdio",["allowed_origins"]=new[]{Origin}});
        internal static string DataDir=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"Laniakea","3.6");
        internal static string Manifest=>Path.Combine(DataDir,"chrome-host.json");
        static string bundledFolder;
        internal static string ExtensionFolder{
            get{
                if(bundledFolder!=null)return bundledFolder;
                string folder=Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"browser");
                if(!Directory.Exists(folder)&&new DirectoryInfo(AppDomain.CurrentDomain.BaseDirectory).Name.Equals("dist",StringComparison.OrdinalIgnoreCase))
                    folder=Path.GetFullPath(Path.Combine(AppDomain.CurrentDomain.BaseDirectory,"..","browser"));
                return folder;
            }
        }
        // Only the main tray process can extract resources. The Chrome host
        // and the installer verification path never write user files.
        internal static void PrepareFiles(){
            if(ExtensionBundle.Matches(ExtensionFolder))return;
            bundledFolder=ExtensionBundle.Extract(DataDir);
        }
        internal static bool BrowserInstalled()=>ChromePath()!=null;
        internal static bool ExtensionAvailable(string folder){
            try{
                var manifest=Path.Combine(folder,"manifest.json");
                if(!File.Exists(manifest)||new FileInfo(manifest).Length>65536)return false;
                var d=J.Read(manifest);
                return J.Int(d,"manifest_version")==3&&J.Str(d,"version")==LocalRelease.Current.ToString(3)&&
                    J.Str(J.Obj(d,"action"),"default_popup")=="popup.html"&&
                    new[]{"worker.js","read-page.js","grant-page.js","star20.png","star64.png","star128.png","popup.html","popup.css","popup.js"}
                        .All(name=>File.Exists(Path.Combine(folder,name)));
            }catch{return false;}
        }
        internal static bool Matches(D d,string exe){
            var origins=J.Arr(d,"allowed_origins");
            return J.Str(d,"name")==HostName&&J.Str(d,"type")=="stdio"&&
                string.Equals(J.Str(d,"path"),exe,StringComparison.OrdinalIgnoreCase)&&origins.Length==1&&Equals(origins[0],Origin);
        }
        internal static string Status(){
            try{
                using(var user=RegistryKey.OpenBaseKey(RegistryHive.CurrentUser,RegistryView.Registry32))
                using(var key=user.OpenSubKey(Key)){
                    var path=key?.GetValue(null) as string;
                    if(path==null)return "未注册本机连接";
                    if(!string.Equals(path,Manifest,StringComparison.OrdinalIgnoreCase))return "本机连接名称被占用";
                    if(!File.Exists(Manifest)||new FileInfo(Manifest).Length>16384||!Matches(J.Read(Manifest),Assembly.GetExecutingAssembly().Location))
                        return "连接路径已失效，请修复";
                }
                return "";
            }catch{return "连接配置无法读取，请修复";}
        }
        internal static void Register(bool enable) {
            using(var user=RegistryKey.OpenBaseKey(RegistryHive.CurrentUser,RegistryView.Registry32)){
                using(var existing=user.OpenSubKey(Key)){
                    object value=existing?.GetValue(null);
                    if(value!=null&&!string.Equals(value as string,Manifest,StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException("Chrome 本机连接名称已被其他程序占用。");
                    if(!enable&&existing==null){if(File.Exists(Manifest))File.Delete(Manifest);return;}
                }
                if(enable){
                    Directory.CreateDirectory(Path.GetDirectoryName(Manifest));
                    J.Write(Manifest,J.Parse(Config(Assembly.GetExecutingAssembly().Location)));
                    using(var key=user.CreateSubKey(Key))key.SetValue("",Manifest,RegistryValueKind.String);
                    if(Status()!="")throw new IOException("注册后校验失败，请检查当前用户权限。");
                }else{
                    using(var key=user.OpenSubKey(Key,true))key.DeleteValue("",false);
                    using(var key=user.OpenSubKey(Key))if(key.SubKeyCount>0||key.ValueCount>0)return;
                    user.DeleteSubKey(Key,false);
                    if(File.Exists(Manifest))File.Delete(Manifest);
                }
            }
        }
    }
}
