# Windows 桥接覆盖升级关键路径与计时（2026-12-10）

## 来源、范围与通过标准

- 发起端：Codex Cloud（Linux）；接收端：Windows。基线 `68b2d27e`（2026-12-10 实际 fetch 的 `origin/main`，桥接 0.6.46），独立分支 `codex/windows-upgrade-timing`。本轮不改 VERSION、不改视觉、不改发布/构建策略、不合入、不发布、不动日用安装或设备。
- 目标：正常、无文件占用、已具备依赖的正式安装覆盖升级，尽量使确认升级至新桥接可用及设备首个认证心跳均在 10 秒以内，也单独记录实际不可用窗口。不是首装、拒绝授权、依赖安装、慢退出或回滚的强制超时预算；不能以跳过完整性、权限、回滚或启动存活换取达标。
- 用户提供的本地 0.6.45 → 0.6.46（12/10 17:25–17:26）：TAB5 心跳间隔 70.3 s、设备 uptime 连续；前置 4.8 s、Begin 32.9 s、覆盖 8.3 s、完整性/注册/启动 17.7 s、Commit 6.9 s。各阶段内部尚无时间分解，不能据此预测新版本的 Windows 实测时间。

## 原始关键路径与本轮改动

| 路径 | 现状 / 本轮变化 |
| --- | --- |
| UI 确认 → `DesktopUpdate.StartAfterExit` | 旧桥接对已下载的原包校验、复制到受保护位置并复验 SHA-256 后，先退出旧托盘，PowerShell relay 等旧 PID 退出才启动安装器。未改变原包验证及退出前用户数据检查。旧 0.6.46 已发布的 relay 无法被新安装包追溯改变。 |
| Inno `PrepareToInstall` | 原已进行固定路径、保护目录、依赖检查；将安装事务脚本和两个清单从固实压缩包提取到临时位置移到 RequestBridgeShutdown 之前，手动启动安装器且旧托盘仍在运行时有效。没有把未验证的内容写入安装目录，没有新增授权或绕过 UAC。内置升级若由旧 relay 发起，仍需计入这段不可用时间。 |
| `payload_transaction.ps1 Begin` | root / pending recovery / 清单及路径 → 旧进程退出 / Restart Manager 与独占打开检查 → 原文件完整哈希及退役计划 → ACL、卸载元数据、注册表、快捷方式快照 → 备份复制/哈希 → 快照保护 / 退役文件移除。以 .NET 路径/属性 API 替代逐层 PowerShell Provider、管道和重复目录创建；仍逐次检查每个路径祖先（无缓存），仅允许实际不存在的路径，更早拒绝悬空链接，其余错误中止；ACL 规则本身不变：留档使用同一份已验证的 ACL descriptor，避免不相关的第二次读取；快照拥有者本身已是 Administrators 时不重复写 ACL，但仍重新读回完整验证。无 ACL 缓存或跳过。未改变哈希、RM、备份、写入/回滚边界。 |
| Inno 文件覆盖 | 原完整覆盖流程不变；开始/结束计时。 |
| `InstallerCompletion.Run` | 旧普通同路径覆盖的完整 `Read(machine)`、`Read(previous=machine)`、`Configure()` 内再次 `Read(previous=machine)` 和 `Read(machine)`，共 4 次（静态调用计数，不是耗时）。现在现有安装 gate 覆盖同一完成事务；初次已验证的同一受保护机器路径只复用于上一注册位置/端口，不复用切换前最终验证。仍重新检查实际注册目标，并重新完整 `Read(machine)`，比较 owner、端口与清单身份；不一致或消失明确失败，不走旧目录创建分支。该路径完整扫描从 4 次到 2 次；非同路径分支保留原有独立核验。新托盘进程仍独立 `BridgeElevation.EnsureTray` 验证；原 task 快照、firewall 事务和失败回滚不变，2 秒存活观察不缩短。 |
| `Commit` | 成功确认后仍重新校验恢复快照，精确删除已知字节；未知内容不递归删除。清理耗时独立记录，不以 setup 退出代替服务恢复。 |

