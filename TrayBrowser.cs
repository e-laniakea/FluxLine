using System;
using System.IO;

namespace Laniakea {
    internal static partial class ChromeSetup {
        internal static string ChromePath(){
            foreach(var id in new[]{Environment.SpecialFolder.ProgramFiles,Environment.SpecialFolder.ProgramFilesX86,Environment.SpecialFolder.LocalApplicationData}){
                string root=Environment.GetFolderPath(id);
                if(string.IsNullOrEmpty(root)||!Path.IsPathRooted(root))continue;
                var path=Path.Combine(root,"Google","Chrome","Application","chrome.exe");
                if(File.Exists(path))return path;
            }
            return null;
        }

    }

    internal sealed partial class Tray {
        // A live pipe alone is insufficient. Older extensions may create a
        // window and must never receive page queries from this version.
        bool PluginReady=>Connected&&browser.SilentTabs&&browser.WindowAvailable;
        internal bool Independent=>settings.Independent;
        // Keep a single Google account source for the entire session. A main
        // browser reconnect must not re-route independent work (or vice versa).
        bool CanReadPages=>!SigningIn&&(Independent||PluginReady);
        long windowSignal;
        bool waitingForWindow;
        const string WaitForWindow="浏览器打开后自动刷新";
        const string LoginRequired="登录已过期 · 请到设置里登录与换号";
        string PendingReason=>SigningIn?"请完成登录":Connected&&!browser.SilentTabs?"请更新额度助手":WaitForWindow;
    }
}
