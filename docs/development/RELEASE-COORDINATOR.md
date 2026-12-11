# 自动发布协调器：生产候选、Work 输入输出及待验边界

独立工具候选基于 #140 已双端通过的 4b805bcc；#140 不因本分支的新增范围重做原生整包。此候选尚未合入、发布或改凭据。原 Windows 冷包装 516.643s，source audit 155.960s，public self-test 235.198s；5 分钟目标从既有正式候选实际用户确认至正式公开下载核验，首次请求→全部验收/双站收尾仍分别记录。不能利用新确认节点改口径。

## 一份不可变计划 / 原生请求和传输

实际最终版本必须先登记，正常 PR 上完成既有 freeze（精确 source/tree/version、正式产品号、实际首次请求时间），不能用已发布版本伪造下一锁。生成协调工作区（在源码 checkout 外或其忽略目录）：

    python scripts/release_coordinator.py init <lock.json> <新workspace> --publisher-platform <实际platform> --publisher-account <实际注册账号> --gitee

只有此次实际授权范围包含 Gitee 仓库源码镜像时才在计划中加 --gitee-source-sync；不猜 remote 或凭据。仅确有受影响媒体时用 --media-changed --media-path docs/assets/...（每个确切路径一个参数）；只读媒体验收/准确复用不需要重编视频。TAB5 外部工程证据暂未有原生生产者，保持原完整流程，不进入此 fast coordinator。

init 创建 plan.json、lock.json 以及 requests/<platform>.json。必要平台按锁自动派出（单 Mac 额外 macos-source，其它不重档案）。scope/planId、lockId、requestId、source/tree/version、command 数组、预期附件文件和回传槽位固定；不得手工重抄 SHA 或模拟为真。锁、计划、请求随 Work 会话受支持文件传输交给对应已登记实际设备，Work adapter 只绑定 TRANSFER_ROOT 和 RESULT_ROOT 两个绝对路径（源码外），在精确 SHA 的干净 checkout 执行 command 数组，不经 shell eval。脚本本身不能调用 Work 会话服务，不猜私有 API；Dot 已有受支持会话任务机制负责 dispatch 与回传实际目录。正常成功只返回机器可读 receipt，阻塞才报告具体必要操作。

实际原生入口：

    python scripts/release_coordinator.py native-run <transfer>/plan.json <transfer>/requests/windows.json --drop <新的源码外输出路径> --windows-cache <真实可信已验证短cache>

Mac/ESP 按相同请求格式，Mac正式包仍需要真实固定签名模式及已配置 signer；不用虚假回执代替。保留原 native log、native.json、raw原件/sidecar/stamp和result.json。成功必须与实际出口0、各原marker、文件哈希和身份一致。失败结果保留，不登记通过。

Dot 接收目录后自动调用：

    python scripts/release_coordinator.py import-native <workspace>/plan.json windows <收到的结果目录>
    python scripts/release_coordinator.py assemble <workspace>/plan.json
    python scripts/release_coordinator.py status <workspace>/plan.json

可并行原生、正常 CI、发布身份预检和镜像未变原件准备：

    python scripts/release_coordinator.py prepare-unchanged <workspace>/plan.json

import-native 复用同一真实结果，拒绝不同的已成功原件；失败历史归档，校验实际接收字节再导入。assemble 调既有 --require-stamps 合同，自动生成 requests/accept-*.json（candidateID、source、原包、必要检查和目标验收文件）。原生实际安装/设备/rollback检查如原流程，需要时取得真实操作授权；不为工具反复动日常安装。将各真实检查按既有 release_pipeline.py record 记录；多个平台可返回独立部分 acceptance JSON，自动合并：

    python scripts/release_coordinator.py import-acceptance <workspace>/plan.json bridge <实际记录JSON>

更新只接受同候选真实 evidence 和时间；同一项新的失败/改动保留历史，绑定后禁止静默改变。status 报告下一必要缺项，正常回执无需用户重新说明。

## 一次确认的确切授权范围

所有必要候选接受后：

    python scripts/release_coordinator.py scope <workspace>/plan.json

