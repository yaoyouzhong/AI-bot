# Windows 桥接覆盖升级第二轮：首刷新、锁检查与快照准备（2026-12-10）

## 交付身份与目标

- 发起端 Codex Cloud，接收端 Windows；从已原生验收的第一轮源码 `f58dee3f408b147069470c962b3b02a353cf952e` 单独分支 `codex/windows-upgrade-timing-round2`。原第一轮从 `68b2d27e3d4b74e0b7bd167b58fa3dd8a6799792` 开发；不混入同期视觉/发布流程更改，不改 VERSION（0.6.46 内部候选），不合入、不发布，不安装日用机，不动设备/凭据。目标为常规覆盖升级尽量 10 s，端到端与实际不可用单列。
- 第一轮 Windows Sandbox 原生真覆盖成功（原生验收会话提供的摘要，未在 Cloud 重读 ZIP）：退出请求→新托盘 Ready 15.226 s；安装准备→Ready 19.121 s；完整 setup 退出 27.016 s。目录准备 3.879 s、事务准备 5.181 s、覆盖 3.781 s、完整性/注册/启动/存活 7.780 s、清理 3.994 s；task 启动→Ready 5.008 s。证据 ZIP `C:\Users\yaououzhong\Documents\Codex\2026-12-10\windows-speed-f58dee3\AI-bot-f58-Sandbox-timing-evidence.zip`，原生端报告 SHA-256 `4b2565f59a0db3d1c5dbb8657638a66c88d41b199a5bb21cd24814920cdcb755`。这些是实际 Sandbox 数据，不等同正式设备认证心跳；主机日用未修改。
- 旧公开 0.6.46 relay 先等待旧程序退出，不能由本次候选追溯改变；继续保持真实安全授权、签名/哈希核验、正常覆盖/资料保留、回滚和启动存活确认。第二轮候选结果不能与第一轮 Sandbox 的环境差异混算。

## 第二轮源码变化（低风险、可原生核验）

| 路径 | 旧行为与新行为 | 保留的边界 |
| --- | --- | --- |
| `TrayApplicationContext` 首刷新 | 原 2,000 ms 周期 timer 在构造中途启动；新的首次间隔 100 ms，等 ApplyAsync/UpdateDemand 调用返回及原启动队列安装后才启动，第一个真实 UI Tick 立即恢复原 2,000 ms 周期。首次仍执行完全相同的退出信号判定、原任务、状态/连接、健康、通知、配额、显示工作。 | 不伪造 Ready，不改 `StartupReady` 判定、原 Idle 事件、用户授权流程或正常刷新频率。配置间隔减少 1,900 ms **不是实测节省**，旧 timer 可能在构造期间已经到期，Windows调度/构造耗时也可能主导。 |
| `Program.RunTray` 与 `InstallerCompletion.StartAndWait` | 将 task 提交→进程观察→真实 Ready event 打开→Ready→存活分解；实际托盘存一条固定阶段名和 Stopwatch 数字的短诊断，在真实 Ready event 设置后记录。 | 仍校验 PID/创建时间、正式路径、用户 SID、完整性及真实 Ready；`WaitForExit(2000)` 和第二次 event 验证不缩短；无额外启动、无提前报成功。诊断写在 Ready 设定后；不依赖日志作为成功依据。 |
| `payload_transaction.ps1` 路径分类 | 原每次 Resolve 后又走 PS Provider Test-Path/Leaf；现在重新查询实际路径的 .NET attributes，区分 Missing/File/Directory；拒绝 reparse、非预期类型和异常。 | 路径与祖先检查、完整 source hash、文件锁、未知文件拒绝不省略；不复用跨阶段路径结果，Missing 只接受真实 FileNotFound/DirectoryNotFound。 |
| 快照保护 | 原枚举全树再逐项读 ACL，正确 owner 仍再读一次；现逐层检查并保护父目录后才枚举其直接子项。正确 Administrators owner 且无 ACL 写时直接完整验证刚获取的同一 descriptor；若需改变 owner，仍独立读回验证。 | 完整 owner/DACL policy 不变，不仅根据 owner 判定，不使用跨阶段 ACL cache；写后核验仍保留，未知/reparse 拒绝。快照哈希、恢复描述、备份与最终提交过程不变。 |
| 锁检查 | 将已经存在的 Restart Manager interop 编译前移至同一 Begin 进程检查路径后、实际等待旧进程前（避免在旧 guard 已退后才启动编译）；另记编译阶段。 | 真正 RM session、PID/创建时间比对和独占打开检查仍在进程释放后，全部执行；绝不强停进程，超时与回滚路径保留原规则。并未声称编译移动必然减少正常停机。 |

