# TAB5 0.2.330-ui R3 Antigravity 额度候选 / Antigravity quota candidate

本覆盖层以 329-R3 **公开不变源码 ZIP** 为基线（SHA-256 `0eb19613806b49187a5f7899db0b48633be9d5a3509db02644467ddc0747a5d3`，已发布构建提交 `94806d46d81451b42e24813bbb221be94caf10a0`）。既有 11 个 `quotaDetails` 索引不变；在「模型额度」下拉末尾添加 `Antigravity`，索引 11；R5 增加 Google 总览模型；R6 调整选择网格；R7 校正列表标签为 `Gemini`，R8 统一总览设置与卡片的品牌名称（Gemini、GLM、千帆/Qianfan、MiMo），首排严格为 Codex、Claude、Gemini。R9 仅 Claude/Gemini 首页额度为独立 5h 与 Weekly 双窗显示，并按用户随后明确授权集成官方 Gemini 标识（不宣称 Google 已批准或背书），总览设置／卡片和会话状态切换共用标识。R1 将 R9 功能源码重编为 0.2.330-ui；用户进一步授权 **0.2.330-ui / internal R2**：实际首页卡片优先顺序为 Codex、Claude、Gemini，后接原供应商相对次序；自动仅选择真实可显示额度，Gemini 任一合法 5h 或周窗即具有资格。手选集合、未知状态、索引、最多三个和原数据口径不变。R2 源码及离线 LVGL 已验证；其后已批准一期 R3 详见文末，当前覆盖层为 R3 待验候选。原 R7 默认关闭的仅本地 CLI/ACP 只读连接状态页现默认启用；不支持既有 App/IDE 会话、聊天或远程操作。此页读取可选 `quotas.antigravity`，不将订阅组映射到各已有供应商的使用量或余额字段。

## R4 额度详情设计约定 / R4 detail design

- 入口沿用 280×48 px 下拉控件，保持原导航、点击及默认 Codex 行为。R4 初始入口仅为详情下拉；R5 追加本地总览选择及整卡跳转，见下文。
- 1280×720 横向现有深色工作台：标题状态位于下拉右方，原卡片位置 `(0,64)`，1220×448 px。按固定三个模型组行显示，5 小时和周窗口列并排；24/30 px 字体，内容留白、行分隔，与既有色与字体一致。每窗口只能显示剩余比例或计数之一；同时存在两个非空字段（含错误类型）时剩余额度为未知，独立合法的重置时间仍可显示；重置采用注明 UTC 的年月日及小时分钟，不猜测本地时区。
- 状态文案分别区分未安装、版本过旧、数据格式不兼容、暂不可用、旧桥接无数据、成功、缓存（含桥接断连）；未知值用 `--`，不制造 0 或额度总量。禁用窗口仅标示停用。旧数据仅在明确缓存标记下显示。
- 卡片底部始终说明 Antigravity CLI 的订阅额度与 Gemini API Key 独立项目的口径不同；没有 API 项目余额，也不设任何登录/执行按钮。中英文分组、窗口、状态、说明跟随设备语言切换。
- 其他供应商仍使用原组件，进出此页不改变设备设置或历史余额；不增加任何会话操作能力，不采集账号或凭据，不引入新图片、字体二进制或网络通道。

The detail picker keeps all old indices and gains a last entry. R5 adds the corresponding overview choice without renumbering, changing the original defaults, or migrating the persisted schema. The dedicated read-only card shows three known subscription groups, two windows per row, exclusive remaining percent OR count (both non-null -> unknown), UTC reset times and cached/unknown states. The API-key scope is explicitly separate. No device commands or account actions are added.

## 精确重放 / Exact source replay

本目录是开发增量，不是完整源码 ZIP 或发布附件。将正式公开的 [329-R3 源码 ZIP](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.54/AI-bot-tab5-0.2.329-ui-source.zip) 保存在隔离目录，运行：

```sh
python docs/development/tab5-329-google-quota/replay.py /path/to/AI-bot-tab5-0.2.329-ui-source.zip /new/isolated/google-tab5
```

该脚本先核对 ZIP 摘要、CRC、全部 1159 项清单与文件，再验证覆盖层 SHA-256、`git apply --check` 并应用，R2 时最后复验 1168 项源包成员/新增文件（R3 为 1174 项）（含此次图标原始与归一化 PNG 的 Git 二进制差分）。`overlay-manifest.json` 列出每个改动文件的原/新摘要。除 R9 清单列出的 18 份额度/总览、只读会话状态、预览验证与 Gemini 标识来源／生成覆盖文件以及两份 330-R2 身份文件（共 20 份；R2 还更新原总览与预览文件）外，归档成员不变。语言文本使用既有字体及语言切换机制；指针和缓存状态保存在既有 UI 工作区 PSRAM，详情首次进入才创建卡片；总览追加选择的指针也移至 PSRAM，未扩展静态内部 SRAM。R2 历史候选公开版本为 0.2.330-ui、内部标记 R2；R3 现行候选内部标记 R3；历史公开 ZIP 仍固定 329-R3。分区、SDK/依赖锁和配置均未修改；验收以真实嵌入式身份及摘要判定，不允许将此开发镜像误作原有 R3 发布镜像。

