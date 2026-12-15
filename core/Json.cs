using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Collections;
using System.Globalization;
using System.Web.Script.Serialization;
using D = System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea
{
    internal static class J
    {
        static object Get(D d,string key) {
            object v;
            return d != null && d.TryGetValue(key,out v) ? v : null;
        }
        public static string Str(D d,string key,string fallback="") => Get(d,key) as string ?? fallback;
        public static int Int(D d,string key,int fallback=0) {
            int n;
            return int.TryParse(Convert.ToString(Get(d,key),CultureInfo.InvariantCulture), NumberStyles.Integer,
                CultureInfo.InvariantCulture,out n) ? n : fallback;
        }
        public static double Num(D d,string key,double fallback=0) {
            double n;
            return double.TryParse(Convert.ToString(Get(d,key),CultureInfo.InvariantCulture),NumberStyles.Float,
                CultureInfo.InvariantCulture,out n) && !double.IsNaN(n) && !double.IsInfinity(n) ? n : fallback;
        }
        public static bool Bool(D d,string key,bool fallback=false) => Get(d,key) as bool? ?? fallback;
        public static D Obj(D d,string key) => Get(d,key) as D ?? new D();
        public static object[] Arr(D d,string key) => (Get(d,key) as IList)?.Cast<object>().ToArray() ?? new object[0];
        static JavaScriptSerializer Serializer() => new JavaScriptSerializer { MaxJsonLength = 96*1024*1024, RecursionLimit = 64 };
        public static string Json(object value) => Serializer().Serialize(value);
        public static D Parse(string json) => Serializer().DeserializeObject(json) as D ?? throw new FormatException("需要 JSON 对象");
        public static D Read(string path) => File.Exists(path) ? Parse(File.ReadAllText(path,Encoding.UTF8)) : new D();
        public static void Write(string path,object value) {
            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path)));
            var tmp = path+"."+Guid.NewGuid().ToString("N")+".tmp";
            try {
                using (var f = new FileStream(tmp,FileMode.CreateNew,FileAccess.Write,FileShare.None))
                using (var w = new StreamWriter(f,new UTF8Encoding(false))) {
                    w.Write(Json(value));
                    w.Flush();
                    f.Flush(true);
                }
                if (File.Exists(path)) File.Replace(tmp,path,null);
                else File.Move(tmp,path);
            } finally { if (File.Exists(tmp)) File.Delete(tmp); }
        }
    }
}
