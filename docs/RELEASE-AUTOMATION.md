# 发布自动化 / Release automation


### 发布登记证据复用和原生包优化

见 [v1.0.54/55 实际耗时与原生交接](development/RELEASE-FLOW-OPTIMIZATION-1055.md)。严格的版本登记可复用同一已验源码树的最近有效 CI；仅限明确版本字段及双语日志的提交，保留 tooling 与 alignment-check，缺失证据、混合变更或过期自动恢复对应 CI。最终 native 包仍实际构建和验证，不能用普通 CI 二进制替代。Windows 直接发布路径新增 `-InstallerOnly`（保留内部清单；已有候选 assemble 仍用默认完整产物），Mac 仅在实时 exact-tree receipt 通过时复用 Swift tests，不改变签名要求。各端先只读前置检查再并行构建与直传同一草稿，正式发布仍由唯一发布人控制。收尾先同步 catalog，再按当次公开正文与实际公开组件版本生成双语主页最新摘要；查阅 [完整收尾清单](RELEASE-CHECKLIST.md)。Gitee 发布后执行只读 `python scripts/download_catalog.py verify-gitee`，媒体与安装说明仍单独核验。


### 用户明确授权延期验收

通常仍须完成候选要求的全部验收。若用户明确授权特定候选在个别验收前发布，可用 `record --result deferred --evidence <授权记录> --reason <延期原因>` 将该项记录在本地验收文件，再在 `promote` 或 `promote-set` 显式加 `--allow-deferred`。延期项仍显示为待验收，不会改记为通过；缺失、失败或没有授权依据和原因的项目仍阻止发布。含延期项时验收文件保留在内部，不放入公开附件；候选身份与文件摘要仍逐项校验。用户授权只覆盖其明确同意的候选和范围。

发布负责人执行本页命令，用户无需手工搬运文件或逐阶段确认。同一次明确的发布指令覆盖其范围内的提交、推送、标签、上传、公开发布与收尾；命令的 `--execute --publish` 表示执行这个已有授权，不另设第二轮审批。没有发布授权时只准备候选和运行预检。

四项交付是 Windows 桥接、Mac 桥接、ESP8266 和 TAB5；使用桥接、ESP8266、TAB5 三条版本线。未变化的组件不重新编号、不构建、不刷机。

## 自动协调与 Work 交接（独立工具候选）

[协调器、原生请求/回执合同、Gitee adapter及实际待验](development/RELEASE-COORDINATOR.md)：一份被冻结的计划，明确授权范围，正常准备/真实回执自动消费；Gitee、主页媒体收尾不阻断公开。

## 正式候选快速晋级（opt-in）

先登记最终版本并在实际 GitHub PR head 预构建正式原包；从用户验收的原件直接晋级，不再在确认后创建新的组件版本。参见[快速晋级合同、计时与边界](development/RELEASE-FASTPATH-1057.md)。仅带 `fastPath` 的 release-set plan 使用额外门禁；TAB5 独立工程暂沿用既有完整流程。确认后公开下载 ≤5 分钟是有条件目标，不是冷构建保证。确认时间、首次请求时间及收尾分别如实记录。

## 1. 固定范围，取得候选

用户未指定组件时，「发布版本」覆盖所有待发布更新。开始时运行 `python scripts/release_pipeline.py scope --online`，逐项核对 Windows、Mac、ESP8266 和 TAB5 的公开版本、待发版本及本地 TAB5 候选。发现未登记版本的功能改动时，先确认归属并登记版本；有待发组件缺候选或验收时，把缺项写进同一发布计划。

先完成版本声明和最终中英文更新日志，再选定源码 SHA。优先查找已有候选：同源码、同文件哈希、原生构建与检查记录完整时直接使用。普通代码 CI 的编译输出不是完整发布包，不冒充可晋级候选。

需要新候选时，在干净的指定提交上运行 `candidate.yml`；选择 `bridge`、`esp8266` 或一次构建两者的 `bundle`，桥接平台选 `all`、`windows` 或 `macos`。双平台包从同一 SHA 在各自操作系统构建。候选流程在原生打包成功后登记文件来源，汇集时拒绝混合源码或变化的文件，输出：

