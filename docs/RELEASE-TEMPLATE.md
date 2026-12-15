# Release 说明模板 / Release notes template

每站每版只发布一条产品总页。正式标题使用 `vX.Y.Z 中文变更摘要`，版本号后加一个空格和一行简洁中文说明。以 [GitHub v1.0.56](https://github.com/yaoyouzhong/AI-bot/releases/tag/v1.0.56) 和 [Gitee v1.0.56](https://gitee.com/yaoyouzhong/ai-bot/releases/tag/v1.0.56) 的 `v1.0.56 Windows 设置布局与覆盖升级优化` 为准。标题必须说明改了什么，禁止只写版本号或产品名加版本号。Git 标签仅用 `vX.Y.Z`。

两站均沿用同站 v1.0.56 的结构。顶部「下载」使用程序 / 设备、版本、下载三列表格，按 Windows、Mac、TAB5、ESP8266 排列。区分 TAB5 升级和首次安装。表下列出校验与安装说明链接，逐项匹配同站实际附件，勿照搬示例版本和地址。随后为「本次更新」，各组件用三级标题，分类用加粗文字和项目列表。英文集中在「English」下，顺序和内容与中文一致。恢复已有功能、解决兼容问题均归入「修复」，例如恢复新版 Codex 忙碌会话中追加消息的能力，不能写成新增。

发布前核对两站待发布标题、正文、文件名及链接。公开后分别打开两站实际发布页，复核标题、标签、表格、正文和下载入口。草稿预览不能代替公开核验。

Use the version, one space and a concise Chinese change summary in the title. Follow each site's public v1.0.56 layout. Put the download table first, followed by checksums and installation instructions. Use third-level component headings and bold category labels under both the Chinese updates and English sections. Restored functionality and compatibility fixes belong under Fixes. Verify the actual public pages and download links on both sites.

TAB5 固件的更新标题使用公开简称，例如「TAB5 固件 325」。在下载行同时标明完整镜像版本，例如在 TAB5 行的版本列填写 `0.2.325-ui`，便于核对附件。镜像版本、附件文件名和组件标签均保留完整版本。桌面桥接使用 Windows 和 Mac 实际发布的完整版本。

Use the short TAB5 display version in the update heading, such as “TAB5 firmware 325,” and show the full image version `0.2.325-ui` beside the download links. The image, asset filenames and component tag retain the full version. Show the full published bridge version for each desktop platform.

产品版本沿用独立的 `1.0.x` 版本线。历史显示标题覆盖 `v1.0.0` 至 `v1.0.43`，新发布标签从 `v1.0.44` 起递增。正文更新按实际交付产物分组；未变更组件合并一个「沿用组件（无需更新）」说明。只发固件或只发桥接也使用同一套产品版本。自动晋级会基于已验收候选创建或复用产品总页。历史组件发布页和附件继续保留。

正文先列下载入口，再按实际发布的组件说明更新，英文说明集中放在最后。不同版本只写本次实际交付的内容；历史版本整理保留原有功能、下载链接、来源与验收边界。

给普通用户分享产品总页。一页列齐本次下载，在链接上直接写「Windows 安装器」「Mac 应用」「TAB5 首次安装」或「TAB5 升级」，让用户按手里的设备选择。

<a id="writing-the-change-list"></a>

### 更新明细写法 / Writing the change list

- 对照各平台或组件上一实际公开版本和本次发布的安装包或镜像，逐项核对新增功能、可感知修复和入口变化。
- 按实际产物分组：Windows 安装器、Apple Silicon Mac 应用、TAB5 固件、ESP8266 固件等。共同变化分别写入 Windows 和 Mac 小节，平台专属内容只写到对应产物。每组依实际内容使用 **新增**、**优化**、**修复**、**其他**，没有内容的分类不列出；不凭空补项。每条先说用户会看到什么变化或哪个问题得到修复。
- 公开说明只收录随安装包或固件交付的变化，以及影响用户的必要操作。内部验收边界、模拟缩放、测试过程、日志、测试覆盖和机器特定细节留在 PR、验收报告、构建记录；只有确实影响用户实际使用的已知限制才简短注明，不虚称全部通过。用实际界面名称写最短路径。安装迁移细节放在安装指南，单台电脑上的手动清理、重新固定或临时验收操作留在内部记录。
- 核对中英文覆盖同一组变化和必要说明。公开前审阅最终草稿的渲染结果，逐个检查标题、版本、平台分组及下载入口，修正重复内容。

Compare the packages and firmware images being shipped with the previous public versions. Group by actually delivered artifact. Use only populated **Added**, **Improvements**, **Fixes**, and **Other** categories; explicitly label shared desktop changes and platform-specific changes. List unchanged components together with their published versions and no-update guidance. Describe changes users will notice and give the shortest path for required actions. Keep internal acceptance boundaries, simulated scaling, test process, logs, coverage and machine-specific details in PRs, acceptance reports and build records. Briefly disclose only known limitations that affect actual use; never claim unperformed checks passed. Put migration details in the installation guide and machine-specific cleanup, pinning and test steps in internal records. Cover the same changes in both languages. Review the rendered final draft before publication for versions, headings, platform grouping and download links.

```markdown
## 下载

| 程序 / 设备 | 版本 | 下载 |
| --- | --- | --- |
| Windows 桥接 | X.Y.Z | [安装器](安装器链接) |
| Mac 桥接 · Apple Silicon | X.Y.Z | [应用](应用链接) |
| TAB5 大屏 | 0.2.331-ui | [升级](升级包链接) · [首次安装](首刷包链接) |
| ESP8266 小屏 | X.Y.Z | [刷机包](刷机包链接) |

[Windows 安装器校验](校验链接) · [Mac 校验](校验链接) · [TAB5 固件校验](校验链接) · [ESP8266 固件校验](校验链接)。[安装与升级说明](安装说明链接)

## 本次更新

### Windows 桥接 X.Y.Z

**修复**
- 本次实际修复。

### Mac 桥接 X.Y.Z

**优化**
- 本次实际优化。

### TAB5 固件 331

**新增**
- 本次实际新增。

### ESP8266 小屏 X.Y.Z

**优化**
- 本次实际优化。

## English

### Windows bridge X.Y.Z

**Fixes**
- Describe the Windows fix.

### Mac bridge X.Y.Z

**Improvements**
- Describe the Mac improvement.

### TAB5 firmware 331

**Added**
- Describe the new TAB5 feature.

### ESP8266 firmware X.Y.Z

**Improvements**
- Describe the ESP8266 improvement.

<!-- Preserve actual aibot-product-only / release identity / freeze / manifest markers from automation. -->
```

示例中的组件段落按发布范围增删；不要为凑齐模板虚构其他组件。新产品草稿生成时校验双语非空分类与明显内部验收段落；历史重试保持兼容。下载入口必须对应实际附件，保留必要的校验、兼容、实际用户限制及机器标记（原 product-only、release identity、freeze、manifest 等不得重写或丢失）。自动生成的单组件 Release 采用相同的“下载 → 本次更新 → English”顺序。

Use the same title and section order in future releases. Preserve historical version details and acceptance records separately; public notes disclose only actual user-impacting limits and include only delivered updates, plus one retained-components note. GitHub Draft status remains in place for internal handoffs.