## 离线入口与端侧交接 / Offline and native handoff

重放完成后 `source/` 是独立候选。仅使用已安装的固定 ESP-IDF 5.4.2、NimBLE 与 `dependencies.lock` 中依赖；缺任一工具或材料时记录待验，不安装。按归档流程应用已知 SDK/managed-component 补丁。勿登录 Google，勿连接或操作真机。

- Windows：在重放后的源码目录分别设置 `$env:TAB5_GOOGLE_QUOTA_ONLY='1'` 或 `$env:TAB5_GOOGLE_OVERVIEW_ONLY='1'`（勿同时设置），从 `firmware/main/tab5_ui_outline.zlib` 用 Python 标准库 zlib 解压至隔离路径并设置 `$env:TAB5_VECTOR_FONT_RAW` 为该文件的绝对路径，然后运行现有 `scripts/preview-ui.ps1 -OutputDirectory <isolated-output>`；固件构建入口 `scripts/build.ps1 -LocalArt -LocalVersion 0.2.330-ui`，**不要使用 `-Flash`**。记录日志、应用 SHA-256、实际容量和两库 SRAM 检查。
- macOS/Linux：提供已安装并按锁定源树打补丁的 LVGL 9.2.2 和 SDK；使用本目录 `host-preview` CMake 包装真实源码渲染器（Linux 已通过；macOS 待系统验证）。

```sh
SRC=/absolute/path/to/google-tab5/source
IDF=/absolute/path/to/existing/pinned/esp-idf
OUT=/absolute/path/to/isolated/preview-output
BUILD=/absolute/path/to/isolated/preview-build
mkdir -p "$OUT"
python -c 'import pathlib,sys,zlib; pathlib.Path(sys.argv[2]).write_bytes(zlib.decompress(pathlib.Path(sys.argv[1]).read_bytes()))' "$SRC/firmware/main/tab5_ui_outline.zlib" "$OUT/font.raw"
cmake -S docs/development/tab5-329-google-quota/host-preview -B "$BUILD" -G Ninja -DTAB5_SOURCE="$SRC" -DTAB5_IDF="$IDF"
cmake --build "$BUILD" --target ui-preview --parallel 2
(cd "$OUT" && TAB5_VECTOR_FONT_RAW="$OUT/font.raw" TAB5_GOOGLE_QUOTA_ONLY=1 "$BUILD/ui-preview")
(cd "$OUT" && TAB5_VECTOR_FONT_RAW="$OUT/font.raw" TAB5_GOOGLE_OVERVIEW_ONLY=1 "$BUILD/ui-preview")
```

Windows/macOS 的真实装机、账号、设备三通道及用户现场验证仍待授权与具备条件，不能用云端编译或截图冒充。后续用户开通服务时，核对真实 `agy usage --json` 是否与主机规范化格式一致，验证无登录/旧版本/账号切换、自动缓存与恢复、三通道和双语言实际菜单、页面交互，不应记录账号、凭据、会话原文或完整 CLI 输出。未展示 App/IDE 私有会话或自建会话控制按钮。

## R4 历史云端合成验收 / Prior R4 cloud validation

以下仅记录 R4（上一候选提交 `cfe1e05b12b2d404b9bc6d0e337025e5a3cf313b`）的历史结果；本次 R5 交付以新的覆盖层及后文结果为准。R4 机器记录可从该提交的同路径 `acceptance.json` 查阅。

- **通过**：源包全部 1159 项校验；覆盖层重新播放及 1161 项结果校验；`TAB5_GOOGLE_QUOTA_ONLY=1` 验证真实下拉入口、全部旧 11 模型索引及原 Claude/Codex/PAYG 数值、三组两个窗口、剩余比例与计数互斥、矛盾双字段未知及独立有效重置时间、零/满值、未知、禁用、无效、重复、缓存和断链、来源不符、双语切换；`TAB5_LANGUAGE_ONLY=1`（206 次切换，原草稿/配置不变）、`TAB5_CLOUD_ACTIVITY_ONLY=1` 均通过。
- **视觉通过**：1280×720 实际离屏渲染并人工检查正常中英、缓存英文、不可用中英及旧桥接中文 6 个场景；标题、数值区、时间、底部说明无互相遮挡及文字截断。最大合法数量测试确认数值不覆盖重置标签。
- **通过**：云端已安装 SDK 的完整 Linux ESP-IDF 本地交叉编译，应用 `6,799,952` B（较已发布 `6,794,384` B 增加 `5,568` B），两个 OTA slot 各 `7,208,960` B，余 `409,008` B，超过最低 `65,536` B；画图后端、图库堆栈、显示 ISR/flash-safe ELF 检查全部通过，静态 SRAM 低/高边界仍分别为 `0x4ff2b050` / `0x4ff59730`，未扩展。首次构建发现静态 SRAM 超限 96 B，已移至既有 PSRAM 工作区，重新编译及检查通过。
- **基线已有阻塞**：完整历史 renderer 在天气测试后原有 `home_term == 秋分` 日历断言失败；重新编译并运行未改动的精确 329-R3 来源复现相同断言。未更改无关日历逻辑或将此整套测试记为通过。
- 本地应用 SHA-256 `097b039a4cb784acaf8b31782c7843d789cdae78872ff98eef387895a3b0c7cc`；仅离线构建，不是已发布二进制、无刷机，无安装，无账号，无费用。本次跨端互斥口径集成修正后已按精确 overlay 重放、重跑受影响 Google 预览与固件构建门禁；复用未受影响的语言、云端会话及历史基线测试证据，不重复成功测试。该阶段证据见 R4 提交中的 `acceptance.json`。原生 Windows、macOS、真实 TAB5 三通道与 Google 账号验证均待后续。

