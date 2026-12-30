using System.Text.RegularExpressions;

namespace FluxLine {
    internal static class AccountLabel {
        const RegexOptions IgnoreCase=RegexOptions.IgnoreCase|RegexOptions.CultureInvariant;
        const string Account=@"Google(?:\s+Account|\s*[账帐帳賬][号號户戶])";
        const string Mail=@"[^\s@()（）<>]+@[^\s@()（）<>]+";
        static readonly Regex Button=new Regex(
            @"\A\s*"+Account+@"(?:\s*[:：]|\s)\s*(?<name>[^\r\n@()（）<>]{1,80}?)"+
            // Chrome may append a comma and a secondary label after the address.
            @"(?:\s*[(（]\s*"+Mail+@"\s*[)）](?:\s*[,，]\s*[\p{L}\p{M}\p{Zs}]{1,60})?|\s+"+Mail+@")?\s*\z",IgnoreCase);
        static readonly Regex Generic=new Regex(
            @"\A(?:"+Account+@"|Google|Account|Profile|Guest|User|Sign (?:in|out)|Log (?:in|out)|"+
            @"Manage your Google Account|[账帐帳賬][号號户戶]|登录|登入|登出|个人资料|使用者|用户|訪客|访客)\z",IgnoreCase);
        static readonly Regex Unsafe=new Regex(
            @"[\p{L}\d]{24}|\d{6}|[a-z\d]{2,}\.[a-z]{2,}|\b(?:password|token|bearer|secret|api key|authorization)\b|密码|密碼|令牌|密钥",IgnoreCase);

        // Call only for an account control on a verified Google page. Capture the name alone.
        internal static string FromButton(string label) {
            if(string.IsNullOrEmpty(label)||label.Length>512)return "";
            var match=Button.Match(label);
            return match.Success?Clean(match.Groups["name"].Value):"";
        }

        internal static string Clean(string name) {
            if(string.IsNullOrEmpty(name)||name.Length>80)return "";
            name=Regex.Replace(name,@"\p{Zs}+"," ").Trim(' ');
            if(!Regex.IsMatch(name,@"\A\p{L}[\p{L}\p{M}\d '’·・.\-‐‑]{0,47}\z")||
                Generic.IsMatch(name)||Unsafe.IsMatch(name))return "";
            return name;
        }
    }
}
