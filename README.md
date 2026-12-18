# AI-bot · 桌面助手与日常看板

搭配 Windows 或 macOS 桥接，支持 M5Stack TAB5 触控屏和兼容的 ESP8266 小屏。

- **任务状态**　查看 Codex、Claude Code 是否在运行、完成或等待输入。
- **模型额度**　查 DeepSeek 余额，以及智谱 GLM、Kimi、MiniMax、阿里百炼等国产服务的套餐用量或余额。可用项目取决于服务、设备和账号授权。
- **日常看板**　看时钟、天气、自选股票、音乐和电脑状态。TAB5 还支持日程待办与提醒、每日名画与书法。
- **中英文界面**　Windows、macOS 桥接程序及 TAB5、ESP8266 屏幕均支持中英文界面切换。

**[下载安装](DOWNLOADS.md)** · [首次安装图文](docs/FIRST-INSTALL.zh.md) · [看演示](#宣传视频) · [选设备](#选择适合你的桌面屏幕)

[看全部功能](#能做什么) · [给 Agent 的项目速查](docs/for-agents.md) · [English](README.en.md)

<p><img src="docs/assets/screens/tab5-overview-0331-r5-gemini-demo.gif" width="760" alt="TAB5 331-R5 总览演示，展示工作中的萌宠、Codex 和 Gemini 额度及 DeepSeek 余额"></p>
<sub>TAB5 331-R5 原生界面预览，使用演示数据。<a href="docs/assets/screens/tab5-overview-0331-r5-gemini-demo.png">静态首帧</a> · <a href="docs/SCREENSHOTS.md">预览来源</a></sub>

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
<p><strong>线材提醒：</strong>小屏随附电源线只能供电；刷机或通过 USB 连接电脑时，请换用支持数据传输的 USB 数据线。</p>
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

11 月 27 日版（2 分 08 秒）更新了 TAB5 额度、天气实况、电脑状态、行情、总览、会话提醒和十二月历画面。0:49 可看新版总览，1:39 可看金底红字节气徽章，1:51 起仍可看电脑端全屏欣赏莫奈《睡莲》和苏轼《黄州寒食诗帖》。

https://github.com/user-attachments/assets/37675bb2-ba13-4d87-bf98-5132362f7dc2

[独立观看](https://github.com/yaoyouzhong/AI-bot/issues/8#issuecomment-7235115480) · [下载 1080p 原版](https://raw.githubusercontent.com/yaoyouzhong/AI-bot/main/docs/assets/product-intro/AI-bot-overview-20261127.mp4) · [视频与来源](docs/PRODUCT_VIDEO.md)

## 能做什么

国产服务的配置方式和验证范围见[模型额度设置](docs/DOMESTIC_QUOTA_SETUP.md)。

**Gemini**　登录官方 Antigravity CLI 后，在设备的数据设置中选择 Gemini。订阅额度与 API 项目用量分开计算。已配对的 TAB5 可通过 Wi-Fi 试用授权 CLI 会话的只读浏览，点开才加载正文。暂不支持既有 App 或 IDE 会话，也不能从屏幕发送消息。

TAB5 可选装[每日名画和书法图库](docs/GALLERY-PACKS.md)，也可以在电脑上全屏欣赏。

<table>
<thead><tr><th width="120" nowrap="nowrap">功能</th><th>说明</th></tr></thead>
<tbody>
<tr><td nowrap="nowrap"><strong>AI 任务状态</strong></td><td>两种屏幕均可查看 Claude / Codex 工作、空闲、待输入状态及完成提醒。</td></tr>
<tr><td nowrap="nowrap"><strong>模型额度</strong></td><td>查看账户用量、API 余额、重置时间与 Codex 重置卡；电脑端提供额度历史。<br>实际字段取决于厂商接口与账号授权。</td></tr>
<tr><td nowrap="nowrap"><strong>Codex／Claude 对话</strong></td><td>TAB5 可选择项目与会话、阅读公开回复与历史，分别保存加密草稿。<br>支持语音输入、拍照附件和长按清空；检查后由用户确认发送。</td></tr>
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
<td align="center" valign="middle"><img src="docs/assets/screens/esp-gemini-preview.png" width="180" alt="ESP8266 小屏预览，Gemini 5H 和 Weekly 额度"></td>
<td align="center" valign="middle"><img src="docs/assets/screens/tab5-overview-0331-r5-gemini-demo.gif" width="260" alt="TAB5 331-R5 总览演示，展示工作中的萌宠、Codex 和 Gemini 额度及 DeepSeek 余额"></td>
</tr>
<tr><td align="center" nowrap="nowrap">配置账号、设备与更新</td><td align="center" nowrap="nowrap">展示状态、额度与日常信息</td><td align="center" nowrap="nowrap">触控操作，集中查看信息</td></tr>
</tbody>
</table>

<sub>使用演示数据。小屏为历史 Mac 原生预览，0.5.12 的 Gemini 外框显示本周已用比例，设备中心截图和 TAB5 动图为历史示例。[完整功能图鉴](docs/FEATURES.zh.md)</sub>

[Mac 原生界面图集](docs/FEATURES.zh.md#mac-native)：包含 0.6.15 授权引导示例，管理窗口保留标注来源的历史截图，均采用原生控件及隔离演示数据。

<details>
<summary><strong>查看 TAB5 特色：双客户端对话、Codex 直达与日历</strong></summary>

**日程待办与到期提醒**已包含在 TAB5 210：今日／全部分段筛选与列表对齐，空状态居中新建；本地保存、离线编辑与删除、重连同步，支持时间、重复和提前提醒。最多 16 项；到期事项保留，满额新增时才清理最早结束的过期单次事项。[使用与实机边界](docs/RELEASE-0.6.11.md)

**对话工作区：** 在 Codex／Claude 间选择项目和会话，管理草稿与照片，从总览直接查看同一会话或未读回复。支持定位并控制符合条件的 Claude 原生会话，无法确认目标时保护发送；工具请求在电脑确认。[会话铃铛和未读角标（演示数据）](docs/assets/screens/tab5-dialogue-claude-0324.png)

输入时可以看到最新回复。点「展开」阅读全文，上翻时会保留阅读位置。再次点底部「对话」可回到当前对话，保留草稿和输入状态。

用九键拼出「你好」并点选，再切到英文全键，输入 `hel` 后点选 `hello`。切换键盘会保留草稿，选词不会发送消息。 [观看 8.65 秒离屏演示](docs/assets/screens/tab5-keyboard-0332-demo.gif)

<table><tr>
<td align="center" width="50%"><strong>中文九键 · 拼音选词</strong><br><a href="docs/assets/screens/tab5-keyboard-0332-pinyin.png"><img src="docs/assets/screens/tab5-keyboard-0332-pinyin.png" width="420" alt="九键候选栏中的「你好」"></a></td>
<td align="center" width="50%"><strong>英文全键 · 离线补全</strong><br><a href="docs/assets/screens/tab5-keyboard-0332-english.png"><img src="docs/assets/screens/tab5-keyboard-0332-english.png" width="420" alt="输入 hel 后显示 hello 和 help"></a></td>
</tr></table>

**Codex 直达：** 从最近会话选择目标，结束录音后文字自动填入电脑；可在电脑校对，再通过 TAB5 确认发送。支持提问题卡、连续录音、失败恢复和长按清空。[使用说明](docs/TAB5-QUICK-CONSOLE.md)

<table><tr>
<td align="center" width="33%"><strong>Codex 直达</strong><br><br><img src="docs/assets/screens/tab5-quick.png" width="280" alt="TAB5 Codex 直达：选择会话与语音草稿"></td>
<td align="center" width="33%"><strong>全年点阵</strong><br><br><img src="docs/assets/screens/tab5-annual.png" width="280" alt="年度点阵：365 或 366 天的年度进度"></td>
<td align="center" width="33%"><strong>十二月历</strong><br><br><img src="docs/assets/screens/tab5-floral.png" width="280" alt="十二月历：花卉、农历与节气"></td>
</tr></table>

全年点阵每天一个点，支持闰年、默认自动昼夜配色和暖灰两种选项；十二月历配合农历、节气和节假日。两者无需额外图库。名画与书法支持横竖屏，保留作品名、作者和博物馆；已核实的中文译名直接显示，其他作品保留馆藏原名。

[名画竖屏效果](docs/assets/screens/tab5-painting-portrait.png) · [书法竖屏效果](docs/assets/screens/tab5-calligraphy-portrait.png) · [完整屏保介绍](docs/FEATURES.zh.md#tab5)

</details>

<details>
<summary>查看 TAB5 电脑控制：音量、静音、锁屏与快捷启动</summary>

![TAB5 控制页，隔离演示数据](docs/assets/screens/tab5-computer-control.png)

在电脑“设备中心 → TAB5 → 电脑控制”设置最多四个快捷启动项。程序和文件夹显示图标；静音时改为扬声器加斜杠，锁屏和解锁后状态自动同步。Wi-Fi 最多保存十个网络，保留既有配置。[使用说明](docs/COMPUTER-CONTROL.md)

</details>

<p><img src="docs/assets/screens/tab5-companion-savers-headphones-preview.png" width="880" alt="Codex 和戴耳机的 Claude 萌宠屏保预览"></p>
<sub>两种屏保分别渲染，时钟为演示数据。右侧展示 Claude 工作时的戴耳机形象。<a href="licenses/companion-art/NOTICE.md#native-preview-media">图片来源</a></sub>

## 最新更新

<!-- latest-product:start -->

**v1.0.60** · [完整更新说明](https://github.com/yaoyouzhong/AI-bot/releases/tag/v1.0.60)

当前公开版本：Windows 0.6.51 · Mac 0.6.49 · TAB5 0.2.333-ui · ESP8266 0.5.12

- **Windows 桥接 0.6.51 · 修复**：修复重启 Codex 后，从大屏向已有对话发消息时偶尔提示任务忙的问题。
- **TAB5 固件 333 · 优化**：打字时也能看到最新回复。点「展开」可阅读全文，向上翻阅时保留阅读位置，回到底部后继续跟随新内容。
- **TAB5 固件 333 · 修复**：自动模式下，后续分块下载遇到可恢复的传输错误时，如果 USB 可用，设备可切到 USB 从未完成的分块继续升级。

<!-- latest-product:end -->

**v1.0.56 · Windows 0.6.47**　优化桥接设置布局，缩短覆盖升级等待时间。

**v1.0.55 · Windows / Mac 桥接 0.6.46**　优化双端中英文设置界面、设备中心、电脑控制、显示设置、常用任务及作品浏览布局；修复服务状态刷新时选择、焦点和滚动位置丢失及 Mac 表头偏移。本次固件及图库沿用原正式版本，无需刷机。[本次更新说明](https://github.com/yaoyouzhong/AI-bot/releases/tag/v1.0.55)

**v1.0.54 · Windows / Mac 桥接 0.6.45、TAB5 329**　修复 Windows 覆盖升级失败及双端离线固件更新误报；TAB5 无损优化字库、动画和提示音，增加 OTA 升级空间。[更新说明](https://github.com/yaoyouzhong/AI-bot/releases/tag/v1.0.54)

**v1.0.53 · Windows / Mac 桥接 0.6.44、TAB5 328、ESP8266 0.5.9**　新增电脑桥接及两种屏幕的中英文界面切换，修复 Mac 桥接长时间运行内存持续增长。[更新说明](https://github.com/yaoyouzhong/AI-bot/releases/tag/v1.0.53)

**v1.0.52 · Windows 桥接 0.6.43 / 精选图库 2026.3**　修复普通窗口和全屏作品简介的段落、年代与材质换行。书法精品各版均为 366 件已核实原文，调整 63 件作品；名画精品加入 48 件已核实原文字形并标明完整诗文题跋、题名或部分释文。该次发布未更新 Mac 或固件。[本次更新说明](https://github.com/yaoyouzhong/AI-bot/releases/tag/v1.0.52)

**较早更新 · Windows 和 Mac 桥接 0.6.36**　小米 MiMo 个人 Token Plan 新增官方 API 额度查询，在「模型账号 → 小米 MiMo」中可选择官方 API 或网页登录。Windows 更新中心也能识别内部测试版的版本后缀，完成正式安装包校验后进入升级确认。[桥接更新说明](https://github.com/yaoyouzhong/AI-bot/releases/tag/v1.0.45)

MiMo 两种来源各自保存最近一次成功结果。API 依据真实计费周期显示额度，包含年付套餐。额度查询已通过模拟测试，真实订阅和设备显示待有账号后核验。[套餐设置](docs/DOMESTIC_QUOTA_SETUP.md)

**较早更新 · TAB5 0.2.324-ui**　首页更新日历、天气和模型卡，Codex 可看周额度剩余和重置进度。天气地点过长时优先显示地名，十二月历用金底红字标出节气。[固件更新](https://github.com/yaoyouzhong/AI-bot/releases/tag/v0.6.35)

搭配桥接 0.6.35 或更高版本，TAB5 可以在气象来源提供相应分指数时显示 PM2.5 等级。积累同地点、同来源、同口径的观测后，可显示近 3 小时气压变化。[查看 TAB5 界面](docs/FEATURES.zh.md#tab5)

**精选图库 2026.3** 提供名画和书法各 366 件的标准版与高清版；书法原文全覆盖，名画原文按核实范围标注。[图库下载](docs/GALLERY-PACKS.md)

## 下载与搭配

<!-- downloads:start -->
### 程序与固件

[Gitee 最新程序与固件下载](https://gitee.com/yaoyouzhong/ai-bot/releases)

| 用途 | 版本 | 下载 | SHA-256 |
| --- | --- | --- | --- |
| Windows 桥接 · Windows 10/11 x64 | 0.6.51 | [下载 · 32 MiB](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.60/AI-bot-bridge-v0.6.51-windows-x64-setup.exe) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.60/SHA256SUMS.txt) |
| Mac 桥接 · macOS 13+ / Apple Silicon | 0.6.49 | [下载 · 20 MiB](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.58/AI-bot-bridge-v0.6.49-macos-arm64.zip) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.58/SHA256SUMS.txt) |
| ESP8266 小屏 · 首刷／升级通用 | 0.5.12 | [下载 · 393 KiB](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.58/AI-bot-esp8266-0.5.12-flash.zip) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.58/AI-bot-esp8266-0.5.12-flash.zip.sha256) |
| TAB5 · 出厂系统首次安装 | 0.2.333-ui | [下载 · 5 MiB](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.60/AI-bot-tab5-0.2.333-ui-first-install.zip) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.60/SHA256SUMS.txt) |
| TAB5 · 已有 AI-bot 升级 | 0.2.333-ui | [下载 · 5 MiB](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.60/AI-bot-tab5-0.2.333-ui-upgrade.zip) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.60/SHA256SUMS.txt) |

### 名画与书法

| 用途 | 版本 | 下载 | SHA-256 |
| --- | --- | --- | --- |
| 每日书法 · 标准版 | 2026.3（包 2026.12.07.2） | [下载 · 647 MiB](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.52/AI-bot-gallery-calligraphy-standard-2026.12.07.2.zip) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.52/SHA256SUMS.txt) |
| 每日书法 · 高清完整版 | 2026.3（包 2026.12.07.2） | [下载 · 2.23 GiB](https://github.com/yaoyouzhong/AI-bot/blob/main/docs/GALLERY-HD.md#download) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/blob/main/docs/GALLERY-HD.md#calligraphy) |
| 每日名画 · 标准版 | 2026.3（包 2026.12.07.3） | [下载 · 191 MiB](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.52/AI-bot-gallery-painting-standard-2026.12.07.3.zip) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.52/SHA256SUMS.txt) |
| 每日名画 · 高清完整版 | 2026.3（包 2026.12.07.3） | [下载 · 2.93 GiB](https://github.com/yaoyouzhong/AI-bot/blob/main/docs/GALLERY-HD.md#download) | [SHA-256](https://github.com/yaoyouzhong/AI-bot/blob/main/docs/GALLERY-HD.md#painting) |

[首次安装图文指南](https://github.com/yaoyouzhong/AI-bot/blob/main/docs/FIRST-INSTALL.zh.md) · [升级与排错](https://github.com/yaoyouzhong/AI-bot/blob/main/docs/INSTALL.zh.md) · [书画精选图库](https://github.com/yaoyouzhong/AI-bot/blob/main/docs/GALLERY-PACKS.md)
<!-- downloads:end -->

[图库下载与导入](docs/GALLERY-PACKS.md)

- **图库**：Windows「软件与固件更新 → 屏保图库」直接导入 ZIP，无需解压；升级电脑软件会保留图库。图库 2026.3 随 v1.0.52 发布。更新图库无需刷机。
- **图库版本选择**：同一类别选择标准版或高清完整版即可。高清版含对应标准图和导读，无需重复安装；电脑可浏览高清原作，TAB5 使用适配展示图。点击上表高清版的大小链接，按说明下载、合并后导入；普通版与高清版均可从上表选择。

## 安装与后续更新

1. **安装并打开电脑端。** Windows 用户从托盘右键进入「设备中心」。Windows 覆盖安装会正常退出并重启托盘程序；Mac 用户替换应用前先退出桥接。
2. **添加自己的设备。** 准备 USB 数据线，按[首次安装图文](docs/FIRST-INSTALL.zh.md)完成首次刷机、添加和配对；已经安装 AI-bot 的设备可直接验证并添加。
3. **选择想看的内容。** 配置账号、日常信息和轮播页面；TAB5 艺术屏保需先导入对应图库，图片同步时保持电脑与桥接运行。

**本地升级与备份**　选中设备，打开「管理 → 固件升级」。TAB5 首次安装请用首刷包，已有 AI-bot 请用升级包。小屏使用 USB 数据线，选择「管理 → 只备份设备」无需选固件。刷机前备份默认关闭，勾选后如备份失败将停止写入。部分小屏的 4 MiB 完整备份仍可能失败，需要保留数据时请先确认备份成功。

Windows 和 Mac 都可从「设备中心 → 桥接设置 → 软件固件」查看版本和更新说明。选中项目，点「一键升级」下载并校验。更新桥接时，Windows 点「立即安装」，Mac 点「安装并重启」继续，或点「稍后」留待下次安装。图库按需单独下载与导入。[完整更新步骤](docs/UPDATES.md)

[首次添加设备短片](docs/ONBOARDING_VIDEO.md)：Windows 接入入口与 Mac USB 配对路径。

## 更多资料

**源码：** [Windows 桥接](windows-app/) · [Mac 桥接](mac-app/) · [TAB5 大屏固件](tab5/) · [ESP8266 小屏固件](esp8266/)

- **使用与更新：** [完整功能图鉴](docs/FEATURES.zh.md) · [本次更新明细](https://github.com/yaoyouzhong/AI-bot/releases/tag/v1.0.60) · [更新日志](CHANGELOG.zh.md) · [Mac 更新验收范围](docs/development/MAC-SYSTEM-EVENTS-PREFLIGHT-HANDOFF-20261126.md)
- **数据与隐私：** [数据来源](docs/DATA_SOURCES.md) · [额度趋势统计边界](docs/QUOTA_TRENDS.md)。活动统计提取本地状态与 Token 元数据，账户额度来自厂商接口，两者分开统计。
- **开发与源码：** [开发说明](docs/DEVELOPMENT.md) · [协议](docs/PROTOCOL.md) · [TAB5 源码与构建](tab5/) · [组件独立版本](docs/COMPONENT-VERSIONS.md)
- **素材与许可：** [来源记录](PROVENANCE.md) · [第三方声明](THIRD_PARTY_NOTICES.md) · [截图与作品署名](docs/SCREENSHOTS.md) · [可选桌宠动画包](docs/assets/pet/README.md)

自有代码（含 TAB5）采用 [MIT 许可](LICENSE)，第三方组件与艺术作品保留原许可。项目独立开发，与提及的 AI 厂商无隶属关系。[反馈问题](https://github.com/yaoyouzhong/AI-bot/issues)时请附平台、版本、硬件与复现步骤，并移除凭据和私人日志。