## R5 历史总览模型扩展设计（实现前） / Overview picker design

用户新增要求：在现有「设置 → 内容轮播 → 总览显示的模型」选择 `Google / Gemini`（English: Settings → Pages & cycle → Overview models）。R5 初始在原 3×4 矩阵最后一个空位添加 Google（R8 卡片名改为 Gemini，具体见后文）；R6 将其移至首排第三位，沿用 288×48 触控区，无新增品牌素材。现有 0–10 索引与自动优先级保持，Google 仅追加 index/bit 11，NVS `home_providers` 仍使用原 uint16，最多三个；老 `home_models` 三位迁移仍为 1/5/6。显式选择即保留展示，即使没有 CLI 或额度；自动选择仅当 Gemini 组**周**剩余比例或计数真实可用、原有优先供应商不足三个时才补入。不会用 5 小时值代替未知周额度，也不将余额、总额或本地 tokens 混入。

总览卡维持现有 1/2/3 等宽卡片和 160 px 高度，品牌标题 `Google`，副标题明确 `Gemini 每周剩余` / `Gemini weekly left`（窄卡缩写 `wk`；缓存标识在顶部 `Google · 缓存` / `Google · Cached`，避免副标题截断），底部仅百分比使用**剩余**进度条，计数明确标 `数量` / `Count` 且无百分比条；未知 `--`，停用独立、零值有效、陈旧明确带缓存标签。点击整卡进入 Antigravity 详情 (index 11) 展开全部模型组及 5h、周窗口。设置、总览和详情均跟随语言切换；主页伴侣仍只从 `preferred & 3` 选择现有 Codex/Claude 客户端，不冒充 Google 会话。设备本地设置，无新 host 配置/协议字段。

## R5 历史总览扩展合成验收 / Prior R5 overview validation

以下为上一候选提交 `3ef73063b96ca97e68d6f321044acf3357121e2b` 的历史结果，R6 新覆盖层和证据见下文及现行 `acceptance.json`。

- **通过**：`TAB5_GOOGLE_OVERVIEW_ONLY=1` 走真实触控入口与整卡跳转；保留原自动优先级、最多三个和失败回滚；自动仅在有可用 Gemini 周值且旧供应商不足三时补入，手动选中即显示、5h 或其他模型组不替代周值；周剩余百分比、计数（均含 0）、禁用、未知、矛盾值和缓存均按语义显示。选 Google 不改变原会话伴侣选择。
- **通过**：直接编译实际 `ui_prefs.c` + 既有 `saver_prefs_test.c` NVS 替身。穷举全部 2048 个旧掩码取值、七个旧迁移掩码、新 bit 11、混合选择保存/回读、四选超限、bit 12 非法、自动及保存异常。NVS 存储键与 `uint16` 模式无变化。仅测试替身补齐已存在的 NVS 声明，使实际编译可复验。
- **通过**：重新验证受影响的额度详情、语言切换与真实总览渲染；8 张新增总览／选择界面 PPM 并转换 PNG，实查中英文三选同屏、缓存标识、数量／零／未知；英文四选失败提示在原位置一行完整显示（228 px、18 字号），无截断。原有云端会话回归及整套历史基线日历断言证据复用，不重复无关成功测试。
- **通过**：最终 R5 本地开发镜像 `6,801,600` B，较正式 329-R3 `+7,216` B，较 R4 `+1,648` B；OTA slot `7,208,960` B，余 `407,360` B（门槛 65,536 B）。低/高 SRAM 起点分别 `0x4ff2b050`/`0x4ff59710`（高库 32 B 余量），绘图、图库栈及 flash-safe ELF 门禁全部通过。最终镜像 SHA-256 `fd19ee0f48399fb5e79e11a2eec44d59f12a4ce17f19e027adb1bba0101bc8a4`。
- 新覆盖层 `d847e8aebcfaae861a69fcc43256b12597fb7ad053ba06b605cd680632934876`，精确 329-R3 ZIP 重放校验 1161 项通过。机器可读 `acceptance.json` 绑定全部摘要、R4 来源提交与 R5 证据。仅开发/合成验收，不安装、刷机、登录、付费或发布；原生双端、实际设备、电源/三通道与真实账号仍待后续。

## R6 历史总览设置顺序（实现前） / Prior R6 picker order

