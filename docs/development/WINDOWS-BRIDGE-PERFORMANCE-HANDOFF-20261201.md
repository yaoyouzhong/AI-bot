# Windows 桥接额度快照和会话用量增量读取交接

## 范围与源码

Windows 源码提交 `e6b4dc7270d41a4c287405937078e77fcd659001`，基于 `13646c18df40b86daa9317cc7e1677f753d6acba`，分支 `codex/bridge-runtime-perf`。本次交付为本地开发与测试。桥接协议为 v1，改动适用于现有设备固件。macOS 接收端需跟进会话用量采集。

## 国产额度显示、告警与账户切换

Windows 托盘、设备状态和告警共用已生成的额度视图。服务数据、配置或失败状态变化时重新计算。时间到达过期边界时更新，MiMo API 的账户归属在读取时检查。桌面线程按原有节奏驱动 WebView 刷新，后台检查当前要监控的供应商。Windows Credential Manager 和 WinForms 定时器是平台专用路径。Mac 的数据服务和状态存储独立，此次无对应 WinForms 实现需要迁移。

Windows 回归可运行 `--self-test-domestic-quota`。合成样本覆盖网页与 API 来源切换、缺少对应凭据、周期过期、失败告警与恢复，以及设备额度字段。另用 `--status-once` 在本机确认协议与八个国产额度字段。

## 追加日志时更新本机 Token 用量

Windows 对当天日志按文件标识和已完成行的位置继续读取，检查文件尾摘要以识别截断后重新增长。没有换行的完整 JSON 暂计一次，后续追加时重新核对尾行。Codex 取每会话累计最大值，Claude 系按条累加，日期以本机时区为准。原 Mac 基线对已变化的 JSONL 每次从头读取。

在 macOS 给两个独立会话依次追加记录，覆盖跨块 UTF-8、半行补全、同名换档、截断、跨日及无新内容。对照全量解析的逐供应商结果，要求无漏计和重复，暖机后的普通追加只读取新增部分及少量边界字节。Windows 对应回归入口为 `--self-test-migration`。Mac 端在原生平台补充读量与时间对比。

## Windows 验证

Windows Release 构建通过，0 警告、0 错误。`--status-once` 返回协议 v1 和八个国产额度字段。`--self-test-domestic-quota`、`--self-test-migration`、`--self-test-public` 均通过，覆盖来源切换、告警恢复、缓存过期、Token 增量、同名替换、跨日及合成设备心跳。

在同一台机器使用隔离资料和相同的合成输入进行对照。基线为已发布 Windows 桥接 `0.6.38+f5d2b0a8`，其 Windows 源码与本次开发基线一致。十分钟回放每两秒执行一次额度快照、刷新调度、告警检查，每六秒向约 16 MiB 的会话日志追加一条累计用量记录，并逐次校验统计。

| 场景 | 原实现 | 优化后 |
| --- | ---: | ---: |
| 300 次回调和 100 次日志追加，测试进程 CPU 时间 | 16.27 秒 | 1.75 秒 |
| 同一回放，额度回调耗时 P95 | 143.590 毫秒 | 8.117 毫秒 |
| 同一回放，进程读取字节 | 1,680,067,431 | 26,564 |
| 短测，预热后追加八次的进程读取字节 | 134,354,784 | 2,112 |
| 短测，连续 128 次读取已预热额度快照的总耗时 | 4,515 毫秒 | 小于 1 毫秒 |

十分钟回放覆盖以上两段业务逻辑。工作树 Release DLL 的 SHA-256 为 `fd26ec17632f122b56006c8caf8c4618cd5e031ab3a8dc08c045130247f55b00`；使用同一产品源码的隔离回放 DLL 为 `3a0625cf3875cf91f21596d713eba547261b854e2bbe9592f1487df2e5a412a1`。工作树产物复验了短测的读取字节数和额度快照结果。可复跑的本机测试程序和原始汇总保存在主工作区 `artifacts/acceptance-20261201/bridge-runtime-perf/`。

待验收：Windows｜安装候选后在相同设备连接与会话负载下复测十分钟托盘延迟、整进程 CPU、内存与真实设备心跳

设备连线、个人账户和桌面使用情况会影响整机数据。上述候选来自源码构建与隔离回放，本次没有切换已安装的桥接实例。发布号、安装包和固件未参与本轮开发。

## macOS 接收端回填（2026-12-02）

