# Laniakea Android 3.6.13

[打开安装包](dist/Laniakea-Android.apk) · Android 8.0 及以上 · 应用标识 `com.laniakea.dashboard` · **纯云端模式（HTTPS）**

## 使用方式

1. 电脑完成云端部署后，右键 Windows 托盘图标（或打开桌面看板「⚙ 设置」）进入「手机配对」。
2. 打开 Android 3.6.13 应用点「扫码配对」，授予相机权限后扫描电脑屏幕上的二维码即可绑定并查看加密快照。也可展开「其他方式」粘贴完整配对链接（保留 `#` 后密钥）。**请勿公开分享链接或二维码。**
3. 电脑在线时点右上角「刷新」可远程触发 Windows 重新采集已启用的额度（采集耗时约数十秒至一分钟，60 秒节流防重复请求）。电脑关机或休眠约 50 秒后云端自动标注离线，仍保留最近一次快照与更新时间。
4. 前台每 30 秒自动拉取一次云端状态（电脑正在刷新时约每 9 秒跟进），切至后台立即暂停轮询。如需解除绑定，点「断开」并确认清除本机 Keystore 中的配对凭据与加密缓存。

## 安全机制

- 仅接受标准 `https://laniakea-<12位hex>.workers.dev/#<seed>` 配对地址（禁止重定向与明文 HTTP），桌面端加密写入令牌不分发给手机。
- Android 原生层发送只读派生令牌获取密文后，先校验 HMAC-SHA-256，再使用链接 `#` 后的独立种子在本地解密 AES-256-CBC；链接通过 Android Keystore AES-GCM 加密存储，并已禁用系统云备份（`allowBackup=false`）。
- 渲染层使用禁用了 JavaScript、外部网络访问及文件协议的隔离 WebView（静态 HTML 上限 1 MiB）。

## 构建与测试

Windows 下准备好 JDK 11、Android SDK 34 与 Build Tools 34，在 `android` 目录执行：

```powershell
.\build.ps1 -RunTests
```

脚本会自动检索（首次构建需联网下载并 SHA-256 校验）ZXing Core 3.5.4，运行二维码解码、HTML 校验、云端协议与加密防篡改单元测试，并用本机签名证书构建与校验 `android/dist/Laniakea-Android.apk`（发布产物名 `Laniakea-3.6.13-Android.apk`）。