仅调整「设置 → 内容轮播 → 总览显示的模型」的 3×4 复选框网格显示顺序：第一排 Codex、Claude、Google / Gemini，随后按 R5 原有其他供应商相对顺序排列。独立显示顺序表，不改变自动额度优先级、总览卡片顺序、默认选择、详情下拉索引、NVS bit 11、最多三个和保存回滚逻辑。沿用既有标签、288×48 触控区、颜色及图标策略；无新增素材。

The picker display order alone changes to Codex, Claude, Google / Gemini on the first row, preserving all other providers' relative order. Automatic priority, overview card order, IDs, preference storage and quota wire data remain unchanged.

### R6 历史云端合成验收 / Prior R6 offline validation

以下为上一候选 `f1e91b00ca89ae82e43e2de5c5d43551a7ad79ea` 的历史结果；R7 最终标签与证据见后文。

- 真实 LVGL 双语设置截图中首排严格为 **Codex、Claude、Google / Gemini**；第二排百炼、Kimi、MiniMax；第三排 DeepSeek、智谱、阶跃；第四排百度、小米、火山方舟。英文和中文标签均可读，无截断；英文四选提示仍完整单行。实际坐标断言覆盖全部 12 项，真实点击第三项只保存 bit 11，第四项百炼仍只保存 bit 2，可立即撤销；原最多三个、保存失败回滚及自动优先级测试通过。
- 仅改变独立网格顺序表，不改变 `home_provider_order`、`quotaDetails` 索引、详情选择、NVS 代码或账号数据。六张非设置总览 PNG 与 R5 逐字节一致；旧掩码 2048 项、七个迁移掩码、详情、语言及其他未受影响成功结果复用，不重复运行。
- 最终 R6 本地开发镜像 `6,801,616` B（R5 `+16` B；正式 329-R3 `+7,232` B），OTA 余 `407,344` B，低/高 SRAM 门禁保持 `0x4ff2b050` / `0x4ff59710`（高库仍余 32 B）；绘图、图库栈和 flash-safe ELF 门禁全部通过。应用 SHA-256 `029d1c83c8c284bc9597ca266cd94badae2681c646806240b1d34240811eb5b0`。精确覆盖层和 1161 项重放校验通过；证据见当前 `acceptance.json`。未安装、登录、刷机、发布；原生和真实设备验收仍待后续。

## R7 历史列表名称校正（实现前） / R7 picker label correction

仅依用户明确要求将「总览显示的模型」列表中的 `Google / Gemini` 文案替换为 `Gemini`，中文／英文一致，首行仍严格 Codex、Claude、Gemini。独立的 Google 总览卡品牌、Antigravity 详情名称、真实额度来源、bit/index 11、自动优先级、NVS 配置及交互不改。此项仅设置列表文案，沿用既有触控尺寸、字体和布局。

### R7 历史列表文案合成验收 / Prior R7 label-only validation

以下为加入会话门控源码前的标签-only 结果；新默认关闭的候选身份见后文。

- 仅一处生产设置列表字符串及两份对应预览断言文件变化。中英文实际 LVGL 设置截图首排均为 **Codex、Claude、Gemini**，标签完整；其他位置、交互、储存 bit 和自动优先级不变。真实点击第三项及第四项保存原 bit、最大三选和失败回滚仍通过。六张非设置总览 PNG 与 R6 逐字节一致，卡片标题仍为 Google，详情仍为 Antigravity。沿用未受影响的 NVS 兼容、详情、语言和会话验收结果。
- 最终 R7 本地应用 `6,801,600` B（较 R6 `-16` B，较正式 329-R3 `+7,216` B），OTA 余 `407,360` B，SRAM 低／高库 `0x4ff2b050` / `0x4ff59710`（高库仍余 32 B），绘图、图库栈及 flash-safe ELF 门禁均通过。应用 SHA-256 `3d3ac42c891f57e185f65aea18054e2dbf764540feff616caed10fbf868dd27e`；覆盖层 SHA-256 `bb4da8fba13426004b5e3a94741797dffa50d23c1d7f7f232050fc8e8966da2f`，重放 1161 项通过。精确证据见本次 `acceptance.json`；未安装、刷机、登录或发布。

## R7 历史 Gemini 会话状态页：授权门控、默认关闭 / Prior R7 approval-gated session view, default OFF

以下为 R7 历史门控与独立评审，已由 R9 之后的用户授权更新；当前候选与边界见 R9 段落。用户要求会话页通过第三个 logo 切换。现有 Codex、Claude 真实图标保留；Gemini 官方图标使用批准尚未核实。因此不发布官方图标、变换像素、私有预览或私有镜像；**公开默认仍为原两个图标**，本次不宣称公开固件已有 Gemini 第三切换入口。无文字替代或虚构标识。仅保留不含官方图片字节的门控代码：须先取得可核查批准及实际批准的 `brand_gemini.h`，再由明确授权的候选构建启用 `TAB5_APPROVED_GEMINI_SESSION_MARK`。私有审核使用独立 scratch-only flag，不是发布授权。

