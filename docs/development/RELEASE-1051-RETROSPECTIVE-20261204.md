# AI-bot v1.0.51 发布复盘与下一轮可执行预检

## 事实与范围

2026-12-04 23:09:15 北京时间公开 Latest [v1.0.51](https://github.com/yaoyouzhong/AI-bot/releases/tag/v1.0.51)，Release 469298016。七个服务器资产 SHA/大小和原验收清单一致；Mac 原生回执七个公开下载 HTTP 200，云端正式 download_catalog verify-online 通过。产品 tag/bridge tag 指向 d1d7610438b61968f0104034b1d36c1d8c0e5228、TAB5 tag 指向 726edf3833c248ca0e21683239828fde699555c5，未重建。#113 收尾合入 b28ec1834b1d463feddda99a265587b0a9feaa59，主干中英文主页、安装/版本说明、下载索引与公开包一致。图库、ESP8266、#112 草稿不变。Windows/Mac 0.6.42、TAB5 正式 327；新 TAB5 包装实机后续观察用户授权 deferred，不是 PASS；非空云端和 local/cloud 同时活跃等边界不移除。新流程 PR 只改工具、测试及文档，不改变产品、历史签名/标签/附件，不自动合入。

## 真实耗时（不是可直接求和的独立阶段）

| 测量窗口 | 实测 | 口径 |
|---|---:|---|
| #108/#110 组合 CI Mac | 635s | GitHub run 47331874548 单 job |
| #111 云端预审 | 952.658s | 含 CI 等父任务；不是纯 CI |
| #111 CI | Mac 620s；Windows 206s；tooling 28s | 并行 job，不能相加 |
| Mac 首轮 native | 401.289s | 内含 Release 164.47s、测试 19.377s；剩余未细分 |
| Mac 签名恢复/隔离升级 | 136.937s | 原生实测 |
| Mac 第一次直传会话 | 123.86s | 会话窗口，非纯 copy |
| Windows 本机任务 | 2567.4813658s | 结果文件创建到写入，含等待、检查、失败恢复 |
| Windows 三次 native 包日志 | 608.0224 / 682.7887 / 667.3471s | 第一次下载失败、第二次长路径失败、第三次成功；日志跨度非纯编译 |
| Windows 官方 SSH 原件直传 | 107.3748108s | 三主要文件 118,852,306 bytes |
| 云端组合封存 | 3.196s | 实际原包与 stamp 核验、复制、封存、计划 |
| Windows UAC 修复外层 | 24.61s | 内层原回执 19.0932776s；搬移校验0.4188089s、安装8.6532783s、启动6.63857s，不重复相加 |
| 云端发布失败窗口 | 1.063 / 5.536 / 79.996s | 可选评论 --slurp、旧 JSON 字段、身份适配后上传401与重试；非纯上传 |
| Mac 同一草稿正式续传 turn | 1178.652s | 原生协调器回执，含操作/核验；非纯上传 |
| #113 创建到合入 | 176s | GitHub UTC 15:14:37–15:17:33，含补充修正/CI/审核；从公开到 main 收尾为498s |

不同机器、父任务和并行 job 时间不可相加为精确端到端；未经实测不声称下一轮可节省固定秒数。预估最短路径是 max(Windows、Mac、TAB5 证据路径) 后单次汇集与审查，不是三个耗时之和。

## 问题 → 根因证据 → 本 PR 的可执行修正与状态

| 问题 | 已证实证据（不猜原因） | 防复发措施与实际验证 |
|---|---|---|
| 云端上传401 | 正常 gh 对 REST 元数据可读写，uploads.github.com 对 616-byte 清单返回 HTTP 401 Bad credentials；具体身份/代理故障原因未证实 | 正式上传器先用最小缺失的已授权实际资产实测上传身份；HTTP401/403终止，不向其他资产机械重试，保留服务端成功摘要；fixture 证实只尝试一次。未恢复云端身份，也不提取/传递凭据；正常授权原生 Mac 唯一发布者接管同一 ID |
| 旧 gh --slurp / databaseId | 实际 gh unknown flag --slurp；release view 无 databaseId 但有 apiUrl；曾创建同一 tag/draft 后失败 | 正式 helper 从官方 apiUrl 严格解析同仓库 REST ID；评论显式有界分页，按真实作者/marker 复用。真实旧 gh 对已发布 v1.0.51 read-only 确认 ID469298016；合成两页回归，无重复评论；不再依赖临时适配器 |
| Mac Git commit identity | 已发布后本机 closeout 预演因未配置 Git 提交者停止；云端真实身份收尾完成 | publisher native-probe 可要求本地真实身份、gh CLI；closeout 在 clone/刷新前验证实际身份，缺失明确报错，不设置全局或虚构作者。合成缺身份 fixture 证明不 clone |
| Windows 长路径 | 第二次原生打包 esptool launch 超 MAX_PATH；短 w42 成功 | 自动 windows-path 计算真实 public-profile/GUID、flash-tools/run-GUID 和固定 esptool 4.9.1 member，检查 src/zip 两棵树，早于 build。真实封存 ZIP member 核实，短/长 fixture 均通过；不改系统长路径策略。尚待 Windows 原生执行此新 preflight |
| TightVNC 固定依赖 | 第一次下载失败，经合法缓存同一官方哈希/签名原字节回填后成功 | Windows 正式包装在 build 前复用已有 prepare_tightvnc_component.ps1 同 pinned SHA256/Authenticode/对应 GPL 源和许可验证；只在隔离 scratch 预备，不改签名标准；随后正式 installer 复验同一缓存。新 PS 路径未在 Linux 执行，需 Windows 回填 |
| 旧跨平台运行时 | 真机守卫 expected76/actual86，多10个历史跨架构文件，0缺失/哈希不符，原修复经授权备份逐项哈希后76/76，原保护未降低 | machine-diagnostic 使用可信 expected FILES.sha256（外部已核验 SHA）按 BridgeInstallation.Payload范围只读列 extras/missing/mismatch，拒绝链接、不删/不移、不替代 ACL/signing/身份守卫。实际封存清单过滤76项，合成 extras fixture 留原文件，无自动修改 |
| UAC/真实安装 | Sandbox 无客体回执；正式回退决策不一致停止；获授权后UAC外层24.61s后真实安装、启动、资料备份通过 | native-probe 不提升权限；先核实现用版本/可信回退及用户决策，再实际 UAC。缺真实客体与运行回执不能 PASS。无自动确认/绕过 |
| 固定签名 | Mac 原生固定证书同签名验证及隔离升级通过，未公证；CLI 两次短探针执行0命令 | native-probe 要求 Mac 实际平台与明确 fixed 模式、真实工作区读写，继续已验证原生桌面任务；失败不改全局、不回退 ad-hoc，原签名脚本/私钥边界不变。新通用 probe fixture通过；Mac 新代码需原生验证 |
| Windows 运行时服务/派单 | 既有 Windows CLI 常规读写及真实 native 打包可行，exec resume 当前 cwd 需可信项目；服务/派单未记录可唯一定位根因的日志，不宣称已修好服务 | 每次真实 native-probe 返回当前完整 SHA、实际平台、隔离读写成功及时间/任务回执；没有实际回执不认为任务已启动。失败明确前置停止、保持现有服务/正常任务级审批，避免盲目重派 |
| 云到两端文件通道 | Library 报告失败未确认存储；官方 SSH 直传两端原件完成，Windows107.375s，Mac会话123.86s，云端发布权限失败时 Mac只续传同一草稿 | transfer-check 本地按真实 manifest 分类 verified/missing/mismatch，实际七原件96,746,251字节全部验证；只传缺失、留不符供核查，不下载重复文件、不中继图库、不携带凭据。使用官方私有 SSH 既有授权；无法连通则正常授权渠道，不启动公网服务 |
| 重复验收与往返 | 实际原包传递后同一候选Mac已验证复用；TAB5原件同 BIN但新包装未验，经用户明确 deferred | metadata-scope 保守标识产品源路径不变、实际只版本字段变化及仍需工具/许可审查路径，不自动跳过必需CI或原包冒烟/受影响路径。实际#111对照只版本 plist/csproj、guard及许可登记仍需review；既有正式 stamp/assemble/acceptance 单次冻结，移动原件不作新验收 |

## 下一轮操作（按授权逐项执行）

1. 在实际可信项目，从固定源运行 `python scripts/native_release_preflight.py native-probe --repo <隔离checkout> --source <完整SHA> --platform windows`；Mac 构建由既有原生任务设置已配置的 `AIBOT_MAC_SIGN_MODE=fixed` 后同命令 `--platform macos`。若该 native 也是 publisher，额外 `--publisher` 在任务开始校验真实 Git identity 和 gh CLI。probe 只测实际工作区，不是签名/UAC/设备授权。Windows 0.174 任务级 Approve for me 既有可执行；Mac 仅 help 支持不代表可执行，保留原生桌面线程；官方 [sandboxing](https://developers.openai.com/pt-BR/docs/sandboxing) workspace-write/on-request/auto_review。绝不改全局权限/安全/凭据。
2. Windows 正式包装早期执行上述自动 path 和 TightVNC 官方依赖校验。可先独立诊断 `python scripts/native_release_preflight.py windows-path --scratch <实际计划绝对scratch路径>`；不通过换短隔离工作树，不放宽系统策略。实际机器清单不符时仅只读 `python scripts/native_release_preflight.py machine-diagnostic --root <目标machine目录> --manifest <可信原包清单> --manifest-sha256 <该清单已核验SHA>`；报告不授权删除。
3. 从实际共同 SHA 并行 Windows/Mac 原生打包，TAB5 原应用证据同时审核；`metadata-scope --repo <repo> --base <完整基线SHA> --head <完整候选SHA>` 辅助判断可复用范围，保留必需 CI、原包冒烟、实际签名/UAC/设备验收。安全确认不得绕过。
4. 原包、sidecar、真实 stamp 与脱敏回执一次性交付；从实际目标机器使用 `python scripts/native_release_preflight.py transfer --manifest <实际文件大小/SHA JSON> --target <真实本地目录>`，已验证的不要重传，mismatch 不覆盖。只有两端原包齐备并核验同SHA才一次 assemble --require-stamps；实际验收记录绑定 candidateId；缺项不虚记。
5. 唯一有正常官方上传权限的发布端，使用正式 promote-set 预检/授权草稿/公开流程。实际上传最小缺失资产先验证 upload host；401/403 停止，修复真实身份或交接正常发布者，不盲重试、不绕过云代理。已成功 SHA 的服务端资产跳过。公开后同一 owner/经认可收尾端生成 PR，Git identity 先校验，索引和主页只更新实际发布范围。

最短路径：已审查共同源 → Windows/Mac 同时原生任务 + TAB5 同时证据审查 → 一次私有交付/封存 → 真正剩余门禁 → 正式授权发布 → 公开链接与索引收尾。每个节点记录开始/结束、纯执行与父任务窗口、重试原因；以后可按真实时间线计算瓶颈。不要用更快的计划冒充实测。

## 测试与未验范围

云端用现有正式 v1.0.51 的七文件、真实旧 gh API 读取、原 Windows portable 内清单、真实提交差异验证工具；不重新上传/下载或改动已发布原包。本 PR 增补 portable 单测及 CI，保持既有 release pipeline/上传重试/closeout/packaging 回归。Windows PowerShell 新的早期依赖调用与路径预检接入、Mac CLI实际原生任务、真实 UAC/签名/系统服务仍需独立原生验收，不能从 Linux 单测推断。此 PR 不自动合入；先审查，再由原生端补相应验证。历史媒体已确认适用，实际公开页面视频播放验证应在发布收尾中单独记录，不声称本复盘重新制作素材。