没有预先复制任一仍被锁占用的 DLL，也不以预校验结果替代正式切换检查。下一阶段如果 Windows 实测仍慢，应优先考虑**旧托盘继续服务时启动候选正式安装器**（含正常授权、准备、只读预校验），再由安装器发起明确的停止/撤销握手。现有旧托盘的退出请求可因刷机/任务繁忙或未保存窗口而延后；安装器若先失败而退出请求仍悬挂，不能让旧托盘在安装器结束后才退出且无人重启。因此不能简单删掉 relay 的 PID 等待、不能将“正在运行”当作未来不会退出。需要独立测试授权拒绝、安装准备失败、退出取消、超时晚退出、重入、旧 PID 身份，以及备份中锁文件的降级路径。先只移动有合法读访问且有明确保护身份的准备，切换前复核全部必要身份、ACL/reparse、清单/快照内容和锁占用；备份无法读时必须等释放，不绕过。该工作不在本轮首个低风险补丁内。

## 实测与可复现方法

- Linux + PowerShell 7.4.13，隔离文件样本：240 个 256 KiB 文件（60 MiB），只测生产库里的 Read-PayloadInventory / New-PayloadPlan / Save-PayloadSnapshot；**无 Windows ACL、Restart Manager、Inno、实际 tray 和设备**。相同输入、分别独立进程，三轮实耗（毫秒）：

| 版本 | 第1轮 清单/计划/快照/总计 | 第2轮 | 第3轮 | 总计中位 |
| --- | --- | --- | --- | --- |
| 68b2d27e | 627 / 1642 / 2816 / 5085 | 192 / 1030 / 1467 / 2689 | 76 / 821 / 1550 / 2447 | 2689 |
| 本轮 | 313 / 386 / 418 / 1117 | 291 / 315 / 351 / 957 | 186 / 327 / 347 / 860 | 957 |

中位样本下降 1732 ms（约 64%）；此数据只能证明隔离文件处理改善，不能外推到 32.9 s Begin 或 70.3 s 设备心跳窗口。脚本 `scripts/benchmark_installer_transaction.ps1` 可接受 `-Helper <baseline.ps1>` 做复跑；不在安装目录生成数据。

- `scripts/test_installer_transaction.ps1`：Linux 上 34 项通过（基线 30），真实文件字节覆盖、退役文件迁移、用户/未知文件保留、回滚及幂等、已知/未知文件改动拒绝、损坏恢复快照先拒绝且不改目标、非法路径/目录链接、先前检查后新出现悬空链接拒绝。Windows junction 分支待原生执行。
- Linux .NET SDK 8.0.400：Windows x64 交叉构建（先独立构建 LoginHelper，随后主工程跳过重复项目引用构建；`-p:EnableWindowsTargeting=true -p:AppendRuntimeIdentifierToOutputPath=false -r win-x64 --self-contained false`）；原始无参数 Linux build 因 Windows Targeting 不支持失败，直接互建因 Linux helper apphost 无 .exe 失败，分开构建后成功。直接尝试 `dotnet exec ... --status-once` 返回 150（缺 Microsoft.WindowsDesktop.App 8.0.0）；Windows Desktop runtime / WinForms / Inno 在该环境不可执行，不把交叉构建记为原生 build/status-once 或原包验收。
- `scripts/test_desktop_package_ui.py` 三项通过；仅更新有意调整的 setup/shutdown 源码契约哈希，安装器 UI 文案、资源、Setup/Files/Icons/权限设置均未改。
- `scripts/test_installer_upgrade.py` 保留现有编译安装器真实入口故障注入（长/短文件锁、子进程失败、完整性、任务注册冲突、禁止需求启动、托盘正常提前退出、回滚任务 XML/ACL/资料等）；新增一次性 runner 的错误 ACL 拒绝（恢复原 ACL，核对文件字节未改且没有事务日志），并以刚启动的实际托盘再次运行**同一测试包**的覆盖，校验 setup / transaction / completion 阶段顺序、正常退出事件及同路径最终验证与存活。云端仅 Python 语法检查；Windows CI 原生测试待运行。该 fixture 仅允许 Windows GitHub Actions 的一次性 runner，不能在日用机运行或伪造 runner 环境变量。

