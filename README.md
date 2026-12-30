# AI-bot · 桌面助手与日常看板

搭配 Windows 10/11 x64 或 macOS 13 及以上版本（Apple Silicon）的桥接程序，支持 M5Stack TAB5 触控屏和兼容的 ESP8266 小屏。

> **本地开发预览**　配合Windows 0.6.57 开发桥接与 TAB5 337-R7，可在「对话 → Gemini」通过已配对的 Wi-Fi 查看 Antigravity 桌面会话。启用 [AI-bot Sidecar](docs/development/GEMINI-REPLY-HANDOFF-20261227.md) 后，打开空闲桌面会话，点「回复 → 发送」，再点「重新读取」查看新消息。首页「任务总览」集中显示三端状态，「额度 → 模型详情」显示用量预测。原创萌宠 Orbit 也支持 ESP8266 开发固件。

- **任务状态**　查看 Codex、Claude Code 是否在运行、完成或等待输入。
- **模型额度**　查看 Codex、Claude 和 Gemini 额度、DeepSeek 余额，以及智谱 GLM、Kimi、MiniMax、阿里百炼、小米 MiMo 等服务的套餐用量或余额。可用项目取决于服务、设备和账号授权。
- **日常看板**　看时钟、天气、自选股票、音乐和电脑状态。TAB5 还支持日程待办与提醒、每日名画与书法。
- **中英文界面**　Windows、macOS 桥接程序及 TAB5、ESP8266 屏幕均支持中英文界面切换。

