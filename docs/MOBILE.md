# 手机同步指南（GitHub 账号零部署）

Laniakea `3.6.16` 通过你自己的 **GitHub 私有 Gist（`laniakea-sync.json`）** 在电脑与手机之间同步脱敏后的只读额度，无需租服务器、无需 Cloudflare / Node.js / Wrangler，永久零运维成本。

## 第一步：电脑端开启同步

1. 点击托盘菜单 **「手机同步」**（或「⚙ 设置 → 手机同步」）。
2. 点击 **「打开 GitHub 生成同步口令（仅 Gist 权限）」**，在打开的 GitHub 页面底部点击 **Generate token**（只需勾选 `gist` 一项最小权限）。
3. 将生成的口令粘贴回 Laniakea，点击 **「登录并开启同步」**。
4. 电脑会自动在你的 GitHub 账号下创建名为 `laniakea-sync.json` 的 Secret Gist，并把凭据加密保存在本机 Windows DPAPI 中。

> **可选：启用零口令「使用 GitHub 一键登录」（OAuth Device Flow）**  
> 在 [GitHub OAuth Apps](https://github.com/settings/applications/new) 创建一个免费公开 OAuth App（勾选 **Enable Device Flow**，无需密钥），将获得的 `Client ID` 填入 `src/app/CloudTransport.cs` 的 `OAuthClientId`（或设置环境变量 `LANIAKEA_GITHUB_CLIENT_ID`）及 `android/src/com/laniakea/dashboard/Cloud.java` 的 `OAUTH_CLIENT_ID`，即可直接弹出 8 位授权码一键登录。

## 第二步：手机端连接

### Android 客户端（APK）
1. 下载安装 `Laniakea-3.6.16-Android.apk`（仅 111 KB，支持 Android 8.0+）。
2. 选择任一方式连接：
   - **直接登录**：粘贴同一 GitHub 同步口令（或点一键登录），应用会自动发现你的 `laniakea-sync.json` 并立即同步。
   - **扫码秒连**：点击 **「扫电脑二维码快速连接」**，扫描电脑端「手机同步」页面中的二维码即可完成绑定。
3. 登录凭据存储在 Android Keystore 硬件加密区，支持 5G/Wi-Fi 随时查看并点击顶部 **「刷新」** 远程触发电脑采集。

### Apple / iPhone（Safari PWA，免装包免越狱）
1. 静态页面位于仓库 `mobile/` 目录，可直接通过 GitHub Pages（如 `https://<用户名>.github.io/Laniakea/`）或任意静态托管发布。
2. 用 iPhone 系统相机扫描电脑端「手机同步」页面中的二维码（或直接打开页面粘贴同步口令）：
   - 快捷链接的 `#gh=...` 片段仅在 Safari 本地解析，**绝不会发送给任何服务器**，登录完成后自动从地址栏擦除。
3. 在 Safari 点击底部 **「分享」→「添加到主屏幕」**，即可获得带有 `#29` 星标的全屏原生风格 App。

## 同步频率与限额说明

- 电脑每 30 秒使用 `If-None-Match`（ETag）检查一次远程刷新请求，无变化时返回 `304 Not Modified`，**不消耗 GitHub API 配额**；仅在额度变化、响应手机刷新或每 5 分钟保活时写入一次 Gist。
- 手机点 **「刷新」** 后约 10–35 秒内触发电脑全量采集（最短 60 秒节流），退出电脑时会自动标记离线并保留最近一次快照。
- 在电脑端「手机同步」页面可随时 **「暂停并清空快照」** 或 **「退出账号」**。