- `release-candidate-bridge`：所选 Windows/Mac 包、审计材料及冻结清单。
- `release-candidate-esp8266`：ESP8266 包、审计材料及冻结清单。

`CANDIDATE.json` 的 `candidateId` 绑定源码、组件、平台、文件大小、SHA-256、说明及必要验收项；候选目录不再修改。下载并归档 Actions artifacts，记录批次 ID。重复装配同一候选可直接复用，不重建产品。

桌面两端并行构建并验收。发布负责人下载一份封存归档，向验收端提供同一批次 ID、源码 SHA、候选 ID 和对应安装包摘要。只负责 Mac 实机验收时，从该批次下载 `candidate-macos-arm64`，核对 ZIP 的大小、SHA-256 和内嵌源码与封存清单一致即可。验收端已有匹配原包时直接复用，完整源码和其他平台附件由发布负责人归档。

首次启用本流程后，新的候选源码应包含新版标签工作流。GitHub 的标签事件读取被打标签提交中的工作流；仅更新 main 不能改变旧提交的行为。脚本拒绝给仍带旧构建流程的历史源码创建新标签，避免意外重建；已存在且来源正确的正式标签仍可核对，不追溯重发历史版本。

### 本地正式产品发布的固定顺序

1. **先定唯一发布端，再启动构建/传输。** 当前 v1.0.51 实际成功的发布端是 Mac；云端上传域 401 的平台根因仍未知，不将 REST 成功当作上传权限。发布端在干净候选 checkout 执行 `python scripts/native_release_preflight.py native-probe --repo . --source <完整SHA> --platform macos --publisher --repository yaoyouzhong/AI-bot`（Mac 正式构建先设 `AIBOT_MAC_SIGN_MODE=fixed`；其他端替换真实 platform）。保存脱敏 JSON 至 checkout 之外的发布证据目录。实际 Git identity、隔离读写、官方 `gh api user` 与仓库 push 权限均须确认；不能保证 upload host。缺提交身份由发布端正常配置本人真实身份，缺权限则走正常登录或指定已有授权的发布端。不要提前创建测试 Release。将回执的实际 platform/account 记入本次既有 release-set plan 的 `"publisher":{"platform":"macos","account":"<实际登录账号>"}`，不存凭据。新手工计划须选择此字段；旧计划及 Actions 晋级仍兼容。真正 `promote-set --execute` 会复查已指定平台与官方账户/仓库，不一致在任何远程修改之前停止。
2. **实际原生入口启动门禁。** 两端均将已定完整候选 SHA 作为任务环境变量 `AIBOT_RELEASE_SOURCE`（CI 沿用 GITHUB_SHA）。同一候选 SHA 的 Windows `package_windows_local.ps1` 和 Mac `package_macos.sh` 自动运行 native-probe，记录干净 SHA、实际平台及读写回执。Windows 自动核对路径预算与官方 TightVNC 固定依赖；Mac 正式固定签名在 Swift test/build 前自动核对锁定状态和指定证书的公开身份元数据，独立 `build_macos_app.sh` 同样前置检查。对于已明确选定的固定本机自签名证书，可额外配置该证书的公开 SHA-256 `AIBOT_MAC_SIGN_LOCAL_CERT_SHA256`，仅在 SHA-1 固定指纹和 SHA-256 同时匹配、证书有效期内、subject/issuer 相同且系统身份唯一报告 NOT_TRUSTED 时确认本机签名身份可用，不改变系统信任；仍需实际固定签名、严格验签，不能据此声称公证或 Gatekeeper 通过。无该显式配置或其他身份错误保持停止。退出 75 表示固定签名状态不可用（没有开始耗时 Swift 工作）；用正常已授权的 Mac 桌面签名会话复查或暂缓，不自动解锁钥匙串、切换证书、读取私钥或降级。状态通过不等于实际签名/权限通过；CI 的既有非固定签名候选不算正式固定签名验收。正式入口可使用 `powershell -NoProfile -File scripts/package_windows_local.ps1 -PreflightOnly` 与已设 fixed 的 `bash scripts/package_macos.sh --preflight-only <计划新输出目录>` 先运行完全相同的前置链路；成功以进程退出 0、对应 LOCAL_WINDOWS_PREFLIGHT_OK / MAC_PACKAGE_PREFLIGHT_OK（含源码 SHA）及 scratch 清理结束为准，不创建发布包。正常打包在同一个 worker 中自动直接消费当次预检成功并继续 build，不再另跑一套协调程序或用旧回执跳过新检查；单独预检只用于提前发现阻塞及轻量验收。
3. **证据与原包一次交付。** 上述原生构建和 TAB5 原证据审核并行，使用 `metadata-scope --repo . --base <上次实际源SHA> --head <候选SHA>` 的明确元数据白名单辅助判断可复用路径；资源、未知文档、嵌入 changelog、工具及许可须审查。真实 Windows 安装/UAC 前由对应原生验收人在实际目标机、安装前针对当前已安装版本的可信原包运行 `machine-diagnostic --root <实际machine目录> --manifest <当前版本原包FILES.sha256> --manifest-sha256 <外部核验的清单SHA>`（安装后针对已验候选自己的清单复查，不能用新版本清单判断合法的旧版本文件）；只读盘点，失败先停止核对，原安装的严格保护、真实权限和身份检查照常。无可信清单时不能声称通过；首装无既有 machine 目录记录不适用。每端实际成功后 `stamp` 一次；其 `files` 清单就是传输清单，或使用从真实验收原件生成的平面 bytes/SHA256 JSON。选定发布端/实际接收目录先运行 `transfer --manifest <可信stamp或manifest.json> --target <真实目录>`；只发送缺失项，保留 mismatch 待核对，不覆盖。优先直接到已选发布端/唯一汇集目录，避免先云端后 Mac 的全量重复传输。接收端再次校验；`assemble --require-stamps` 自动以选中资产及其 sidecar 的真实 stamp 做同一传输校验，不混入不同源码。根据旧证据和实际包 `record`，不跳过未覆盖路径。
4. **同一草稿晋级和收尾。** 既有 `promote-set` 先验证候选/验收/范围，再在明确发布授权下创建或恢复同一草稿。第一个最小缺失的真实正式资产是唯一实际上传探针；401/403 停止、保留同一草稿和已成功验收原件/服务端摘要。只在正常授权新发布端上复查身份并更新同一 plan 的 publisher 选择，再只传未具备的原件并续传同一草稿（不得通过测试 Release 验证权限）。服务器所有摘要通过后才公开；收尾前验证 Git 身份、走既有下载/主页检查。不重编已封存原件，也不重做已绑定验收。

