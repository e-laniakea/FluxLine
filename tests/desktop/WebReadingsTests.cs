using System;
using D = System.Collections.Generic.Dictionary<string,object>;

namespace Laniakea
{
    internal static class WebReadingsTests
    {
        static void Check(bool ok,string label) {
            if(!ok)throw new Exception("Browser reading mismatch: "+label);
        }
        static void Usage(D page,string key,double used,double limit,string unit) {
            var q=J.Obj(page,key);
            Check(q.Count==3 && J.Num(q,"used",-1)==used && J.Num(q,"limit",-1)==limit &&
                J.Str(q,"unit")==unit,key);
        }
        static void Balance(D page,string key,double left,string unit) {
            var q=J.Obj(page,key);
            Check(q.Count==2 && J.Num(q,"remaining",-1)==left && J.Str(q,"unit")==unit,key);
        }
        static void Empty(string source,params string[] rows) {
            Check(WebReadings.Parse(source,rows).Count==0,"false positive in "+source);
        }
        static void Project() {
            var page=WebReadings.Parse("limits",new[]{"Model","Category","RPM","TPM","RPD","Charts",
                "Gemini Transcribe 1","Live API","0 / 30","0 / 100K","0 / 300","View in charts",
                "Gemini 4 Neon","Text-out models","0 / 0","0 / 0","0 / 0","View in charts",
                "Gemini 4 Neon","Text-out models","0 / 0","0 / 0","0 / 0","View in charts",
                "Tools","Gemini 2.5 View all models in this group","Search grounding","-","-","0 / 1.5K","View in charts",
                "Missing last rate","Text-out models","0/10","0/100","View in charts",
                "Gemini Plus","View all models in this group","Live API","4/1,000","12 / 2.5M","0 / Unlimited",
                "Gemini 中文","文字模型","—","0 / 2B","0 ／ 無上限","在圖表中查看"});
            var rows=J.Arr(page,"rows");
            Check(rows.Length==5 && J.Str((D)rows[0],"model")=="Gemini Transcribe 1" &&
                J.Str((D)rows[0],"tpm")=="0 / 100K" && J.Str((D)rows[1],"rpm")=="0 / 0" &&
                J.Str((D)rows[2],"model")=="Gemini 2.5" && J.Str((D)rows[2],"rpd")=="0 / 1.5K" &&
                J.Str((D)rows[3],"rpm")=="4 / 1000" && J.Str((D)rows[3],"rpd")=="0 / Unlimited" &&
                J.Str((D)rows[4],"rpm")=="-" && J.Str((D)rows[4],"rpd")=="0 / Unlimited","rate limits");
            Empty("limits","Model","Category","RPM","TPM","RPD","Charts");
            Empty("limits","A","Live","0/1","0/2","0/3","0/4");
            Empty("limits","A","Live","0/1","0/2","0/3","A","Live","0/1","0/2","1/3");
            Empty("limits","foo@example.invalid","Live","0/1","0/2","0/3");
            Empty("limits","A","Live","0/1","0/2","View in charts","0/3");
            var total=WebReadings.Parse("usage",new[]{"Total input tokens","0","No data available",
                "Total output tokens","0","No data available","Total requests","4","Overview Usage is ..."});
            Check(total.Count==1 && total["total"] is int && J.Int(total,"total")==4,"request total");
            Check(J.Int(WebReadings.Parse("usage",new[]{"總請求數：1,002"}),"total",-1)==1002,"Chinese request total");
            Check(J.Int(WebReadings.Parse("usage",new[]{"Total requests","0"}),"total",-1)==0,"zero request total");
            Empty("usage","Total requests","No data available","4","Total input tokens","10");
            Empty("usage","Total requests","-1","Requests per minute","0");
            Empty("usage","Total requests","3","Total requests","4");
        }
        internal static void Run() {
            Project();
            var gemini=WebReadings.Parse("gemini",new[]{"Usage limits","ULTRA","Updated just now",
                "Current usage23% usedResets at 8:16 PM","Current usage","23% used",
                "Weekly limitResets Dec 15 at 1:16 PM3% used","Weekly limit","3% used",
                "Get 20x more usage","$199.99/month","private@example.invalid"});
            Check(gemini.Count==2 && !J.Json(gemini).Contains("private"),"privacy");
            Usage(gemini,"gemini5",23,100,"%");
            Usage(gemini,"geminiWeek",3,100,"%");
            Usage(WebReadings.Parse("gemini",new[]{"Weekly limitResets Dec 15 at 1:16 PM3% used"}),
                "geminiWeek",3,100,"%");
            var notebook=WebReadings.Parse("notebook",new[]{"Gemini Notebook AI Usage & Limits",
                "Current Gemini Notebook AI usage","0% used","Resets at 12:26 AM","Weekly limit","0% used"});
            Usage(notebook,"notebook5",0,100,"%");
            Usage(notebook,"notebookWeek",0,100,"%");
            var zh=WebReadings.Parse("gemini",new[]{"当前用量","已使用 20.5％","每週上限","剩餘 85%"});
            Usage(zh,"gemini5",20.5,100,"%");
            Usage(zh,"geminiWeek",15,100,"%");
            Balance(WebReadings.Parse("credits",new[]{"AI credits activity","AI credits","0","Your recent activity"}),
                "credits",0,"点");
            Balance(WebReadings.Parse("credits",new[]{"AI 點數","1,200"}),"credits",1200,"点");
            Usage(WebReadings.Parse("storage",new[]{"You've got 20 TB of storage","0.38 GB of 20 TB used",
                "Google Drive0 GB","Google Photos0 GB","30 TB total storage for Google Photos, Drive & Gmail"}),
                "storage",0.38,20480,"GB");
            Usage(WebReadings.Parse("storage",new[]{"已使用 20 TB 中的 2 GB"}),"storage",2,20480,"GB");
            Usage(WebReadings.Parse("storage",new[]{"已使用 512 MB（共 1 TB）"}),"storage",0.5,1024,"GB");
            Balance(WebReadings.Parse("flow",new[]{"Credits display","10,050 Google Flow credits",
                "Resets Jan 12 at 12:11 PM"}),"flow",10050,"点");
            Balance(WebReadings.Parse("flow",new[]{"Google Flow 點數餘額","1,050"}),"flow",1050,"点");
            Balance(WebReadings.Parse("music",new[]{"Account settings","30530 credits","Gifted 500 credits",
                "30000 credits granted"}),"flowMusic",30530,"点");
            Balance(WebReadings.Parse("colab",new[]{"Available: 1110.94 compute units","Not connected to runtime."}),
                "colab",1110.94,"单元");
            Balance(WebReadings.Parse("colab",new[]{"可用運算單元：1,000.50"}),"colab",1000.5,"单元");
            Balance(WebReadings.Parse("billing",new[]{"Gemini API credits remaining","$0.25",
                "Redeem $50 in API credits"}),"cloudGrant",0.25,"美元");
            Balance(WebReadings.Parse("billing",new[]{"¥1.23K eligible GCP credits","Paid 1 · $250 Billing Account Tier Cap"}),"cloudGrant",1230,"≈¥");
            Balance(WebReadings.Parse("billing",new[]{"US$2.34 eligible GCP credits"}),"cloudGrant",2.34,"美元");
            if(WebReadings.Parse("billing",new[]{"Paid 1 · $250 Billing Account Tier Cap"}).Count!=0)throw new Exception("Billing cap is not a grant");
            Usage(WebReadings.Parse("studio",new[]{"Daily quota","20 of 500 requests used"}),"studio",20,500,"次");
            Usage(WebReadings.Parse("build",new[]{"Daily usage: 85% remaining"}),"studioBuild",15,100,"%");
            Balance(WebReadings.Parse("gemini",new[]{"Images remaining today","4"}),"images",4,"张");
            Balance(WebReadings.Parse("gemini",new[]{"Video generations left today: 1"}),"videos",1,"次");
            Empty("billing","No billing account","Redeem $50 in API credits","Google Cloud credits remaining: $50");
            Empty("billing","Redeem $50 in API credits","$40/month","Balance","$1,000");
            Empty("flow","Get 20,000 Google Flow credits","AI credits","500","10,000 credits per month");
            Empty("music","Gifted 500 credits","30000 credits granted","$199/month");
            Empty("colab","1,000 compute units per month","Get more compute units");
            Empty("studio","Daily quota","$50","Get 40x higher limits","RPM","Usage limits");
            Empty("build","Generate over 10 apps per day","Daily usage","1,000","20% used");
            Empty("gemini","Images","Video generation","50%","5 videos per day");
            Empty("gemini","Current usage","Weekly limit","101% used","Upgrade","15% used");
            Empty("gemini","Current usage","17% used","Current usage","18% used");
            Empty("notebook","Weekly limit","-12% used","Zoom: 110%","29% used");
            Empty("credits","AI credits activity","200","Buy 5,000 AI credits","AI credits","-40");
            Empty("credits","AI credits","1,00");
            Empty("storage","20 TB","30 TB","0.38 GB","15 GB of storage included");
            Empty("storage","0 GB of 0 GB used","-3 GB of 100 GB used");
            Empty("other","AI credits","700","Weekly limit","50% used");
            Empty("gemini",null,new string('x',40000));
            Console.WriteLine("OK  browser reading labels, units, balances, locale, duplicate and ambiguous data");
        }
    }
}
