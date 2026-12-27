# 0.6.57 Mac 萌宠图鉴对齐

## 原生界面设计

ESP8266「外观设置」沿用宽 680、高 650 点的可调窗口，最小 600 × 440。左右各 24 点，正文纵向滚动，状态栏固定。标题下先展示「萌宠图鉴」与本地预览说明，天气与素材操作紧随其后。预览不依赖任务或连接，不下发设备指令。

对照 Windows 四张实图后，将控件放到画布下方。左侧用原生分段选择器切换待命、工作中、已完成，强调色标记当前项，右侧为暂停或继续按钮。控件高度约 28 点，支持键盘操作。上方黑色圆角画布平分三列，居中排列 Codex、Claude 和 Gemini，标题 13 点中粗，动画保留原始比例。待命轻微起伏，工作配进度点，完成配跃动星光。Gemini 复用六帧 Orbit。隐藏时停表，关闭释放资源。原有镜像、素材、导入、恢复默认和天气动画各自保留。

播放按钮沿用现有尺寸、图标和位置。按钮标题和图标辅助功能描述共用当前操作的译文。播放时为「暂停」或 Pause，暂停时为「继续」或 Resume。在同一窗口切换语言时保持暂停状态和所选动作，描述跟随应用语言，不依赖系统语言。

## 来源与本端实现

- Windows 发起。交接提供的图鉴提交为 `b1b04817018ab0b3ee6fb0c3ecdb2a7f3e24d52b`，父提交为 `cf0dfe434d9a46627a7acc62bc3e2afb64c60422`。交接资料包为 261628 字节，SHA-256 为 `db97eb7b3ea3275ecdea8a364921f5499d0c4298451c6339c29a663438364f37`，CRC、内部 14 项摘要均通过。已查看四张 Windows 对照图、设计、源码及自测。未应用 WinForms 补丁，Mac 仓库没有这两个完整 Windows 提交对象。
- Mac 接收。沿用本地 `codex/mac-0657-alignment`，从已交接的 `5314a3693aa3b993664c1151226bd3819842a593` 和随后的 Sidecar 隔离验证提交 `71a6ae284696dac7e6ed943d905854c650c997db` 接续。桥接开发版保持 0.6.57，无固件或协议改动。仅本地开发、验证及交接，未改现装或指定发布候选。
- 已对齐。AppDelegate.openAppearance 继续打开 MacAppearanceWindow。MacPetGuide 使用本机状态和单独的单调时钟。点击或左右键改变三只萌宠，暂停时切换状态显示该状态的首帧。减弱动态效果已开启时默认暂停。离开可见区、隐藏、最小化或关闭时停表。关闭时清空解码帧，再次打开时重新取素材。
- 已有无需修改。素材来自 MacPetCache.selection，优先本机所选，再取本机默认。两者都不可用时用 MacByteSprout。PetCache.swift 提取同一个 APET 帧索引计算。Gemini 共用 MacMirrorView 的 Orbit 六帧图和毫秒选帧函数。预览只读这些输入，不调度真实任务，不访问设备服务，也不借用实时镜像的播放进度。
- 文案进入 resources/desktop-ui.json 的 macEntries 并由项目生成器生成 Mac 的 DesktopUi.strings。7 个键的中英文显示内容逐条与 Windows 对照，共 14/14 一致。两套 macOS 原生字符串及生成器检查通过，脚本 test_desktop_ui_resources.py 的五个测试通过。

## 原生验收

MacPetGuideTests 通过外观设置控制器实例在屏外渲染。对本机选中 Codex 的副本及本机默认 Claude 的副本、空素材目录各测中英文三态。Codex 为 112 × 112、六帧且每帧 400 毫秒，Claude 为 111 × 120、六帧且每帧 120 毫秒。首轮对比在 250 毫秒采样，Codex 仍处首帧，改到 450 毫秒后确认三列均发生预期变化。另测不等长帧在边界上的索引。没有修改本机原素材或帧率。

人工复核了 AppKit 常规与最小内容区、深色、滚动至底部、缺省素材与播放状态。首轮分段控件过窄，已扩到整行扣除播放按钮后的可用宽度，用勾选标记补充非焦点状态的选中背景。测试包含按键、暂停继续、隐藏复开、释放解码资源、选择项和设置保持、零动作回调、文件字节一致。保留现有编辑和预览入口。此轮没有在用户当前窗口操作或连接实物。

后续用 `dbdb8e57` 的签名 Release 在中文系统的可见窗口内从简中切至英文再切回。预览和按钮标题正常，英文状态下 AppKit 的系统图标描述仍显示中文。新增 `MacPetGuideTests.testPlaybackIconFollowsLanguageAndAction`，旧实现复现三处描述不一致。修正后图鉴 4 项测试通过。此项只涉及 Mac 的系统图标描述，沿用原双语资源，无 Windows、固件或协议变更。

待验收：Windows｜交接补丁向两份 DesktopUi.resx 增加 appearance.guide、guide_hint、idle、working、done、pause、resume，但交接差异没有共享目录 entries 的对应变化。请在 Windows 最新完整树核对这七个键，确认生成后中英文文案仍在并运行 python scripts/generate_desktop_ui_resources.py --check 和 python scripts/test_desktop_ui_resources.py。若已在后续提交同步，记录提交即可。此处没有验证 Windows 最新完整树的 CI。

待验收：macOS｜在双方统一的候选上复查实际可见窗口、系统缩放和真实键盘焦点。图鉴按设计不需连接设备，本轮未做 ESP8266 实物、无线或串口传输验收。发布仍需另行安排。