生成 scope.json 及 requests/merge-release.json。scope 固定 plan/binding/source/tree、产品号、实际 GitHub 原件及 checksum 白名单、Gitee 恰五个最新原件 SHA/大小、注册发布端、实际PR、各具体动作、媒体路径。github_merge_release_pr（现有保护审查正常通过方可合入）、github_publish_and_closeout（精确标签/草稿/附件/公开及创建收尾PR）、github_merge_closeout_pr、gitee_sync、可选 gitee_source_sync、可选 approved_media_update 明确区分。已有授权覆盖的动作不逐个重复询问，实际用户确认事件真实绑定 scope。真实 Work host 负责正常保护合入操作，repo脚本不会自动绕过审查。

    python scripts/release_coordinator.py confirmation <workspace>/plan.json --confirmed-at <真实UTC> --authorization-ref <实际用户批准记录的非敏感ID> --actions github_merge_release_pr github_publish_and_closeout github_merge_closeout_pr gitee_sync gitee_source_sync

只填写实际被批准的、scope.json 已列出的动作（例子不表示授权必然包含这些）。该文件是实际外部授权留证，不是 token 或授权生成器；执行器必须验证已有真实用户授权与平台权限。不能把人工生成的 fixture 当授权。更改锁/计划/绑定/批准范围不能自动套用旧记录；同一批准重试不改时间。UAC、锁定钥匙串、平台显式审批仅在真正阻塞时由正常界面处理，汇总最小必要动作；不关闭、保存密码、持续解锁、伪造确认或借用权限。

保护合入由 Work adapter 使用请求并按正常 GitHub 审查/CI完成，保持真实 PR head为第二父和精确树，试图改用其他提交则 fast gate停止。随后同一已授权 host：

    python scripts/release_coordinator.py run <workspace>/plan.json
    python scripts/release_coordinator.py run <workspace>/plan.json --execute

第一条仅本地预检，不写站点；第二条才调用实际 release_pipeline.py promote-set --execute --publish --commit-closeout --confirmed-at，沿用正常官方CLI权限、前置真实合入检查和原包摘要。Linux/Cloud也显式创建隔离收尾PR，避免在发布 checkout直接改主页；发布设备需已配置真实提交identity及origin hook（不是自动补假身份）。默认一次直接晋级，不机械先stage再publish；既有安全草稿和已完整附件仍受原幂等路径复用。输出 JSON 明确 publicDownloadVerified 与后续各分支状态；公开前失败进程exit非零，公开成功但收尾阻塞不标记全部完成。

实际 publicDownloadVerifiedAt 才触发镜像任务和 homepage-closeout.json，不以 CLI edit 或上传退出0当成功。独立镜像准备不堵公开；homepage任务不等待公开后的Gitee上传，须自行等待实际页面已合入、检查实际渲染。原 native/CI/验收/签名仍是必要门禁。运行采用系统文件锁（进程崩溃自动释放）；重新执行同一计划和授权记录后验证实际public并恢复后续，不重新发布。若公开成功而closeout失败则单走已有closeout入口，不重打包不复发。不同进程写分支独立receipt，共享原 timing JSON 的 verify-homepage 与主run串行。

## Gitee 实际 adapter（可只读检验；未获写授权绝不调用实际 POST/PATCH）

Gitee API v5 documented release and attach_files endpoints: https://gitee.com/api/v5/swagger#/ ；官方发布说明 https://help.gitee.com/repository/release/create 和官方 CLI https://gitee.com/gitee-frontend/gitee-release-cli 。使用既有 GITEE_TOKEN binding（仅实际execute时加载，Authorization header不进入argv或日志，认证API不跟随重定向；公共下载不携带token）。未添加、更改或读取保存 credentials。

