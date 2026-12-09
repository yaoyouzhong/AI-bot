# Windows 覆盖升级事务交接 / Windows overlay upgrade handoff

- 来源：Cloud，`codex-cloud-aibot`；独立分支 `codex/windows-overlay-upgrade`，基于正式 main `b96952a759d391d0c42a8f51af935c02a9536b81`。
- 终点：独立 PR、Cloud 可运行回归、Windows CI、Windows Work 最小验收清单。没有安装到用户设备、合入、标签或发布授权。
- 原事项证据：`AI-bot-v1.0.53-Windows-three-upgrades-and-installer-evidence.zip`，Library ID `libfile_fde3_f-ddca4b42e2908191961ddc466087a2b7_e7441d288f20819193e3827b6d2324cb`，15261 字节，SHA-256 `26fdc58cd0bda6fe0d30f221e283181f175ec268e1e3a5ac3de3698025d1fe3a`。读取了原交接、旧运行库路径/哈希、安装结果及脱敏日志。首次 DLL 占用的实际持有者仍未知；不归因为托盘或守护进程。

## 用户行为与实现

旧行为：托盘互斥体消失后立即覆盖；Inno 只写入新包，留下旧包废弃运行库。严格 payload 校验因此拒绝注册。`ssPostInstall` 中抛异常没有设置 Setup 的失败退出码，外层看到 0。

新行为：

1. 复用原 SID 退出事件、刷机保护、45 秒托盘等待及受保护固定安装路径检查。再有界等待安装目录内的桥接/守护进程，以及 Restart Manager 和独占读检查确认的文件持有者；Restart Manager 中的历史已退出记录以 PID+创建时间向内核核对，不把退出历史当作仍在占用；不调用强杀或 Restart Manager 关闭接口。其他会话或无法安全识别/正常退出的持有者只会阻止本次升级。
2. 内嵌新包完整 FILES 清单；读取旧安装的管理员保护 FILES 清单，逐项验证已有目标的 SHA-256。新包或外部修改导致当前字节既不匹配旧清单、也不匹配新清单时，必须非零失败并保留原文件及受保护快照；不能为完成回滚而覆盖未知字节。拒绝缺失清单、修改过的替换目标、路径别名、重复大小写项和重解析点。旧清单不含的新目标若已有同名文件则阻止覆盖。
3. 只清理旧清单减去新清单中的顶层程序 DLL/必要入口、`runtimes` 和 `LoginHelper` 文件。`Assets`、图库、配置、资料及未知目录不属于废弃清理范围。未知文件保留；若未知文件导致严格 payload 验证失败则升级失败并回滚，不放宽校验。
4. 对已经发生过旧覆盖安装、旧 FILES 已被覆盖的 0.6.43→0.6.44 情况，内嵌十项兼容清单，路径和 SHA-256 逐项取自上述旧正式包对照证据。仅当该路径不在新包且字节完全匹配时处理；同名不同内容保留并阻止升级。清单中没有本机路径、账号或其他日志内容。
5. 复用 Inno 处理安装/卸载登记和快捷方式，增加管理员保护 `.install-<32 hex>` 事务快照，先完整验证备份再移除废弃文件。失败时按清单恢复旧字节、清单、原 ACL、Inno 元数据、卸载登记和所触及快捷方式；成功才清理这份快照。回滚证据保留为 `.retired-…`，不递归删除未知内容。中断后遗留未决 plan 会阻止下一次覆盖，保留可恢复证据。
6. 同步调用正式 `--complete-installer register|start`：仍用既有 `BridgeInstallation.Read/Configure`、任务注册和防火墙策略。注册/启动失败恢复原可信任务 XML、DACL、登录开关、Run 值、端口设置及新添的防火墙规则。安装末尾启动托盘时等待真实目标路径/用户进程的第一轮消息循环和两秒存活确认；任务提交本身不算启动成功。无法正常退出的失败进程阻止完整回滚并明确保留快照。
7. `GetCustomSetupExitCode` 将子入口非零码传给 Setup 调用方；创建进程失败/无法验证结果返回非零。安装事务/子入口诊断写入 Setup 日志，恢复失败单列 `INSTALLER_ROLLBACK_INCOMPLETE`。内置更新 relay 先取得进程句柄、等待并刷新退出码，保留 3010 和安装失败码。首装可选电脑解锁组件仍用原有组件自回滚/未完成提示，现返回非零，不把它记为全部完成。

适用边界：此改动仅针对 Windows 安装及自动升级；不改版本号、协议、固件、macOS、签名、ACL/UAC 策略或完整性要求。手动与静默安装均在提交事务前同步验证启动；取消原完成页的延迟可选启动项，需系统重启时保留登记并由 3010 和独立完成文案明确交付重启要求，由用户保存工作后自行重启，不自动重启系统；安装失败优先返回失败码，避免 Inno 的重启码掩盖失败。正常成功启动不证明之后无限期健康。

## UI 设计与渲染

