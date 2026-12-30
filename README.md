<div align="center">

<img src="src/assets/star.png" width="56" alt="FluxLine" />

# FluxLine

**轻量原生 Windows AI 额度托盘看板（v1.0.0）**

一屏掌握 **Claude Code**、**ChatGPT / Codex**、**Google**、**Antigravity** 与 **OpenAI API 赠金** 剩余配额  
通过 **GitHub 私有 Gist** 零部署同步至 **Android APK** 与 **iPhone Safari PWA**

[下载最新版](https://github.com/e-laniakea/FluxLine/releases/latest) · [iPhone PWA](https://e-laniakea.github.io/FluxLine/) · [使用指南](docs/QUICKSTART.md) · [手机同步](docs/MOBILE.md) · [隐私说明](docs/PRIVACY.md) · [MIT License](LICENSE)

</div>

---

### 界面预览 · 三套风格一键切换

| 焦点看板（默认） | 控制中心 | 精密星环 |
| :---: | :---: | :---: |
| <img src="docs/images/overview-bento.png" width="260" alt="焦点看板" /> | <img src="docs/images/overview-control.png" width="260" alt="控制中心" /> | <img src="docs/images/overview-ring.png" width="260" alt="精密星环" /> |

<details>
<summary>查看更多截图（浅色主题 · 平台详情 · 手机端 · 悬浮条 · 设置）</summary>

<br />

| 焦点看板（浅色） | 控制中心（浅色） | 精密星环（浅色） |
| :---: | :---: | :---: |
| <img src="docs/images/overview-bento-light.png" width="260" alt="焦点看板浅色" /> | <img src="docs/images/overview-control-light.png" width="260" alt="控制中心浅色" /> | <img src="docs/images/overview-ring-light.png" width="260" alt="精密星环浅色" /> |

| Claude Code | Google | ChatGPT |
| :---: | :---: | :---: |
| <img src="docs/images/claude.png" width="260" alt="Claude Code" /> | <img src="docs/images/google.png" width="260" alt="Google" /> | <img src="docs/images/chatgpt.png" width="260" alt="ChatGPT" /> |

| Android APK（深色） | iPhone PWA（深色） | 设置面板 |
| :---: | :---: | :---: |
| <img src="docs/images/android-board-dark.png" width="220" alt="Android 深色" /> | <img src="docs/images/iphone-board-dark.png" width="220" alt="iPhone 深色" /> | <img src="docs/images/settings.png" width="240" alt="设置面板" /> |

| Android APK（浅色） | iPhone PWA（浅色） | 桌面同步页 |
| :---: | :---: | :---: |
| <img src="docs/images/android-board-light.png" width="220" alt="Android 浅色" /> | <img src="docs/images/iphone-board-light.png" width="220" alt="iPhone 浅色" /> | <img src="docs/images/pairing-test.png" width="240" alt="桌面手机同步" /> |

<p align="center">
  <img src="docs/images/strip-dark.png" height="44" alt="桌面悬浮条深色" />
  &nbsp;&nbsp;
  <img src="docs/images/strip-light.png" height="44" alt="桌面悬浮条浅色" />
</p>

</details>

---

### 核心特性

- **极简纯原生**：.NET Framework 4.8 WPF 单文件仅 `~500 KB`，零 Electron / WebView2，无浏览器插件。
- **三套风格 + 深浅自适应**：顶栏一键切换「焦点看板 / 控制中心 / 精密星环」，克制单色语义体系，仅偏快或低额窗口亮起提醒。
- **统一剩余 % + 节奏预判**：全平台统一展示剩余百分比与 **Pace 时间基准标线**，实时提示预计耗尽时间。
- **常驻悬浮条与系统提醒**：支持可拖动桌面迷你悬浮条、托盘低额红/黄点，以及 Windows 低额预警与满血重置通知。
- **GitHub 账号零部署手机同步**：无需服务器或 Cloudflare，登录同一 GitHub 账号即可通过私有 Gist 同步至 **Android（~120 KB 原生 APK）** 与 **iPhone（Safari PWA）**，支持 5G 查看与远程触发电脑刷新。

---

### 快速开始

1. **Windows 电脑**：从 [Releases](https://github.com/e-laniakea/FluxLine/releases/latest) 下载 `FluxLine-1.0.0-win-x64.exe` 双击运行。
2. **手机同步（可选）**：在电脑托盘点击 **「手机同步」** 登录 GitHub；Android 安装 `FluxLine-1.0.0-Android.apk` 点「使用 GitHub 一键登录」（或扫码），iPhone 直接相机扫码在 Safari 中「添加到主屏幕」即可（详见 [手机同步指南](docs/MOBILE.md)）。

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
FluxLine/
├── src/
│   ├── app/          # Windows 托盘、WPF 面板、三套风格与 GitHub Gist 同步
│   ├── core/         # 数据模型、Claude/Codex/Agy 客户端、存储与预警
│   ├── readers/      # 隔离无头浏览器页面读取脚本
│   ├── assets/       # 应用图标资源
│   ├── FluxLine.csproj
│   └── app.manifest
├── android/          # Android 原生客户端 (Java · ~120 KB APK)
├── mobile/           # Apple / iPhone Safari 零部署 PWA
├── scripts/          # 构建与图标生成脚本
├── tests/            # 桌面端 C#、页面读取脚本与 iOS PWA 自动化测试
└── docs/             # 使用指南、手机同步说明、隐私说明与界面截图
```

---

### 开发与构建

环境要求：Windows x64、.NET Framework 4.8、Visual Studio 2022 Build Tools、Node.js 22+（Android 构建另需 JDK 11+ 与 Android SDK 34/35）。

```powershell
npm test                     # 运行桌面端与页面读取测试
npm run test:mobile          # 运行 iPhone 15 Pro PWA 端到端测试
npm run pack:release         # 编译独立单文件 EXE 至 release/
npm run test:release         # 校验独立 EXE 完整性与自检
.\android\build.ps1 -RunTests # 运行 Android 单元测试并构建签名 APK
```

---

### 开源协议

本项目基于 [MIT License](LICENSE) 开源；Android 二维码解码内置 ZXing Core（Apache-2.0，见 [ZXing-LICENSE.txt](android/assets/ZXing-LICENSE.txt)）。