门控视图的设计（已私有合成审核）：原 342×64 图标切换条保留 10px 间距；三个可用时 108/107/107×64 按钮、36×36 居中图标、原选中边框；不会自动选中 Gemini。第三视图左侧仅有 CLI/ACP 连接状态行（不伪造列表），右侧只读状态说明，隐藏原会话列表及编辑、语音、图片和发送控件。独立本地视图，`workspace_client` 仅 0/1；旧请求在途时不切入，普通未发送草稿保留、局部远程读写暂停，退出回原用户选中编辑器。不增加远程 RPC、批准、工具执行、模型运行推断或会话内容。只接受认证快照中可选 `antigravitySession` 的两个唯一字符串字段 `scope=owned_cli_acp` 与固定 `state` 枚举；重复、额外、格式错误、未共享、无链路或 >6000ms 均未知，不沿用缓存连接。`connected` 仅 ACP 握手；既有 App/IDE 会话不支持。未知页提示到电脑 Antigravity 窗口检查状态共享。

**R7 历史公开默认关的验收：**精确重放 1164 项通过；`TAB5_GEMINI_SESSION_PARSER_ONLY=1` 固定九态及拒绝未知、额外、重复、错误来源/类型通过；`TAB5_WORKSPACE_BRAND_TABS_ONLY=1` 原 0/1/2 供应商图标布局、触控、密集/溢出及原列表位置回归通过。R7 Gemini 列表标签及未受影响回归证据复用。默认 off 的 Linux 交叉构建通过：`6,801,600` B，OTA 余 `407,360` B，SRAM 低/高 `0x4ff2b050` / `0x4ff59710`（高库 32B 余量），绘图、图库栈及 flash-safe ELF 门禁通过；应用 SHA-256 `7328629ce1bde0581ef4cb37c5f740c13a6204c9c3dce10cbf0b1874ae1670b2`。

**仅本地私有审核元数据（不得作为公开构建通过）：**使用单个官方 Gemini 图标的独立私有合成视图完成中英文真实三-logo 切换、目标状态与未知指引、双旧草稿保留、无远程调用、6 秒新鲜度和断线验证；私有组合镜像门禁通过（6,815,488 B，OTA 余 393,472 B）。批准仍未核实，不包括该图标、私有源/补丁、截图或镜像。未安装、刷机、真实 CLI/账号验证或发布。

In R7, the asset-free source extension was approval-gated and **disabled by default**. That historical default retained the original Codex/Claude icon switches; no third switch was claimed, no Gemini mark was bundled, and no visible text fallback was provided. The private visual evaluation is not a redistributable candidate. Parser, default-off old two-icon LVGL regression, build gates and exact source replay pass. Native/hardware/live-account acceptance and approval remain pending.

## R8 历史总览品牌命名（实现前） / R8 overview naming

仅总览设置复选框及总览额度卡片名称按用户统一为：Codex、Claude、Gemini；百炼/Bailian、Kimi、MiniMax；DeepSeek、GLM、阶跃/StepFun；千帆/Qianfan、MiMo、火山方舟/Volcengine。保留既有选择网格四行、品牌色、已批准的旧标识、选中区域及缓存状态；Gemini 总览卡及其缓存标题同样使用 `Gemini`。不改全局语言资源、独立额度详情下拉/协议、内部 provider ID/bit、自动选择或 Antigravity 会话门控。千帆英文仅本地总览配置按语言重绘为 Qianfan，避免改动全局共用标签。保持公开默认无未批准新图标。


### R8 历史云端合成验收 / Prior R8 offline validation

- R7 确切提交 `31ff0426f36d517dfeea613f128bdf5b41a16d13` 上，仅两处生产 UI 文件（`ui.c`、`ui_dashboard.h`）及预览测试 `google_quota_test.h` 后像变化；全局 locale 字符串、原 Antigravity 详情、数据字段、所有索引及会话门控不变。精确 329-R3 源包 1159 项和新覆盖结果 1164 项验证通过；新覆盖 SHA-256 `0e58e3f5b208c9db375aa549faa27549bf731decbf5de9ffd96207829127e650`。
- **通过**：`TAB5_GOOGLE_OVERVIEW_ONLY=1` 真实 1280×720 LVGL 预览入口，双语十二项名称和坐标准确，实际第三/四项触控 bit 与保存/失败回滚不变，原自动优先级与三项上限不变；GLM、千帆/Qianfan、MiMo 同屏；Gemini 独立周剩余、正常及缓存标题（`Gemini · 缓存` / `Gemini · Cached`）、零值、计数、禁用、未知及详情整卡跳转符合原语义。双语网格和改名卡片字号及边界断言通过，人工检查关键截图无截断；详情下拉实际保留独立旧名称。原 NVS 穷举、详情、语言切换与会话等未受影响证据沿用；新增局部语言刷新已在本次测试中实际核对。
- **通过**：R8 当时公开默认关闭会话新入口、无官方图标字节的开发镜像 `6,801,616` B（较 R7 门控候选 +16 B，较已发布基线 +7,232 B），OTA 余 `407,344` B，超过 65,536 B 门槛；低/高 SRAM `0x4ff2b050` / `0x4ff59710`（高库仍余 32 B），绘图、图库栈、flash-safe ELF 门禁全部通过。应用 SHA-256 `e53dede3b1553e46ac6f573a4141ff1efdf5dfed59b4fd5e711867ca8ec425b9`。该 R8 提交中的机器回执 `acceptance.json` 绑定摘要、截图及日志；本地截图路径 `/workspace/scratch/google-tab5/r8-rendered/`（非发布附件）。
- 未安装、刷机、发布、实际 CLI/账号验证；原生双端和真实设备验收仍待后续。公开仍为原两个会话图标，官方 Gemini 标识许可待核实，未将私人审核资产、截图或镜像纳入覆盖层。