## 原生计时字段与隔离验收

- Setup 日志 `INSTALLER_TIMING`（Inno 自带带毫秒时间戳）：prepare_begin、directory_prepared、prerequisites_checked、transaction_inputs_extracted、shutdown_check_begin、bridge_exit_signaled（确实发出信号时才有）、shutdown_check_end、transaction_begin/end、overlay_begin/end、completion_begin/end、commit_end、setup_deinitialize（退出前的清理标记，不等于进程实际退出）。
- PowerShell `INSTALLER_TRANSACTION_TIMING`：mode、stage、Stopwatch elapsedMs、相邻阶段 durationMs、UTC；Begin 细分 root/pending、清单路径、进程、文件持有者、哈希计划、元数据 ACL、注册表/快捷方式、快照复制校验、快照保护、退役删除，Rollback/Commit 也记录阶段与失败。
- C# `INSTALLER_COMPLETION_TIMING`：初次完整扫描、注册快照、同路径复用/非同路径检查、firewall、最终清单验证、配置注册、task 启动、tray ready 事件、2 秒存活验证及提交；Stopwatch duration/elapsedMs 与 UTC。仅固定阶段和数字，无新增个人资料。
- 原生记录同一时钟基准（UTC 或明确带时区的时间，设备时间若不能对齐则用同一主机记录接收时间）。记录确认升级 T0，实际旧进程/服务停止 T1，新进程 PID/路径/版本且正式服务可用 T2，存活确认 T3，设备最后一个旧心跳 H0、首个新桥接认证且有效的心跳 H1（含设备 uptime、版本/当前连接证据），setup 进程实际退出 T4 和退出码。报告 T2−T0、H1−T0（两个端到端），T2−T1、H1−T1（停止后的服务/设备恢复），H1−H0（观察的心跳间隔，含正常采样周期），T3−T0、T4−T0；如无其中任何证据写“未测”，不将 tray ready、setup 退出或设备 uptime 替代认证心跳。记录每个组件阶段，至少正常覆盖多次，分别列实值/中位/最大值，不把预处理挪出计时即可算达标。
- 待验收：Windows｜一次性原生 CI：运行现有 installer language/download 与 `test_installer_transaction.ps1`、`test_installer_upgrade.py`；所有故障/拒绝/回滚、原生 ACL/reparse、实际运行托盘覆盖及新日志顺序通过；`dotnet build ... -c Release` 与 `--status-once` 在隔离环境执行。影响发布。
- 待验收：Windows｜Windows Sandbox / 一次性原生 VM 中用正式公开旧版（0.6.46 或独立授权指定的旧版）原安装包，记录 SHA-256、安装目录、登录任务、用户配置、快捷方式；使用最终冻结候选原安装包实际覆盖并验证资料保留、准确版本、正式路径、新进程、任务正常运行及阶段时间；不要用同版本 fixture 冒充旧→新。分别测手动启动安装器旧托盘仍运行，以及内置更新旧 relay（预期旧 relay 的停机前置限制仍在）。缺失正常 Windows Sandbox 的设备接口时该环境只做无设备测试，不伪造心跳。
- 待验收：Windows/TAB5｜独立授权后在正式旧版→**同一验收候选原包**覆盖，记录候选 ID、源码和包 SHA-256，核对实际设备连续 uptime、配置/授权保持、认证心跳与上述计时。未获得实机授权不得启动安装，不涉及系统关机、钥匙串、外围设备。影响发布。Mac 和固件没有改动；接收端核对无共同协议变化即可。

**结论：10 秒尚未达成或证实；目前仅有云端文件处理 A/B 实测与静态调用次数下降。下一轮先拿到 Windows 分段真实数据，再决定是否推进更大退出/切换事务改造。**
