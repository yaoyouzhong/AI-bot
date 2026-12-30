# 发布与上线收尾 / Release closeout

每次上线都执行本清单。发布附件完成不等于上线收尾完成；记录各项结果及未完成原因，不把候选、模拟或构建通过写成真机验收。

开发、双平台交接和候选验收统一遵循 [Windows / Mac 开发发布流程](DESKTOP-DEVELOPMENT-RELEASE.md)。双平台构建锁定同一源码 SHA；每次仅一个发布负责人。[发布自动化](RELEASE-AUTOMATION.md)负责冻结候选、绑定验收、晋级原包与下载元数据收尾。标签事件不构建，同一原包不因上传或收尾重新验收；变化范围之外的有效证据直接复用。

## 冻结前逐项核对

发布负责人在原发布事项登记上一公开标签、拟冻结提交及 tree。先从两端原会话回执、交接文档、已验收任务、隔离补丁和未合入分支列出本轮事项，再与最终差异双向核对。不能只从拟发布分支反推已完成事项。

| 事项及平台 | 验收证据或补丁摘要 | 结论 | 最终实现、替代证据或延期依据 | 中英文说明对应条目 |
| --- | --- | --- | --- | --- |
| 每个独立场景一行 | 来源提交、测试或真机回执 | 已包含 / 已替代 / 明确延期 | 填写下列依据 | 用户可见变化逐条对应，内部事项注明原因 |

- **已包含**。用 `git rev-parse HEAD HEAD^{tree}` 和 `git diff <上一公开标签> HEAD -- <路径>` 比对最终实现和回归用例。独立补丁核对文件内容和摘要。仅有提交祖先关系不足以证明修复未被撤销。
- **已替代**。列出替代提交及同一场景复验结果，避免重复套补丁。
- **明确延期**。记录决定人、原因和后续事项。单独测试、放在其他工作树或未进分支都不能作为延期决定。

清单有空行未判定、缺证据或存在未解释的已完成修复时，先补齐或解决范围冲突，再冻结。提交或 tree 变化后重核受影响的行。按最终 diff 和验收证据逐条生成双语说明，逐项核对入口、行为和限制，反查每条说明均已交付。不得把历史样本写成整日总量，也不得把未验证目标写成实测结果。

## 发布与收尾步骤

1. 明确本次组件、平台、版本、远端与提交，核对已有授权。未变更的平台保留已发布版本；Windows 与 Mac 可独立交付。
   电脑端标签发布前，将 `release-manifest.json` 中的 `components.bridge.desktopPlatform` 设为本次范围：`windows`、`macos` 或 `all`。缺省为 `all`；此项应随每次发布重新核对。自动候选只构建指定平台，单平台发布不重建另一平台。