### 进一步提前准备与两阶段协议决策

第一轮已将安装器事务脚本和清单的提取前移到请求退出前，Sandbox 手动启动路径的目录/依赖准备也在旧程序仍运行时完成。第二轮保留这段，并在实际进程等待前预备锁检查 interop。没有为移出计时而额外复制或重复验证整个安装包。

如果把旧源码 hash/备份复制、快照保护进一步搬到旧托盘仍运行时，必须处理旧 DLL/映射读共享、取消/崩溃和抗篡改问题。仅按文件名、长度、mtime、版本号或 ACL owner 复用都不成立。将预备备份与正式恢复 journal 分离，只有同一受控事务可使用；进入切换后重新核对实际旧/新清单和字节、ACL/reparse、真实实例/文件占用、备份哈希及可变注册表/任务/快捷方式。锁拒绝需正常退出后走原有效路径或提交前拒绝；不能强制占用、写活动 payload 或以未验证的新内容启动。若重复 hash、额外 PowerShell 进程与 staging 反使确认→Ready 变长，不算端到端优化。更改 Inno [Files] 为不同目录切换也会改变真实安装、卸载和回滚语义，须另行原生证明，未做。

前述两阶段协议仍需原生双端实验：旧 relay 先停，未来含可信目标 capability 且两端确认的事务才能提前发起安装器；未知/旧目标保留原兼容路径。现有通用退出事件不是事务提交，`_exitPending` 在 busy 时可延后且可能抑制刷新，旧 setup 超时后不能撤销。不能简单去掉旧 relay 的 WaitForExit 或依赖“旧 PID 还活着”。未来由受控准备 → 可撤销确认 → 原子 StopCommit → 唯一恢复责任 → 最终一致性/释放验证 → 确定回滚描述 → 实际覆盖/验证/存活。必须测试 UAC/用户拒绝、busy/未保存、拒绝/超时后晚回调、Cancel 与 Commit 竞争、setup/relay 崩溃、旧 PID 再利用、重入/跨会话、journal 前/后失败及恢复失败。安全拒绝优先于达到 10 秒。第二轮不引入未经原生验证的新退出握手或改变旧版 relay、保护目录、权限/签名/发布策略。

## Cloud 实际验证（不是 Windows 原生）

- Linux PowerShell 7.4.13：`scripts/test_installer_transaction.ps1` 40 项通过（f58 34），新增实际 File/Missing/Directory 分类、目录目的拒绝、悬空链接再次检查、编译原有 interop 声明（仅编译，未调用 Windows RM）。继续覆盖真实文件字节、回滚、损坏恢复/陌生文件拒绝和用户资料保留。
- 同一 240 × 256 KiB 隔离 benchmark 的 3 组交替独立进程（每进程 3 次）；计时仅 inventory/plan/copy+hash snapshot，不覆盖 ACL、真实 Windows setup、RM 或 tray。毫秒原始值：
  - f58 plan：532, 239, 226；315, 263, 245；463, 222, 211。总计：1652,1153,765；961,899,808；1899,855,810。
  - R2 plan：288, 307, 125；242, 222, 128；211, 207, 120。总计：1542,1219,618；1059,789,631；1103,765,628。
  - 9 点中位：plan 245→211 ms（约 −14%），总计 899→789 ms（约 −12%）；存在冷暖和并行环境噪声，第一组总计中位反而较慢。不外推 Windows 5.181 s，也不声称 ACL/启动已实测变快。
