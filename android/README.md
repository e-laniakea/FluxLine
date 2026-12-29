# Laniakea Android 3.6.19

Android 8.0 及以上（API 26–35） · 应用标识 `com.laniakea.dashboard` · 仅 ~120 KB · **GitHub 一键登录（Device Flow）零部署同步**

## 使用方式

1. 先在 Windows 版 Laniakea「手机同步」中点击 **「使用 GitHub 一键登录」** 开启同步。
2. 在手机上安装 `Laniakea-3.6.19-Android.apk`，选择任一方式连接：
   - **一键登录（推荐）**：点击 **「使用 GitHub 一键登录」**，浏览器确认授权后自动定位 `laniakea-sync.json` 并同步。
   - **扫码秒连 / 口令登录**：点击「扫电脑二维码快速连接」扫描电脑二维码，或粘贴 `gist` 同步口令。
3. 电脑在线时点右上角「刷新」可向 GitHub Gist 写入刷新请求，电脑在 30 秒内自动执行采集并回传最新快照（60 秒节流）。电脑离线时保留最近一次快照与更新时间。

## 安全机制

- 同步凭据通过 Android Keystore AES-256-GCM 硬件加密存储，并禁用系统云备份（`allowBackup=false`）与明文 HTTP（`usesCleartextTraffic=false`）。
- 仅与 `https://api.github.com` 通信（`If-None-Match` ETag 条件轮询，`304` 不消耗配额）。
- 看板渲染使用禁用了 JavaScript、文件协议与外部网络加载的隔离 WebView，并叠加严格 CSP 防注入。

## 构建与测试

在 Windows 下准备好 JDK 11+ 与 Android SDK（API 34 或 35），在仓库根目录执行：

```powershell
.\android\build.ps1 -RunTests
```

脚本会自动校验 ZXing Core 3.5.4，运行 HTML 净化、GitHub Gist 协议与四向二维码解码单元测试，并输出已签名的 `android/dist/Laniakea-Android.apk`。
