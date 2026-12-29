<div align="center">

<img src="src/assets/star.png" width="56" alt="Laniakea" />

# Laniakea

**轻量原生 Windows AI 额度托盘看板**

一屏掌握 **Claude Code**、**ChatGPT / Codex**、**Google**、**Antigravity** 与 **OpenAI API 赠金** 剩余配额

[下载最新版](https://github.com/e-laniakea/Laniakea/releases/latest) · [使用指南](docs/QUICKSTART.md) · [云端同步部署](docs/DEPLOY.md) · [隐私说明](docs/PRIVACY.md) · [Android 客户端](android/README.md)

</div>

---

### 界面预览 · 三套风格一键切换

| 焦点看板（默认） | 控制中心 | 精密星环 |
| :---: | :---: | :---: |
| <img src="docs/images/overview-bento.png" width="260" alt="焦点看板" /> | <img src="docs/images/overview-control.png" width="260" alt="控制中心" /> | <img src="docs/images/overview-ring.png" width="260" alt="精密星环" /> |

<details>
<summary>查看更多截图（浅色主题 · 平台详情 · 桌面悬浮条 · 设置）</summary>

<br />

| 焦点看板（浅色） | 控制中心（浅色） | 精密星环（浅色） |
| :---: | :---: | :---: |
| <img src="docs/images/overview-bento-light.png" width="260" alt="焦点看板浅色" /> | <img src="docs/images/overview-control-light.png" width="260" alt="控制中心浅色" /> | <img src="docs/images/overview-ring-light.png" width="260" alt="精密星环浅色" /> |

| Claude Code | Google | ChatGPT |
| :---: | :---: | :---: |
| <img src="docs/images/claude.png" width="260" alt="Claude Code" /> | <img src="docs/images/google.png" width="260" alt="Google" /> | <img src="docs/images/chatgpt.png" width="260" alt="ChatGPT" /> |

<p align="center">
  <img src="docs/images/strip-dark.png" height="44" alt="桌面悬浮条深色" />
  &nbsp;&nbsp;
  <img src="docs/images/strip-light.png" height="44" alt="桌面悬浮条浅色" />
</p>

<p align="center">
  <img src="docs/images/settings.png" width="260" alt="设置面板" />
</p>

</details>

---

### 核心特性

- **极简纯原生**：基于 .NET Framework 4.8 WPF，单文件可执行程序仅 `~490 KB`，零 Electron / WebView2，无需安装浏览器插件。
- **三套风格 + 深浅自适应**：顶栏一键切换「焦点看板 / 控制中心 / 精密星环」，克制单色语义体系，仅消耗偏快或低额窗口亮起提醒。
- **统一剩余 % + 节奏预判**：所有窗口统一展示剩余百分比与 **Pace 时间基准标线**，实时提示偏快预计耗尽时间。
- **零打扰常驻与提醒**：支持置顶桌面悬浮条、托盘低额红/黄点状态指示，以及 Windows 原生低额预警与满血重置通知。
- **端到端加密云同步（可选）**：自托管至个人 Cloudflare Workers，手机通过 Android 客户端或浏览器扫码远程查看与触发刷新。

---

### 快速开始

1. **仅电脑桌面使用**：前往 [Releases](https://github.com/e-laniakea/Laniakea/releases/latest) 下载 `Laniakea-3.6.15-win-x64.exe`，退出旧版托盘后双击运行。
2. **手机远程同步**：下载 `Laniakea-3.6.15-Cloud-win-x64.zip` 解压，双击 `开始部署.cmd` 完成 Cloudflare 授权，随后在托盘菜单点击「手机配对」扫码即可（详见 [云端部署指南](docs/DEPLOY.md)）。

### 支持的数据来源

| 来源 | 接入方式 | 展示内容 |
| --- | --- | --- |
| **Claude Code** | 只读本机 OAuth 凭证（不消耗刷新令牌） | 5h / 每周 / Sonnet 剩余 %、Pace 节奏、按量余额 |
| **ChatGPT / Codex** | 本机官方客户端（签名校验） | 5h / 每周剩余 %、额外点数、计划任务与 14 天用量 |
| **Google 网页** | 隔离无头 Chrome 3 路并发快刷 | Gemini、NotebookLM、AI 点数、One、Flow、Music、Colab、AI Studio |
| **Antigravity** | 本机官方 CLI（`agy usage`） | Gemini / Claude / GPT 模型组 5h 与每周剩余 % |
| **OpenAI API 赠金** | 隔离无头 Chrome 组织账单页 | 剩余赠金、已用 / 总额与到期时间 |

---

### 目录结构

```text
Laniakea/
├── src/
│   ├── app/          # Windows 托盘宿主、WPF 面板、三套风格与云端传输
│   ├── core/         # 数据模型、Claude/Codex/Agy 客户端、本地存储与预警
│   ├── readers/      # 隔离无头浏览器页面读取脚本
│   ├── assets/       # 应用图标资源
│   ├── Laniakea.csproj
│   └── app.manifest
├── cloud/            # Cloudflare Workers + Durable Object 云端同步服务
├── android/          # Android 扫码查看客户端
├── scripts/          # 构建、图标生成与 Cloudflare 一键部署脚本
├── tests/            # 桌面端 C#、页面读取脚本与 PowerShell 自动化测试
└── docs/             # 部署指南、隐私说明、使用文档与界面截图
```

---

### 开发与构建

环境要求：Windows x64、.NET Framework 4.8、Visual Studio 2022 Build Tools（C# 工具链）、Node.js 22+。

```powershell
npm test                                    # 运行全套桌面与页面读取测试
npm run pack:release                        # 编译独立单文件 EXE 至 release/
npm run test:release                        # 校验独立 EXE 完整性与自检
.\scripts\Quick-Deploy.ps1 -PackageOnly     # 打包 Cloudflare 便携部署 ZIP
```

> 更多测试命令（`npm run test:setup`、`npm run test:window`、`node cloud/test-protocol.mjs`、`.\tests\scripts\NodeBootstrap.ps1`）及 Android 构建说明见 [云端部署指南](docs/DEPLOY.md) 与 [Android 文档](android/README.md)。
