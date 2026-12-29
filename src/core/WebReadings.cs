using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using D = System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea
{
    // Accept only named metrics. Neither raw browser text nor free-form labels
    // are returned. A balance without a denominator is not a utilization rate.
    internal static class WebReadings
    {
        const string Number = @"(?:[0-9]{1,3}(?:,[0-9]{3}){1,4}|[0-9]{1,15})(?:\.[0-9]{1,8})?";
        const string Percent = @"(?<n>[0-9]{1,3}(?:\.[0-9]{1,5})?)\s*%";
        const string Points = @"(?:credits?|点数|點數|点|點|积分|積分)";
        static Regex Pattern(string expression) => new Regex(expression,
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant,TimeSpan.FromMilliseconds(80));
        static readonly Regex Spaces=Pattern(@"\s+");
        static readonly Regex Current=Pattern(@"^(?:current (?:gemini notebook ai |notebooklm )?usage|(?:5|five)[ -]hour (?:usage|limit)|(?:当前|目前|當前|现时|現時)(?:的\s*)?(?:(?:gemini notebook ai|notebooklm)\s*)?(?:使用量|用量|使用情况|使用情況|使用率|使用額度|使用额度)|5\s*(?:小时|小時)(?:用量|上限|限额|限額|使用量))\s*[:：]?\s*");
        static readonly Regex Week=Pattern(@"^(?:weekly (?:usage|limit)|(?:每周|每週|本周|本週|一週|一周)(?:的)?(?:使用量|用量|使用|额度|額度)?(?:上限|限额|限額|限制|配额|配額|用量|使用量)?)\s*[:：]?\s*");
        static readonly Regex Share=Pattern(@"^(?:(?:resets? (?:at |on )?|(?:重置|重設|重設時間|將於|将于|將在|将在)).{0,55}?(?<![\d.:%]))?(?:"+
            Percent+@"\s*(?:used|已用|已使用)|(?:已使用|已用|已耗用|已用掉|使用了)\s*[:：]?\s*"+Percent+
            @"|(?<left>remaining|剩余|剩餘|還剩|还剩)\s*[:：]?\s*"+Percent+@"|"+Percent+
            @"\s*(?<left>remaining|left|剩余|剩餘))(?:\s*(?:resets?|重置|重設|將於|将于|將在|将在).{0,70})?$");
        static readonly Regex Reset=Pattern(@"^(?:resets? |重置|重設|將於|将于|將在|将在)[^%]{0,64}$");
        const string UsedBytes=@"(?<used>"+Number+@")\s*(?<u>[KMGT]B)";
        const string TotalBytes=@"(?<limit>"+Number+@")\s*(?<v>[KMGT]B)";
        static readonly Regex Disk=Pattern(@"^(?:"+
            UsedBytes+@"\s*(?:of|/)\s*"+TotalBytes+@"\s*(?:used|已用|已使用)|"+
            @"(?:已使用|已用|使用了)\s*"+UsedBytes+@"\s*(?:of|/|，|,|（|\()\s*(?:共|总共|總共|上限为|上限為)?\s*"+TotalBytes+@"[)）]?|"+
            @"(?:已使用|已用|已使用了)\s*"+TotalBytes+@"\s*(?:中|中的|之中|之中的)\s*"+UsedBytes+@"|"+
            @"(?:總共|总共|共)?\s*"+TotalBytes+@"\s*(?:，|,|中|中的)\s*(?:已使用|已用)\s*"+UsedBytes+@")$");
        static readonly Regex Credit=Pattern(@"^(?:(?:available|remaining)\s+|(?:剩余|剩餘|可用)\s*)?AI\s*"+Points+
            @"(?:\s*(?:available|remaining|balance|余额|餘額))?\s*[:：]?\s*(?<n>"+Number+@")(?:\s*"+Points+@")?$");
        const string Amount=@"(?<n>"+Number+@")";
        const string FlowLabel=@"(?:Google\s+)?Flow\s*"+Points;
        const string Available=@"(?:available|remaining|left|余额|餘額|剩余|剩餘|可用)";
        const string Units=@"(?:compute units?|计算单元|運算單元|計算單元)";
        const string Grant=@"(?:Google Cloud|(?:Gemini\s+)?API)\s*(?:credits?|赠金|贈金|抵免額|抵扣金)";
        static readonly Regex Flow=Pattern(@"^(?:"+Amount+@"\s*"+FlowLabel+@"(?:\s*"+Available+@")?|"+
            FlowLabel+@"(?:\s*"+Available+@")?\s*[:：]?\s*"+Amount+@")$");
        // Account settings exposes the standalone balance, followed by individual
        // credits granted. Keep those transactions and subscription ads out.
        static readonly Regex Music=Pattern(@"^"+Amount+@"\s*"+Points+@"$");
        static readonly Regex Compute=Pattern(@"^(?:"+Available+@"\s*[:：]?\s*"+Amount+@"\s*"+Units+@"|"+
            Amount+@"\s*"+Units+@"\s*"+Available+@"|"+Available+@"\s*"+Units+@"\s*[:：]?\s*"+Amount+@")$");
        static readonly Regex Eligible=Pattern(@"^(?<symbol>[¥￥$]|US\$|USD)\s*"+Amount+@"\s*(?<scale>[KMB]?)\s+eligible GCP credits$");
        static readonly Regex Cloud=Pattern(@"^(?:"+Available+@"\s*"+Grant+"|"+Grant+@"\s*"+Available+
            @")\s*[:：]?\s*(?:(?:US\$|\$|USD)\s*"+Amount+"|"+Amount+@"\s*(?:USD|美元))$");
        static readonly Regex NoBilling=Pattern(@"^(?:No billing account|没有结算账号|沒有帳單帳戶|未关联结算账号)[.。]?$");
        static readonly Regex Daily=Pattern(@"^(?:daily (?:request )?(?:usage|quota|limit)|requests today|今日(?:用量|请求数|請求數)|每日(?:配额|配額|限额|限額|用量))\s*[:：]?\s*");
        static readonly Regex Fraction=Pattern(@"^(?:(?<left>remaining|剩余|剩餘)|used|已用|已使用)?\s*"+
            Amount+@"\s*(?:/|of)\s*(?<max>"+Number+@")\s*(?:requests?|次)?\s*(?:used|已用|已使用|(?<left>remaining|left|剩余|剩餘))?$");
        static readonly Regex Media=Pattern(@"^(?:(?<image>image generations?|images?|图片生成|图像生成|圖片生成|圖像生成)|"+
            @"(?<video>video generations?|videos?|视频生成|影片生成))\s*(?:(?:remaining|left) today|today (?:remaining|left)|今日剩余|今日剩餘)\s*[:：]?\s*"+
            Amount+@"\s*(?:张|張|次)?$");
        static readonly Regex RequestCount=Pattern(@"^(?:total requests|总请求数|總請求數|请求总数|請求總數|總要求數|要求總數|要求次數總計|请求总次数|請求總次數)\s*[:：]?\s*(?<n>[0-9]{1,3}(?:,[0-9]{3}){1,3}|[0-9]{1,10})$");
        static readonly Regex GroupLink=Pattern(@"\s*(?:view all models in this group|查看(?:此|该|這個)?(?:群組|组|組|分组)(?:中)?(?:的)?所有模型)$");
        static readonly Regex Meta=Pattern(@"^(?:model|category|rpm|tpm|rpd|charts?|view (?:in )?charts?|模型|类别|類別|分類|分类|图表|圖表|在图表中查看|在圖表中查看|查看图表|查看圖表)$");
        static readonly Regex Name=Pattern(@"^(?=.*[A-Za-z\u3400-\u9fff])[A-Za-z\u3400-\u9fff0-9 .+()（）-]{1,100}$");
        const string ShortNumber=Number+@"\s*[KMBT]?";
        static readonly Regex Rate=Pattern(@"^(?<used>"+ShortNumber+@")\s*[/／]\s*(?:(?<limit>"+ShortNumber+
            @")|(?<open>unlimited|无限制|無限制|无限|無限|不限|无上限|無上限|不限制|∞))$");

        static D Requests(string[] rows) {
            int? total=null;
            for(int i=0;i<rows.Length;i++){
                var m=Metric(RequestCount,rows[i],i+1<rows.Length?rows[i]+" "+rows[i+1]:rows[i]);
                if(!m.Success)continue;
                if(!int.TryParse(m.Groups["n"].Value,NumberStyles.AllowThousands,CultureInfo.InvariantCulture,out var n)
                    || (total.HasValue && total.Value!=n))return new D();
                total=n;
            }
            return total.HasValue?new D {["total"]=total.Value}:new D();
        }
        static string RateCell(string text) {
            if(text=="-" || text=="—" || text=="–")return "-";
            var m=Rate.Match(text);
            if(!m.Success)return null;
            string Compact(string key) => m.Groups[key].Value.Replace(",","").Replace(" ","").ToUpperInvariant();
            return Compact("used")+" / "+(m.Groups["open"].Success?"Unlimited":Compact("limit"));
        }
        static D Limits(string[] rows) {
            // Optional links and group titles change the stride. Anchor every
            // row to exactly three adjacent rates, not to an assumed table size.
            var cells=rows.Select(s=>GroupLink.Replace(s,"")).Where(s=>s.Length>0).ToArray();
            var rates=cells.Select(RateCell).ToArray();
            var indices=new Dictionary<string,int>(StringComparer.OrdinalIgnoreCase);
            var records=new List<D>();
            for(int i=2;i+2<cells.Length;i++){
                if(rates[i-1]!=null || rates[i]==null || rates[i+1]==null || rates[i+2]==null ||
                    (i+3<cells.Length && rates[i+3]!=null))continue;
                string model=cells[i-2],category=cells[i-1];
                if(!Name.IsMatch(model) || !Name.IsMatch(category) || Meta.IsMatch(model) || Meta.IsMatch(category))continue;
                var row=new D {["model"]=model,["category"]=category,
                    ["rpm"]=rates[i],["tpm"]=rates[i+1],["rpd"]=rates[i+2]};
                string key=model+"\t"+category;
                if(indices.TryGetValue(key,out int existing)){
                    var old=records[existing];
                    if(old!=null && (J.Str(old,"rpm")!=rates[i] || J.Str(old,"tpm")!=rates[i+1] ||
                        J.Str(old,"rpd")!=rates[i+2]))records[existing]=null;
                } else {
                    indices.Add(key,records.Count);
                    records.Add(row);
                }
            }
            object[] result=records.Where(r=>r!=null).Cast<object>().Take(180).ToArray();
            return result.Length==0?new D():new D {["rows"]=result};
        }

        static double Read(Match match,string name="n") {
            double n;
            return double.TryParse(match.Groups[name].Value,NumberStyles.AllowDecimalPoint|NumberStyles.AllowThousands,
                CultureInfo.InvariantCulture,out n) && n>=0 && n<=9007199254740991d?n:-1;
        }
        static double InGB(string unit) {
            switch(unit.ToUpperInvariant()){
                case "KB":return 1d/1048576;
                case "MB":return 1d/1024;
                case "GB":return 1;
                case "TB":return 1024;
                default:return -1;
            }
        }
        sealed class Results
        {
            readonly HashSet<string> conflicts=new HashSet<string>();
            internal readonly D Values=new D();
            void Set(string key,D metric) {
                if(conflicts.Contains(key)) return;
                if(Values.TryGetValue(key,out var previous) && J.Json(previous)!=J.Json(metric)){
                    conflicts.Add(key);
                    Values.Remove(key);
                    return;
                }
                Values[key]=metric;
            }
            internal void Usage(string key,double used,double limit,string unit) {
                if(used>=0 && limit>0 && limit<=9007199254740991d && used<=limit)
                    Set(key,new D {["used"]=used,["limit"]=limit,["unit"]=unit});
            }
            internal void Balance(string key,double amount,string unit) {
                if(amount>=0 && amount<=9007199254740991d)
                    Set(key,new D {["remaining"]=amount,["unit"]=unit});
            }
        }
        static void Windows(Results output,string prefix,string[] lines,int i) {
            Match heading=Current.Match(lines[i]);
            bool weekly=!heading.Success;
            if(weekly)heading=Week.Match(lines[i]);
            if(!heading.Success)return;
            string amount=lines[i].Substring(heading.Length);
            if(amount.Length==0 && ++i<lines.Length)amount=lines[i];
            if(Reset.IsMatch(amount) && ++i<lines.Length)amount=lines[i];
            if(amount.Count(c=>c=='%')!=1)return;
            var m=Share.Match(amount);
            if(!m.Success)return;
            double n=Read(m);
            output.Usage(prefix+(weekly?"Week":"5"),m.Groups["left"].Success?100-n:n,100,"%");
        }
        static void DailyUse(Results output,string key,string[] rows,int index) {
            var heading=Daily.Match(rows[index]);
            if(!heading.Success)return;
            string amount=rows[index].Substring(heading.Length);
            if(amount.Length==0 && index+1<rows.Length)amount=rows[index+1];
            var m=Share.Match(amount);
            bool percent=m.Success;
            if(!percent)m=Fraction.Match(amount);
            if(!m.Success)return;
            double n=Read(m), limit=percent?100:Read(m,"max");
            output.Usage(key,m.Groups["left"].Success?limit-n:n,limit,percent?"%":"次");
        }
        static Match Metric(Regex rule,string row,string pair) {
            var m=rule.Match(row);
            return m.Success?m:rule.Match(pair);
        }
        static string Clean(string line) {
            if(string.IsNullOrWhiteSpace(line))return "";
            if(line.Length>384 || line.Contains("@"))return "\uFFFD";
            return Spaces.Replace(line.Replace('％','%').Replace("\u200b","").Trim()," ");
        }
        internal static D Parse(string source,string[] lines) {
            var output=new Results();
            if(lines==null)return output.Values;
            var rows=lines.Take(4096).Select(Clean).Where(s=>s.Length>0).ToArray();
            try {
                if(source=="limits")return Limits(rows);
                if(source=="usage")return Requests(rows);
                if(source=="billing" && rows.Any(s=>NoBilling.IsMatch(s)))return output.Values;
                for(int i=0;i<rows.Length;i++){
                    string s=rows[i], pair=i+1<rows.Length?s+" "+rows[i+1]:s;
                    switch(source){
                        case "gemini":case "notebook":
                            Windows(output,source,rows,i);
                            if(source=="gemini"){
                                var m=Metric(Media,s,pair);
                                bool image=m.Groups["image"].Success;
                                if(m.Success)output.Balance(image?"images":"videos",Read(m),image?"张":"次");
                            }
                            break;
                        case "storage":{
                            var m=Metric(Disk,s,pair);
                            if(m.Success)output.Usage("storage",Read(m,"used")*InGB(m.Groups["u"].Value),
                                Read(m,"limit")*InGB(m.Groups["v"].Value),"GB");
                            break;
                        }
                        case "credits":{
                            var m=Metric(Credit,s,pair);
                            if(m.Success)output.Balance("credits",Read(m),"点");
                            break;
                        }
                        case "flow":{
                            var m=Metric(Flow,s,pair);
                            if(m.Success)output.Balance("flow",Read(m),"点");
                            break;
                        }
                        case "music":{
                            var m=Music.Match(s);
                            if(m.Success)output.Balance("flowMusic",Read(m),"点");
                            break;
                        }
                        case "colab":{
                            var m=Metric(Compute,s,pair);
                            if(m.Success)output.Balance("colab",Read(m),"单元");
                            break;
                        }
                        case "billing":{
                            var m=Metric(Cloud,s,pair);
                            if(m.Success)output.Balance("cloudGrant",Read(m),"美元");
                            else{
                                var g=Metric(Eligible,s,pair);
                                if(g.Success){
                                    string scale=g.Groups["scale"].Value.ToUpperInvariant();
                                    var factor=scale=="K"?1000d:scale=="M"?1e6:scale=="B"?1e9:1d;
                                    bool yen=g.Groups["symbol"].Value=="¥"||g.Groups["symbol"].Value=="￥";
                                    // ¥ by itself does not identify a currency. Never infer an exchange rate.
                                    string unit=yen?"¥":"美元";
                                    if(factor>1)unit=yen?"≈¥":"≈$";
                                    output.Balance("cloudGrant",Read(g)*factor,unit);
                                }
                            }
                            break;
                        }
                        case "studio":case "build":
                            DailyUse(output,source=="studio"?"studio":"studioBuild",rows,i);
                            break;
                    }
                }
            } catch(RegexMatchTimeoutException){return new D();}
            return output.Values;
        }
    }
}