## R9 首页双额度窗设计（实现前） / R9 home two-window design

仅 Claude 和 Gemini 在原 160 px 总览卡中各显示两行独立 5h/Weekly 进度：保留品牌标题、图标空间及卡片整体触控入口，两行左侧注明窗口、已用（Claude）或剩余（Gemini），右侧实际数值；仅真实百分比显示百分比轨道（0 为真实零，未知、禁用、计数不填充）。超长计数单独占一行，不截断、不借百分比轨道。Claude 从宿主既有 `quotaDetails[0].primary/weekly` 的五小时/七天 utilization 已用百分比读取，不从其他额度或计划补齐；若明确提供窗口长度且不匹配则该窗未知，兼容旧宿主省略周期元数据。Gemini 从 `quotas.antigravity` 的 Gemini 订阅组按精确 18000/604800 秒匹配剩余值，其他模型组、API 余额、5h 与周窗不得相互替代。缓存仅标注真实已有样本、值及轨道降为灰色。新 widget 指针位于既有 PSRAM 工作区且按需创建，离开双窗供应商恢复原卡布局；其他供应商、选择网格顺序、自动优先级（Gemini 自动资格仍只依赖可用周窗）、索引/bit、协议、详情及既有只读会话逻辑均不变。初始设计保留此前门控；随后用户明确授权直接使用官方标识，见下节。


### R9 Gemini 官方服务标识及会话入口 / Shared Gemini identifier and session switch