- 本次为用户明确补充授权后接续原 #187；将原第 4 项文件打开失败或读取中途失败的保护纳入实现和验收。#188 保留为原失败快照；未重放 #190，也不补写旧自动化审批或交付回执。
- 分支为 `codex/align-mac-94bb466b725a`。Windows 对照区间仍为 `13646c18df40b86daa9317cc7e1677f753d6acba` 至 `94bb466b725a4d85432801fdae9835d1066ec1f2`；本次 Mac 改动以 `0389ac5859839aeb71c7ccfb10c7e073f677726c` 为合入基线，完整保留主干新增的 TAB5 资料。
- 交付终点为 Mac 原生测试、Release 构建及 PR；真实 CI 和独立审查均通过后才能合入。发起端 Windows 已有下述共同用量行为，不需反向对齐。桥接协议仍为 v1；不改布局、配置、版本、发布包或固件，不安装、不操作实体设备。

### 会话日志增量与供应商用量

**Mac 已对齐。** 在后台采集器中缓存每个文件的已完成行位置和汇总，未到复核时间且路径元数据未变时，不重新打开文件。普通追加只读取新增部分、少量验证字节和未封口尾行。扫描期间仍有纯追加时，对已读范围核对摘要后提交已采到的统计，后续采集再读取新增加的内容；若复核期间再次变动，做有限次复核，无法确认则沿用最近成功统计。Codex 仍取独立会话内累计最大值，Claude 系仍逐条累加。Codex 完成事件只采信已换行的记录；增量发现候选时，通过稳定的完整扫描确认主会话身份。确认期间用量继续更新，可见窗口内在同一轮后台采集再核对一次。历史或超窗才确认的记录不触发高频全量读取或迟到的完成提醒、屏保唤醒。

验收：`ActivitySamplingTests` 的 `testUsageIncrementalReadBudgetAndFullScanAgreement`、`testUsageCrossBlockUTF8AndUnchangedReuse`、`testUsageIndependentSessionsAndProviderAggregation` 分别比较读量及耗时、跨块中文、跨会话汇总；`testUsageConcurrentAppendPublishesVerifiedPrefixWithoutRetryingWholeFile` 验证冷启动与增量读取期间的并发追加；`testUsageCodexCompletionConfirmsSessionIdentityAfterRegrowth`、`testUsageCodexCompletionRequiresASealedRecord`、`testUsageCodexCompletionDefersDuringGrowthButUsageUpdates`、`testUsageCodexOneConcurrentAppendDoesNotMissAsyncDisplayWindow`、`testUsageOldCodexCompletionDoesNotForceNewFullReads`、`testUsageLateCodexConfirmationDoesNotRereadOrWakeDisplay`、`testUsageSlowVerificationDoesNotRepeatFullReadAfterDisplayDeadline` 核对会话身份、完整行、并发增长、与显示一致的整秒截止点及慢复核超时。

### 完整尾行和半行补全

**Mac 已对齐。** 半条 JSON 不计入；写完整后即使没有换行也计入一次，再补换行或追加不重计。保持已支持的 UTF-8、BOM 与 CRLF 格式。

验收：`testUsagePartialTailCompletesWithoutNewline`、`testUsageProvisionalTailCommitsOnlyOnce`、`testUsageLegacyUTF8BOMAndCRLF`，另核对超长尾行不吞掉后续有效记录。

### 文件替换、截断重写、跨日和删除

**Mac 已对齐。** 通过文件身份检测同名、同大小和同修改时间的替换，通过旧内容的首、中、尾摘要识别同一文件截断再增长。不保证仅凭有限字节立刻发现所有内部重写；首次复用已读范围后安排两分钟后的全量核对，即使此后没有写入也执行，在下一次成功核对时纠正未采样到的变更。文件日用量随本机日期重算，昨日活动按实际最后活跃时刻过期，不会逐条触发重读；删除文件不再贡献用量。

验收：`testUsageSameNameSizeAndMtimeReplacement`、`testUsageTruncateAndRegrowSameFile`、`testUsageMidnightAndDeletedSession` 独立核对三种情形；`testUsageRegrowthChecksInteriorAndReconcilesUnprobedChanges`、`testUsageYesterdayActivityExpiresWithoutRepeatedFullReads`、`testUsageCodexYesterdayStartKeepsRenewedActivity`、`testUsageCodexExpiredCompletionDoesNotReviveFromTokens` 核对内部重写、静止后重新校验、跨午夜读量及运行中与已结束任务。

