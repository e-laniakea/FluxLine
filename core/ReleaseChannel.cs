using System;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace Laniakea {
    // Only the publisher-supplied channel (embedded at build time) or an explicit
    // user choice. Release notes, asset URLs and redirects are never executed.
    internal static class ReleaseChannel {
        internal static readonly string Publisher=Bundled();
        internal static string Clean(string input){
            string repo=(input??"").Trim();
            return Regex.IsMatch(repo,@"\A[A-Za-z0-9](?:[A-Za-z0-9-]{0,37}[A-Za-z0-9])?/[A-Za-z0-9_-][A-Za-z0-9_.-]{0,99}\z")&&
                !repo.Contains("..")&&!repo.EndsWith(".git",StringComparison.OrdinalIgnoreCase)?repo:"";
        }
        static string Bundled(){
            using(var source=typeof(ReleaseChannel).Assembly.GetManifestResourceStream("release.repo")){
                if(source==null||source.Length>256)return "";
                using(var reader=new StreamReader(source))return Clean(reader.ReadToEnd());
            }
        }
        internal static string Page(string repository){
            string repo=Clean(repository);
            if(repo=="")throw new ArgumentException("未设置发布仓库");
            return "https://github.com/"+repo+"/releases/latest";
        }
        internal static Version Parse(string response){
            var d=J.Parse(response);
            string tag=J.Str(d,"tag_name");
            if(J.Bool(d,"draft",true)||J.Bool(d,"prerelease",true)||
                !Regex.IsMatch(tag,@"\A[vV]?\d{1,5}\.\d{1,5}\.\d{1,5}\z")||
                !Version.TryParse(tag.TrimStart('v','V')+".0",out var version))throw new InvalidDataException("无正式版本");
            return version;
        }
        internal static Version Latest(string repository){
            string repo=Clean(repository);
            if(repo=="")throw new ArgumentException("未设置发布仓库");
            var request=(HttpWebRequest)WebRequest.Create("https://api.github.com/repos/"+repo+"/releases/latest");
            request.UserAgent="Laniakea/"+typeof(ReleaseChannel).Assembly.GetName().Version.ToString(3);
            request.Accept="application/vnd.github+json";
            request.AllowAutoRedirect=false;request.Timeout=6500;request.ReadWriteTimeout=6500;
            using(var response=(HttpWebResponse)request.GetResponse()){
                if(response.StatusCode!=HttpStatusCode.OK||response.ContentLength>524288)throw new InvalidDataException();
                using(var stream=response.GetResponseStream())using(var data=new MemoryStream()){
                    byte[] buf=new byte[8192];int n;
                    while((n=stream.Read(buf,0,buf.Length))>0){
                        if(data.Length+n>524288)throw new InvalidDataException();
                        data.Write(buf,0,n);
                    }
                    return Parse(Encoding.UTF8.GetString(data.ToArray()));
                }
            }
        }
    }
}