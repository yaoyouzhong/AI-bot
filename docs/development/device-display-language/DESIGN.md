# 独立设备显示语言：第一批设计 / Device display language: stage one

基线 `af9534f212b25f5824efa248cae1725a72b70575`；独立分支 `codex/device-display-language`。
目标：保留电脑界面语言与设备语言的独立性，先完成容量可行的 ESP8266 固件与离线模拟；TAB5 先过容量门槛。此批不修改桌面第六批，不连接设备、不刷机、不发布。

ESP8266 的 `zh-CN` 保留当前中英混合外观、原字体和全部页面。`en` 使用已有 TFT ASCII 字体；天气城市、股票名称、音乐、作品、用户文本和业务/协议值不翻译。天气英文条件从已有 WMO 代码生成，空气显示原 AQI 数值及缓存状态；不根据中文字符串猜译。城市仍用原 RGB565 头图，英语空气/日期直接绘制，不生成第二套 RGB565 或下载缓存。条件无代码时显示 `Unknown`。

天气仍为 240×240 黑底，城市区 (14,1,122,26)，右上空气区 (136,2,100,48)，日期区 (14,117,190,30)。空气用字体2的 AQI 数值，字体1的缓存状态/条件；保留原温湿度、动画及数值配色。英文日期字体2，使用设备已有 UTC+偏移，每日自动更新，即使桥接中断也不依赖日期图片。屏保保留大时钟与柔和切页，日期旁使用三字母星期；农历用 `Lunar [leap] MM-DD`，不改变农历换算值。未知时钟不显示 1970 或虚构农历。全部文本须实际字体渲染检查，英文不增加全屏缓冲。

设备偏好默认 `zh-CN`，独立文件原子替换，失败保留旧值；只有显式设置才写入，心跳和电脑语言不覆盖。新增带关联 request_id 的 USB `display_language`/`display_language_ack`，以及沿用现有 token 授权的 POST `/api/display-language`（language 参数）；info/hello 附带语言与能力标志。协议仍为 version=1，旧桥接未知字段可忽略，旧固件不支持新命令，不改模式ID、轮播列表/间隔、亮度、配对、控制或授权。

本批先交付设备侧能力；桌面语言选择器与原生桌面镜像须在下一批接入并独立验收，不声称已具备普通用户入口。TAB5 正式327-R2双OTA各0x6e0000，原应用7205168字节，仅3792字节余量；未证明安全空间前不塞入整套词典或改分区。真机RAM/堆碎片/栈水位、手感和面板效果留待明确安排的设备验收。

English: This stage adds an independent ESP8266 firmware preference and a production ASCII renderer, while preserving the existing mixed Chinese presentation as the default. It does not translate original content or modify device controls. Desktop selectors and mirror parity remain a subsequent stage. TAB5 must first pass its measured OTA capacity gate. Compilation and native offscreen rendering do not establish physical-device acceptance.

## 第二批：桥接入口与镜像

在两端既有ESP8266显示设置中，亮度之前增加「设备显示语言」下拉框（简体中文/English），标题与下拉同行，无保存按钮。打开时沿用原有设备信息读取；未知能力、旧固件、断线、读取失败时禁用选择，提示需支持语言的固件。选择后仅发一次关联请求，等待期间禁用；核对回执并回读同一device_id，成功才更新镜像/资源视图。失败或超时先回读真实值、不重发；无法确认时保持禁用并提示重新读取。电脑界面语言重标只换外层标题，不触发设备写入、读写偏好或改变已选语言。Windows沿用500px设置窗的自适应行；Mac沿用现有可滚动表单与原按钮尺寸，增加的一行不挤压轮播。

缓存不复制语言资源：原始城市、股票、音乐保持一份；只有明确报告en时，USB/LAN目录过滤旧中文weatherText/date/air三个kind（28536B），城市header仍发送。未知/旧设备使用完整目录；中文切回恢复既有资源并沿用CRC去重。设备语言是读回的内存状态，不新增电脑语言偏好，不删除设备已有文件。镜像画布的英文天气/日期/星期/农历使用相同TFT字体和固定几何，外层控件继续由ui_language决定。