### 日志暂时无法读取

**Mac 已对齐。** 已采集文件打开失败、读到一半失败或在采样过程中变动而无法确认一致性时，丢弃本次不完整的采样，保留该文件当天最近一次成功的用量；其他文件仍正常更新。读取恢复后补计有效新记录；如果文件已重写或同名替换，则在成功读取当前文件后重算。过了本机午夜不沿用昨天的用量，确认删除后也不保留该文件的旧值。

验收：`testUsageTemporaryOpenAndReadErrorsRetainLastSuccess` 验证打开及读失败；`testUsageFailureAfterFirstBlockDoesNotCommitPartialScan` 在追加和截断重写两种情况下均先让有效记录被读取，再注入错误，确认本轮部分统计未生效及恢复后与全量一致；`testUsageRetryDoesNotCarryYesterdayOrRetainDeletedFile`、`testUsageConcurrentRewriteKeepsLastSuccessfulCheckpoint`、`testUsageFileRemovedAfterEnumerationIsNotCounted`、`testUsageFileRemovedDuringReadIsNotRetained`、`testUsageMovedDirectoryDoesNotPublishDetachedLog`、`testUsageReplacementDuringReadKeepsPreviousUntilNewFileSucceeds` 验证跨日、读取时发生的重写和替换，以及删除与移动整个目录。

### 国产额度显示、来源与后台刷新

**Mac 已有等价行为，无需改产品代码。** 复用内存额度数据，独立保存 MiMo 网页及官方接口额度；换 Key 隔离旧账户，套餐周期结束隐藏旧进度。网页和官方请求失败时保留最近数据并按本平台原有节奏重试，展示相应提示；不移植 Windows 的额度缓存实现、凭据检查或告警调度。

验收：复用离屏模型账户窗口、来源切换与换 Key、API 限流和恢复测试，并补充快照一致性及网页错误重试测试。未修改菜单栏或设备界面。

### Mac 原生验收证据

- 环境：macOS 27.3（arm64），Apple Swift 6.4.2。使用独立 SwiftPM 构建目录执行 `swift test --package-path mac-app`；共 654 项，649 通过、5 跳过、0 失败，XCTest 共 55.4 秒。跳过项为既有的隔离 Claude 环境、终端及签名 fixture，不在本轮范围。原审批 9 个本机场景、本轮补充边界、额度等价回归共 41 个独立验收标识均核对到 XCTest 的通过行。
- 性能回放：预热约 1 MiB 的 Codex 与 Claude 会话各一份，连续追加 6 轮；逐轮校验全量结果及读取上限。增量实际读取 6,738 字节、共 13.1 毫秒；每轮新建采集器全量读取共 12,742,683 字节、950.0 毫秒。时间仅为合成回放观测，非整机或实机性能结论。
- `swift build --package-path mac-app -c release` 通过（151.39 秒）。两项命令均使用隔离的 `--scratch-path`，没有运行安装版或触及设备；构建器既有告警不作为设备验证结论。
- 独立只读审查已核对与本次原生验证相同的 Mac 源码差异，完成时间窗口及其他本次对齐场景无合入阻塞。GitHub CI 状态以同一终版提交在本 PR 的检查结果为准。

本轮仅为源码级合入验收，不是安装包、实机或发布验收；无新设备验收事项。原 Windows 实机待验项继续由 Windows 端按原通过标准处理，不阻止这项 Mac 源码对齐。

## Windows 对齐 Mac 审核追加项（2026-12-02）

- 普通追加沿用记录边界和增量统计。检查旧范围的头部、中部、尾部。首次使用增量检查点后安排两分钟内全量对账，覆盖采样窗口以外的日志内部重写。
- 用打开句柄上的卷、文件 ID、大小、写入及变更时间标记读取范围。新结果提交前核对打开句柄及当前路径。遇到并发写入、在途替换或临时读取失败时保留上一次完整结果，后续扫描重试。文件已删除时移除旧贡献。
- Codex 生命周期读取同样在提交新事件前检查文件身份和版本。两端使用相同的 12 秒完成提醒窗口，迟到的完成接受为状态信息，超过窗口时不补发显示或桌面提醒。
- Mac 已通过同类原生回归，Windows 使用 Win32 文件信息和既有 Codex 生命周期入口，协议与国产额度刷新无需改动。
