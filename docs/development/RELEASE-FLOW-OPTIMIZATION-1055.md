# v1.0.54 / v1.0.55 发布流程复盘与优化交接

2026-12-10，云端独立开发；范围是发布工具及文档，不是产品功能变更，不发布、不合并、不更新历史 Release。来源为已合入的 #126、#130、#131、#132 和 GitHub/Gitee 正式发布元数据；首页实际内容修复由 #133 独立完成，本分支不改 README 正文。

## 实测历史耗时（不是节省预测）

GitHub Actions API 的 createdAt 到 updatedAt（含排队及运行）；Windows/Mac 是 jobs 的 started_at 到 completed_at。两端并行而不是相加的关键路径。

| 阶段 | CI run ID | 总耗时 | Windows | Mac |
| --- | --- | ---: | ---: | ---: |
| #124 产品源码 PR | 48444930513 | 10m57s | 5m21s | 10m31s |
| #126 v1.0.54 登记 PR | 48448817898 | 11m25s | 5m35s | 11m02s |
| #126 合入 main 后 | 48450432886 | 10m39s | 5m34s | 10m21s |
| #129 产品源码 PR | 48497636264 | 9m29s | 4m33s | 9m06s |
| #130 v1.0.55 登记 PR | 48499577506 | 14m49s | 5m30s | 14m24s |
| #130 合入 main 后 | 48501841347 | 13m04s | 5m13s | 12m39s |
| #131 时间夹具修复 PR | 48503629194 | 7m28s | （单端涉及） | （不计） |
| #132 v1.0.55 收尾 PR | 48509560692 | 1m02s | skipped | skipped |