详细实际耗时与失败回执见 [v1.0.51 复盘](development/RELEASE-1051-RETROSPECTIVE-20261204.md)。这些读取和本地校验不等于授权安装、上传、发布或修改安全配置；这些操作仍分别受已有授权限制。

本地已有原生候选可用 `stamp`、`assemble --require-stamps` 汇集；仅在原生构建和回归确实成功后登记来源，不给未提交工作区补写假的源码 SHA。已有 `prepare_release_assets.py` 验证目录可用 `seal` 接入，不重新打包。TAB5 仍由独立工程构建，先用 `prepare_release_assets.py --component tab5 --tab5-source ...` 核对首刷、升级、实际镜像和源码，再用 `seal --tab5-source ...` 封存对应源码 ZIP。封存不刷机。

组合候选的两个选项分别控制组件与桌面平台。例如 `bundle + windows` 构建 Windows 与 ESP8266，`bundle + macos` 构建 Mac、其对应源码与 ESP8266。TAB5 继续使用独立工程和实机验收。

## 2. 一次登记实际验收

Agent 先读已有证据，只补本次受影响路径。在 Windows PowerShell 中可这样登记一项，实际路径与证据由发布负责人填写：

```powershell
$candidate = 'artifacts/release-next/bridge'
$acceptance = 'artifacts/release-next/bridge-acceptance.json'
python scripts/release_pipeline.py record $candidate $acceptance --check windows-install-startup --result passed --evidence '实际候选安装、启动与资料保留的结果及证据编号'
python scripts/release_pipeline.py status $candidate $acceptance
```

必要项为 `release-review`，另按范围要求 `windows-install-startup`、`macos-install-startup`、`esp8266-device` 或 `tab5-device`。`release-review` 一次记录范围、关键变更、最终双语说明、剩余限制及媒体采用“更新”还是“准确可复用”。记录可以是 `passed`、`reused`、`failed`；`reused` 必须同时提供完整基线 SHA（`--baseline`）、原证据（`--evidence`）及未受影响的理由（`--reason`）。记录将公开，不能写入个人资料或凭据。

