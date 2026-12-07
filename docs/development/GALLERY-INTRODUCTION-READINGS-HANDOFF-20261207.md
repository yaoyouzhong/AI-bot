# Windows 简介与四套图库候选交接

状态更新：v1.0.52 已正式公开；本文保留初始开发／交接边界，最终结果见[发布收尾](RELEASE-1052-CLOSEOUT-20261207.md)。

## 范围与来源

- 云端：AI-bot 配置环境 `codex-cloud-aibot`，Linux，基于 `main` 的 `c0aa97bbd285fc45e57b1787bb5c16f5f0e2c328` 开发；候选分支 `codex/gallery-introduction-reading-validation`。最终源码身份以本 PR 的提交 SHA 为准。
- 授权终点：代码、可执行回归、独立候选提交和 PR；暂不合入或发布。不经过 AutoLoop；真实来源 trailer 按仓库规则保留。
- 对外发布范围：Windows 桥接、名画精品和书法精品，各精品保持 366 件。全量库此前从未公开发布；本次 1765 件名画、929 件书法只打包供本地使用，禁止上传全量 ZIP、分卷或提供全量下载入口。四套本地打包和验证不等于四套公开发布，不设计公开全量的新机制。最终版本号、精品候选包与公开发布由根会话唯一负责人协调。
- 旧精品下载入口保持兼容：沿用现有 `painting`／`calligraphy` 资源键及标准版附件命名，保留 `AI-bot-DailyPainting-Curated-*`、`AI-bot-DailyCalligraphy-Curated-*` 的读取兼容。本 PR 不修改下载索引、下载 URL、客户端附件识别或发布／上传脚本。现有 `GalleryUpdateCatalog.Read` 与 `GalleryUpdateSelfTest` 已覆盖标准名和旧精品名共存。
- Mac 没有改动，用户明确无需 Mac 验收或重打包；不改固件，不部署设备，不覆盖正式图库。
- 精品书法继续减少碑帖，只保留很短且适合小屏者，其余换成知名作品或知名书家，保持 366 件；名单由 Windows 图库会话提供。本 PR 不替换、猜测或改写其数据。

## 用户可见行为与 UI 设计

用户从“检查更新 → 屏保图库 → 浏览图库”打开作品，查看普通窗口或全屏中的“简介”。此前 LF 数据直接交给原生 EDIT 控件，可能丢失可见的段落／元数据换行。本次在显示边界把 LF、CR、CRLF 统一为 CRLF；先用逻辑 LF 比较完整简介前缀，再去重，保留背景后缀、空行和逐项元数据。

沿用现有只读多行文本框、普通／最小窗口及全屏布局、100/150/200% 缩放、字体、字号、颜色、间距和滚动行为，无新增按钮或交互。正文数据与设备协议不因显示格式改写。视觉通过条件是背景后缀仍可读，段落空行和年代／材质／尺寸各自行显示，无重复简介；键盘滚动及全屏阅读保持原行为。`GalleryBrowserSelfTest` 的实际入口夹具已包含混合换行及元数据，截图与原生渲染仍须在 Windows 检查。

## 名画释文输入契约

沿用 `transcription`，新增显式 `readingLevel`；来源仍放在作品的 `sources` 中，并由 `sourceId` 精确关联。不得按文字长度、标题或正文内容推断“完整”。

| readingLevel | scope | explanation 的可见前缀 | 发布含义 |
| --- | --- | --- | --- |
| `poem_or_colophon` | `painting_poem_or_colophon_transcription` | `【完整诗文／题跋】` | 已核对的完整诗文或题跋 |
| `title` | `painting_title_transcription` | `【题名】` | 只核实题名，不是完整诗文 |
| `signature` | `painting_signature_transcription` | `【署款】` | 只核实署款 |
| `partial` | `painting_partial_inscription` | `【部分释文】` | 仅已核对的部分，不能当作全文 |
| `uncertain` | `painting_uncertain_inscription` | `【存疑释文】`（研究记录） | 保持 `withheld_pending_review`，打包时清空阅读文字与说明 |

前四类使用 `source_verified`，必须保留原文字形、非空释义、HTTPS 来源、64 位证据 SHA-256 与定位信息。当前中文／日文题跋输入要求原有非拉丁字母字形；只有罗马字转写，或标记 `isRomanized=true`／`script=romanized` 的记录不得作为原文发布。题名、署款与部分释文不得通过另附参考全文膨胀成作品原文。书法既有 scope、参考全文与迁移格式保留。

通过馆方文字核对的名画来源使用 `scope=work_identity_and_museum_transcribed_inscription`，`snapshot` 是证据根目录内的 UTF-8 快照，`locator` 指向原文字段；`verify_reading_evidence` 验证快照摘要及原文确实出现。以图核对者沿用 `imageEvidence` 的文件名及摘要。打包保留可移植 URL、摘要、等级及标记，不依赖研究电脑路径。

