# 正式候选快速晋级：独立工具候选（v1.0.56 后）

状态：云端独立开发，基线 b6d082a（#139 收尾已合入）。不改正在使用的安装程序、正式 Release、正式附件，不推送。下列是待真机验收的实现，不是已经达成 5 分钟的生产实测。

## 实际基线与口径

v1.0.56：确认 → 冻结 25m23s；Windows 原生任务约 32m39s；真实安装器上传 25.898s。确认 → 正式公开 61m38s；双站包/目录核验 68m05s。#138 PR CI 7m25s，合入后 push CI 8m31s；登记混入 release-manifest.json 和测试脚本，严格登记检查回退正确。#135 正常 Windows InstallerOnly 9m38s、Mac 固定签名 7m09s，单次 public self-test 约4min。不能把未变更的 Mac/固件不重建作为新增优化，也不能把准备期排除出总耗时。

新流程的目标是**用户既有候选确认至正式公开下载 ≤300s**。已有授权草稿预计 200s，未预上传但候选/CI/审查已就绪预计 300s；这是预算，不是实测。冷构建、必要真实设备操作、签名/授权故障、CI 尚未完成或多端大附件可能超过预算。在确认发生于候选未就绪时仍使用真实确认时间，不改口径。同步报告：
- 首次发布请求 → 登记/构建/全部验收记录完成 → 公开下载。
- 用户实际确认 → 公开下载验证完成。
- 公开后 Gitee、两站主页实际核验及完整验收收尾分别完成的时间。元数据检查不等于二进制/页面视觉验收；后者仍在真实发布记录中登记。

## 使用顺序（已有发布权限及实体设备约束不变）

1. 开发收敛至一个同一发布范围的集成 PR，保持其他来源提交和真实 trailers；**先**登记最终组件版本、双语最终日志及真实桌面平台，完成 `check_version`。不要在用户验收后追加登记 PR。保留正常审查、CI，先推送的动作需已有相应授权。不为试验创建正式标签或测试 Release。
2. 在干净 PR head（真实来源 C）调用只读 freeze。参数为实际 remote main 基线 B、已打开 PR 号、下一真实产品 tag、首次请求的实际 UTC 时间。产品 tag 只是本地锁定，不创建远端 tag。

   ```sh
   python scripts/release_fastpath.py freeze /path/to/lock.json --repository yaoyouzhong/AI-bot \
      --base <B> --pr <PR> --product-tag v1.0.57 --requested-at <actual-UTC>
   ```

   freeze 检查 open PR/source/base、远端版本冲突、完整正式版本及最终双语说明，从本地公开 catalog 判定待发范围并冻结精确 Git tree、版本和生成 notes 摘要。产品源或范围有变必重新冻结。正式晋级还会核对在线公开范围。固定版本注意需同步两个平台 project 镜像，不等于双端都发包。

3. 原生负责人在同一 C 的独立短路径干净 checkout 使用真实 OS 构建。各必需端并行；保留 native JSON 和完整日志（内部证据，不放公共附件）。路径必须在独立输出目录，不覆盖旧包。

   ```sh
   python scripts/release_fastpath.py native /path/to/lock.json windows /path/to/raw-win /path/to/win.json --windows-cache <explicit-short-trusted-cache>
   # On Apple Silicon, AIBOT_MAC_SIGN_MODE=fixed and approved fixed local signer configured:
   python3 scripts/release_fastpath.py native /path/to/lock.json macos /path/to/raw-mac /path/to/mac.json
   # Mac-only delivery needs corresponding source:
   python3 scripts/release_fastpath.py native /path/to/lock.json macos-source /path/to/raw-src /path/to/src.json
   # Only when the firmware is in the scope:
   python3 scripts/release_fastpath.py native /path/to/lock.json esp8266 /path/to/raw-esp /path/to/esp.json
   ```

   这些入口执行既有实际 package worker（非 mock），保留其成功/失败退出和日志，只有完整的成功 marker 序列、退出0、干净源码、原件完整预期库存及哈希均满足才 stamp。Mac 还要求固定签名 marker、实际 certificate zip 字段与严格验签。原生收据只是已运行包验证的内部记录，不是安装、真机或用户接受证明。普通 code CI 编译产物不得冒充正式包。所有收据和源 ZIP/portable 原件需在可信内部传递，摘要核对仍保留；这不是独立签名的构建 attestation。

   Windows 默认为完整 `package_windows_local.ps1`（保留 portable/source 审计文件），只发布 installer 和 checksum。现有 InstallerOnly 不是完整 seal 合同，本阶段**不伪造缺失 ZIP**。冷耗时须实测完整入口，不能拿旧 InstallerOnly 时间直接当新路径实测。新的可选短 cache 专用于已有真实依赖，继续使用原有 hash/签名/许可核对，依赖版本改变新建匹配 cache 子目录，校验失败停止而非自动删除或换源。TightVNC HIT/MISS 真实记录；正式 worker 的路径预算、证书和依赖检查不跳过；单独预检只在发现问题需要时用，不在每次打包前机械再跑一次。

   ESP8266 支持包装完整刷机材料+精简原件等价核验。TAB5 相邻独立工程还没有能用此入口真实运行、外部 SDK/config/source/固件绑定的原生证据生产者，因此本轮 fast freeze/绑定明确拒绝 TAB5，不给现有镜像补造源码身份；TAB5 继续现有首刷/升级镜像、对应源码和装置验收流程。将外部真实 builder 的回执协议完整接入后再启用 TAB5 快路径。

