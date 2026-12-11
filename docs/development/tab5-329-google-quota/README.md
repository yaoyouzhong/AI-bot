# TAB5 Antigravity 额度候选 / Antigravity quota candidate

本覆盖层以 329-R3 **公开不变源码 ZIP** 为基线（SHA-256 `0eb19613806b49187a5f7899db0b48633be9d5a3509db02644467ddc0747a5d3`，已发布构建提交 `94806d46d81451b42e24813bbb221be94caf10a0`）。既有 11 个 `quotaDetails` 索引不变；在「模型额度」下拉末尾添加 `Antigravity`，索引 11；R5 同步将 `Google / Gemini` 追加为可选总览模型；R6 只调整选择网格，使 Codex、Claude、Google / Gemini 同列首排。原选择、默认行为及自动优先级保持。此页读取可选 `quotas.antigravity`，不将订阅组映射到各已有供应商的使用量或余额字段。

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

该脚本先核对 ZIP 摘要、CRC、全部 1159 项清单与文件，再验证覆盖层 SHA-256、`git apply --check` 并应用，最后复验 1161 项源包成员/新增文件。`overlay-manifest.json` 列出每个改动文件的原/新摘要。除 `firmware/main/ui.c`、`ui_dashboard.h`、`ui_prefs.h`、新增 `ui_google_quota.h`，及 `tests/ui-preview/preview.c`、`google_quota_test.h`、`saver_prefs_test.c`、`reading-stubs/nvs.h` 八份覆盖文件之外，归档源码成员不变。语言文本使用既有字体及语言切换机制；指针和缓存状态保存在既有 UI 工作区 PSRAM，详情首次进入才创建卡片；总览追加选择的指针也移至 PSRAM，未扩展静态内部 SRAM。公开版本、内部基线标记、分区、SDK/依赖锁和配置均未重编号或修改；验收以摘要而非版本名称判定，不允许将此开发镜像误作原有 R3 发布镜像。

## 离线入口与端侧交接 / Offline and native handoff

重放完成后 `source/` 是独立候选。仅使用已安装的固定 ESP-IDF 5.4.2、NimBLE 与 `dependencies.lock` 中依赖；缺任一工具或材料时记录待验，不安装。按归档流程应用已知 SDK/managed-component 补丁。勿登录 Google，勿连接或操作真机。

- Windows：在重放后的源码目录分别设置 `$env:TAB5_GOOGLE_QUOTA_ONLY='1'` 或 `$env:TAB5_GOOGLE_OVERVIEW_ONLY='1'`（勿同时设置），从 `firmware/main/tab5_ui_outline.zlib` 用 Python 标准库 zlib 解压至隔离路径并设置 `$env:TAB5_VECTOR_FONT_RAW` 为该文件的绝对路径，然后运行现有 `scripts/preview-ui.ps1 -OutputDirectory <isolated-output>`；固件构建入口 `scripts/build.ps1 -LocalArt -LocalVersion 0.2.329-ui`，**不要使用 `-Flash`**。记录日志、应用 SHA-256、实际容量和两库 SRAM 检查。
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

## R5 总览模型扩展设计（实现前） / Overview picker design

用户新增要求：在现有「设置 → 内容轮播 → 总览显示的模型」选择 `Google / Gemini`（English: Settings → Pages & cycle → Overview models）。R5 初始在原 3×4 矩阵最后一个空位添加 Google；R6 将其移至首排第三位，沿用 288×48 触控区，无新增品牌素材。现有 0–10 索引与自动优先级保持，Google 仅追加 index/bit 11，NVS `home_providers` 仍使用原 uint16，最多三个；老 `home_models` 三位迁移仍为 1/5/6。显式选择即保留展示，即使没有 CLI 或额度；自动选择仅当 Gemini 组**周**剩余比例或计数真实可用、原有优先供应商不足三个时才补入。不会用 5 小时值代替未知周额度，也不将余额、总额或本地 tokens 混入。

总览卡维持现有 1/2/3 等宽卡片和 160 px 高度，品牌标题 `Google`，副标题明确 `Gemini 每周剩余` / `Gemini weekly left`（窄卡缩写 `wk`；缓存标识在顶部 `Google · 缓存` / `Google · Cached`，避免副标题截断），底部仅百分比使用**剩余**进度条，计数明确标 `数量` / `Count` 且无百分比条；未知 `--`，停用独立、零值有效、陈旧明确带缓存标签。点击整卡进入 Antigravity 详情 (index 11) 展开全部模型组及 5h、周窗口。设置、总览和详情均跟随语言切换；主页伴侣仍只从 `preferred & 3` 选择现有 Codex/Claude 客户端，不冒充 Google 会话。设备本地设置，无新 host 配置/协议字段。

