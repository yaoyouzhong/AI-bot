# Windows 常驻桥接只读截图交接

Windows 发起，分支 codex/gemini-direct，基于 7bc0aa3312179a27029cf54586c38d53528a9f35。源码以本文件所在提交为准。与 Gemini 直接查看改动分开提交。用户授权本地开发、自测和向 Dot 交接，未推送、安装、刷机或发布，版本与发布负责人未定。

## 使用方法

常驻桥接和调用程序都必须包含本改动。使用同一 Windows 用户和登录会话，在已存在的目录内指定一个新 PNG 文件名。PowerShell 中通过管道等待 WinExe 退出。

```powershell
$bridge = 'C:\Program Files\AI-bot\AIBotBridge.exe'
& $bridge --device-screenshot tab5 "$env:TEMP\tab5-$(Get-Date -Format yyyyMMdd-HHmmssfff).png" | Out-Host
& $bridge --device-screenshot esp8266 "$env:TEMP\esp-$(Get-Date -Format yyyyMMdd-HHmmssfff).png" | Out-Host
```

成功退出码 0，标准输出仅含 ok、source、width、height、bytes。失败退出码 1，错误写到标准错误。连接等待 2.5 秒，帧等待上限 38 秒，客户端总期限 48 秒。未升级的常驻程序没有监听端点。已存在文件拒绝覆盖。截图可能包含屏幕上的私人内容，文件仅保存在调用者指定位置。

- tab5 返回 device-preview。只读取当前配对且已启用的设备，使用既有 USB、Wi-Fi 或 BLE 预览协议。没有活动窗口时申请一次临时预览，结束或超时即释放。已有预览时等待后续确认帧，不取旧缓存，不替窗口续租或关闭窗口。设备离线、忙或归属改变时失败。尺寸和压缩质量由现有设备预览协商。
- esp8266 返回 desktop-mirror。使用启用设备的现有桌面镜像渲染、语言和轮播策略，分辨率 240×240。即使设备离线也可能生成镜像，不能用作真屏、在线或已刷机证据。

每设备一条本机只出站命名管道，仅当前用户可读，拒绝网络客户端并检查客户端会话号。当前用户同会话的本机程序可以请求画面。托盘不接收路径、操作指令或写入数据。文件由调用进程创建。不增加 HTTP 路由，不调整 OTA、设备控制权限或系统设置，不改固件和页面。

## 验证与接收端

Release 编译成功，三个已有警告。status-once、screen-preview 106 项、Gemini ACP、TAB5 会话与 RPC、传输以及托盘回归通过。--self-test-device-screenshot 加全新输出目录可复验。用独立测试管道和子进程验证合成 640×360 RGB565 回传、240×240 镜像、来源与文件大小、拒绝覆盖、等待新帧、保留窗口、换主机、离线、超时释放及失败后恢复。当前旧版托盘上两条新命令均超时退出 1，未生成文件。

待验收：Windows｜升级常驻程序后，使用普通权限客户端读取管理员托盘的两个端点。分别打开和关闭预览，确认截图和轮播、串口、草稿及原有预览互不干扰。断连和不同用户应拒绝 TAB5 截图。当前只实测同权限跨进程，未验证提权跨越或真机画面。

待对齐：macOS｜复用相同命令、PNG、退出码、source 和不覆盖语义。使用仅当前用户可访问的本机 IPC 和现有预览，不创建网络接口。分别验收有无预览窗口、离线、切换设备与文件保护。无需调整 TAB5、ESP8266 设备协议。
