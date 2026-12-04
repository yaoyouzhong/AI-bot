# 书法原文阅读排版交接 / Original artwork text layout

## 基线和范围

独立工作树 `.worktrees/art-original-reader-layout`，分支 `codex/art-original-reader-layout`，基于 #109 经核验的确切 SHA `04f2ff534988456bf73cbefcab297e6b1aa420ee`；仅修改桌面显示层、相关回归和本交接。#108、#109 各自的工作树与已有研究保持原样。不修改源图录、导读包、证据、原件、目录身份、校验和、固件、设备协议、日用桥接，不合并或发布。

## 根因与实际数据口径

- 主目录 867 件书法，年度独有 62 件，合并共 929 件（可读 853 件、未核实 76 件）。实际显示正文为已核实的 `completeReferenceText`（如存在）否则 `text`，解释为独立 `explanation`。其中 436 件已有 LF 换行（没有 CR），417 件是单行；123 件无常见断句标点（包含有换行及无换行）。这不是一律数据缺换行。
- `package_daily_art.select_guides` 逐字段校验并保留正文和解释；`Tab5ArtGuides.Read` / `MacTab5ArtGuide.read` 读取完整原文并校验原始哈希及分页，桌面 `BrowsePage/browserPage` 返回原值。使用真实六件主目录作品，实际调用生产 pack-guide 投影函数，正文、解释逐字相同。云端没有用户实际安装包，不声称已打开完整安装包；年度原始补充记录不冒充已安装正式导读（醉翁亭记原始年度记录的 looking 证据门禁不满足，未绕过）。
- Windows `GalleryBrowserForm.LoadDetailAsync` 原直接拼接正文和释文后赋原生 WinForms multiline `TextBox`（`GalleryReaderTabs`）；源 LF 未转换为原生 EDIT 使用的 CRLF，普通窗口及由 `SetPage` 复制文本的全屏窗口均有风险。源单行也没有显示段落。Mac `MacGalleryPage.chapters` 同样直接拼接，普通与全屏 `MacGalleryStage` 使用 `MacGalleryReader` 的 NSTextView，支持 LF 但未格式化单行。此为真实数据统计+代码路径确认；原生旧版/新版实际渲染差异留待 Windows 与 Mac 截图复验。

## 设计与代表性作品

维持既有布局、阅读栏宽度/响应式切换、颜色、字体（Windows 微软雅黑 11.5pt、24px 边距；Mac 系统字体 15pt、20pt inset）、标题与标签、选字/复制、自然折行、竖直滚动、图文切换、全屏键盘和无空帧翻页。仅「原文」正文的展示空白改变，释文以现有双换行独立跟随，不进入诗句/段落判定；不新增标点和文字，不改原始资料。视觉目标是诗联清楚逐行、长文有适当阅读留白、书札不被擅自断句、源段落与明确落款不动。

- 单纯 CRLF/LF/CR 规范为逻辑 LF；Windows 到最终原生控件时转 CRLF，Mac 使用 LF。已有行/段一律不重新推断结构（也不去空白）。
- 仅标题明确诗、词、绝句/联句等文体并有完整、规则的标点分句时分行：诗/词须 2/4/8 个等长五言、七言汉字分句；联须 2 个等长 4–20 字汉字分句，含原标点；不猜缺标点、异文占位、注释或不规则诗行、署款。不按固定字数硬切。例 `npm-K2B000002` 书七言绝句四句、`colbase-tnm-TB-1530` 行书七言联双行、`cma-1961.421.2` 草书王维诗两句；`cma-2023.162` 原有双联换行和 `calligraphy-met-39919` 原有题名、段落和 12 联结构原样保留。
- 仅明确记/序/说/论、单行、至少 160 标量、至少 4 个既有句末、无括号/引号/书札标识的散文，在已有句末且下句为汉字时每约 100 字留一空行，尾段至少 48 字。是显示阅读块，非文献段落断定。例 `colbase-tnm-TB-667` 北海王元详造像记、`expansion-npm-wen-zuiweng` 醉翁亭记（年度原始记录）。`met-45660` 致镛翁札原有独立题名、日期和落款保留；无标点、书札、混合题跋、不确定断句和其他单行原文交由自然折行。未使用模型猜断句。
- C# 全库实际 41 件增加新布局空白（37 诗联 + 4 明确散文）；436 件原有源换行不重排（Windows 统一 CRLF 呈现），剩余 376 件单行不强分。所有非空白字符、标点、既有空格保持，新增只有显示换行；释文内容不变。原文体裁依据标题及文本结构，不根据名称推断落款。
- 普通 Windows 原文文本相同时不重新赋值；全屏原先已有相同文本检查，Mac 也已检查。减少同作品翻页时不必要的正文重置，不改图片路径。

## 已完成验证（云 Linux）

- `python scripts/test_art_original_layout.py --dotnet /workspace/.aibot-tools/dotnet/dotnet --skip-swiftc`：实际链接 C# 显示函数，929 件（含未核实 76）+ 18 个边界样例 = 947 项；逐件去显示 LF 后与源逐字符一致、去空白字面与标点一致；保留已有换行、源哈希、原文独立释文、规则联句/诗、补充平面 Unicode、无标点、未核实、混合署款/注释、长散文；六件实际生产 pack-guide 投影通过。
- `python scripts/test_art_guide_display.py --dotnet ... --skip-swiftc` 3382 检查通过，目录并集原 589 件简介去重不变；`python scripts/test_gallery_long_readers.py` 7 篇 26 页全部通过，原始正文哈希/分页不变。
- Windows Release win-x64 Linux 交叉编译成功，0 警告、0 错误。登录助手仅在隔离工作树复用其刚编译的输出至原项目预期构建路径，未修改构建设置。
- Linux 缺 swiftc 和 WinForms/AppKit 原生运行时。Swift 新源和 XCTest、端侧 UI 断言及截图入口已补，未声称已运行 Mac 原生测试或实际渲染。没有安装/重建图库包或图片资源。

## 接收端截图验收（同一候选，不改日用程序）

Windows 独立 Release 构建 + `--status-once` 后，在隔离输出目录执行已有 `--self-test-gallery-browser <截图目录>`。实际普通及全屏控件检查 CRLF 物理行、自然折行、全文、独立释文、只读、PageUp/PageDown、选字、连续翻页无空帧；截图 `calligraphy-original.png`、`calligraphy-verse.png`、`fullscreen-details.png`、`fullscreen-verse.png`。再通过真实但只读的安装图库选择上述作品和长文书札，检查上中下滚动、窄宽窗口/全屏、段落/字号可读性及图片稳定返回。已有 `--self-test-gallery-browser <截图目录> <实际包目录> [实际桌面索引]` 入口可选，不重复扫描所有大图若端侧近期已完成同包校验。

Mac 执行 `python scripts/test_art_original_layout.py --skip-dotnet`、`python scripts/test_art_guide_display.py --skip-dotnet`、`swift test --package-path mac-app`、`swift build -c release --package-path mac-app`。原生 `AIBotBridge --self-test-tab5-ui <隔离截图目录>` 既有入口新增普通/全屏 NSTextView 原文选中、真实行位置、独立释文和长文滚动断言；四张 `gallery-original-{verse,long}-{normal,fullscreen}.png`。同样用真实书法库核验代表性作品，特别是已有独立落款、无标点长文、诗联及释文，不改用户安装包。原生截图/视觉比对与真实数据验收由接收端回填，不能用云端交叉编译替代。未获合并、推送或发布授权前保持独立候选。