## R5 历史总览扩展合成验收 / Prior R5 overview validation

以下为上一候选提交 `3ef73063b96ca97e68d6f321044acf3357121e2b` 的历史结果，R6 新覆盖层和证据见下文及现行 `acceptance.json`。

- **通过**：`TAB5_GOOGLE_OVERVIEW_ONLY=1` 走真实触控入口与整卡跳转；保留原自动优先级、最多三个和失败回滚；自动仅在有可用 Gemini 周值且旧供应商不足三时补入，手动选中即显示、5h 或其他模型组不替代周值；周剩余百分比、计数（均含 0）、禁用、未知、矛盾值和缓存均按语义显示。选 Google 不改变原会话伴侣选择。
- **通过**：直接编译实际 `ui_prefs.c` + 既有 `saver_prefs_test.c` NVS 替身。穷举全部 2048 个旧掩码取值、七个旧迁移掩码、新 bit 11、混合选择保存/回读、四选超限、bit 12 非法、自动及保存异常。NVS 存储键与 `uint16` 模式无变化。仅测试替身补齐已存在的 NVS 声明，使实际编译可复验。
- **通过**：重新验证受影响的额度详情、语言切换与真实总览渲染；8 张新增总览／选择界面 PPM 并转换 PNG，实查中英文三选同屏、缓存标识、数量／零／未知；英文四选失败提示在原位置一行完整显示（228 px、18 字号），无截断。原有云端会话回归及整套历史基线日历断言证据复用，不重复无关成功测试。
- **通过**：最终 R5 本地开发镜像 `6,801,600` B，较正式 329-R3 `+7,216` B，较 R4 `+1,648` B；OTA slot `7,208,960` B，余 `407,360` B（门槛 65,536 B）。低/高 SRAM 起点分别 `0x4ff2b050`/`0x4ff59710`（高库 32 B 余量），绘图、图库栈及 flash-safe ELF 门禁全部通过。最终镜像 SHA-256 `fd19ee0f48399fb5e79e11a2eec44d59f12a4ce17f19e027adb1bba0101bc8a4`。
- 新覆盖层 `d847e8aebcfaae861a69fcc43256b12597fb7ad053ba06b605cd680632934876`，精确 329-R3 ZIP 重放校验 1161 项通过。机器可读 `acceptance.json` 绑定全部摘要、R4 来源提交与 R5 证据。仅开发/合成验收，不安装、刷机、登录、付费或发布；原生双端、实际设备、电源/三通道与真实账号仍待后续。

## R6 总览设置顺序（实现前） / R6 picker order

仅调整「设置 → 内容轮播 → 总览显示的模型」的 3×4 复选框网格显示顺序：第一排 Codex、Claude、Google / Gemini，随后按 R5 原有其他供应商相对顺序排列。独立显示顺序表，不改变自动额度优先级、总览卡片顺序、默认选择、详情下拉索引、NVS bit 11、最多三个和保存回滚逻辑。沿用既有标签、288×48 触控区、颜色及图标策略；无新增素材。

The picker display order alone changes to Codex, Claude, Google / Gemini on the first row, preserving all other providers' relative order. Automatic priority, overview card order, IDs, preference storage and quota wire data remain unchanged.

### R6 云端合成验收 / R6 offline validation

- 真实 LVGL 双语设置截图中首排严格为 **Codex、Claude、Google / Gemini**；第二排百炼、Kimi、MiniMax；第三排 DeepSeek、智谱、阶跃；第四排百度、小米、火山方舟。英文和中文标签均可读，无截断；英文四选提示仍完整单行。实际坐标断言覆盖全部 12 项，真实点击第三项只保存 bit 11，第四项百炼仍只保存 bit 2，可立即撤销；原最多三个、保存失败回滚及自动优先级测试通过。
- 仅改变独立网格顺序表，不改变 `home_provider_order`、`quotaDetails` 索引、详情选择、NVS 代码或账号数据。六张非设置总览 PNG 与 R5 逐字节一致；旧掩码 2048 项、七个迁移掩码、详情、语言及其他未受影响成功结果复用，不重复运行。
- 最终 R6 本地开发镜像 `6,801,616` B（R5 `+16` B；正式 329-R3 `+7,232` B），OTA 余 `407,344` B，低/高 SRAM 门禁保持 `0x4ff2b050` / `0x4ff59710`（高库仍余 32 B）；绘图、图库栈和 flash-safe ELF 门禁全部通过。应用 SHA-256 `029d1c83c8c284bc9597ca266cd94badae2681c646806240b1d34240811eb5b0`。精确覆盖层和 1161 项重放校验通过；证据见当前 `acceptance.json`。未安装、登录、刷机、发布；原生和真实设备验收仍待后续。