- [#126](https://github.com/yaoyouzhong/AI-bot/pull/126) 只登记 0.6.45 / TAB5 329 与双语日志；[已公开 v1.0.54](https://github.com/yaoyouzhong/AI-bot/releases/tag/v1.0.54) 02:37:47 UTC。Windows 安装器上传 01:47:39–01:47:54、Mac 02:16:13–02:16:31、TAB5 对应源码 02:18:30–02:18:44。
- [#130](https://github.com/yaoyouzhong/AI-bot/pull/130) 只登记双端 0.6.46 和双语日志，未变 TAB5、ESP8266 和图库。Windows 实际 public self-test 发现固定 9 月 10 日兑换时间过 90 日窗口；[#131](https://github.com/yaoyouzhong/AI-bot/pull/131) 用真实 UTC 的相对夹具，并单测固定观察时刻的 90 日和未来边界。没有改时钟、生产逻辑或屏蔽失败。最终冻结为 6bcd56454ed1148193be4071e1e4c3e743db2c24。
- [已公开 v1.0.55](https://github.com/yaoyouzhong/AI-bot/releases/tag/v1.0.55) 08:56:09 UTC，Mac 08:36:54–08:37:10、Windows 08:53:13–08:53:29、摘要 08:55:45。两端原包直传同一草稿；GitHub 附件只有两份程序及摘要，Gitee 最新镜像 08:58 UTC 包含两端程序、TAB5 首刷/OTA、ESP8266 刷机和总摘要。
- 上述时间为 API 真实事件，不能把发布间隔说成编译耗时，也不能把原有约 22m04s（v1.0.54）/27m53s（v1.0.55）登记两轮 CI 全部算作实测节省。云端未执行新 Windows/Mac 原生包计时。后续记录新流程的 scope/CI wall time、源树复制、publish/Swift、签名、安装器编译、解包自测、上传及线上审核，和此表同口径比较。

## 核心修改

1. **精确登记 CI**：仅明确版本文件、两处精确版本镜像和双语日志的单次新版本段落允许；普通文件模式不变、版本递增、日志历史原字节不动、中英文日期一致。PR 用实际 synthetic merge tree，push 用实际目标树，严格要求 base 为第一父提交。查 GitHub 同一仓库 ci.yml 的最新 code PR run；真实两父及 tree SHA 必须与已合并祖先一致，成功且最近 24h，changes/tooling/所需 native job/alignment-check 必须成功。最多查五个受保护节点，仅跨字节证明的登记节点（无其他更改），不能跨任意 docs、脚本、工作流、源码或失败节点。没有证据或 API 不通时恢复正常对应 CI；ESP8266 版本编译入镜像仍正常构建。main push 还需核对登记 PR 自身已通过的精确保护检查：若它实际执行过所需 native jobs，可直接复用更强的新树回执，否则只有其 protected check 通过且严格登记时才向前查祖先。失败或缺失登记 PR 不复用。tooling 和 PR 必需 alignment-check 始终运行，原编辑事件 exact-merge reuse 不变。版本及日志也作为嵌入资源，最终原生包仍要构建和自测。
   - 以真实提交回放：#129 合入 tree `301a3722a63386821d3ff2057663e2a8c2398481` 与 synthetic merge `14139aa492de8f61b29cbb6093eba8a0fba2f507` tree 相同，run 48497636264 所需 jobs 成功。新 scope 对 #130 输出 windows=false、macos=false、tools=true。对 #126，#124 与登记间的 #125 修改 CI workflow，#122 修改发布工具，不能跨过它们复用旧 native jobs，因此登记 PR windows=true、macos=true（有意保守）。#126/PUSH 同一实际合并树的登记 PR run 48448817898 通过，复用 windows=false、macos=false、tools=true；#130/PUSH 同理复用登记 PR run 48499577506，若未来登记 PR 两端已跳过则回查受保护祖先。真实 CI 未重新触发；这是四次实际入口决策回放，不是新耗时测量。
2. **Windows**：package worker 只调用验证器的 `-SnapshotOnly`，独立验证器默认仍原样编译和自测。源树/内容/许可/版本/工具核对不变，publish 一次，在最终 staging 内容的 ZIP 解包中做唯一 public self-test 和 flash tool test；清单验证强化为完整集合+SHA-256，而非仅核对列出的文件。真实 installer 编译、短路径 byte-copy、固定 compiler/runtime/TightVNC 摘要和签名、编译后的 SELFTEST/CHECKONLY、正式包升级及 rollback 验收均保留。新增直接发布 `-InstallerOnly`：只输出安装器+sidecar 与内部 FILES/SOURCE_FILES 清单，临时测试 ZIP 随 scratch 清理，不生成额外 desktop source ZIP。已有 assemble/seal 候选合同仍用默认完整输出，不以该选项绕过冻结或验收。
3. **Mac**：在固定签名预检通过后，实时查询同一 SHA/严格登记祖先受保护完整 Mac CI；有证据才复用 Swift tests，否则照常本地 swift test。终态 native build、固定 signer、原始 Info.plist、arm64、解包清单/哈希、strict deep codesign、离线 flash tool test 不变。证书与钥匙串仍只读早期 preflight；必要时正常用户解锁，不记录密码、不改变系统信任、不使用 ad-hoc 代替固定签名。
4. **收尾**：从实际已公开 Release 正文与下载 catalog 生成双语 README 顶部精确可替换的最新产品块（原历史/图片/说明不动），按实际分类取代表条目；拒绝旧版覆盖新版、草稿、预发布、缺双语/缺更新条目。closeout 本地模式和 PR 模式都 sync/check；download_catalog check 强制新版 managed block 的 tag、链接、真实平台版本，已有 #133 的 .55 人工修复作为唯一迁移例外。新增只读 verify-gitee 检查最新稳定 tag、必须五份原包 + 总 SHA256SUMS，忽略 Gitee 自动 Git 源归档，无需图库大包；不删除历史 release；服务器实际内容未全量下载时只称元数据匹配。同步两站中英文主页、安装升级说明、媒体展示/播放仍需发布负责人逐项验证。
5. **兼容**：15 个已公开 v0.6.21–v0.6.35 历史 tag 的精确 mapped v1.0.29–v1.0.43 描述性标题；draft/identity/tag/prerelease 门禁未改。Release 模板按产物分组、非空新增/优化/修复/其他，未变组件合并列明，保留机器标记、下载、实际用户使用限制；非用户价值的测试过程/内部验收边界保留 PR 与回执。v1.0.56 起自动生成验证显式双语对应非空分类及明确内部验收段落，历史重试兼容。完整自动草稿渲染改为强制新版全部产物结构和从真实 catalog 自动生成沿用组件行另行做，不改历史发布正文。
6. **TAB5 对应源码**：[公开基线记录](TAB5-SOURCE.md)实际下载且核对全部 1159 个成员。未来不重复完整源码 ZIP 仅在公开重建完整输入通过之后采用；本轮不撤掉现有对应源码要求。下一次固件版本须做公开材料独立回放、补齐生成器/输入 SHA/SDK/config/patch/licenses 与实际 build-tree 对照，未证明继续附必要源码。

## 分平台交接和验收（尚待原生）

- 云端：负责这次 PR 的源码、回归与提交来源；完整原 CI tooling 命令、版本、公有来源、TAB5-279 归档、目录检查、差异检查及新增回归已通过（Windows 原生专属测试按既有平台条件跳过四项）；真实 Gitee v1.0.55 五份附件名和公开 SHA256SUMS 与 catalog 一致，未声称全包下载。没有 Win/macOS 原生 OS、安装器签名钥匙串或真实硬件，不能声明原生 package、安装、rollback、媒体播放通过。
- Windows 接收端：在相同候选 SHA 独立 checkout，先 `powershell -NoProfile -File scripts/package_windows_local.ps1 -PreflightOnly`；直接上传路径使用 `-InstallerOnly -OutputDirectory <新目录>`，既有冻结候选用默认输出。记录单次 publish、依赖固定摘要/签名、真实安装器 SELFTEST 与环境检测、ZIP 解包完整 manifest（本次历史接受为 112 项，不硬编码未来数量）、public/flash self-tests 均通过；匹配 installer SHA 与实际安装的机器 payload，覆盖升级、失败回滚、设置/图库保留和恢复。负例：缺/多/改文件、依赖签名失败、public test 失败都不得成功。比较原、现各阶段实际计时，不运行生产旧程序的退出信号或做未获授权安装。
- Mac 接收端：同一 SHA，正常 fixed 模式前置 `bash scripts/package_macos.sh --preflight-only <新目录>`；签名状态阻塞则正常授权桌面会话解锁一次后复查。正常入口核对 `MAC_SWIFT_TEST_CI_REUSED` 或实际 Swift tests，两种都必须真实 release build、固定签名/严格验签、Info.plist/arm64、解包文件和 SHA、flash self-test；实际安装/启动及覆盖升级单独验收。代替 Swift tests 的回执不得代替实际 native build 或用户接受。记录各阶段计时。
- 发布负责人：两端仅在各自原生验收确认后并行直传同一草稿，各自原包/摘要与固定候选 SHA 一致；未变平台不构建、不重复上传 GitHub。合并清单、核对唯一草稿全部附件后单负责人公开，Gitee 复用原包仅上传最新必要程序固件，随后运行 `python scripts/download_catalog.py verify-gitee`；不上传图库大文件。之后同步两站中英文主页、版本/功能/安装升级指南，视频截图复用/更新有明确记录，逐实际公开页面验证；播放/网络阻断记待验。
- 下游接收端按统一交接准则将实际原生、真实设备和公开页面验收结果回填，并对本 PR 给出结论。未测/阻断项目保持未完成；本轮候选未发布。