Windows 图库会话最终核对 92 件原文字形，其中 2 件纯外文原文暂不进入发布包，保留 90 件中文原文；另 5 件仅罗马字转写不发布。名画精品含 48 件原文。书法精品最终替换 63 件，366 件全部有正式原文，仅保留鲁孝王刻石与莱子侯刻石两件简短石刻。最新计数与范围以[发布准备记录](GALLERY-RELEASE-1.0.52-PREP-20261207.md)为准；原始全量元数据只在私有归档核验，未提交 Git 或公开下载入口。

## 已执行与待验

云端实际执行：

- `python -m unittest discover -s scripts -p test_art_reading_contract.py -v`：8 项通过，包括四 ZIP 夹具的清单／摘要验证、缺包与篡改拒绝、已有书法数据回归及实际候选清单选择零／一篇长文。
- `python scripts/test_gallery_long_readers.py`：归档年度文本通过，长篇 ID、页拼接与摘要从数据计算。可用 `--guides <候选导读> --catalog <候选目录>` 验证变动后的精品名单，不固定为 6 或 7。
- `dotnet run --project scripts/art_guide_display_tests/Display.csproj -c Release`：10 组真实 C# 显示函数回归通过。相同回归已接入 Windows `--self-test-public`。
- Linux 上 Windows 目标交叉编译通过；使用 `-p:EnableWindowsTargeting=true -p:DefaultAppHostRuntimeIdentifier=win-x64`，0 警告、0 错误。这不是 Windows 原生运行或安装包验收。
- `python scripts/test_release_packaging.py`：22 项通过，其中 3 项平台条件跳过；`python scripts/test_artifact_names.py`：2 项通过。现有 2,632 件导读通过 `select_guides` 的身份、字段、来源与边界校验。
- 无 Mac 或固件代码改动，无设备操作。此 PR 不含图像、正式候选安装包或图库 ZIP。
- 源码 `519a1fee36a18e41d49163df5c29737e68a1b4bd` 的 [Windows 原生 CI](https://github.com/yaoyouzhong/AI-bot/actions/runs/47792618357) 已通过构建、`--status-once`、`--self-test-public`（包含 10 组简介回归）及必需的 `alignment-check`。这份记录补齐下列命令的 CI 原生执行；实际图库入口渲染截图、候选安装包和实际 ZIP 验收仍待完成。本次发布范围修订只改交接说明，运行代码和原有功能验证身份保持该 SHA。

待验收：Windows｜原生构建、状态与公共回归已有上述 CI 证据；在本地候选上通过生产图库管理入口执行下面的浏览回归并检查截图，记录实际安装包身份。涉及本次简介渲染，影响 Windows 发布。

```powershell
dotnet build windows-app/AIBotBridge/AIBotBridge.csproj -c Release
dotnet run --no-build -c Release --project windows-app/AIBotBridge/AIBotBridge.csproj -- --status-once
dotnet run --no-build -c Release --project windows-app/AIBotBridge/AIBotBridge.csproj -- --self-test-public
dotnet run --no-build -c Release --project windows-app/AIBotBridge/AIBotBridge.csproj -- --self-test-gallery-browser artifacts/gallery-introduction-native
```

待验收：Windows 图库会话｜在 Windows 本地用四套最终 ZIP 运行只读验证器，检查实际报告的精品各 366 件、全量书法 929 件、全量名画 1765 件及最终名单；精品／全量共有作品的原文、等级与年度顺序必须一致。报告逐包记录完整文件摘要、类别等级统计和动态长篇 ID。两个全量包及其验证始终保留本地，不进入公开附件、分卷、下载索引或发布上传输入。以下路径替换为现有实际候选路径，输出使用新目录／文件。

```powershell
python scripts/verify_gallery_candidates.py --pack <精品名画.zip> --pack <全量名画.zip> --pack <精品书法.zip> --pack <全量书法.zip> --output <新的四包验证报告.json>
dotnet run --no-build -c Release --project windows-app/AIBotBridge/AIBotBridge.csproj -- --self-test-gallery-collection-pack <实际候选.zip> <新的对应验收目录>
```

第二条命令逐包运行四次：使用生产 `GalleryPack.Install` 导入隔离测试 profile，核对全部作品、横竖屏帧、Windows 完整原文、旧读者升级提示、v3 分页、精确重组 SHA-256 和非法／过期请求拒绝。全量模式只在隔离 profile 暂时启用并恢复；不会写正式图库。原年度书法验收命令继续可用。`annual-pack-verification.json` 为兼容保留的输出名，内部记录实际类别、集合、数量、ZIP SHA-256 和长篇 ID，不表示只有年度包可验。

后续状态：Windows 原生浏览及四套标准 ZIP 的隔离导入验收已完成，云端已交叉核对私有回执、实际清单、正文摘要及精品白名单。精品书法长篇为 4 件，全量书法为 9 件，不固定旧数量。HD 沿用 Windows 的原包摘要及内嵌标准包一致性证据，不声称已分别执行原生 HD 安装。详见[发布准备记录](GALLERY-RELEASE-1.0.52-PREP-20261207.md)。桥接 0.6.43 的最终安装器已绑定冻结源码及摘要，实际安装／启动／资料保留通过；v1.0.52 已由云端正式发布，见[收尾证据](RELEASE-1052-CLOSEOUT-20261207.md)。已验图库未重新打包，Mac 不列为阻塞项。
