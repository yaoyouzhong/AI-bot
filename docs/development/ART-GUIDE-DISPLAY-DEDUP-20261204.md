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
