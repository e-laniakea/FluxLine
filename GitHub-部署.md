# Laniakea 云端看板部署指南

每位使用者在自己的 Cloudflare 账户下部署一份服务。GitHub 分发代码和程序，运行时不需要 GitHub 授权。电脑负责查询，手机连接自己的服务，即使使用 5G 也能查看。电脑和路由器都不用开放入站端口。

## 第一次使用

1. 从可信的 GitHub Releases 下载 **Laniakea-3.6.11-Cloud-win-x64.zip**，校验同版本的 `.sha256` 清单并完整解压到本地固定目录。可以用带空格或中文的路径。单独的 EXE 可以在本机看额度，首次配置云端需要 ZIP 中的脚本和服务端文件。
2. 在 Windows x64 电脑上使用 .NET Framework 4.8 和 Windows PowerShell 5.1。准备自己的 Cloudflare 账户，在 Workers & Pages 确认已设置 [workers.dev 子域名](https://developers.cloudflare.com/workers/configuration/routing/workers-dev/)。
3. 右键托盘图标退出旧版，双击解压后的 **开始部署.cmd**。保持联网即可，脚本会自动准备 Node.js、npm 和 Wrangler，无需管理员权限或手动安装 Node.js。
4. 已登录 Wrangler 时直接继续。首次授权请在浏览器核对 Cloudflare 身份和权限，确认可读取账户信息、管理 Workers 脚本和 Durable Objects。多账户时在本机选择目标账户。部署期间请保留窗口。登录由 [Wrangler 的 OAuth 流程](https://developers.cloudflare.com/workers/wrangler/commands/general/#login)处理，软件不要求你向作者提供密码或令牌。
5. 部署成功后看板自动启动。按欢迎页、看板「设置 → 数据来源」或 Chrome 扩展中的说明启用自己的来源，Chrome 扩展按需安装。右键托盘图标选择 **手机配对**（或在看板设置中进入）。在 Android 3.6.11 客户端点 **扫码配对**，允许使用相机，对准电脑二维码。无法使用相机时也可以粘贴完整配对链接，保留井号后面的内容。手机系统相机扫码可在浏览器查看。iPhone、Mac 和 Linux 可直接在浏览器打开配对链接。
6. 等电脑完成一轮查询，再用手机切至移动数据。点击「刷新」后，电脑会在下一次心跳接收请求。请等实际查询结束，以看板的更新时间及各项状态为准。手机网页的配对信息限当前标签页，关闭后可能需要再次配对。

首次授权、旧版退出和数据来源确认都需要本人操作。若 Windows 策略阻止运行，先确认文件来源和本机执行策略，组织管理的设备请联系管理员。勿关闭系统防护。直接使用 GitHub 源码 ZIP 时，先安装 Visual Studio Build Tools 的 .NET 桌面开发组件和 .NET Framework 4.8 开发包。脚本会执行 `npm.cmd run pack:exe` 编译看板。

## 部署工具如何准备

- 脚本先检查系统中的 Node.js x64（至少 22.19.0）和 npm。都可用时直接复用。否则从 nodejs.org 自动下载约 38 MB 的 [Node.js 24.24.0 LTS 官方便携包](https://nodejs.org/en/blog/release/v24.24.0)，按脚本中预设的官方 SHA-256 校验。校验失败会停止，未核验的文件不会执行。
- 便携包缓存在当前用户的 %LOCALAPPDATA%\Laniakea\Tools 目录。再次部署时先校验缓存，损坏时自动重新下载。每次使用一份新解压的临时副本，退出部署脚本时清理。系统 PATH 和已安装的 Node.js 都保持原样。
- 脚本复用同版本的 Wrangler，或从 registry.npmjs.org 把固定版本 4.173.1 安装到同一用户工具目录。网络受限时请确认可访问这些官方站点及 Cloudflare。仅运行看板、扫码和刷新时无需 Node.js 或 Wrangler。

## 在线、关机和费用

- 电脑每约 15 秒向自己的 Worker 报告一次连接状态。手机只能请求查询电脑已启用的额度来源，不能提交命令、改账号或替你登录。正在运行的查询不会并发重启，新请求至少间隔 60 秒。
- 正常退出后会尝试立即通知云端。断网或突然关机后约 50 秒判为离线。此时仍可读取已上传的最近一次快照及更新时间。没有成功上传过快照时，会显示等待首次同步。离线请求不会留到下次开机执行，执行超时的请求也会过期。
- 服务使用一个 Worker 和一个 SQLite Durable Object，只保留一个当前快照。每 15 秒心跳约为每天 5,760 次，手机查看、手动刷新和其他访问另计。建议使用 Workers Free 并核对账户里其他应用的用量。此脚本不会替你购买套餐，免费额度耗尽可能导致同步暂时中断，付费账户按自身套餐执行。详见 [Workers 定价](https://developers.cloudflare.com/workers/platform/pricing/) 和 [Durable Objects 定价](https://developers.cloudflare.com/durable-objects/platform/pricing/)。

## 数据、更新和撤销

**配对链接具有查看与刷新权限。** 链接和二维码请只保存在自己可信的设备，不要发到聊天群、公开仓库、截图或工单。电脑将筛选后的看板加密再上传，服务处理密文、连接时间和请求状态。解密材料随配对链接的片段传给查看设备。浏览器会运行你部署的网页代码，因此只应使用自己信任的代码和 Cloudflare 账户。

- 更新时先退出看板，将新版完整解压到固定目录，用原 Windows 用户和原 Cloudflare 账户重新执行「开始部署.cmd」。程序会复用现有配置。更换路径后请核对开机启动项及 Chrome 扩展。部署失败可在网络恢复后用同一账户重试。
- 临时停用时，在电脑「设置 → 高级设置」选择「停止同步并清空云端快照」并确认。保持联网直到确认清理完成。此操作会删除当前可读快照。Cloudflare 的[存储恢复机制](https://developers.cloudflare.com/durable-objects/api/sqlite-storage-api/)可能保留历史备份。恢复同步后原配对链接可以再次使用。
- **链接泄露时请轮换密钥。** 先停止同步并等云端清理成功，再退出程序。在解压目录用 PowerShell 执行 `.\tools\Quick-Deploy.ps1 -Rotate`，完成授权和重新部署。若提示有待完成的部署，先完成普通部署再轮换。确认使用原账户，重新启用同步并让可信设备重新配对。已下载的旧数据无法远程收回。
- 永久停用时先清空云端快照并退出程序，再到 Cloudflare 控制台核对并移除自己的 Worker 和对应的 Durable Object 资源。若不再使用 Wrangler，可通过其 `logout` 命令撤销该工具的登录。此操作可能影响同机其他项目。仅退出 Wrangler 无法撤销设备链接。
- 运行时配置由当前 Windows 用户的 DPAPI 保护。不要上传本机配置、浏览器资料、配对码、发行签名密钥、`.wrangler`、`.dev.vars`、`.env`、测试产物或个人账单。换电脑时可由新电脑单独部署，再撤销旧部署。

## 项目维护者

使用干净的 Windows x64 工作目录，先校验来源、构建说明和发布授权。向仓库提交项目源码、扩展、资源、云端代码、测试、脚本、说明和工作流。发布时只分发公开文件清单，避免直接打包开发机目录。仓库代码与个人云服务的部署分开，Actions 不需要 Cloudflare 密钥。

在项目根目录运行以下命令。

```powershell
npm.cmd test
node cloud/test-protocol.mjs
npm.cmd run pack:release
npm.cmd run test:release
powershell.exe -NoProfile -File .\tools\Quick-Deploy.ps1 -PackageOnly
```

最后一条仅打包，既不登录也不访问云服务。`release` 中的 ZIP 仅包括根目录的 `Laniakea-Portable.exe`、启动器、三个 PowerShell 脚本、四个服务端文件与公开说明。SHA-256 清单覆盖 ZIP 和同版独立 EXE。

运行 `powershell.exe -NoProfile -File .\tests\NodeBootstrap.ps1` 可离线检查运行环境选择、校验失败和路径保护。附加 `-Online` 时还会在隔离目录中模拟没有 Node.js 的电脑，实际下载官方 ZIP，检查缓存复用和清理。两个模式都不会访问 Cloudflare 账号。

`.github/workflows/verify.yml` 负责 Windows 自动构建、模拟数据测试、Miniflare 本地整合测试及打包。推送分支、提交拉取请求或手动运行可获得 `windows-cloud` 构建产物。发布前确认版本号一致并保护发布标签。只有推送与 `package.json` 版本相符的 `v3.6.N` 标签，并且验证通过，才会自动创建 GitHub Release。请仅给发布任务授予仓库内容写权限。发布任务不会登录或部署任何 Cloudflare 账户。

Android 由发布者按源码包中的 `android/README.md` 独立构建、签名和验证。将核验后的 APK 另附到同一 Release，后续更新须使用同一签名。不要将签名材料提交到仓库。