**[下载安装](DOWNLOADS.md)** · [首次安装图文](docs/FIRST-INSTALL.zh.md) · [看演示](#宣传视频) · [选设备](#选择适合你的桌面屏幕)

[看全部功能](#能做什么) · [给 Agent 的项目速查](docs/for-agents.md) · [English](README.en.md)

<p><img src="docs/assets/screens/tab5-tour-0333.gif" width="760" alt="TAB5 四页轮播，依次展示总览中的工作桌宠、对话草稿、Codex 额度和应用九宫格"></p>
<sub>TAB5 0.2.333-ui · 总览 → 对话 → 额度 → 应用。原生界面预览，使用演示数据。 <a href="docs/assets/screens/tab5-overview-0333.png">静态总览</a> · <a href="docs/SCREENSHOTS.md">预览来源</a></sub>

## 选择适合你的桌面屏幕

AI-bot 由电脑端软件与桌面屏幕配合使用，两类设备按需选择。

<table>
<tr>
<td width="50%" valign="top">
<p align="right"><a href="docs/FLASH_BUILD.zh.md#1-核对硬件并留好回退材料">硬件介绍 ↗</a></p>
<h3>ESP8266 小屏</h3>
<p><strong>桌面状态看板</strong></p>
<p align="center"><img src="docs/assets/hardware/esp8266-product-composite.png" width="280" alt="ESP8266 SD2 小电视外形与 AI-bot 额度界面的产品合成示意"></p>
<p>采用 ESP8266 的小型桌面设备，搭配 240 × 240 彩屏。放在电脑旁，随时查看 AI 任务状态、模型额度、天气和音乐信息，主要通过电脑配置。</p>
<p><strong>线材提醒：</strong>部分小屏随附的线只能供电。刷机或通过 USB 连接电脑时，请使用支持数据传输的 USB 数据线。</p>
<p><strong>连接方式：</strong>USB / Wi-Fi<br><strong>电脑支持：</strong>Windows / macOS<br><strong>适合：</strong>以信息展示为主，希望抬眼就能查看状态的用户。</p>
<p><a href="docs/INSTALL.zh.md#esp8266">安装与连接</a> · <a href="docs/FEATURES.zh.md#esp8266">查看界面</a></p>
</td>
<td width="50%" valign="top">
<p align="right"><a href="https://docs.m5stack.com/zh_CN/core/Tab5">硬件介绍 ↗</a></p>
<h3>M5Stack TAB5 大屏</h3>
<p><strong>触控桌面助手</strong></p>
<p align="center"><img src="docs/assets/hardware/tab5-product-composite.png" width="280" alt="M5Stack TAB5 官方机身与 AI-bot 原生额度界面的合成展示"></p>
<p><a href="https://shop.m5stack.com/pages/about-us">M5Stack</a> 是面向物联网开发的模块化硬件品牌，提供主控、传感器与扩展模块；TAB5 是其 5 英寸触控终端。</p>
<details>
<summary>查看 4 个侧面与背面实图（共 5 张）</summary>
<p align="center"><strong>USB 接口侧</strong></p>
<p align="center"><a href="docs/assets/hardware/tab5-side-official.png"><img src="docs/assets/hardware/tab5-side-official.png" width="360" alt="TAB5 官方侧面实图：USB-A、USB-C、耳机接口与 PORT.A"></a></p>
<p align="center"><strong>GPIO / microSD 侧</strong></p>
<p align="center"><a href="docs/assets/hardware/tab5-side-gpio-official.png"><img src="docs/assets/hardware/tab5-side-gpio-official.png" width="360" alt="TAB5 官方侧面实图：GPIO 扩展口、microSD 卡槽、支架螺孔与扬声器"></a></p>
<p align="center"><strong>M5 标识侧</strong></p>
<p align="center"><a href="docs/assets/hardware/tab5-side-logo-official.png"><img src="docs/assets/hardware/tab5-side-logo-official.png" width="360" alt="TAB5 官方 M5 标识侧实图"></a></p>
<p align="center"><strong>外置天线接口侧</strong></p>
<p align="center"><a href="docs/assets/hardware/tab5-side-antenna-official.png"><img src="docs/assets/hardware/tab5-side-antenna-official.png" width="360" alt="TAB5 官方侧面实图：外置天线接口与产品标识"></a></p>
<p align="center"><strong>背面</strong></p>
<p align="center"><a href="docs/assets/hardware/tab5-back-official.png"><img src="docs/assets/hardware/tab5-back-official.png" width="260" alt="TAB5 官方背面实图：电池位、M5-Bus 与接口引脚标注"></a></p>
<p><sub>5 张均为 M5Stack 官方实图，仅裁去留白。点击图片可放大。</sub></p>
</details>
<p>配备 5 英寸触控屏的桌面设备。除了查看状态和额度，还能继续 Codex／Claude 会话、语音输入、拍照添加附件和管理日程，也可展示时钟、名画与书法。</p>
<p><strong>连接方式：</strong>USB / Wi-Fi / 蓝牙<br><strong>电脑支持：</strong>Windows / macOS<br><strong>适合：</strong>需要触控操作、处理任务和更丰富展示的用户。</p>
<p><a href="docs/INSTALL.zh.md#tab5-first">安装与连接</a> · <a href="docs/FEATURES.zh.md#tab5">查看界面</a></p>
</td>
</tr>
</table>

<sub>两图均为硬件外观与 AI-bot 界面的合成展示，使用演示数据，非实机拍摄；不按实物比例排列。<a href="docs/HARDWARE-IMAGES.md">图片来源与说明</a></sub>

## 宣传视频

这段项目介绍对照展示 TAB5 大屏与 ESP8266 小屏的共有功能，并单独介绍 TAB5 的总览、会话、语音草稿、相机、电脑控制、日程和艺术屏保。画面使用原生界面演示数据与硬件合成图，非硬件实拍。

**12 月 19 日版 · 2 分 08 秒**　0:11 看两块屏幕上的 Gemini 额度，0:19 看中英文键盘和输入时的回复预览，0:49 看总览里的工作桌宠，1:16 看电脑控制。

https://github.com/user-attachments/assets/d5bd4094-cadd-400a-88b4-7f2d4414c2c8

[独立观看](https://github.com/yaoyouzhong/AI-bot/issues/8#issuecomment-7874911362) · [下载 1080p 原版](https://raw.githubusercontent.com/yaoyouzhong/AI-bot/main/docs/assets/product-intro/AI-bot-overview-20261219.mp4) · [视频与来源](docs/PRODUCT_VIDEO.md)

## 能做什么

国产服务的配置方式和验证范围见[模型额度设置](docs/DOMESTIC_QUOTA_SETUP.md)。

**Gemini**　登录官方 Antigravity CLI 后，在设备的数据设置中选择 Gemini，小屏还需在显示设置中选择 Gemini 页面。订阅额度与 API 项目用量分开计算。TAB5 配对并启用会话活动后，可通过 Wi-Fi 在「对话 → Gemini」只读浏览已授权项目的 CLI 会话，点开才加载正文。以上为正式版范围。Windows 开发版的 App 支持见页首预览。

TAB5 可选装[每日名画和书法图库](docs/GALLERY-PACKS.md)，也可以在电脑上全屏欣赏。

<table>
<thead><tr><th width="120" nowrap="nowrap">功能</th><th>说明</th></tr></thead>
<tbody>
<tr><td nowrap="nowrap"><strong>AI 任务状态</strong></td><td>两种屏幕均可查看 Claude Code 和 Codex 的工作、空闲、待输入状态及完成提醒。<br>TAB5 总览还能只读查看 Codex Cloud 返回的任务标题、环境和状态，优先显示本地会话。</td></tr>
<tr><td nowrap="nowrap"><strong>模型额度</strong></td><td>查看账户用量、API 余额、重置时间与 Codex 重置卡；电脑端提供额度历史。<br>实际字段取决于厂商接口与账号授权。</td></tr>
<tr><td nowrap="nowrap"><strong>Codex／Claude 对话</strong></td><td>TAB5 可选择项目与会话、阅读公开回复与历史，分别保存加密草稿。<br>支持九键拼音、英文键盘、语音输入和拍照附件。检查草稿后手动发送。</td></tr>
<tr><td nowrap="nowrap"><strong>日程与日历</strong></td><td>TAB5 提供日程待办、重复与到期提醒；查看月历、农历、节气和生日。</td></tr>
<tr><td nowrap="nowrap"><strong>天气与行情</strong></td><td>两种屏幕展示天气和自选股票；TAB5 还可查看小时及七日天气预报。</td></tr>
<tr><td nowrap="nowrap"><strong>音乐与电脑状态</strong></td><td>查看播放信息、封面以及电脑 CPU、内存和网络状态。<br>TAB5 音乐页可按播放器能力控制播放；支持范围因 Windows、Mac 和播放器而异。<a href="docs/MEDIA-PLAYERS.md">媒体支持说明</a></td></tr>
<tr><td nowrap="nowrap"><strong>电脑控制</strong></td><td>TAB5 可调节音量、静音、锁屏、解锁及打开快捷项。<br>Windows 与 Mac 的解锁配置和权限要求不同。<a href="docs/COMPUTER-CONTROL.md">使用说明</a></td></tr>
<tr><td nowrap="nowrap"><strong>时钟与屏保</strong></td><td>两种屏幕均有时钟；TAB5 提供多种表盘、倒计时、全年点阵及十二月历，名画与书法图库支持横竖屏欣赏。<br>电脑端安装<a href="docs/GALLERY-HD.md">高清图库</a>后，可全屏欣赏名画和书法原作，放大查看细节并阅读作品导读。</td></tr>
<tr><td nowrap="nowrap"><strong>桌宠与显示</strong></td><td>按 AI 状态显示桌宠；选择固定页面、轮播或智能跟随，配置页面、顺序与间隔。</td></tr>
<tr><td nowrap="nowrap"><strong>设备与监控</strong></td><td>管理设备、连接与独立更新：小屏支持 USB / Wi-Fi，TAB5 还支持蓝牙。<br>Windows 运行监控及 TAB5 诊断页提供状态、原因与建议。<a href="docs/RUNTIME-MONITOR.md">运行监控</a></td></tr>
</tbody>
</table>

<table>
<thead><tr><th width="33%" nowrap="nowrap">电脑端管理</th><th width="33%" nowrap="nowrap">ESP8266 小屏</th><th width="33%" nowrap="nowrap">TAB5 触控大屏</th></tr></thead>
<tbody>
<tr>
<td align="center" valign="middle"><img src="docs/assets/screens/device-center.png" width="240" alt="Windows 设备中心：我的设备与设备设置入口"></td>
<td align="center" valign="middle"><img src="docs/assets/screens/esp-gemini-mac-0652.png" width="180" alt="ESP8266 小屏预览，Gemini 5H 和 Weekly 额度"></td>
<td align="center" valign="middle"><img src="docs/assets/screens/tab5-overview-0333.gif" width="260" alt="TAB5 333-R15 总览演示，展示工作中的萌宠、Codex 和 Gemini 额度及 DeepSeek 余额"></td>
</tr>
<tr><td align="center" nowrap="nowrap">配置账号、设备与更新</td><td align="center" nowrap="nowrap">展示状态、额度与日常信息</td><td align="center" nowrap="nowrap">触控操作，集中查看信息</td></tr>
</tbody>
</table>

<sub>使用演示数据。小屏为 Mac 0.6.52 原生预览，外框显示本周 Gemini 已用比例。大屏展示 TAB5 0.2.333-ui。设备中心截图为历史示例。[完整功能图鉴](docs/FEATURES.zh.md)</sub>

[Mac 原生界面图集](docs/FEATURES.zh.md#mac-native)：包含 0.6.15 授权引导示例，管理窗口保留标注来源的历史截图，均采用原生控件及隔离演示数据。

<details>
<summary><strong>查看 TAB5 特色：对话、输入法、Codex 直达与日历</strong></summary>

**日程待办与到期提醒**　从「应用 → 日程」新建事项，按今日或全部筛选。支持重复和提前提醒，离线编辑或删除后会在重连时同步。最多 16 项；到期事项保留，满额新增时才清理最早结束的过期单次事项。[使用与实机边界](docs/RELEASE-0.6.11.md)

**对话工作区：** 在 Codex／Claude 间选择项目和会话，管理草稿与照片，从总览直接查看同一会话或未读回复。支持定位并控制符合条件的 Claude 原生会话，无法确认目标时保护发送；工具请求在电脑确认。[会话铃铛和未读角标（演示数据）](docs/assets/screens/tab5-dialogue-claude-0333.png)

长按退格键会连续删除。按住退格键上滑，看到「松手清空」后松开，可清空文字和待选拼音，保留附件。

输入时可以看到最新回复。点「展开」阅读全文，上翻时会保留阅读位置。再次点底部「对话」可回到当前对话，保留草稿和输入状态。

用九键拼出「你好」并点选，再切到英文全键，输入 `hel` 后点选 `hello`。切换键盘会保留草稿，选词不会发送消息。 [观看 8.65 秒离屏演示](docs/assets/screens/tab5-keyboard-0333-demo.gif)

<table><tr>
<td align="center" width="50%"><strong>中文九键 · 拼音选词</strong><br><a href="docs/assets/screens/tab5-keyboard-0333-pinyin.png"><img src="docs/assets/screens/tab5-keyboard-0333-pinyin.png" width="420" alt="九键候选栏中的「你好」"></a></td>
<td align="center" width="50%"><strong>英文全键 · 离线补全</strong><br><a href="docs/assets/screens/tab5-keyboard-0333-english.png"><img src="docs/assets/screens/tab5-keyboard-0333-english.png" width="420" alt="输入 hel 后显示 hello 和 help"></a></td>
</tr></table>

**Codex 直达：** 从最近会话选择目标，结束录音后文字自动填入电脑；可在电脑校对，再通过 TAB5 确认发送。支持提问题卡、连续录音、失败恢复和长按清空。[使用说明](docs/TAB5-QUICK-CONSOLE.md)

<table><tr>
<td align="center" width="33%"><strong>Codex 直达</strong><br><br><img src="docs/assets/screens/tab5-quick.png" width="280" alt="TAB5 Codex 直达：选择会话与语音草稿"></td>
<td align="center" width="33%"><strong>全年点阵</strong><br><br><img src="docs/assets/screens/tab5-annual.png" width="280" alt="年度点阵：365 或 366 天的年度进度"></td>
<td align="center" width="33%"><strong>十二月历</strong><br><br><img src="docs/assets/screens/tab5-floral-0324.png" width="280" alt="十二月历：花卉、农历与节气"></td>
</tr></table>

全年点阵每天一个点，支持闰年、默认自动昼夜配色和暖灰两种选项；十二月历配合农历、节气和节假日。两者无需额外图库。名画与书法支持横竖屏，保留作品名、作者和博物馆；已核实的中文译名直接显示，其他作品保留馆藏原名。

[名画竖屏效果](docs/assets/screens/tab5-painting-portrait.png) · [书法竖屏效果](docs/assets/screens/tab5-calligraphy-portrait.png) · [完整屏保介绍](docs/FEATURES.zh.md#tab5)

</details>

<details>
<summary>查看 TAB5 电脑控制：音量、静音、锁屏与快捷启动</summary>

![TAB5 控制页，隔离演示数据](docs/assets/screens/tab5-control-0333.png)

在 Windows 或 Mac 的「设备中心 → TAB5 → 电脑控制」中可设置最多四个快捷启动项。Windows 可显示程序和文件夹图标。静音时改为扬声器加斜杠，锁屏和解锁后状态自动同步。Wi-Fi 最多保存十个网络，保留既有配置。[使用说明](docs/COMPUTER-CONTROL.md)

</details>

<p><img src="docs/assets/screens/tab5-companion-savers-headphones-preview.png" width="880" alt="Codex 和戴耳机的 Claude 萌宠屏保预览"></p>
<sub>两种屏保分别渲染，时钟为演示数据。右侧展示 Claude 工作时的戴耳机形象。<a href="licenses/companion-art/NOTICE.md#native-preview-media">图片来源</a></sub>

## 最新更新

<!-- latest-product:start -->

**v1.0.66** · [完整更新说明](https://github.com/yaoyouzhong/AI-bot/releases/tag/v1.0.66)

当前公开版本：Windows 0.6.57 · Mac 0.6.57 · TAB5 0.2.337-ui · ESP8266 0.5.13

- **Windows 桥接 0.6.57 · 新增**：在 TAB5 的「对话 → Gemini」按项目浏览已配对电脑上的会话。启用发送组件并获得授权后，可向选中的空闲桌面会话回复文字。CLI 会话保持只读。
- **Windows 桥接 0.6.57 · 优化**：Windows 的 TAB5 显示设置改为两栏，轮播顺序可直接调整，Gemini 帮助可按需展开。
- **Mac 桥接 0.6.57 · 新增**：在 TAB5 的「对话 → Gemini」按项目浏览已配对电脑上的会话。启用发送组件并获得授权后，可向选中的空闲桌面会话回复文字。CLI 会话保持只读。
- **TAB5 固件 337 · 新增**：首页「任务总览」优先显示待处理和正在运行的任务。进入「额度 → 模型详情」可查看桥接提供的四级额度状态和用量预测。
- **TAB5 固件 337 · 优化**：从 USB 切到 Wi-Fi 时，如果已加载的 Gemini 目录遇到临时限流或超时，设备会在重新确认连接和权限后尝试恢复列表。接回原电脑也会尝试恢复。不会自动重发消息。
- **ESP8266 小屏 0.5.13 · 新增**：镜像模式新增原创萌宠 Orbit，随 Gemini 的活动状态切换待命、工作和完成动画。

<!-- latest-product:end -->

v1.0.61 仅更新 Mac 桥接，无需刷机。若发送结果待确认，请保留草稿并等待回执，避免重复发送。

[历次产品发布](https://github.com/yaoyouzhong/AI-bot/releases) · [电脑桥接更新日志](CHANGELOG.zh.md) · [TAB5 更新日志](docs/development/TAB5-CHANGELOG.zh.md) · [ESP8266 更新日志](esp8266/CHANGELOG.zh.md) · [图库版次](docs/GALLERY-VERSIONS.md)

## 下载与搭配

<!-- downloads:start -->
### 程序与固件

[Gitee 最新程序与固件下载](https://gitee.com/yaoyouzhong/ai-bot/releases)

| 用途 | 版本 | 下载 | SHA-256 |
| --- | --- | --- | --- |
| Windows 桥接 · Windows 10/11 x64 | 0.6.57 | [下载 · 32 MiB](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.66/AI-bot-bridge-v0.6.57-windows-x64-setup.exe) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.66/SHA256SUMS.txt) |
| Mac 桥接 · macOS 13+ / Apple Silicon | 0.6.57 | [下载 · 20 MiB](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.66/AI-bot-bridge-v0.6.57-macos-arm64.zip) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.66/SHA256SUMS.txt) |
| ESP8266 小屏 · 首刷／升级通用 | 0.5.13 | [下载 · 409 KiB](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.66/AI-bot-esp8266-0.5.13-flash.zip) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.66/AI-bot-esp8266-0.5.13-flash.zip.sha256) |
| TAB5 · 出厂系统首次安装 | 0.2.337-ui | [下载 · 6 MiB](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.66/AI-bot-tab5-0.2.337-ui-first-install.zip) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.66/SHA256SUMS.txt) |
| TAB5 · 已有 AI-bot 升级 | 0.2.337-ui | [下载 · 6 MiB](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.66/AI-bot-tab5-0.2.337-ui-upgrade.zip) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.66/SHA256SUMS.txt) |

### 名画与书法

| 用途 | 版本 | 下载 | SHA-256 |
| --- | --- | --- | --- |
| 每日书法 · 标准版 | 2026.3（包 2026.12.07.2） | [下载 · 647 MiB](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.52/AI-bot-gallery-calligraphy-standard-2026.12.07.2.zip) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.52/SHA256SUMS.txt) |
| 每日书法 · 高清完整版 | 2026.3（包 2026.12.07.2） | [下载 · 2.23 GiB](https://github.com/yaoyouzhong/AI-bot/blob/main/docs/GALLERY-HD.md#download) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/blob/main/docs/GALLERY-HD.md#calligraphy) |
| 每日名画 · 标准版 | 2026.12.23.16 | [下载 · 191 MiB](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.64/AI-bot-gallery-painting-standard-2026.12.23.16.zip) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.64/AI-bot-gallery-painting-standard-2026.12.23.16.zip.sha256) |
| 每日名画 · 高清完整版 | 2026.12.23.16 | [下载 · 2.93 GiB](https://github.com/yaoyouzhong/AI-bot/blob/main/docs/GALLERY-HD.md#download) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/blob/main/docs/GALLERY-HD.md#painting) |

[首次安装图文指南](https://github.com/yaoyouzhong/AI-bot/blob/main/docs/FIRST-INSTALL.zh.md) · [升级与排错](https://github.com/yaoyouzhong/AI-bot/blob/main/docs/INSTALL.zh.md) · [书画精选图库](https://github.com/yaoyouzhong/AI-bot/blob/main/docs/GALLERY-PACKS.md)
<!-- downloads:end -->

[图库下载与导入](docs/GALLERY-PACKS.md)

- **导入图库**　Windows 和 Mac 均可打开「设备中心 → 桥接设置 → 软件固件」，选择「屏保图库 → 管理图库… → 安装图库包…」，导入完整 ZIP，无需解压。设备卡片上的「屏保图库」用于浏览。升级电脑软件会保留图库，更新图库无需刷机。
- **选择版本**　名画和书法各 366 件。每类选标准版或高清完整版即可。高清版包含标准图和导读，电脑可浏览高清原作，TAB5 使用适配展示图。点击上表高清版的大小链接，按说明下载并合并两个分卷后再导入。

## 安装与后续更新

1. **安装并打开电脑端。** 先核对下载包的 SHA-256。Windows 安装器未签名，安装后右键托盘图标打开「设备中心」。Mac 应用采用固定自签名，未经 Apple 公证，请按 [Mac 安装说明](docs/INSTALL.zh.md#mac)操作，从菜单栏打开「设备中心」。
2. **添加自己的设备。** 准备 USB 数据线，按[首次安装图文](docs/FIRST-INSTALL.zh.md)完成首次刷机、添加和配对；已经安装 AI-bot 的设备可直接验证并添加。
3. **选择想看的内容。** 配置账号、日常信息和轮播页面；TAB5 艺术屏保需先导入对应图库，图片同步时保持电脑与桥接运行。主动选择 TF 卡并完成整库保存后，可离线欣赏。

**TAB5 首刷与升级**　出厂设备按[首刷步骤](docs/FIRST-INSTALL.zh.md#tab5-setup)安装，首刷会先备份再替换原固件和设置。已有 AI-bot 的设备请用升级包。手动升级时完整解压 ZIP，打开「管理 → 固件升级」，选择 `aibot_tab5.bin`，同目录保留更新说明文件。

**ESP8266 备份**　用 USB 数据线连接，选择「管理 → 只备份设备」即可单独备份。小屏刷机前备份默认关闭，勾选后如备份失败将停止写入。部分小屏的 4 MiB 完整备份仍可能失败，需要保留数据时请先确认备份成功。

Windows 和 Mac 都可从「设备中心 → 桥接设置 → 软件固件」查看版本和更新说明。选中项目，点「一键升级」下载并校验。更新桥接时，Windows 点「立即安装」，Mac 点「安装并重启」继续，或点「稍后」留待下次安装。开启自动检查后可收到新版提醒。图库按需单独下载与导入。[完整更新步骤](docs/UPDATES.md)

[首次添加设备短片](docs/ONBOARDING_VIDEO.md)：Windows 接入入口与 Mac USB 配对路径。

## 更多资料

**源码**　 [Windows 桥接](windows-app/) · [Mac 桥接](mac-app/) · [TAB5 大屏固件](tab5/) · [ESP8266 小屏固件](esp8266/)

- **使用与更新：** [完整功能图鉴](docs/FEATURES.zh.md) · [本次更新明细](https://github.com/yaoyouzhong/AI-bot/releases/tag/v1.0.61) · [更新日志](CHANGELOG.zh.md) · [Codex 发送修复与验收范围](docs/development/WINDOWS-CODEX-SEND-HANDOFF-20261218.md)
- **数据与隐私：** [数据来源](docs/DATA_SOURCES.md) · [额度趋势统计边界](docs/QUOTA_TRENDS.md)。活动统计提取本地状态与 Token 元数据，账户额度来自厂商接口，两者分开统计。
- **开发与源码：** [开发说明](docs/DEVELOPMENT.md) · [协议](docs/PROTOCOL.md) · [TAB5 334 源码与构建](docs/development/tab5-334-source/) · [组件独立版本](docs/COMPONENT-VERSIONS.md)
- **素材与许可：** [来源记录](PROVENANCE.md) · [第三方声明](THIRD_PARTY_NOTICES.md) · [截图与作品署名](docs/SCREENSHOTS.md) · [可选桌宠动画包](docs/assets/pet/README.md)

自有代码（含 TAB5）采用 [MIT 许可](LICENSE)，第三方组件与艺术作品保留原许可。项目独立开发，与提及的 AI 厂商无隶属关系。[反馈问题](https://github.com/yaoyouzhong/AI-bot/issues)时请附平台、版本、硬件与复现步骤，并移除凭据和私人日志。
