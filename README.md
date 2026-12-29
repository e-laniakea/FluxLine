# Laniakea 3.6.15

精炼高效的 Windows 托盘与云端多平台 AI 额度看板。自动静默刷新已启用的 **Claude Code**、**Codex**、**Google 网页**、**Antigravity** 与 **OpenAI Platform API 赠金** 额度；手机通过 Cloudflare 加密同步查看快照，电脑在线时可远程触发刷新。

单击托盘图标查看自适应看板，或开启**桌面悬浮条**（零点击常驻迷你剩余额度胶囊）；右键菜单提供「打开看板」「立即刷新」「桌面悬浮条」「手机配对」「设置」「退出」。

![焦点看板（风格 C）](docs/overview.png) ![控制中心（风格 A）](docs/overview-control.png) ![精密星环（风格 B）](docs/overview-ring.png)

![Claude Code 看板](docs/claude.png) ![Google 看板](docs/tray.png) ![ChatGPT 看板](docs/chat.png)

![桌面悬浮条深色](docs/strip-dark.png) ![桌面悬浮条浅色](docs/strip-light.png)

## 3.6.15 更新

- **Apple HIG / Stitch 级视觉重设计 + 三套风格一键切换**：
  - 全新深/浅霜面玻璃体系（`#16181F`/`#1F222B` 与 `#F5F6F8`/`#FFFFFF`）、同心圆角（`20px → 14px → 10px`）、`ClearType Ideal` 清晰排版与克制单色语义体系（健康状态呈冷银/深炭，仅偏快或低额窗口亮起琥珀/红）。
  - 顶栏集成 `#29 双影折射五角星` 玻璃徽章、纯净 Apple 分段控制栏与**一键风格切换按钮**（同时支持在设置页切换并持久化）：
    - **控制中心（Option A）**：全宽水平进度条 + 同行 Pace 节奏提示，极速扫视；
    - **精密星环（Option B）**：Apple Watch 风格径向环表 + 环上 Pace 时间刻度缺口；
    - **焦点看板（Option C，默认）**：自动将当前最紧迫 / 消耗最快的窗口抬升至顶部 Hero 焦点大卡，其余平台退居下方极简 Bento 卡片。
  - 桌面悬浮条同步升级为单色克制玻璃胶囊，仅紧迫平台亮起琥珀指示点。
- **顶栏多平台总览 + 3px 迷你水位条**：启用 2 个及以上平台时，顶栏分段胶囊自动展示 `总览 | Google | ChatGPT | Claude`，每个平台标签下方内置 3px 迷你剩余水位条；「总览」页将各平台核心 5h/每周进度条聚合为一屏卡片，点击卡片直达对应平台详情。
- **新增 Claude Code（OAuth 直连）**：自动检测本机 `%USERPROFILE%\.claude\.credentials.json` 中的 `accessToken`（只读、绝不消耗单次刷新令牌 `refreshToken`），直连官方用量接口展示 5 小时 / 每周 / Sonnet 每周剩余百分比及额外按量计费额度；本机未安装 Claude Code 时默认保持关闭与隐藏。
- **统一剩余 % + Pace 消耗节奏标线 + 等宽数字**：所有额度条统一显示剩余百分比与等宽对齐数字（Tabular Numerals）；5 小时与每周进度条叠加 **2px 垂直时间刻度标线（Pace）**，一眼对比「剩余额度 vs 剩余时间」，并实时提示 `偏快 · 约 X 后耗尽` / `平稳` / `充裕` / `刚重置`。
- **零点击桌面悬浮条（Option D）+ 动态托盘图标与悬停摘要**：新增可自由拖动、置顶、记忆坐标的迷你悬浮胶囊（`CL 36% · CO 70% · GE 63% | ↻`），点击平台芯片直达对应标签；托盘图标在任一核心剩余跌破 25% / 10% 时动态叠加琥珀/红色指示点，鼠标悬停即显多平台剩余百分比摘要。
- **Google 抓取 5× 极速并行重构**：底层 CDP 升级为多路复用异步并发管道，常规自动刷新聚焦 7 项核心首页并在登录后 3 路并发采集（耗时从 ~2 分钟缩短至 ~20 秒），AI Studio 与 Gemini API 限额（5 项）改为点开详情时按需查询；无头 Chrome 绑定 Windows Job Object 并在启动时自动降权防管理员权限冲突。
- **Windows 系统通知（低额预警 + 满血重置）**：任一核心 5h/每周窗口跌破 **20% / 10%**（附预计耗尽时间）或新一轮**满血重置**时，弹出 Windows 原生通知横幅并持久化去重，点击通知直达对应平台；可在设置页一键开关。