镜像只在真实 GitHub Latest、精确 public product tag/merge tree 和五原件与批准scope相符后进行：
- 只读恢复或准备五个最新必要程序/固件原件（变更用已验本地原件，旧件从可信公开下载或内容摘要缓存复用）。
- 查 Gitee 目标真实源提交及现有tag；不移动旧标签。若未同步源码，且批准包括 repository scope，则用已正常配置的 gitee git remote、真实既有权限、严格 fast-forward 推送精确commit（拒绝不同repo、非fast-forward、无配置；不force、不写token进URL、不改凭据）。
- 当前 API支持 prerelease 字段的候选流程：创建同tag的暂不稳定release，回读要求确实处于prerelease且绑定该镜像身份；并行最多2个实际附件写，每个都下载实际原字节核对SHA及大小；五件全成功才上传checksum，最后PATCH为稳定并读回。该过程只在 GitHub 已公开之后且获实际镜像动作授权才允许。不是假设有完全私有草稿；Gitee prerelease 可能已可见。真实Gitee create/upload/patch 尚未在本候选执行，待首次明确授权的真实发布验证，若服务行为不符立即停止，不声称完成。
- 现有稳定镜像只核验，不覆盖，不删除；错字节或不完整稳定附件阻断。401/403 停新写；响应丢失读回同一tag/附件再恢复，无重复创建、无clobber。新GitHub或Gitee产品变更使旧Latest镜像停止。

安全只读实际入口：

    python scripts/gitee_release_mirror.py --tag v1.0.56

本次已真实通过：目标7177c02eab329a48b9b92d4350ad965f3d48407e、稳定、6件必要附件名称/大小完全一致、无重复/额外；未全量下载，verifiedBytes=false，不声称Gitee真实写API已验证。实际写失败路径用fixture回归。

## 主页/媒体非阻塞、异步真实回执

Dot按 requests/homepage-closeout.json 消费准确计划、关闭独立收尾PR、实际受保护审批、受影响路径与批准动作，真实站点渲染、截图、视频播放及准确复用/变更证据。使用原有页面编辑/视觉工具和实际 Work 会话，不伪造 UI 证据；真机/媒体动作不由 repo 启动。只有此次明确范围中的文件才改。可通过既有稳定发布后的源同步流程镜像 exact 已合入收尾：

    python scripts/release_coordinator.py sync-homepage-source <plan.json>
    python scripts/release_coordinator.py sync-homepage-source <plan.json> --execute
    python scripts/release_coordinator.py verify-homepage <plan.json>
    python scripts/release_coordinator.py collect-homepage <plan.json> <真实Work回执JSON>

source sync dry-run 会验证版本化 closeout PR 实际已合入、base为该产品的正式M、main尚为该closeout、变更文件仅批准的明确首页/描述/下载/安装及媒体路径；不跨其它PR，不同步任意新main，不Force。execute需本次gitee_source_sync真实批准和配置正常remote。verify-homepage走原两站实际公开raw元数据检查；媒体需要外部真实回执：requestId、scopeId、productTag、checks keyed by request.required；每项 result passed/reused/failed/blocked、observedAt UTC、evidence具体实际依据，reused附reason且仅允许未变化媒体。只有实际metadata通过+完整真实Work结果才记录complete；此信封校验不代表自行观察截图/视频。

## 独立 PR 和 Windows 窄项基准

#140 已有同SHA双端与CI证据，不将本分支扩大进#140导致证据失效。该候选新增实际远端写adapter、跨端调度及包装snapshot入口，不同风险；在#140完成正常审查合入后以独立PR处理。当前未推送/合入。8a9f0d8 的6项原源码审计并行及批量snapshot在Cloud实测10.062s、3535件实际摘要全匹配，不能和Windows155.960s直接相减。新增窄项命令在本候选同一干净真实SHA上只比较原序列和新入口：

    powershell -NoProfile -File scripts/benchmark_release_source.ps1 -Source <此候选完整SHA> -OutputRoot <新的短路径隔离目录> -Order legacy-first

两次只做 source snapshot+原6审计，绝不dotnet publish/installer/真实public self-test/签名/安装/上传。核对两个真实进程exit0、唯一LOCAL_RELEASE_SNAPSHOT_OK、逐项stdout相同检查和所有实际文件SHA/库存一致；返回 benchmark.json（实际时间、顺序、完整manifest match）和logs。单对wall time可能存在冷暖缓存差异，报告顺序、不能过度归因；不重复全量原生包。Work adapter需要确切本地branch对象（可转移git bundle，正常读取已有#140对象），无需正式push才能做窄项测试。

仍待真实阻塞：此会话没有可调用的Dot-native dispatch adapter，必须由根Dot现有Work机制传送上述请求/回执；Gitee真写及新snapshot Windows基准尚未实际执行，首次瞄准5分钟仍要使用真实候选同口径实测。真实额外平台审批若发生，仅按受支持流程处理，绝不规避。