同一原包和场景已经通过，就不因换会话、换机器传递、准备标签、上传重试或纯文档变动再验收。不要求每次重做旧公开版升级、配对、草稿解密、设备刷机或媒体编码。安装器、迁移、依赖或具体功能变化才补对应检查；不能复用覆盖不了该变化的结论。失败、缺项、错候选或文件变化会阻止晋级；工具不自动宣称真机通过。

只需真实物理操作或必要账户时才让用户参与。自动化不得置顶或切换前台；安装验证可采用受控临时目录和后台启动，保存恢复安装登记及用户资料。同一路径受阻且没有新证据时换方法，不机械重试沙盒。

用户明确同意保留原包时，验收通过后可直接保留该安装，记录正在运行的版本、关键权限与备份位置。验收失败时按备份恢复并核对原应用状态。

发布负责人在下方计划中填写原发布 PR 编号 `releasePr`。有封存候选后运行 `python scripts/release_pipeline.py handoff <plan.json>` 查看每个组件的原包 SHA-256、源码 SHA 及待验项。加 `--execute` 在原 PR 创建或更新同一条「当前发布候选」评论。更换候选或补验后重复此命令，保留其他人的评论。公开摘要只包含身份和检查状态，详细证据保留在验收记录中。单组件晋级可用 `--handoff-pr <编号>` 指定同一个 PR。

## 3. 审阅草稿并发布原包

本地单组件预检不访问 GitHub、不建标签、不上传、不构建：

```powershell
python scripts/release_pipeline.py promote $candidate $acceptance --repo yaoyouzhong/AI-bot
```

