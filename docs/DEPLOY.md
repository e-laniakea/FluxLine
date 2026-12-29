# Laniakea 云端看板部署指南（3.6.15）

每位使用者在自己的 Cloudflare 账户下部署一份独立服务，不需要自购域名或开放路由器端口。电脑负责抓取并加密上传快照，手机通过 5G 或 Wi-Fi 查看并可请求立即刷新。

## 第一次使用

1. 从 GitHub Releases 下载 **Laniakea-3.6.15-Cloud-win-x64.zip**，校验同版本 `.sha256` 清单并完整解压到本地固定目录。
2. 确认 Windows x64 系统具备 .NET Framework 4.8 与 PowerShell 5.1，并已在自己的 Cloudflare 账户 Workers & Pages 开启 [workers.dev 子域](https://developers.cloudflare.com/workers/configuration/routing/workers-dev/)。
3. 右键托盘图标退出旧版，双击 **开始部署.cmd**。若本机缺少 Node.js x64 22.19+ / npm，脚本会自动从官网下载官方便携版 Node.js 24 并通过内置 SHA-256 校验，再准备固定版本 Wrangler 4.173.1，无需管理员权限或修改系统 PATH。
4. 在浏览器完成 Wrangler OAuth 授权后等待部署完成。部署结束会自动拉起新版看板，右键托盘图标选 **手机配对**（或在「⚙ 设置 → 手机配对」进入）并用 Android 3.6.15 客户端扫码即可完成绑定。

直接使用仓库源码构建时，需安装 Visual Studio Build Tools（.NET 桌面开发 + .NET Framework 4.8 目标包），部署脚本会自动调用 `npm.cmd run pack:exe` 编译桌面端。

## 在线状态与费用说明

- 电脑在线期间每约 15 秒向自己的 Worker 同步状态，正常退出会即时通知离线，断电或休眠约 50 秒后云端标记为离线，保留最近一次加密快照。
- 手机点击刷新仅触发已启用来源的采集（同一台电脑 60 秒节流），不能越权更改配置或替你登录。
- 15 秒心跳约合每日 5,760 次请求，部署在 [Workers Free](https://developers.cloudflare.com/workers/platform/pricing/) 与 [SQLite Durable Objects Free](https://developers.cloudflare.com/durable-objects/platform/pricing/) 上请同时关注同账户下其他 Worker 配额。

## 更新、停用与密钥轮换

- **版本升级**：退出旧版托盘，解压新版后使用原 Windows 用户和原 Cloudflare 账户再运行一次 `开始部署.cmd` 即可保留已有配对；若移动了便携版目录，请到「⚙ 设置」修复开机启动项。
- **临时清空停用**：在看板「⚙ 设置 → 手机配对 → 停止同步并清空云端快照」并确认（需要联网），恢复同步后原链接继续有效。
- **链接泄露轮换**：先停止同步并清空，退出托盘后在解压目录运行 `.\scripts\Quick-Deploy.ps1 -Rotate` 重新生成密钥并重新绑定受信任设备。
- **永久移除**：在 Cloudflare 控制台删除对应的 Worker 与 Durable Object。

## 项目维护与 CI 验证

在仓库根目录执行完整验证与打包：

```powershell
npm.cmd test
npm.cmd run test:setup
npm.cmd run test:window
node cloud/test-protocol.mjs
.\tests\scripts\NodeBootstrap.ps1
npm.cmd run pack:release
npm.cmd run test:release
powershell.exe -NoProfile -File .\scripts\Quick-Deploy.ps1 -PackageOnly
```

`.github/workflows/verify.yml` 在 Windows runner 上执行上述构建、协议测试、Miniflare Durable Object 回环测试与公开云端 ZIP 打包校验。Android 构建请见 [Android 说明](../android/README.md)。
