# 名画与书法导读展示去重交接 / Artwork introduction display deduplication

## 范围与可信基线

独立候选从 main `e925852e1b5d21bee9cd85103b81000328fce511` 发起；仅桌面图库阅读显示、相关测试与本交接。与 PR #108 无关；不改源图录、研究材料、图库包、协议、释文、馆藏元数据或固件，不推送或发布。

## 定位与实际统计

Windows `GalleryBrowserForm.LoadDetailAsync` 把 brief 与 overview 无条件拼接，普通及全屏阅读共用同一文本；Mac `MacGalleryPage.chapters` 也无条件拼接，两种窗口布局共用该章节。年度静态 HTML 仅显示 overview；设备预览的 brief 在独立简述图，详情章节只展示 overview；归档 TAB5 阅读层也是 overview。二者无需修改。入口、标题、图片、日期、章切换、字号、色彩、间距和滚动交互保持原样，仅改变重复文本的显示组合。

云端 Git 基线（不是 Windows 未提交研究数据）逐件实算：

| 数据源 | 件数 | brief 去空白等于 overview 首段 | 首段含完整 brief | 字段内独立重复段落 |
| --- | ---: | ---: | ---: | ---: |
| 主图录 | 2632（1765 名画、867 书法） | 365 | 589 | 0 |
| 年度 JSON | 732 | 238 | 405 | 0 |
| 年度独有补充 | 62（书法） | 0 | 0 | 0 |
| 主图录及年度独有并集 | 2694（1765 名画、929 书法） | 365 | 589 | 0 |

实际 `supplemental.zh.json` 是 5 项元数据补充字典，不是 62 件作品目录；62 件来自年度 JSON 与主目录 ID 差集。589 件全部为精确字面前缀（无需模糊匹配）、全部 brief 以「。」结束。未发现 brief、overview、looking 内部有完全重复的独立段落，不改任何字段。用户示例 `colbase-tnm-TB-1219`：保留完整 overview 中的文徵明背景及「年代：明代 1552年」，另保留独立欣赏提示和完整录文。

## 修复设计与边界

两端各自纯展示合成函数：仅比较去外围空白后的字面前缀，完整相等或紧邻完整句末/明确空白边界时，返回原样 overview 一次。不剥离 overview 的任何字符，不重写 brief、标点或段落；不对中间包含、模糊语义相似、仅词根前缀做合并；不重复空字段。独立 brief 与 overview 仍按原顺序及平台原有空行分隔。许可、looking、原文与解释仍走独立原路径。既有安装包无需变更，更新桌面显示即可。

## 实际验证与端侧交接

- `scripts/test_art_guide_display.py` 实际链接 C# 新合成器，主图录 2632 + 年度 732（含 62 独有）+ 5 补充覆盖 + 13 边界合成项，共 3382 检查通过；覆盖真实示例、完全相同、前缀及唯一后缀、不重复和不应合并的近似项。核对五份原始 JSON/HTML 的 SHA 前后一致，Git 数据目录差异为零。此脚本可在 Mac 用 `--skip-dotnet` 运行实际 Swift 合成器；本 Linux 无 swiftc，未运行。
- 云端交叉构建 Windows Release win-x64（.NET 8.0.400）通过，0 警告、0 错误；Linux 登录助手的生成物需放到项目原本期望的 Windows 输出路径，不改构建配置。并非 Windows 原生运行。
- `python scripts/test_gallery_long_readers.py` 通过 7 件长文本分页和保持全文的检验（含用户示例）。`test_gallery_pack_guides.py` 在前置图录验证后因已有工作树缺少 `calligraphy-01-00-portrait.jpg` 停止，未宣称整包测试通过。
- Windows 已追加实际普通/全屏简介控件及不重复作品的断言；Mac 已追加真实样例和章节、许可、欣赏、原文/释文不变的 XCTest。Linux 不能运行 WinForms/AppKit；待 Windows 运行 Release、status-once 和 gallery-browser 自测，Mac 执行 swift test、swift build -c release 及图库浏览验收。两端实际原生渲染视觉检查仍待完成，不将文本/交叉构建等同于真机 UI 验收。
- 接收端先保护任何未提交研究数据（严禁 reset/覆盖），只接收桌面源码、测试和本交接。由独立审核确认 diff 不含图录或固件，再按实际使用库验证用户示例、另一条前缀含独有后缀作品、非重复作品、年度补充书法、普通/全屏阅读、欣赏提示和原文。

## 同一 PR 承接已审阅释文研究（2026-12-04）

保留两个来源提交：云端显示修复 `284ae898e628199136b836dfd1d17e6b8ec8a9c1`，Windows 研究快照 `d716eb7dd57bc45949f94544cdb5077679db3edc`。快照为 31 个研究文件（4 修改、27 新增），没有改变显示逻辑或年度资料。原本机研究工作树和未提交资料维持原状。

