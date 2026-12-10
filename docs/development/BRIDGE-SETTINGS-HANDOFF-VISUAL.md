# Windows 桥接设置视觉预览（独立开发；尚未验收）

## 设计与通过条件（实现前）

正式 0.6.46 用户截图 1183×712 外窗：标签栏下方是巨大重复标题，启动与语言挤成两条低矮的带状区域，卡片只有约 75px 高，最后一张卡片下约 200px 空白。原因是布局优先压缩总高度，而不是以正常工作区的阅读节奏设计。问题是排版间距和层次，并非设置项的位置。

- 顺序：适度页面标题 → 同一行全局偏好（左：界面语言 + 原生下拉，即时保存；右：单行开机启动复选框，保留待处理及失败反馈）→ 七张等高操作卡，保持原顺序与一行简介。
- Windows：统一页面左右边距；标题 13pt 加粗、使用现有墨色；保留卡片 9.5pt 加粗标题、次级色、边框、焦点及升级标记。参照 Mac 14pt/12pt 字号比例，说明为标题字号的 12/14；上下留适中内边距，七卡以最大自然内容高度等高，不按视口剩余空间拉伸。组间距与卡片间距按字体/DPI 留出，紧凑视口也不把文本贴到边缘。优先三列单行、否则两列单行；真正狭窄时换行/纵向滚动，不截断文本。不根据窗口临时缩小字号或基本可点击高度来硬塞所有控件。
- 真实 1034×628 外窗、1180×660 客户区 @168 DPI（175%）及原始 1183×712 外窗应查看 PNG 实际画面；常规尺寸尽量同时显示全部内容，窄/短屏或错误反馈可必要滚动。检查中文/英文、空闲/更新数/启动失败、下拉即时切换/保存，最后一行可达。

仅 Windows；用户已明确确认 Mac 界面无需修改，保留基线 Mac 布局和测试。不改业务动作、数据、启动写入、语言存储、发布流程或其他页。不安装、推送、合入或发布。

本轮修正（用户否定 60adbe5 的三个区域过近、下方空旷）：实际查看仓库原生 Mac 界面截图 `docs/assets/screens/mac-bridge-settings.png`（旧版 2026-10-28 原生截图，确实有较充分的标题、启动与网格间隔，尚无语言项）；对照当前 Mac 0.6.46 源码 `MacBridgeSettingsLayout.swift` 的 24pt 页面内距、16pt 纵向 stack 间距、12pt 卡片行列间距及 68pt 自然卡片高；`MacTab5Window.swift` 当前启动后即语言。当前 Mac 原生图的 Library 下载在云端报 401，未把旧截图冒充当前原生图。Windows 依此将分散在底部的空间放回主要块之间：上下页面内距约 0.6 正文行高，标题到启动约 0.75 行高，启动到语言及语言到卡片均约 0.9 行高（至少 16px），卡片行距约 0.75 行高，列距约 0.5 行高。不同 DPI 以最终原生字体高度测量间距；不按剩余窗口高度拉高卡片，沿用上一版用户已要求收紧的自然卡高和字体层次。设置区为白底原生控件，与标题、卡片左沿对齐，不再用两条长条背景。开机启动按最新用户指示仅一行 checkbox + 「开机启动」／"Start on startup"，不显示重复标题、描述或稳态状态文字；勾选本身表明状态，操作中的待处理、错误和实际结果反馈仍保留。界面语言保持原位，仍即时存储。仅 Windows。

最新调整：实际查看 dc85a47 的两张原生图（1183×712 有滚动条，1204×724 无滚动；Library 42922cfc… 与 f132dd11…）。观察确认标题和界面语言文字相对复选框、卡片边缘右移约 6–7px，是 WinForms Label 默认文本绘制边距造成。用户指出未左对齐，并主动建议“界面语言放左边，开机启动放到最右边？哪个更合理，你决定”。采用该方案：标题、左侧语言标签文字、七卡外边缘视觉统一左对齐；右侧启动复选框贴齐卡片区域右边缘；两控件同一行垂直居中；空间不足或长错误反馈时回退两行，避免裁切。标题与设置行约一行高的间隔，设置行至卡片约 1.2 行高，保留 dc85a47 的 88px 自然卡片高度及 21px 行间距（所见 175% DPI），不因合并设置行而拉高卡片。正常窗口余量自然保留，并在实际截图确认页面平衡。仅这两处布局及相关测试变更，不改功能。

