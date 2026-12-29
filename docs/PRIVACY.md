# Laniakea 3.6.15 · 本机数据与隐私说明

Laniakea 为纯本地工具（配合自部署的个人 Cloudflare Worker 可选开启手机同步）。所有账号凭据由官网桌面客户端、Claude Code 本机凭证或你本机的专用 Chrome 资料自行保管，程序不收集、不上报任何账号密码、Cookie、聊天记录或原始网页到作者服务器。

## 纯无头隔离浏览与账号范围

- **不注入日常 Chrome**：不再包含任何浏览器扩展或 Native Messaging 主机，不读取、复制或修改你日常浏览器的历史、扩展或登录凭据。
- **专用登录与无头并发采集**：点击「登录与换号」「登录 Flow Music」或「登录 OpenAI」，桌面端会拉起官方签名验证通过的 Google Chrome（禁用扩展，不使用远程调试端口）并将站点数据单独保存在 `%LOCALAPPDATA%\Laniakea\3.6\LaniakeaQuotaProfile`。平时后台与手动刷新按需启动无界面的 Chrome（绑定 Windows Job Object 确保退出无残留），通过私有匿名管道并发采集预设固定页面 ID 后立即关闭，绝不开放本机 HTTP 监听端口。
- **严格 URL 与文档隔离**：专用页面读取脚本 `src/readers/read-page.js` 与 `src/readers/grant-page.js` 只允许命中预设官方 HTTPS 页面且仅在非嵌套的后台受控页面内读取公开可见指标。
- **OpenAI API 赠金**：在相同专用 Chrome 资料下访问 OpenAI Platform 组织账单页，仅提取可用余额、发放总额、起止日期及权限状态；登录失败或无权限会准确提示，不用旧读数掩盖错误。

## 本地客户端与脱敏缓存

- **Claude Code**：启用后仅以只读方式读取 `%USERPROFILE%\.claude\.credentials.json` 中的 `accessToken` 与套餐等级，向官方 `https://api.anthropic.com/api/oauth/usage` 查询用量；**绝不读取、存储、日志记录或消耗 `refreshToken`**，绝不持久化任何令牌到 `tray_usage.json`。
- **Codex / Antigravity**：仅调用通过数字签名校验的官方客户端；Codex 任务只保留启用/暂停计数，邮箱仅在本地结合随机盐与套餐类型做 SHA-256 摘要用于切换账号识别。
- **本地文件位置（`%LOCALAPPDATA%\Laniakea\3.6`）**：
  - `settings.json`：已启用的来源掩码、界面风格（`uiStyle`）、刷新间隔分钟数、暂停标记、悬浮条开关/坐标与通知开关。
  - `tray_usage.json`：最近读数、随机盐、脱敏身份摘要、各页面状态、选中标签与通知去重水位（仅含数值与时间戳，不含个人标识）。
  - `cloud-v1.dpapi`：通过 Windows DPAPI（当前用户作用域）加密保存的 Cloudflare 写入令牌与配对种子。
  - 开机启动项（默认关闭）：当前用户注册表 `Software\Microsoft\Windows\CurrentVersion\Run` 下的 `Laniakea.Tray.v36`。

## Cloudflare 个人云端同步（HTTPS 单向加密）

- 看板仅上传经过脱敏筛选的只读 HTML 快照，并在本机通过 AES-256-CBC + HMAC-SHA-256（每次使用随机 IV）加密后再发往**你自己部署**的 Cloudflare Worker + SQLite Durable Object。
- 解密种子仅保留在配对链接 URL `#` 片段后与本机 / Android 安全存储（Android Keystore + `allowBackup=false`）中，不发送给服务端或包含在查询请求里。
- 手机端持有查看快照和请求刷新（最短间隔 60 秒）的权限，无法修改桌面设置或执行其他指令。
- 在电脑端「设置 → 手机配对 → 停止同步并清空云端快照」可清除当前可读快照；如需彻底吊销旧配对链接，请使用部署脚本 `-Rotate` 参数轮换密钥。

## 清理建议

- 仅清空软件状态：在设置底部点击「重置本地数据」并确认，将清空 `tray_usage.json`、`settings.json` 及开机启动项（保留 `LaniakeaQuotaProfile` 登录态、Claude 本机凭证与自部署云端配置）。
- 彻底卸载：停用并清空云端快照后退出托盘，删除程序与 `%LOCALAPPDATA%\Laniakea\3.6` 目录即可。