按既有 `refresh_coverage` 派生方法重算覆盖率、gaps、catalog SHA 和修订日期，核对 24 件书法、26 条新证据 SHA-256 与来源身份、研究状态一致；20 条直接文本匹配，1 条为有记录的日文通行字形转换，2 条为明确标注的中英释意参考，1 条文学参考按公开出处逐字核对（不冒充作品墨迹释文）。3 个参考文本文件在仓库 reference-texts，与档案 sources 引用按精确文件名和 SHA 匹配。本次核验继承上一轮 7486 条已核验证据，新增 26 条；未声称重新取得历史图片或逐一重新访问全部来源。原有 331 条图片核验为历史数据。未把参考记录升格为原作录文。

| 口径 | source_verified | reference_verified | not_available |
| --- | ---: | ---: | ---: |
| 主图录 867 书法 | 519 | 272 | 76 |
| 含年度独有 62 件的 929 书法 | 519 | 334 | 76 |

可读 853 件；76 件继续未核实。24 件与年度选集交集为空；只更新全量书法标准和高清包，年度精选及名画沿用原版本。原文分页 7 篇 26 页、C# 全库合成 3382 项再次通过，不需改变已验收 UI。脚本 `refresh_art_research_delta.py --base-ref 284ae898e628199136b836dfd1d17e6b8ec8a9c1` 只读核对，明确加 `--write` 才生成 coverage。

### 单类别正式素材复用（Windows 执行，云端不重传图片）

`scripts/repackage_art_guide_delta.py` 读取已安装正式全量标准包（PACK.json 清单含 929 件、7162 页、独立 annual-index）和已核验的 HD 可移植目录。只在新输出目录生成新版本；旧包永久不改。先验证旧标准每个文件 SHA，校对受影响的旧 guide 字段与研究基线；对 24 件应用生产 `select_guides` 的文本变化，完整验证 929 行（包括 62 件已安装的年度独有导读），未改的 905 行原样保留。不会用未经验证的 raw 年度数据替代、不会跳过 looking evidence。标准索引与图片均保留原 SHA。可通过 `--new-standard` 和 `--new-standard-sha` 验证已生成的标准 ZIP 而不重建；没有则在新输出目录创建。

高清端重用原 SHA256SUMS 列出的所有素材，核对原 HD 和内置 standard.zip、全量身份、横竖屏标准图 SHA、高清索引页身份及来源哈希；更新外层 catalog edition、必要的说明版本、内置标准 ZIP 与校验清单。禁止把安装时生成且含本机绝对路径的 desktop-originals.json 打入包。不包含新固件、图片不缩放、不重新编码、不传输原图。新 ZIP 全成员重新读取校验，输出 SHA sidecar 与 validation.json。源目录必须是已验证的完整包，不是仅有散图的目录。

用实际 Windows 已核验路径替换占位符：

```powershell
python scripts/repackage_art_guide_delta.py --old-standard "<原正式全量书法标准目录>" --old-hd "<原正式全量书法高清素材目录>" --base-ref 284ae898e628199136b836dfd1d17e6b8ec8a9c1 --category calligraphy --old-version 2026.11.12.1 --version 2026.12.04.1 --expected-changes 24 --expected-works 929 --expected-frames 7162 --output "<全新候选输出目录>"
```

若标准包已生成，只追加 `--new-standard "<原候选ZIP>" --new-standard-sha <已核验SHA256>`；拒绝任何非允许成员或元数据差异。标准和高清命名分别为 AI-bot-gallery-calligraphy-standard-2026.12.04.1.zip / AI-bot-gallery-calligraphy-hd-2026.12.04.1.zip。完成后在独立验收目录走实际生产标准/高清导入器及 SHA 核验，不部署到日用目录，不发布。

云端实际通过 `test_repackage_art_guide_delta.py`：使用真实 24 件研究行与 1 件不变行、50 个合成图像字节成员，验证标准+HD 更新、原图和索引保持、已有标准 ZIP 复用、篡改来源拒绝。本合成测试不冒充真实图片解码或安装。真实 929 件大包仅在具备正式原始素材的 Windows 端实施并验收。

## Independent final review: packaging reproduction

The Windows production importer removes the original embedded `standard.zip` after installing an HD package. The text-only repackage tool now supports that genuine installed layout: it verifies every retained HD member against the historical listing and verifies the separately supplied old standard pack and the entire HD preview/index mapping; it does not claim to have re-hashed the removed original archive. It preserves the historical `-full` edition marker and supports `--new-standard` / `--new-hd` with pinned SHA-256 to verify pre-existing candidate ZIPs without rebuilding. Both the compact synthetic fixture (including the installed layout and corrupted-source rejection) and the actual old 2026.11.12.1 installed inputs plus already-built 2026.12.04.1 standard/HD archives passed on Windows. Their exact SHA-256 values remain unchanged. Coverage now stores the Git LF-normalized catalogue hash, so a Windows CRLF checkout reproduces the committed coverage; source-evidence hashes remain byte-exact. The 24-work/26-source delta, 3,382 display assertions and seven long readers (26 pages) passed again; no catalogue, reader implementation, image assets, installed packages or daily app changed in this tooling-only correction.

An independent Mac-side source review reproduced a fresh Windows-style Git checkout changing archived evidence bytes with core.autocrlf=true. Repository attributes now preserve exact source and reference-text archive bytes (no evidence content or historical Git blob is rewritten). The catalogue remains normal text and its coverage hash is LF-normalized.
