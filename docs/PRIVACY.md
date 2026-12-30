# FluxLine 1.0.0 · 本机数据与隐私说明

FluxLine 为纯本地工具，手机同步采用用户自己的 GitHub 私有 Gist 直接通信，不经过任何作者或第三方中继服务器。程序不收集、不上报任何账号密码、Cookie、聊天记录或原始网页。

## 纯无头隔离浏览与账号范围

- **不注入日常 Chrome**：不包含任何浏览器扩展或 Native Messaging 主机，不读取、复制或修改你日常浏览器的历史、扩展或登录凭据。
- **专用登录与无头并发采集**：在「设置 → 资源」点击「Google 账号」「Flow Music 登录」或「OpenAI 账单」，桌面端会拉起官方签名验证通过的 Google Chrome（禁用扩展，不使用远程调试端口）并将站点数据单独保存在 `%LOCALAPPDATA%\FluxLine\1.0\FluxLineQuotaProfile`。后台与手动刷新按需启动无界面的 Chrome（绑定 Windows Job Object 确保退出无残留），通过私有匿名管道并发采集后立即关闭，不开放本机 HTTP 端口。
- **严格 URL 与文档隔离**：页面读取脚本 `src/readers/read-page.js` 与 `src/readers/grant-page.js` 只允许命中预设官方 HTTPS 页面且仅提取公开可见额度指标。

## 本地客户端与脱敏缓存

- **Claude Code**：仅以只读方式读取 `%USERPROFILE%\.claude\.credentials.json` 中的 `accessToken` 与套餐等级，向官方 `https://api.anthropic.com/api/oauth/usage` 查询用量；**绝不读取、存储或消耗 `refreshToken`**，绝不持久化任何令牌到 `tray_usage.json`。
- **Codex / Antigravity**：仅调用通过数字签名校验的官方客户端；Codex 任务只保留启用/暂停计数，邮箱仅在本地结合随机盐与套餐类型做 SHA-256 摘要用于切换账号识别。
- **本地文件位置（`%LOCALAPPDATA%\FluxLine\1.0`）**：
  - `settings.json`：已启用的来源掩码、界面风格（`uiStyle`）、刷新间隔分钟数、暂停标记、悬浮条开关/坐标与通知开关。
  - `tray_usage.json`：最近读数、随机盐、脱敏身份摘要、各页面状态、选中标签与通知去重水位（仅含数值与时间戳）。
  - `github-sync-v1.dpapi`：通过 Windows DPAPI（当前用户作用域）加密保存的 GitHub 同步口令与 Gist ID。
  - 开机启动项（默认关闭）：当前用户注册表 `Software\Microsoft\Windows\CurrentVersion\Run` 下的 `FluxLine.Tray`。

## GitHub 私有 Gist 手机同步（仅脱敏只读快照）

- 同步仅申请最小 `gist` 权限，绝不访问你的代码仓库、组织或邮箱。
- 上传到 `fluxline-sync.json`（Secret Gist，`public: false`）的仅为经过 `SharePage` 严格过滤的脱敏只读额度快照与状态时间戳，**不含任何邮箱、令牌、Cookie、项目名或原始页面文本**。
- Android 客户端将凭据存入 Android Keystore（AES-256-GCM，`allowBackup=false`），并使用禁用了 JavaScript 与网络加载的沙箱 WebView 渲染快照；iPhone Safari PWA 使用严格白名单 DOM 净化器 + Shadow DOM 渲染，且二维码 `#gh=...` 片段仅在本地解析并立即从地址栏擦除。

## 清理建议

- **仅清空软件状态**：在「设置 → 常规」底部点击「重置本地数据」并确认，将清空 `tray_usage.json`、`settings.json` 及开机启动项。
- **彻底卸载**：在「手机同步」退出 GitHub 账号并退出托盘，删除程序与 `%LOCALAPPDATA%\FluxLine\1.0` 目录即可。