4. 传输原生文件到同一汇集目录（同 source），所有收据/原生日志单独保存。使用既有 `release_pipeline.py assemble ... --source <C> --require-stamps`，按真实组件和 platform 组装封存。Mac-only source 由上述源包命令提供；Windows 包包含 desktop source，双端不重复建立一份。无须生成新的正式二进制。检查 `CANDIDATE.json` 和原包、真实安装/启动/升级/rollback/资料保留/设备等必要验收后，以同 candidateId `record` 逐项登记，`status` 全部通过。时间字段 recordedAt 是实际登记时间，不倒填成较早的观察时间；证据文字记录具体实际场景和观察时间。已有准确原件记录不因换设备传输而失效；同条记录幂等保持时间。

5. 在既有 release-set plan 中新增 opt-in 字段（其余候选、实际 publisher 平台/账号、releasePr 仍按现有合同填写）：

   ```json
   {
     "fastPath": {
       "lock": "lock.json",
       "nativeReceipts": ["win.json"],
       "binding": "binding.json",
       "timing": "timing.json"
     }
   }
   ```

   `python scripts/release_fastpath.py bind /path/to/plan.json`
   `python scripts/release_pipeline.py promote-set /path/to/plan.json --publish`（不带 --execute：无远端修改；只验证本地绑定）。

   绑定对实际完整候选、原生库存、logs、component versions、精确 source、最终说明及验收逐项 hash。任何日志、候选、验收、计划改变均阻断，重新绑定新候选计划；旧 plan 不静默改回执。只读 preflight 不宣称 live PR/CI 通过。fast-path 禁止 deferred 或缩小实际未发范围。

6. 正常审查通过后 GitHub 以常规 merge 保留 head C 为第二父（不可 squash 成替代来源）；最终 main M 第一父必须是冻结 B，M、C、PR CI synthetic S 的 tree 完全相等。已有 `ci_scope.ancestor_native_jobs` 实际受保护 CI 回执检查：same PR、latest 成功 code run、近期、synthetic 两父和 tree、changes/tooling/alignment-check 及 actual changed scope + 交付范围所有必需 native jobs 均成功。任何 skipped/failed/stale/unknown、base 前移、树/模式/版本不同都退出，不改旧回执或豁免白名单。该首版有意保守：不能证明完全同树时回现有流程，而非隐式复用。组件标签仍点向 C，产品标签指向真正的 M，不能改写原包内提交。
   - 先 stage 草稿只在此前已有明确授权涵盖该操作时，在 merged M checkout 执行 `promote-set ... --execute`，通过服务端摘要核对。但不能在用户未授权时提前建草稿或合入。
   - 既有用户确认发布之后在同一 M 执行：
     ```sh
     python scripts/release_pipeline.py promote-set /path/to/plan.json --execute --publish --confirmed-at <actual-confirm-UTC>
     ```
     不是一次新的产品确认。此参数本身不是授权凭证，执行者仍必须具有明确用户发布授权及官方 publisher 身份。若草稿完整已上传，验证白名单/状态/大小/服务器 SHA 后不再调用上传入口。若缺少真实附件则用既有有界断点恢复；已经上传的不同字节或未知资产停止，不 clobber 完整但不匹配的附件。既有上传 401/403 均停止，正常授权续传，不绕过审批。竞争版本、product tag 错目标或 main 前移停止；发布前复查当前同一草稿、摘要/标签及不存在更新的 public product；项目单发布负责人协调，非原子跨 GitHub/Git 锁。
   - 公开后 read-only 匿名 Latest、全部实际公开下载 URL HEAD 长度及公开 SHA256SUMS 自身实际下载 digest 与 server manifest；这证明公开可取和可信服务器摘要，不是假称逐个全量重下。真实 GitHub closeout 随现有入口运行；失败后只完成收尾，不重打包、不覆盖已公开内容。若 main 已推进或新版本覆盖了 Latest，使用既有 closeout 核对入口，不移动已发布 tag。