仅修改既有完成页的失败/待重启状态：沿用原页尺寸、字体、间距和按钮，正文使用完成页剩余空白高度，避免长错误说明被默认短正文高度截断；不新增控件；移除已由事务内同步启动取代的完成页启动复选框；失败标题先说明未完成，正文说明恢复尝试、保留日志及未完成恢复时停止重试。中英双语都从现有资源目录生成。`resource-preview.iss` 增加 `install-failed` 和 `restart-required` 原生预览，检查标题/正文边界和截断，包含于既有 12 张/语言的 action-free 渲染回归。Cloud 不冒充 Windows 原生视觉验收；需读取 CI PNG 后记录结果。

## 自动验证与证据边界

- `scripts/test_installer_transaction.ps1`：Cloud PowerShell 7 实际文件回归，30 项；覆盖真实旧字节恢复、旧清单迁移、旧清单已被覆盖的兼容迁移、独立修改拒绝、未知同名目标拒绝、用户/图库/未知文件保留、路径/重复清单拒绝、幂等恢复。Windows CI 另用系统 Windows PowerShell 5.1 执行：Linux 符号链接夹具由真实 Windows Junction 夹具替代，仍为 30 项；两端结果分别记录。
- `scripts/test_installer_upgrade.py`：仅允许全新、一次性 Windows Actions runner，从正式 `setup.iss` 编译实际 Setup 并安装；真实句柄锁有界阻止覆盖/暂时解除后继续、非零子码 17 触发恢复、旧字节/FILES/卸载元数据恢复、成功清理旧库、用户数据保留（含真实 Roaming AppData 设置、设备清单和用户图库夹具）。先使用明确标注的子入口夹具验证精确退出码，再用当前源码实际 Windows 发布程序分别测试错误哈希、未知 payload、任务冲突、任务时限导致的真实启动早退（恢复原 XML/DACL/禁用登录选择）、正常任务注册及托盘就绪。WebView 检测标记仅避免运行依赖安装器；不连接物理设备。这些结果不能冒充后文的真实旧正式包或实机设备验收。
- Windows CI 继续执行原生 build、`--status-once`、公共回归及中英安装器渲染。Cloud 交叉编译的结果不替代这些原生检查。
- 脱敏 ZIP、正式旧包、个人数据和候选二进制均不进入源码 PR。

## Windows Work 最小实机验收清单（待 Dot 调度）

由 Windows Work 在获批后执行；本 PR 不安装到用户设备。先在隔离 Windows 用户/VM 完成自动可测项，再由实际持有设备的 Work 补最后一项。

1. 绑定本 PR 最终源码 SHA 和候选 Setup SHA-256，保留原正式 0.6.43+5ffffa3 包、其清单/哈希、安装登记、登录任务、快捷方式及用户资料备份。记录程序实际路径、版本和资料摘要；不要改签名、UAC、ACL、配对或设备固件。
2. 从真实旧包覆盖升级：保持托盘和守护正常运行，通过实际 Setup 与内置更新入口各验证一次；检查正常退出、有界等待、十项废弃旧库精确处理、FILES/严格 payload 校验、任务动作/权限、托盘路径和版本。并行的其他应用必须保留。关掉产品后持有旧 DLL 的隔离夹具应使升级有界失败且原字节可恢复；释放后正常升级。
3. 在 VM 复现旧 FILES 已被 0.6.44 覆盖、十项旧文件残留的状态，验证内嵌兼容清单迁移。另放同名不同哈希文件、未知 DLL、路径/ACL/链接异常，分别确认非零失败与保留；不要在用户正常安装目录注入测试故障。
4. 在 VM 用受控任务冲突/拒绝注册和受控启动早退分别注入失败；实际 Setup/内置更新必须非零，明确显示未完成；旧程序字节、清单、任务 XML/DACL/登录开关、端口、卸载登记、快捷方式和用户资料回到基线。验证新进程正常退出；如被卡住，不强杀或声称回滚成功，登记快照路径和缺项。成功升级再正常回滚旧候选，确认资料格式兼容。
5. 查看中英 `install-failed` 原生完成页：无成功标题、无启动选项、文字可读且不截断。首装解锁组件取消/失败需明确未完成和非零；请求重启的结果应保留 3010。
6. 用户实际设备只检查正常候选原包：现有配对、图库、解锁开关/凭据、USB/Wi-Fi 恢复及四端原有对齐状态均保持。按原流程保护用户当前设备展示选择，不为猜测安装问题反复刷固件。

交接状态：Cloud 负责实现/PR/CI；Dot 负责调度 Windows Work。Windows Work 将原包身份、实测结果、失败日志及余项回填本文件/原事项。未经真实旧包、真实任务与启动回滚、资料保留验收，不合入或发布。

## English

The Windows installer now waits for normal product exit and payload release, uses protected old/new inventories plus ten evidence-bound legacy hashes for precise obsolete-program cleanup, snapshots overwritten files and installer metadata, and propagates synchronous registration/start failures. Existing integrity, signing, ACL/UAC and path guards remain mandatory. Unknown/user/gallery files are retained; an unknown payload member can still cause verification to fail and trigger recovery.

Portable tests execute real filesystem recovery. Disposable Windows CI compiles the production Setup and tests real locked handles and child status propagation first with a synthetic child, then with the actual current native product for hash/inventory, task failure, startup failure and ready-tray checks; real legacy release binaries and devices remain pending. Windows Work must validate the exact candidate from real old releases, task/readiness failure recovery, data preservation and device continuity. No installation on the user's device, merge, tag or publication is part of this delivery.