2. 核对源码身份、必要回归、安装及真实设备验收。保留已验收包的字节，不为文档或发布流程修改重复打包。
   - 按[更新明细写法](RELEASE-TEMPLATE.md#writing-the-change-list)对照各组件上一实际公开版本及本次原包，写清用户可感知的变化和新入口，核对中英文内容一致；非用户价值的验收边界、测试过程/日志/覆盖/模拟缩放记录保留在 PR、验收和构建记录，公开仅简短注明实际使用限制。
   - 分别对照两站 v1.0.56 公开页，确认每站只有一条正式发布。标题须为 `vX.Y.Z 中文变更摘要`，禁止仅写版本号或产品名加版本号。核对下载表、校验和安装链接、本次更新及英文对应部分。旧功能恢复或兼容性修复不得列为新增。核对总页下载、组件版本和适用平台，确认更新器可从总页识别本次交付的包。
3. 校验包格式、首刷与升级区别、兼容别名、许可证和 SHA-256。先用 `promote` 或 `promote-set` 上传草稿并核对服务器摘要。发布负责人预览实际草稿的渲染结果，核对标题、版本、平台分组、附件和下载入口，修正后在既有授权内公开同一草稿。把本次审阅结果记入发布记录。一旦公开，保留原附件。
4. 公开后从 GitHub 和 Gitee 实际发布页读回标题、正文层级和下载入口，逐个检查链接，不用草稿替代。按[统一 Release 模板](RELEASE-TEMPLATE.md)核对标题、中英文说明、组件版本、Assets 和校验文件是否覆盖所有实际交付的组件。核对已发布桥接能从正式发布列表按平台获取安装包，并按组件获取固件升级包。刷新 `download-catalog.json`，运行 `download_catalog.py sync`，按实际公开正文运行 `homepage_release.py sync --tag <本次产品tag>` 和同参数 `check`，最后 `download_catalog.py check`。自动 closeout 执行这一顺序，同步中英文主页最新摘要和完整下载中心。Windows、Mac、ESP8266、TAB5 和图库按实际附件分别取版本。
   - Windows 桥接发布后，用 SHA-256 与公开附件一致的正式安装包更新日常使用的 Windows 本机。设备验收期间若临时切换了日常桥接，验收结束后用正式包恢复，并执行同一核验。
   - 确认本机 `/status` 返回新鲜状态，并核对提供该响应的实际进程路径。桥接组件版本和构建提交须匹配候选清单，程序文件 SHA-256 须匹配已验收原包中的对应文件。确认 Windows 登录计划任务已启用且指向同一正式构建。记录发布标签、安装包 SHA-256、运行和登录启动核验结果。任一项未通过或待验证时，本机切换仍待完成。
5. 全面复核 **GitHub 与 Gitee 各自的中英文公开主页**、最新摘要、项目介绍、功能说明、安装手册、安装说明、更新步骤及组件版本页，更新本次变化。保留正确的兼容性下限和历史验收记录。Gitee 最新发布仅上传必要程序/首刷/升级原包及 SHA256SUMS，不上传图库大包、不重建未变组件；执行 `python scripts/download_catalog.py verify-gitee`，核对其稳定 tag、附件名及摘要与 GitHub catalog 一致。自动 Git 源码归档不是上传附件；历史 release 不因此删除。
   - 每站每语言分别回填：页面 URL、摘要/各实际版本/下载链接、功能、安装及升级文档核对结果（修改/准确复用/失败/待验）、源提交和证据。不能用只有下载表通过代表首页内容完整。
   - 收尾记录须列媒体 URL 与版本/场景、是否受实际变化影响、更新或复用理由、来源/许可/摘要、公开访客截图显示及视频实际起播结果、验证时间及剩余边界。网络 TLS、访问限制或无法起播标记待验，不写已通过。
6. 按实际变化评估截图和宣传视频（含封面与可复现工程）。小幅更新且旧素材仍准确时，登记“已有无需修改”并复用，不要求每次重新截图或编码。界面、操作路径或功能表达发生实质变化、旧素材会误导用户时，仅更新受影响部分；以当前实际组件或隔离原生控件录制，检查文字、点击路径、版本及音画，标明演示数据与实拍边界，登记来源、许可及媒体 SHA-256。复用素材保留原来源与摘要，不写成新媒体已更新。
   - 主页宣传片介绍整个项目：共有功能对照两种硬件，TAB5 独有功能单独介绍；画面、文字和设备排列一致，封面不带具体版本号。中英文文案同步，历史更新放入更新日志。
   - 宣传视频的现有展示顺序已由用户优化确认，作为后续维护基线。只替换受影响的页面或镜头，或按需增加内容；新增内容保持既有段落的相对顺序。未经用户另行明确要求，不大幅改版、重排顺序或整片重做。仅为输出更新文件而重新编码，不视为获准重设计视频。
   - 每次发布收尾都以未登录访客身份打开中英文公开主页，确认宣传视频渲染为内嵌播放器，并在两站各自的中英文页面点击播放、看时间轴前进。GitHub 视频附件 URL 单独占一个段落；封面链接和 MP4 下载不能替代播放器。新增或改动视频或播放入口时，另验暂停、拖动、重播、独立观看与原版 MP4 下载；HTTP 200 不等同播放成功。未变更时仅复验本次播放起步，不重复整套验收。
7. 运行公开内容与许可检查、文档链接检查和 `git diff --check`；核验公开主页、安装说明、媒体及实际下载入口。大文件优先比对本地完整哈希、服务器 digest、HEAD 和小 Range；不把抽查称为远端完整下载校验。
   - 高清图库后续发布默认在本地生成分段，并在上传前验证各段 SHA-256、合并后的完整包 SHA-256 和导入；上传后核对服务器报告的大小、摘要及公开链接。例行发布不再为校验而重新下载整套高清包；下载工具、协议或网络路径发生变化时，按受影响范围另做下载与续传验证。
8. 记录正式发布地址、提交、附件摘要、验证和剩余限制。按 [本地工作区保留与清理](WORKSPACE-RETENTION.md) 提取长期验收证据，核实公开附件可下载后清理本地重复包，并核对项目占用及需继续保留的例外。以上项目均有完成证据后交付。

Every release follows this checklist: confirm scope and authorization; preserve accepted bytes; validate source, tests, installation and hardware separately; publish verified assets; synchronize affected bilingual descriptions and download/install instructions; and verify public pages and downloads. Minor changes may retain accurate screenshots, video, covers and media source projects. Replace only material made misleading by changed interfaces, workflows or feature claims, registering new provenance, licenses and hashes. Record reuse without claiming new media was produced. An unchanged platform retains its published version; upload alone does not complete closeout.

Before publishing, the release owner compares the notes with the previous public versions and the accepted packages, then reviews the rendered draft against the [release template](RELEASE-TEMPLATE.md#writing-the-change-list). Check headings, versions, platform grouping, assets and download links in the draft. Record the review and publish the same draft under the existing authorization.

After a Windows bridge release, update the daily-use Windows machine with the official installer whose SHA-256 matches the public asset. Restore the official package and repeat these checks after hardware acceptance that temporarily replaced the daily-use bridge. Confirm that local `/status` returns fresh data and identify the executable path of the process serving it. Match the bridge component version and build commit to the candidate manifest and the program file SHA-256 to the corresponding file in the accepted package. Confirm that the Windows logon task is enabled and targets the same official build. Record the release tag, installer SHA-256, and both verification results. Leave the local rollout open if any check fails or is pending.

After verification, follow the [workspace retention policy](WORKSPACE-RETENTION.md) to retain essential acceptance records and review local copies, exceptions and storage use.

For future HD galleries, split locally and verify every part, the reconstructed archive SHA-256, and import before upload. After upload, check server-reported sizes and digests and public links; do not routinely redownload complete HD archives just for verification. Test actual download and resume paths when the tools, protocol, or network path changes.

Homepage video covers the whole project: compare shared hardware features, present TAB5-only features separately, match captions and device order, and omit version numbers from covers. After each release, open the Chinese and English public homepages on both GitHub and Gitee while signed out; verify feature, install and upgrade text, actual downloads, screenshots and each embedded player advancing. Record page/media links, updated or accurate-reuse decisions, provenance, checks and any blocked TLS/playback or unresolved items. Run the read-only Gitee mirror inventory/checksum check; it does not establish full asset bytes or playback. Put the GitHub video attachment URL in its own paragraph; a linked cover or MP4 download does not replace the player. When the video or playback integration changes, also verify pause, seek, replay, the separate watch page, and the original MP4 download. Synchronize affected bilingual copy.

Preserve the existing user-approved presentation order and overall video structure. Future updates replace only affected pages or shots, or add needed content while retaining the relative order of existing sections. Major redesign, reordering or a complete remake requires a separate explicit user instruction. Re-encoding an updated file does not authorize redesign.