7. 从原计划 timing JSON 获取所有阶段 UTC 时间戳/monotonic duration、失败原因类别、首次请求/确认/实际 publishedAt/公共下载验证、期间累计时长。retry 保持首次确认原文，不重置。原生报告保留各自 build/marker/exit 和日志内分段（Windows 路径/依赖/源码/compile/installer/extracted checks/文件复制；Mac preflight/Swift/signed app/archive；ESP 命令耗时）。Gitee 上传仍由已授权发布者使用现有方式并行同步最新五类必要附件和摘要（未变组件复用既有原件，不上传图库），不为本新工具创造额外上传流程或权限。镜像及两站实际原文检查可并行运行，但**写入同一 timing JSON 的命令串行**：

   ```sh
   python scripts/release_fastpath.py finish /path/to/plan.json gitee
   python scripts/release_fastpath.py finish /path/to/plan.json homepage
   ```

   gitee 检查对应正式 Latest 及完整附件白名单/公开 checksum；homepage 获取 GitHub 与 Gitee 实际公开 raw README 中英文与 download-catalog，核对最新产品和版本。这两个仅记 metadata_verified，实际镜像二进制链接/校验、双站页面 UI/截图/播放/安装说明、全部必要真实验收仍按原清单记录实际完成时间。不要把创建 closeout PR 的时间表示为主页已公开。

## Windows public self-test 异常边界

v1.0.56 出现过 suite success 文字但实际异常退出；原 worker 缺最终 marker，不得作成功。现有同包复查 276 秒退出0是原包复查证据，不证明第一次成功。此轮修正：
- 隐藏桌面进程等待由无限变为默认900s（超时仅终止本次自己创建的进程句柄，等待最多10s；超时一律失败，绝不以 success 文字替代）。
- 输出实际桌面创建、进程启动/结束（含真实 exit）、句柄/desktop 清理耗时；外层仅在真实退出0、cleanup 成功、恰一条 suite marker且无 failed marker 时打印 PUBLIC_SELF_TEST_DESKTOP_OK。逐阶段完整 package markers 必须有序，wrapper 自身 exit0，结果才可封存。
- 已核对 ComputerControlSelfTest.Run 的两次调用：同函数完全相同测试序列，入参仅独立 fixture 路径，无不同测试模式。保留一次运行，使用 artifacts 下唯一 fresh 目录保留实际证据，不改变断言和覆盖场景。记录该测试和整个 suite 真实耗时，**未在 Linux 虚报节省时间**。
- Windows runner 新增真实隔离小型 .NET fixture：正常、成功文字但 exit7、成功文字但挂起、零退出但无 marker 四种，经同一个 run_public_self_test.ps1 入口验证。无真实安装或居民进程操作。云端未运行 Powershell/.NET/Windows UI，因此仍待 Windows 原生 CI/开发机验收。异常退出根因尚未证实，不以 guard 改善宣称消除 CLR/桌面生命周期异常；现有外层 job group lease 清理策略未降低保护，若有遗留 descendant 仍需实际诊断，不伪造清理成功。

## 验收计划

云端本地工具合同包括实际 CLI promote-set dry-run、同包 staging 后确认晋级的 mock remote 入口（第二次不调用 uploader），错版本、错 source/tree、CI skipped、异常退出/缺 marker、收据/log/file 改变、验收改变、同包固定 Mac ZIP、ESP 完整/精简包、无真实证据时 fail-closed、发布下载长度和 checksum、重试保留原确认时间。mock 仅测程序控制流，不是生产上传、签名或硬件回执。

下一次获授权新候选再运行实际原生包、Windows hidden fixture + 真实 payload、Mac fixed signer（若本轮涉及）、设备（若本轮涉及），记录冷/热缓存观察、实际原生 EXIT/markers、rollback/升级/资料保留。用用户正常发布入口观察至少连续三次可用候选；样本少仅报每次真实墙钟/最大值，不能声称 p95；首次冷构建与多端候选另列。未达5分钟据证据继续改，绝不省略关键验收。
