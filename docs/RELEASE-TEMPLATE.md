# Release 说明模板 / Release notes template

每次产品发布在 Releases 里只有一条产品总页。标题尽量简短，使用「版本号 + 主要变化关键词」，便于仓库主页右侧 Releases 栏显示，例如 `v1.0.53 双语·Mac内存修复`；不要堆砌完整句子或内部候选代号。组件实际版本写在正文，历史 `AI-bot vX.Y.Z` 标题继续兼容。图库单独使用 `AI-bot Gallery YYYY.N`。内部交接保留 Draft 状态。

Keep the product title short: version number followed by the main user-facing changes, so it fits the repository's Releases sidebar. Preserve the exact version; historical `AI-bot vX.Y.Z` titles remain compatible. Set the reviewed title with `gh release edit <product-tag> --title '<short title>'`; promotion retries preserve a compatible descriptive title rather than renaming it. This changes only release metadata, not packages or source tags.

TAB5 固件的更新标题使用公开简称，例如「TAB5 固件 325」。在下载行同时标明完整镜像版本，例如「TAB5 固件 325（镜像版本 `0.2.325-ui`）」，便于核对附件。镜像版本、附件文件名和组件标签均保留完整版本。桌面桥接使用 Windows 和 Mac 实际发布的完整版本。

Use the short TAB5 display version in the update heading, such as “TAB5 firmware 325,” and show the full image version `0.2.325-ui` beside the download links. The image, asset filenames and component tag retain the full version. Show the full published bridge version for each desktop platform.

产品版本沿用独立的 `1.0.x` 版本线。历史显示标题覆盖 `v1.0.0` 至 `v1.0.43`，新发布标签从 `v1.0.44` 起递增。正文仅列出本次实际交付的组件和各自版本。只发固件或只发桥接也使用同一套产品版本。自动晋级会基于已验收候选创建或复用产品总页。历史组件发布页和附件继续保留。

正文先列下载入口，再按实际发布的组件说明更新，英文说明集中放在最后。不同版本只写本次实际交付的内容；历史版本整理保留原有功能、下载链接、来源与验收边界。

给普通用户分享产品总页。一页列齐本次下载，在链接上直接写「Windows 安装器」「Mac 应用」「TAB5 首次安装」或「TAB5 升级」，让用户按手里的设备选择。

<a id="writing-the-change-list"></a>

### 更新明细写法 / Writing the change list

- 对照各平台或组件上一实际公开版本和本次发布的安装包或镜像，逐项核对新增功能、可感知修复和入口变化。
- 按组件分组。桌面共同变化写一次，平台专属变化分别放在 Windows 或 Apple Silicon Mac 下。每条先说用户会看到什么变化或哪个问题得到修复。
- 公开说明只收录随安装包或固件交付的变化，以及影响用户的必要操作。用实际界面名称写最短路径。安装迁移细节放在安装指南，单台电脑上的手动清理、重新固定或临时验收操作留在内部记录。
- 核对中英文覆盖同一组变化和必要说明。公开前审阅最终草稿的渲染结果，逐个检查标题、版本、平台分组及下载入口，修正重复内容。

Compare the packages and firmware images being shipped with the previous public versions. Group changes by component, list shared desktop changes once, and put platform-specific changes under Windows or Apple Silicon Mac. Describe changes users will notice and give the shortest path for required actions. Put migration details in the installation guide and machine-specific cleanup, pinning and test steps in internal records. Cover the same changes in both languages. Review the rendered final draft before publication for versions, headings, platform grouping and download links.

```markdown
## 下载

从本页 Assets 或[下载中心](下载中心链接)获取本次安装包。[首次安装图文](安装指南链接)

- TAB5 固件 325（镜像版本 `0.2.325-ui`） · [首次安装](首刷包链接) · [固件升级](升级包链接)

## 桌面桥接 X.Y.Z

- 本次实际更新。

## TAB5 固件 325

- 本次实际更新。

## 图库 YYYY.N

- 本次实际更新及下载／导入说明。

## English

English download and release notes for the same published components.
```

示例中的组件段落按发布范围增删；不要为凑齐模板虚构其他组件。下载入口必须对应实际附件，保留必要的校验、兼容与验收说明。自动生成的单组件 Release 采用相同的“下载 → 组件更新 → English”顺序。

Use the same title and section order in future releases. Preserve historical version details and acceptance limits; include only components actually delivered. GitHub Draft status remains in place for internal handoffs.
