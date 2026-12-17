# Laniakea 3.6.12

精炼高效的 Windows 托盘与云端 AI 额度看板。自动静默刷新已启用的 Google 网页、OpenAI Platform API 赠金、Codex 与 Antigravity 额度；手机通过 Cloudflare 加密同步查看快照，电脑在线时可远程触发刷新。

单击托盘图标查看看板；右键菜单提供「打开看板」「立即刷新」「手机配对」「设置」「退出」。看板右上角「⚙」一键进入设置。

![Google 深色看板](docs/tray.png) ![ChatGPT 深色看板](docs/chat.png)

## 3.6.12 更新

- **纯无头隔离浏览器抓取（零扩展、零原生宿主）**：彻底移除 Chrome 扩展与 Native Messaging。Google 网页（12 项）与 OpenAI Platform API 赠金均在专用隔离资料目录 `%LOCALAPPDATA%\Laniakea\3.6\LaniakeaQuotaProfile` 中通过受信任的官方 Chrome `--headless=new` 短生命周期管道顺序采集；单窗口即可完成 Google 与 OpenAI 登录。
- **极简云端同步**：保留 Cloudflare Worker + SQLite Durable Object 与 Android 端扫码配对，移除局域网 HTTP 共享、离线 HTML 导出与多套局域网配置分支，手机端即配即用。
- **现代自适应 WPF 视觉重构**：
  - 统一深/浅色板（`#18181B`/`#222226` 与 `#F5F5F7`/`#FFFFFF`），动态贴合内容高度，配合 6px 极细主题滚动条，常规视图一屏完整展示。
  - 48px 单行顶栏：分段式 `Google / ChatGPT` 切换胶囊 + 刷新 + 8 齿设置按钮；双进度条紧凑卡片、2×2 余额网格与相对重置时间。
  - 单层分组设置页：移除「高级设置」二级页，开关胶囊（Toggle Pill）与分段式刷新间隔选择器（`1h / 3h / 6h / 12h / 24h`）点选即保存，支持「恢复」与清空确认。
- **精简无用分支**：移除 MSI 安装脚本、本地目录更新扫描，以及 ChatGPT 看板中的无数据占位空壳页，精简为 5 小时/每周额度、额外点数、可用重置券、计划任务（直达官网）、API 赠金与 14 天 Token 用量统计。

## 个人云同步快速开始

1. 从发布页下载 `Laniakea-3.6.12-Cloud-win-x64.zip` 并完整解压。已在这台电脑部署过的用户可直接运行新版 `Laniakea-Portable.exe`。
2. 首次部署双击 `开始部署.cmd`，在官方浏览器页面完成 Cloudflare 授权并启用 `workers.dev` 子域。缺少合格 Node.js / npm 时，脚本会自动下载并按 SHA-256 校验官方便携版。
3. 右键托盘图标 → **手机配对**（或在看板右上角「⚙」设置页进入）。打开 Android 3.6.12 客户端点「扫码配对」扫描二维码，也可直接使用系统相机在浏览器查看。请勿公开二维码或配对链接。
4. 电脑每约 15 秒向云端同步状态，手机可远程请求立即刷新。在「设置 → 手机配对 → 停止同步并清空云端快照」可停用同步并删除服务端可读快照；若需作废旧链接，使用 `.\tools\Quick-Deploy.ps1 -Rotate`，见[部署指南](GitHub-部署.md)。

自托管架构适配 [Cloudflare Workers Free](https://developers.cloudflare.com/workers/platform/pricing/) 与 [SQLite Durable Objects Free](https://developers.cloudflare.com/durable-objects/platform/pricing/)，请留意账户免费配额。

## 首次使用与升级

1. 右键托盘图标退出旧版，运行 `Laniakea-3.6.12-win-x64.exe`（或便携包内的 `Laniakea-Portable.exe`）。需要开机自启请在「⚙ 设置 → 开机静默启动」开启；如曾使用 3.5 版，请关闭旧版自启。
2. 首次启动打开欢迎页：自动检测本机 Codex、Antigravity 与 Chrome 登录资料；可直接点「只看 Codex」，或在首页 / 设置页点击登录 Google（以及可选的 Flow Music、OpenAI Platform）。
3. 在「⚙ 设置」打开或关闭四个来源并选择刷新间隔（默认 `6h`，允许通过配置文件使用 5 至 1440 分钟）。关闭来源后即刻停止其任务并清除对应读数。

[首次使用与移除](先读我.txt) · [本地数据与隐私说明](PRIVACY.md) · [Android 使用说明](android/README.md)

## 自动查询范围

| 来源 | 需要什么 | 自动查询内容 |
| --- | --- | --- |
| Google 网页 | 正式版 Google Chrome，并在专用登录窗口登录 Google | 每轮 12 项：Gemini、NotebookLM、Google AI 点数、Google One、Flow、Flow Music、Colab，及 AI Studio 项目请求数/限额/赠金/用量等 5 项 |
| OpenAI API 赠金 | 已安装正式版 Chrome，在同一专用登录窗口登录 OpenAI Platform 并有组织账单权限 | 组织剩余赠金、已用/发放总额、到期日与权限状态，与 Codex、Google 赠金独立展示 |
| Codex | 登录 ChatGPT 的官方 Windows 桌面端（验证 `OpenAI\Codex\bin` 数字签名） | 先展示主额度（5 小时/每周），再补充额外点数、重置券、计划任务计数与 14 天 Token 用量 |
| Antigravity | 验证通过的官方 CLI（`agy usage`） | 各模型组（Gemini、Claude / GPT）5 小时与每周剩余百分比 |

## 开发与验证

在 Windows x64 上安装 .NET Framework 4.8、Visual Studio 2022 C# 工具链（或 Build Tools）与 Node.js 22+：

```powershell
npm.cmd test
npm.cmd run test:setup
npm.cmd run test:window
node cloud/test-protocol.mjs
npm.cmd run pack:release
npm.cmd run test:release
.\tools\Quick-Deploy.ps1 -PackageOnly
```

- 默认测试离线运行：使用合成 DOM/响应、模拟 `IQuotaSession` 与桌面窗口验证，输出预览截图至 `dist/checks/`，不访问真实账号或生产云端。
- Android 构建与验证（需 JDK 11、Android SDK 34、Build Tools 34）：运行 `.\android\build.ps1 -RunTests`，输出 `android/dist/Laniakea-Android.apk`（发布名 `Laniakea-3.6.12-Android.apk`），详见 [Android 说明](android/README.md)。