用户在获知官方品牌使用条款和之前独立评审的限制后明确授权直接使用该标识，现将同一份官方源图与归一化资源集成到本开发候选。原始文件来自 [Google 官方产品页](https://about.google/products/) 引用的 [Gemini PNG](https://www.gstatic.com/marketing-cms/assets/images/a4/97/92c1ec494d129f3fb8d7caa91584/gemini-update.png)，300×300 RGBA，SHA-256 `55ff4f4a4f449731d37f3071511545a678f101e560d1d65ac18372403bbc6c5a`。归一化 `firmware/assets/brands/gemini.png`（36×36 画布、34px 等比光学尺寸、透明边距裁剪、保留原色）SHA-256 `091cf6c30a2c2a77146c83c0f08de4906fe6dc6eea45302100718634a6d1ce47`。一个 `firmware/main/brand_gemini.h` 描述符由网格、总览和会话页共用，ARGB8888，LZ4 编码 2170 B。生成器 `scripts/generate-gemini-brand.py` 只使用已安装 Pillow + liblz4，无网络/依赖安装，可在重放目录执行 `python scripts/generate-gemini-brand.py --check` 核对原图、归一化 PNG 及描述符字节。现行 `providers.json`、`firmware/assets/brands/README.md` 和覆盖清单均记录来源/摘要。Google LLC 保留著作权和商标权；仅识别兼容服务，不以 MIT 重新许可，不声称 Google 背书、关联或独立核实的正式批准。实际发布仍须核对适用品牌条款；本次不授权发布、安装或刷机。

R7 已私有合成验证、默认关闭的三图标只读连接状态页，本候选默认启用（可显式使用 `TAB5_GEMINI_SESSION_ENABLED=0` 编译关闭此页；不影响总览服务标识）。实际已有 Codex/Claude 可用时，以三个纯图标切换，原 342×64 区及旧边框、草稿、编辑器、选择逻辑保留。Gemini 仍仅主动选择，绝不自动取代旧会话；只接收已认证快照的 `owned_cli_acp` 固定状态九态，未知／断链／超 6 秒不显示连接成功；仅 CLI/ACP 握手，不等于模型运行，既有 App/IDE 会话与消息不支持。无新增 RPC、自动执行、远程读取、批准或发送控制。未知页指引在电脑 Antigravity 窗口检查状态共享。

### R9 历史功能云端合成验收 / Prior R9 functional offline validation

- **通过**：基于确切 R8 提交 `adf8ba2bfd386d12aae3299a778feee68dd37a66`，R9 覆盖层 SHA-256 `160fc9eae7de69207d115c21d007a4d61432e7203138b9b36a69f706f1777bfc`；精确源 ZIP 的 1159 基线成员及 1168 后像（含图标原始与生成文件）验证和离线再生成 `--check` 通过。
- **通过**：`TAB5_GOOGLE_OVERVIEW_ONLY=1` 真实 1280×720 LVGL 预览、触控和双语 12 项网格；三卡中 Claude 两条已用、Gemini 两条剩余百分比进度、明确窗口标签；独立 5h/周值、零、未知、计数（含最大数值无轨道且可读）、停用、矛盾、缓存及显式错误周期；两标题保留缓存及真实 mark，无重叠；点击两张卡进入各自原有详情。Codex 周剩余原有分割条和其他卡布局保留，GLM/Qianfan/MiMo 双语 PNG 与 R8 逐字节相同。原 NVS/自动优先级/三选限制与失败回滚保持；未变更额度详情与协议或其他供应商数据。
- **通过**：`TAB5_GEMINI_SESSION_ONLY=1` 实际三纯图标触控（共享 Gemini 36×36 标识），中英连接、未知、失效、明确断开，6000/6001ms 临界，旧两客户端未发草稿和版本保留，远程读写/语音调用数不增加。严格状态解析随此测试通过。`TAB5_WORKSPACE_BRAND_TABS_ONLY=1` 验证当前默认启用条件下原 0/1/2 客户端的图标、触控、密集／溢出布局和原列表位置。未改动独立详情渲染/存储/语言资源测试的证据沿用。
- **通过**：当前 Linux ESP-IDF 开发镜像 `6,817,712` B（R8 +16,096 B），OTA 余量 `391,248` B > 65,536 B；两库静态 SRAM 起点仍为 `0x4ff2b050` / `0x4ff59710`（高库余 32 B），画图、图库栈与 flash-safe ELF 门禁通过。应用 SHA-256 `7e2f53e82b342d76cb0086473232c14d78e18d0549392b029d160e0cf8f14553`。
- R9 提交中的机器可读 `acceptance.json` 绑定实际预览、来源、重放及构建摘要；本地 R9 总览截图 `/workspace/scratch/google-tab5/r9-rendered/`、会话截图 `/workspace/scratch/google-tab5/r9-session-rendered/`，均仅候选合成证据，不是正式发行包。无真实 CLI、账号、付费、原生 Windows/Mac 设备验证、安装、刷机或发布。之前独立私有评审的截图／镜像不作为当前候选发行资产。


### 0.2.330-ui R1 历史联调候选：身份专用重编 / Prior 330-R1 identity rebuild

基于精确 R9 `a0ea7686e4571e70d070af8a7942e73d0b5c28a7` 的功能源码，用户要求 Windows/Mac 联调新版本身份。仅变更 `firmware/CMakeLists.txt` 的 PROJECT_VER 为 `0.2.330-ui`、`firmware/main/build_revision.h` 内部标记为 `R1`；使用同一固定 SDK、NimBLE、依赖锁、分区、配置，实际重编而非改名。所有 R9 功能和测试源字节不变、成功预览与功能回归证据沿用。

- **通过**：真实 ESP-IDF 镜像 app descriptor 公开版本 `0.2.330-ui`、project_name `aibot_tab5`、唯一 NUL 终止的 `AIBOT_INTERNAL_REVISION=R1`（偏移 696736）、无旧 R3 标记；esptool ESP32-P4 镜像校验与 validation hash 均有效，嵌入 ELF SHA-256 与实物一致。应用 SHA-256 `d5f071c8078b77512efdc0c914d805f818bc71812c02e73e3a00b2956bfef19b`，ELF SHA-256 `d624bb2f6f6654f8eb518b4a7ef7177631c7daa5baf0591f3e3eb301d5df0e43`。
- **通过**：实际 `6,817,712` B，较 R9 大小不变；OTA 余 `391,248` B，SRAM 低/高 `0x4ff2b050` / `0x4ff59710`（高库余 32 B），画图、图库栈、flash-safe ELF 门禁全部通过。
- **通过**：新覆盖层 SHA-256 `ed808cd2e9d3fd57ec5394913d663b3d682451152560cb8df838c6ca3b21021f`，20 份覆盖项；329-R3 公开 ZIP 原始基准 1159 项，精确重放后像 1168 项。R1 提交中的机器回执 `acceptance.json` 绑定该镜像和真实身份及沿用的 R9 功能验收；旧 329-R3 身份的 R9 app 不再是本次交付文件。
- 仅联调开发候选。不覆盖历史公开源码、二进制或版本；未执行安装、刷机、真实账号验证或正式发布。


### 0.2.330-ui R2 当前对应源码：总览排序及自动可用性 / R2 source and prebuild evidence

R1 交接后确认用户需要的是实际首页卡片顺序，而不只是设置网格。R2 对应源码在精确 R1 提交 `4b11a8c109d4a1f5ed3e3958d857f2d42126057d` 上，只修改 `firmware/main/ui_dashboard.h`、`tests/ui-preview/google_quota_test.h` 及 `build_revision.h`（R1→R2），公开版本仍 `0.2.330-ui`。旧 R1 应用与证据保留，不覆盖历史公开版本。

- 首页手选原 bit 保存集合且未知照常显示，卡片按 Codex、Claude、Gemini、原其他供应商相对次序。自动优先同序，只填真实可显示数据，最多三项；Gemini 任一合法 18000/604800 秒的 `gemini` 模型组百分比或计数（含 0）具有资格，不引用其他组、不将一窗补成另一窗。Codex 非 PLUS 短窗不能占用空白卡，Claude 使用其实际两窗验证而非其他字段。其他原数据、自动伴侣、会话、详情、设置、协议和账号接口不变。
- **源码重放、实际 LVGL 通过**：330-R1→R2 功能补丁摘要 `43778f0190c261bebf3b0c27681d47b36765b33caf695ac1d5fe58a0b90ed2c8`，隔离真实渲染器测试双语优先顺序、Gemini 5h/周单窗、零值/计数及拒绝错误组/禁用/矛盾数据/旧桥缺失，Codex PLUS/非 PLUS、Claude 正确与错误窗，真实手选未知按优先顺序、保留其他选择、触控/回滚/详情均通过。两份已测功能后像逐字节一致，仅 R2 marker 另变。新累计覆盖层 SHA-256 `a3da1e78cf3ba36021e29363cee842655490430bb5e6a739d6ef9bb61bf50485`，原 1159 项与全部 1168 项后像校验通过。
- **此提交的 `acceptance.json` 是正式候选构建前回执**：只声明源码重放与宿主合成预览通过；R2 二进制身份／摘要／容量／SRAM 等固件门禁尚待对应提交的唯一实际构建，独立机器回执将绑定精确 commit 和应用 SHA-256。不得将 R1 或离线 host 预览冒作 R2 真实固件。未发布、安装、刷机或使用真实账号。


### 0.2.330-ui R3 — 第一阶段只读历史与统一首页

当前覆盖层从固定 329-R3 archive 直接重放，保留原图标、索引、配置、协议 public version
和分区；用户已批准的时钟位于条下、Codex 三行等距，5H/Weekly 等距标线保留。未获批准的
冰蓝圆环不包含。三 Logo 会话入口，Gemini 使用相同查看回复/全宽逐轮导航，只读本机审核的
配对 Wi-Fi 快照。详细协议见 docs/PROTOCOL.md 及统一交接，非发送或执行路径。

覆盖层 SHA-256 59c65cbc33cab8789136d5dc192ef3d0495b72480bd397107f259b63a7371ab5；
27 个变更路径、1159 原始成员及 1174 后像校验、1073 物化源码文件完全一致（相对已通过
一期源码仅内嵌 R2→R3）。0.2.330-ui 应用描述与 R3 marker 分别验证，原 329-R3 marker
字节相同并不等同应用版本一致。先通过新镜像完整性/容量/安全门禁，再实机；不将历史 R2
容量或设备回执冒充当前。

### 0.2.330-ui R4 — 集中实机反馈修订

固定归档和 SDK 基准不变。用户批准冰蓝圆环及双语标签：首页的有效 5H/Weekly 周期以
条内 9px 冰蓝环显示时间位置，保留真实进度与等分线；中文 5小时/周额度，英文
5H/Weekly；百分比文本截断为整数，Codex 仍为单周期，过期/未知不虚构圆环或零值。
本轮仅物化首页及相关合成夹具和真实内部修订 R4 变化；配对只读会话与旧设备配置保持不变。
覆盖层精确 SHA-256：
`1af049717c26c11cd92d029bd555da79fd0bdf193cd6b21c411ccfa2f295496e`。
原1159成员、1174后像和1073物化源码文件独立重放已通过；17种实际LVGL图完成检查。
镜像真实版本、容量和完整性由单次候选构建回执证明，物理设备验收尚未执行。

### 0.2.330-ui R5 — 暂无会话提示修订

桥接取消 Gemini 专属入口后，TAB5 既有未获授权会话的空列表显示「暂无会话 / No sessions」，
不再指向已删除的桌面窗口。原有配对、已审核内容、只读列表与逐轮分页、权限和布局保持不变。
仅首页之外的 Gemini 会话状态文字、对应定向测试以及实嵌 R5 修订标记变化；固定归档、SDK、
原设备配置和数据协议不变。真实双语 LVGL 无会话画面通过，既有会话 UI 回归通过；
覆盖层独立重放全部1073物化源文件及1174后像。新镜像及真实设备验收绑定独立回执。

### R5 实装后源码追加 — Gemini 从现有对话入口主动授权项目

用户 23:07 批准项目/会话只读一期；源基线 0ac21be71ee6592e561dd984414783d92ce8d174。
仅会话页面/认证请求/合成夹具的 7 个物化源文件变化，首页与真实已装 R5 修订 marker
逐字节不变。新盖层 SHA-256
`06af8e80bbfd5c2a8d17a3b6427beec106f93b602d03f4a95a66c08be83e298e`；
固定原归档 1159 成员、1174 后像及 1073 物化文件独立重放一致，物化 inventory
`2cf5b6634f59e09c2b329120ebc57d4fda57a1d7f99e8e9c915ca74fd88e398f`。
纯 C 协议核心、新中英文各 18 张真实 LVGL 鉴权/项目/详情状态、原三 Logo 与草稿回归、
固定 SDK 生产 remote.c/ui.c syntax-only 检查通过。只有实际点击才请求本机临时授权，
120 秒待本机确认期限、旧桥接拒绝、原授权撤销、配对/连接变化清数据；一次授权一个
选定项目、最多四个审阅会话。没有发送、执行或设备提供的工作区。未链接固件、不改变
版本、不刷机；以上不是实装 R5 的实际产物身份，真机及双端原生审核待统一候选阶段。