## 来源、验证与接收端交接

- 发起平台：cloud / codex-cloud-aibot；接收端 Windows。分支 `codex/bridge-settings-windows-single-row-preview`，基于 `origin/main` 的 `68b2d27e3d4b74e0b7bd167b58fa3dd8a6799792`。本地提交、私有源码交接；无远端分支和 PR。完整候选 SHA 与 bundle 摘要随交接提供，不把云端当作原生构建机器。
- 版本仍为 0.6.46 源码开发预览，未改版本声明，未确定发布版本或负责人。无需连接设备或改用户配置；原生检查只在隔离工作树、临时测试目录及隔离配置执行。
- Linux C# Release 编译目标通过：`dotnet msbuild windows-app/AIBotBridge/AIBotBridge.csproj -target:Compile -p:Configuration=Release -p:EnableWindowsTargeting=true`。普通全量 Build 在 Linux 进入复制 Windows login helper EXE 的阶段失败（Linux apphost 无 .exe），不记为 Windows build 通过。上一轮直接调用 `--self-test-bridge-settings-field` 因 Linux 缺 Microsoft.WindowsDesktop.App 退出 150；本次编译通过不证明实际渲染，未在 Linux 重复不可能运行的原生入口。
- Windows 测试沿用实际 DeviceCenterForm 与隔离 delegates。保留正常逻辑尺寸和真实 168 DPI 1180×660 客户区全内容可见断言；补原图 1183×712 外窗开启状态、1034×628 外窗及滚动必要时完整可达、语言在左、启动在右的同一行（宽度不足可换行）、七卡之前、等高、必要反馈和下拉可达。1034 外窗若确需滚动须提交首屏和底部的实际图，不能把几何断言当作视觉通过。旧固定压缩预算因新布局取消，未更改业务测试。上一预览 b597c59612ca2032edb8469bacc7dc3b1b34c0fa 因语言位置被用户否定，60adbe5a643331f094381099d78c426f2dc050a5 因区块太靠近和底部空白被否定；本轮修改组间距、开机启动文案和测试，须重新取得真实原生视觉预览，不继承其视觉结论。Mac 保持基线完全一致。

### Windows 原生任务（不安装）

在候选源码独立工作树内构建、运行：

```powershell
dotnet build windows-app\AIBotBridge\AIBotBridge.csproj -c Release
$exe = (Resolve-Path windows-app/AIBotBridge/bin/Release/net8.0-windows10.0.19041.0/AIBotBridge.exe).Path
$out = Join-Path $env:TEMP ("aibot-bridge-visual-" + [guid]::NewGuid())
& $exe --self-test-bridge-settings (Join-Path $out "normal")
& $exe --self-test-bridge-settings-field (Join-Path $out "zh-field")
& $exe --self-test-bridge-settings-english-field (Join-Path $out "en-field")
& $exe --self-test-ui-language (Join-Path $out "language")
```

若 native DPI 非 168，报告记录里的 actualDpi，不宣称 175% 真机通过。优先获得真实 168 DPI 字体和实际窗体截图；人工截图必要时只启动隔离 `--isolated-desktop-ui <唯一ID>`，不动正常桥接进程及资料。报告 1183×712 原图同尺寸、1034×628 外窗、1180×660 客户区中英文实际图，更新/错误/最小窗口补充证据；先由接收端逐图检查真实渲染：标题下留白、启动和语言间距、单行启动复选框右对齐、语言与标题及卡片视觉左对齐、同一行的垂直居中、实际块间距、卡片行距及自然高度、首屏/底部及中英标题不裁切；发现问题先调整并重新渲染，不直接把未经视觉检查的截图发给用户。用户看图确认后才考虑合入。原生 `--status-once` 正常运行检查仍待原生端按项目隔离规则验证。

待验收：Windows｜真实原生图、实际尺寸与 175% DPI、状态和保存、无裁切及必要滚动，经用户视觉确认（阻止合入）。