- `scripts/test_desktop_package_ui.py` 3 项通过，安装器 UI/语言/固定权限和代码基线未改。Python 原生入口 fixture 语法检查成功。
- Windows x64 .NET SDK 8.0.400 交叉构建成功、0 警告/错误。Linux 默认引用工程 apphost 拷贝不支持，先使用同一参数构建引用再单独构建 Windows x64 LoginHelper，主工程 `-p:BuildProjectReferences=false --no-restore` 成功。Windows Desktop runtime/Inno/RM、真实 tray、设备不可在 Linux 运行，不记为原生通过。
- 新增真实 Windows 一次性 CI fixture：已正确 owner 的快照含拒绝 ACL 时必须拒绝；保持 lock、完整性、任务、启动、正常提前退出、回滚回归；真实运行托盘同候选覆盖后从实际诊断核对 first Tick/refresh/Idle 及两秒生存。未在 Linux 冒充原生栈。

## 原生验证与计时材料

待验收：Windows｜与 f58 同 OS / VM / 原公开旧安装包、同依赖、同用户隔离配置、同一覆盖入口，基于 R2 完整源码原生构建一次候选原 EXE，冻结 SHA-256/candidate ID。不要把源码版本仍为 0.6.46 的同名新包误装到日用。既有第一轮 Sandbox 真实测试和正式旧原包 SHA 见上一份交接。若采用正式 0.6.45→R2 0.6.46，使用已公开的旧 setup 原件（v1.0.54，SHA-256 `8e7bd900871f50e49074ff555b1a7cbab116693085f2b8d591c72c9e5e0373ed`）；若实际首轮是不同原版，优先复刻真实首轮条件。影响发布。

待验收：Windows｜复跑编译 setup 的明确授权拒绝/保护 ACL/链接/实际占用/故障回滚/活托盘退出/完整性/启动存活，先一次性 VM，不在普通机器伪造 Windows GitHub runner 环境。真实覆盖成功、旧资料、启动新路径/版本、实际服务可用不能只靠日志。影响发布。

新增日志：
- Setup/transaction/completion 保留 f58 标记。Begin 新 `lock_inspection_initialized` 单列 interop 编译成本；原 `payload_holders_released` 现在只含真实锁等待。
- completion 新 `tray_process_observed`、`tray_ready_event_opened`；`tray_ready_observed`、`tray_survival_confirmed` 和退出码仍分别记录。进程观察不是 ready。
- 实际 tray 的 `%LOCALAPPDATA%\AI-bot\diagnostics\tab5.log`：`INSTALLER_TRAY_TIMING result=ready_idle`，字段为 entry、protected_entry_verified、instance_acquired、service_initialization_returned、context_constructed、message_loop_entered、first_tick、first_refresh_entered、first_refresh_completed（若同步工作已完成）、ready_idle 的累计 Stopwatch 毫秒。日志时间为写入时刻，真实 Ready 以 completion/event 证据为准。service_initialization_returned 不保证设备成功；前台普通/模态授权可推迟或影响刷新，若未得到某字段记录未观测，不擅自填补。只有固定数字和阶段，不上传完整日用诊断。

统一 UTC 及原始时间精度；分别记录确认 T0、退出请求 TS、实际旧服务停止 T1（另计旧 PID+创建时间实际退出）、新正式服务可用 T2、新 Ready event R、存活 T3、Setup **实际进程退出** T4、末/首认证设备心跳 H0/H1。报告 T2−T0/ H1−T0、T2−T1/ H1−T1、H1−H0、R−TS、T3−T0、T4−T0。与 f58 对比同名口径 R−TS=15.226 s、准备→R=19.121 s、setup 全程=27.016 s。请如实分别列三轮冷/暖原始值、中位/最大；如果只能 VM 无设备，H0/H1=未测。不能把 Ready 写成认证心跳，也不把 exit request 写成实际停止。

待验收：Windows/TAB5｜另行授权后以同一冻结原包实测真实设备 uptime/认证心跳及资料保留，确认旧/新实际身份；设备固件、系统关机、钥匙串、外围不动。Mac/固件协议无变更。**第二轮目前没有 Windows 时间数据，不虚称低于 10 s；可证明的改善仍以首轮 Sandbox 数据和本轮 Linux 局部 A/B 为限。**