先加 `--execute` 创建或复用草稿。脚本创建或核对指向候选源码的带注释标签，生成兼容别名与公开证据，断点上传并校验服务端摘要。发布负责人按[更新明细写法](RELEASE-TEMPLATE.md#writing-the-change-list)核对实际草稿的渲染预览。草稿通过审阅后，在已有授权内给原命令加 `--publish` 公开同一草稿。整个流程复用已验收的原包。

多组件一起交付时，用一份计划一次执行，路径相对计划文件所在目录：

```json
{
  "schemaVersion": 1,
  "repository": "yaoyouzhong/AI-bot",
  "candidates": [
    {"directory": "bridge", "acceptance": "bridge-acceptance.json", "minimalBridgeAssets": true},
    {"directory": "esp8266", "acceptance": "esp8266-acceptance.json"},
    {"directory": "tab5", "acceptance": "tab5-acceptance.json"}
  ]
}
```

```powershell
python scripts/release_pipeline.py promote-set artifacts/release-next/plan.json --publish
python scripts/release_pipeline.py promote-set artifacts/release-next/plan.json --execute
# 发布负责人审阅草稿后，在已有授权内继续
python scripts/release_pipeline.py promote-set artifacts/release-next/plan.json --execute --publish
```

只列本次变化的组件。执行前先预检全部验收并对照公开下载清单，缺少任一待发组件时停止在建标签前。用户明确指定部分组件时，用 `--scope-reason` 记录原指令，发布报告会同时列出本轮未纳入的更新。网络失败后重试同一命令，继续上传或核验原包。

晋级脚本要求草稿正文和封存材料一致。若已上传的草稿只需改文案，先预检发布范围并核对草稿附件摘要，再用 `gh release edit <产品标签> --notes-file <已审阅正文>` 更新现有草稿。保留正文末尾的发布身份注释和原有下载链接。重新读回并预览正文，确认标题、标签和摘要后，用 `gh release edit <产品标签> --draft=false --latest=true` 公开同一草稿，再执行本页的公开版本收尾命令。

也可显式调度 `promote.yml`，提供成功的 `candidate.yml` 批次 ID、组件、`record` 生成的完整验收 JSON 和 `publish`。先用 `publish=false` 创建草稿，审阅通过后在已有授权内使用 `publish=true`。它取回该批次的原候选并核对 SHA。输入只通过环境变量交给 JSON 解析器。多组件发布在本地用 `promote-set` 可统一收尾；独立组件适合 Actions 晋级入口。TAB5 用本地晋级入口。

每次交付在 Releases 只公开一条 `vX.Y.Z 中文变更摘要`，使用 `vX.Y.Z` 标签。产品版本使用独立的 `1.0.x` 版本线。历史显示标题为 `v1.0.0` 至 `v1.0.43`，保留原标签及下载地址。新发布标签从 `v1.0.44` 起递增。`promote` 和 `promote-set` 创建或复用同一个产品草稿。总页列出实际交付的组件版本、中英文说明、验收通过的安装或升级包及 `SHA256SUMS.txt`。脚本核对服务端附件摘要，再公开总页并设为 Latest，随后刷新下载中心。中断后重试复用原产品版本和草稿。

Each delivery creates one public Release titled with `vX.Y.Z`, one space and a short Chinese change summary and tagged `vX.Y.Z`. The product version advances independently of component versions on the `1.0.x` line. Historical display titles cover `v1.0.0` through `v1.0.43` and retain their original tags and URLs. New product tags start at `v1.0.44`. Both `promote` and `promote-set` reuse one product draft for the selected candidates. It contains the shipped component versions, bilingual notes, accepted packages, and `SHA256SUMS.txt`. Promotion verifies server-side asset digests, publishes the product as Latest, and refreshes the download center. Retries reuse the reserved product version and draft.

组件标签 `bridge-vX.Y.Z`、`esp8266-vX.Y.Z`、`tab5-vX.Y.Z-ui` 只用于追溯源码。更新器按总页附件名中的组件版本查找安装包，继续兼容历史发布。ESP8266 精简包与完整包在候选封存前核对固件原件一致。新版桥接从总页优先选择带独立 `.sha256` 的精简包，旧版桥接从总页选择完整包。验收时核对两端识别的包和各自校验文件。

Component tags `bridge-vX.Y.Z`, `esp8266-vX.Y.Z`, and `tab5-vX.Y.Z-ui` identify source commits. Updaters read component versions from product assets and continue to recognize historical releases. The compact and full ESP8266 packages contain identical firmware bytes verified before sealing. Current updaters prefer the compact package with its dedicated `.sha256` file. Installed older updaters can use the full package on the same product release. Verify both updaters and their selected checksums during acceptance.

## 4. 自动收尾，集中复核

总页公开后自动刷新并验证 `download-catalog.json`、中英文下载中心及 README 下载块。自动核验实际公开下载大小和摘要。候选归档包含 `CANDIDATE.json`、`ACCEPTANCE.json`、便携包和完整桥接源码，发布包保留许可证、第三方声明和校验文件。发布闭环后的本地副本与长期验收记录按 [本地工作区保留与清理](WORKSPACE-RETENTION.md) 处理。

桌面源码归档保留构建输入、许可证及源码清单。历史 TAB5 固件源码快照、补丁叠加 ZIP 和对应校验文件继续从 Git 获取。已封存候选按原清单留证。

从登记了真实来源的 Windows 或 Mac 执行 `promote` / `promote-set --execute --publish`，公开原包后自动创建或复用 `codex/closeout-vX.Y.Z` 到 `main` 的 PR。脚本在临时检出中刷新并核验五个下载文件，使用本机的提交来源钩子，再验证来源。负责人在同一 PR 补齐安装说明、素材和验收。再次执行会沿用已推送分支、保留人工改动；已合并返回原 PR 链接。只生成本地下载文件可用 `--local-closeout`。

托管 Linux 的公开晋级将生成文件和产品标签保存到运行记录。由登记的发布端运行 `python scripts/release_pipeline.py closeout --execute --commit --repo yaoyouzhong/AI-bot --product-tag vX.Y.Z` 接续收尾；这个入口只处理已经公开的产品版本。

负责人只做一轮语义复核：受影响主页亮点、安装说明、兼容性和媒体是否准确。下载表可自动生成，功能文案不能由哈希推断。小更新复用仍准确的截图、视频和播放结果，仅更新会误导用户的部分；完成 [收尾清单](RELEASE-CHECKLIST.md) 并保留限制后交付。该复核由 Agent 完成，不要求用户再批准已授权的普通收尾。

宣传视频保持当前已确认的展示顺序和整体结构。媒体更新只替换相应页面或镜头，或增加必要内容，保持既有段落的相对顺序；未经用户另行明确要求，不大幅改版、重排顺序或整片重做。自动化不得把“同步视频”解释成重新设计整支宣传片。

## 下个版本起的 Assets 整理约定

以下约定适用于新发布。Windows 安装器从 v0.6.19 起只提供统一命名的一份。

- Assets 保留可直接安装或刷写的产物：Windows 安装程序、Mac 应用 ZIP、TAB5 首刷与升级 ZIP、ESP8266 精简刷机 ZIP，以及更新器需要的 `SHA256SUMS.txt` 和精简 ZIP 的 `.sha256`。
- `LICENSE`、`THIRD_PARTY_NOTICES.md` 保留在包内；确认包内齐全后，后续版本不再重复上传独立声明附件。
- `CANDIDATE.json`、验收记录、额外源码包与构建依赖、宣传视频移至对应构建归档、开发资源或演示页面，保留来源、校验与引用关系，不作为普通用户安装附件。
- 兼容文件名别名只有在确认已有桥接客户端具备升级路径后才退役。GitHub 自动生成的 Source code ZIP/tar.gz 入口保留。
- 桥接独立发布在确认安装包内已包含许可声明后，使用 `promote --minimal-bridge-assets`。每个平台发布一份安装包，并提供对应校验清单。Windows 0.6.8 起识别统一命名的安装器。更早的 Windows 桥接可先升级到 0.6.18，再升级到当前版本。冻结清单、验收记录、便携包和额外源码包随候选封存，发布闭环后的本地保留范围按 [本地工作区保留与清理](WORKSPACE-RETENTION.md) 复核。
- TAB5 使用 `promote --minimal-tab5-assets`，发布首刷 ZIP、升级 ZIP、兼容升级别名和校验清单。完整源码随候选封存，在发布页链接到对应的 Git 源码路径。

Release Assets contain installable or flashable packages and updater checksums. Keep licenses and third-party notices inside packages. Archive candidate and acceptance records, extra source and build resources, and media at their linked locations. For a bridge-only release, use `promote --minimal-bridge-assets` after checking the bundled notices. Publish one installer per platform with checksums. Starting with v0.6.19, publish only the canonical Windows installer name. Windows bridge 0.6.8 and later recognize it. Earlier Windows clients can upgrade to 0.6.18 first, then upgrade to the current release. Retire firmware aliases after verifying an upgrade path for existing clients. GitHub continues to provide its source archives.

## 重试与边界

| 情况 | 继续方式 |
| --- | --- |
| 上传断线或回包丢失 | 重跑同一晋级命令；按服务器摘要跳过已成功附件 |
| 部分组件已公开 | 重跑同一计划；只校验已公开原包，继续其余组件 |
| 已公开但下载文档收尾失败 | 在发布端执行 `closeout --execute --commit --repo ... --product-tag vX.Y.Z`，继续本版本的 PR。 |
| 候选、说明或验收范围变化 | 新候选身份，只补受影响检查；不能让旧记录静默通过 |
| 标签或已公开附件与候选不符 | 停止，不移动标签、不替换正式附件；查明原因或另发版本 |
| 只有文档/工具改动 | 跑相应工具回归；不编译 Windows/Mac/ESP8266，不重验设备 |

`release.yml` 标签事件只校验版本与最终说明；`ci.yml` 通过 `ci_scope.py` 选择受影响产品和工具检查。常规代码 CI 编译仍用于开发质量，正式交付物在候选阶段构建一次；不能把“无重复发布构建”表述为整个开发过程只有一次编译。原生候选批次构建、真实验收与公共下载是三类不同证据。

单独发布 Windows 或 Mac 桥接时，CI 读取候选提交的 `desktopPlatform`，比较两个提交中的版本声明。另一端仅同步根目录 `VERSION` 对应的版本号时，Linux 工具检查验证版本一致性，原生测试和编译只在发布平台运行。另一端同时修改源码、依赖、权限声明或其他项目配置时，仍运行该端原生检查。

## English

Use four steps: select changed scope and source, reuse or build native candidate packages once, record actual or justified reused acceptance once, then promote those exact bytes and close out. Four deliverables share three component version lines. Tag events validate metadata only. Candidate identities bind source, scope, notes and file hashes; altered packages or missing/failed acceptance block promotion. Record explicit baseline evidence and reasons when reusing unchanged-path results.

Build and validate the desktop platforms in parallel. The release owner archives the sealed bundle and shares its run ID, source SHA, candidate ID, and package digests. A Mac acceptance station can download `candidate-macos-arm64` from the same run and compare the ZIP size, SHA-256 and embedded source with the frozen manifest. Reuse a matching local copy when available.

With explicit user approval, keep the accepted installation in place and record the running version, relevant permissions, and backup location. Restore the backup and verify the original app when acceptance fails.

Desktop source archives retain build inputs, notices and the source inventory. Historical TAB5 source snapshots, overlay ZIPs and their sidecar checksums remain in Git. Existing sealed candidates retain their original manifests and bytes.

`release_pipeline.py promote` defaults to a local-only preflight. Both `promote` and `promote-set` create or resume one independently numbered product draft. The product page uses selected accepted packages and their checksums. `--publish` publishes it after verifying the staged assets, then refreshes the download metadata. Retries preserve the same reserved product number. Actions promotion retrieves the selected successful native candidate run. TAB5 retains separately validated local artifacts and corresponding source.

Native publication opens or resumes the product's closeout PR from a registered publishing device. The release owner reviews generated downloads, bilingual installation prose and any changed media in that PR. Hosted promotion records the public tag for the native closeout command. Candidate handoff previews and updates use the sealed package hashes and actual acceptance statuses.

New candidate source commits must contain the metadata-only tag workflow. GitHub reads tag workflows from the tagged commit, so promotion refuses to create a new tag on historical source that would trigger the old rebuild flow. Existing correctly sourced tags remain verifiable; historical releases are not republished during rollout.

Keep the current user-approved video order and overall structure. Update only affected pages or shots, or add necessary content without reordering existing sections. Video synchronization does not authorize a major redesign or complete remake without a separate explicit user instruction.

### Optional canonical five-package product

For the regular `release_pipeline.py promote-set PLAN` workflow only, opt in
with plan `schemaVersion: 2` and `publicAssetProfile: "canonical-five-v1"`.
Older tooling rejects this schema. Keep the three exact source commits and
all ordinary acceptance files. Do not use deferred checks or fast mode.
The dry run reports the product identity, manifestId and seven managed assets
(Windows installer, Mac ZIP, both TAB5 ZIPs, ESP flash ZIP, its .sha256 and
SHA256SUMS.txt). GitHub-generated source archives are outside assets[].
Legacy schema 1 plans retain their original behavior.

Before execution, place reviewed `updater-compatibility.json` beside the plan.
Bind the exact dry-run `identity` and `manifestId`, and record `result: "passed"`
only with concrete evidence strings for `windowsBridgeFirst`, `macBridgeFirst`,
`windowsCurrent` and `macCurrent`. Verify the old updater discovers the new
bridge, then verify both firmware updates with the new bridge. Older clients
may only recognize full ESP bundles or require a component tag for flash ZIPs.
Document the bridge-first route in both languages. Stop on any unresolved route.
Do not add legacy or internal ZIPs to a compact release.

### 双站发布限时

从用户首次明确确认发布的 UTC 时刻起算，目标 600 秒内完成。不得从开始上传、重试或恢复会话重新计时。超过 480 秒提示具体缺项，超过 600 秒计为超时，继续安全收尾。禁止因赶时间跳过 CI、回读、权限或实机验收。

1. 确认前完成构建、验收、来源登记、受保护 PR 检查和平台权限预检。把双语安装、升级和版本说明作为同一份待审核差异准备好，避免逐项推送触发多轮 CI。对支持协调器的范围，生成 scope 后运行 `python scripts/release_coordinator.py preflight PLAN`。在本地验证正式版本对应的双语分类及首页模板，核对已发布目录，按摘要预备五个镜像文件。成功不代表有写权限。工作目录和已验原件保留在各自持久目录，内存目录只做可重建缓存。
2. 记录真实授权后另开终端执行 `python scripts/release_coordinator.py budget PLAN --watch`。沿用原 run 和单草稿路径。前 120 秒用于受保护合入、标签和唯一草稿，至 300 秒完成原端并行上传及 GitHub 回读。确认过期、身份不符或网络错误均不能当成功。
3. GitHub 可下载后立即并行执行 Gitee 镜像和同一个双语文档 PR 的收尾。五个原件按摘要复用，单版本不缺包。争取在 480 秒内完成镜像和文档 CI。按原审批正常合入文档后依次执行 sync-homepage-source、verify-homepage 和 collect-homepage。预留 120 秒给最终同步及回读。budget 返回 0 表示限时内完成，1 表示待办或失败，2 表示超时。run 中的 publicDownloadVerified 仅指 GitHub。
4. 独立 TAB5 工程仍走原已批准分端路径，不能伪装成协调器原生构建。两站收尾后执行只读 `python scripts/release_sync_audit.py TAG PRODUCT_COMMIT DOCUMENT_MAIN GITHUB_MANIFEST --confirmed-at UTC`。清单使用上传前冻结的 GitHub 文件名到 bytes、sha256 的映射。它检查两站主干和标签、正式发布、摘要、Gitee 五个文件的完整字节及双语下载和主页。实际画面和用户验收另留原始回执。报告使用本次核验结束时间，事后复核不能倒填首次完成时间。外部服务和保护审批超出预算时如实记超时。

### 独立 TAB5 与 366 名画同版发布

v1.0.64 从首次授权至两站回读共 111 分 09 秒。按北京时间拆分，准备到创建 #176 用时 17:00，PR 至合入 57:49，合入到草稿 03:01，草稿至 GitHub 公开 23:35，公开至双站核验 09:44。分卷及普通包串行上传占草稿阶段的 19:57。#176 最终提交的 macOS 首次任务取消，重跑排队 10:03，运行 13:24。详见 [构建记录](https://github.com/yaoyouzhong/AI-bot/actions/runs/51543229020) 和 [文档检查](https://github.com/yaoyouzhong/AI-bot/actions/runs/51555681478)。不得相加并行作业耗时。

1. 开始准备时一次核定变更范围，尤其是否更新名画。先跑最小窗口下的 Windows 操作可达性测试，再提交正式候选。CI 进行中并行完成原生封装、安装验收、独立 TAB5 来源登记、文档预览和图库预检。避免在重排队时重复触发已经成功的作业。保留完整平台检查。
2. 只在具备相应授权时提前合入、登记标签和预传至唯一未公开草稿。若只有准备权限，停在本地检查。若用户已经明确发布，从该次指令计时，任何未完成的准备均计入耗时。
3. 在名画源端对经审核的 annual-366 目录执行下列命令。三个摘要分别来自已冻结的普通 ZIP、高清完整 ZIP、分卷清单。预检逐卷重组计算摘要，生成唯一四项校验文本（两卷时），打印图库附件清单。把清单合入本地冻结的 GitHub 文件映射。不要从上传结果反推预期值。

```text
python scripts/painting_preflight.py ANNUAL_DIR VERSION --standard-sha STD --hd-sha HD --manifest-sha INDEX --output PRIVATE_DIR
```

   仅获预传授权后，在同一命令后加 `--execute --draft-id ID --tag TAG --target MERGE_SHA`。先验证最小缺件的上传权限，再以两个工作线程传大件。仅传普通包、校验文本、分卷清单和各卷。相同附件跳过，冲突或已有未完成附件先查证。Windows、Mac、TAB5 按原分工并行。Gitee 不传图库。

4. 在最终确认前，从已有合入 PR、确切 CI run 和唯一草稿核对分端准备情况。清单来自本地验收、标题和双语正文来自已审核的预览。此检查不替代构建来源、授权、原生验收或分支保护。若返回未就绪，列出欠项，不要求用户提前确认。公开前再次核对。

```text
python scripts/split_release_ready.py TAG MERGE_SHA --draft-id ID --pr PR --run RUN --manifest GITHUB_MANIFEST --title TITLE_FILE --body NOTES_FILE
```

5. 公开后同时推进 Gitee、双语目录及指南 PR。核对安装指南、首页媒体适用性，完成合入后同步两站 main。若匿名 GitHub API 限流或列表缓存陈旧，原审计命令追加 `--github-cli` 使用已登录的 gh 获取仓库元数据。仍要求未登录访问 Latest 跳转、实际下载、完整摘要与双站页面一致。仅对超时或未收满字节的 Gitee 文件重读一次，共用原截止时间。