## 个人云同步快速开始

1. 从发布页下载 `Laniakea-3.6.15-Cloud-win-x64.zip` 并完整解压。已在这台电脑部署过的用户可直接运行新版 `Laniakea-Portable.exe`。
2. 首次部署双击 `开始部署.cmd`，在官方浏览器页面完成 Cloudflare 授权并启用 `workers.dev` 子域。缺少合格 Node.js / npm 时，脚本会自动下载并按 SHA-256 校验官方便携版。
3. 右键托盘图标 → **手机配对**（或在看板右上角「⚙」设置页进入）。打开 Android 3.6.15 客户端点「扫码配对」扫描二维码，也可直接使用系统相机在浏览器查看。请勿公开二维码或配对链接。
4. 电脑每约 15 秒向云端同步状态，手机可远程请求立即刷新。在「设置 → 手机配对 → 停止同步并清空云端快照」可停用同步并删除服务端可读快照；若需作废旧链接，使用 `.\tools\Quick-Deploy.ps1 -Rotate`，见[部署指南](GitHub-部署.md)。

自托管架构适配 [Cloudflare Workers Free](https://developers.cloudflare.com/workers/platform/pricing/) 与 [SQLite Durable Objects Free](https://developers.cloudflare.com/durable-objects/platform/pricing/)，请留意账户免费配额。

## 首次使用与升级

1. 右键托盘图标退出旧版，运行 `Laniakea-3.6.15-win-x64.exe`（或便携包内的 `Laniakea-Portable.exe`）。需要开机自启请在「⚙ 设置 → 开机静默启动」开启；如曾使用 3.5 版，请关闭旧版自启。
2. 首次启动打开欢迎页：自动检测本机 Codex、Claude Code、Antigravity 与 Chrome 登录资料；可直接点「只看 Codex」，或在首页 / 设置页点击登录 Google（以及可选的 Flow Music、OpenAI Platform）。
3. 在「⚙ 设置」打开或关闭 5 个来源，选择自动刷新间隔（`30m / 1h / 3h / 6h / 12h`，默认 `6h`，允许通过配置文件使用 5 至 1440 分钟），并按需开关「桌面悬浮条」与「预警与重置通知」。关闭来源后即刻停止其任务并清除对应读数。

[首次使用与移除](先读我.txt) · [本地数据与隐私说明](PRIVACY.md) · [Android 使用说明](android/README.md)

## 自动查询范围

| 来源 | 需要什么 | 自动查询内容 |
| --- | --- | --- |
| Claude Code | 已在终端完成登录的 Claude Code（`%USERPROFILE%\.claude\.credentials.json`） | 5 小时、每周、Sonnet/Opus 每周剩余百分比（含 Pace 节奏标线）与额外按量计费余额 |
| Codex | 登录 ChatGPT 的官方 Windows 桌面端（验证 `OpenAI\Codex\bin` 数字签名） | 先展示主额度（5 小时/每周剩余与 Pace 标线），再补充额外点数、重置券、计划任务计数与 14 天 Token 用量 |
| Google 网页 | 正式版 Google Chrome，并在专用登录窗口登录 Google | 常规快刷 7 项（3 路并发）：Gemini、NotebookLM、Google AI 点数、Google One、Flow、Flow Music、Colab；AI Studio / Gemini API 限额 5 项在详情页按需刷新 |
| Antigravity | 验证通过的官方 CLI（`agy usage`） | 各模型组（Gemini、Claude / GPT）5 小时与每周剩余百分比 |
| OpenAI API 赠金 | 已安装正式版 Chrome，在同一专用登录窗口登录 OpenAI Platform 并有组织账单权限 | 组织剩余赠金、已用/发放总额、到期日与权限状态，与 Codex、Google 赠金独立展示 |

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
- Android 构建与验证（需 JDK 11、Android SDK 34、Build Tools 34）：运行 `.\android\build.ps1 -RunTests`，输出 `android/dist/Laniakea-Android.apk`（发布名 `Laniakea-3.6.15-Android.apk`），详见 [Android 说明](android/README.md)。
