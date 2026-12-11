# TAB5 Antigravity 额度候选 / Antigravity quota candidate

本覆盖层以 329-R3 **公开不变源码 ZIP** 为基线（SHA-256 `0eb19613806b49187a5f7899db0b48633be9d5a3509db02644467ddc0747a5d3`，已发布构建提交 `94806d46d81451b42e24813bbb221be94caf10a0`）。既有 11 个 `quotaDetails` 索引和总览选择完全保持；在「模型额度」现存下拉控件末尾添加 `Antigravity`，索引 11。此页读取可选 `quotas.antigravity`，不将订阅组映射到各已有供应商的使用量或余额字段。

## 设计约定 / Design before change

- 入口沿用 280×48 px 下拉控件，保持原导航、点击及默认 Codex 行为。既有总览卡片与持久化的供应商选择不扩容；Antigravity 通过详情下拉单独访问。
- 1280×720 横向现有深色工作台：标题状态位于下拉右方，原卡片位置 `(0,64)`，1220×448 px。按固定三个模型组行显示，5 小时和周窗口列并排；24/30 px 字体，内容留白、行分隔，与既有色与字体一致。每窗口只能显示剩余比例或计数之一；同时存在两个非空字段（含错误类型）时剩余额度为未知，独立合法的重置时间仍可显示；重置采用注明 UTC 的年月日及小时分钟，不猜测本地时区。
- 状态文案分别区分未安装、版本过旧、数据格式不兼容、暂不可用、旧桥接无数据、成功、缓存（含桥接断连）；未知值用 `--`，不制造 0 或额度总量。禁用窗口仅标示停用。旧数据仅在明确缓存标记下显示。
- 卡片底部始终说明 Antigravity CLI 的订阅额度与 Gemini API Key 独立项目的口径不同；没有 API 项目余额，也不设任何登录/执行按钮。中英文分组、窗口、状态、说明跟随设备语言切换。
- 其他供应商仍使用原组件，进出此页不改变设备设置或历史余额；不增加任何会话操作能力，不采集账号或凭据，不引入新图片、字体二进制或网络通道。

The existing provider picker gains a last entry without changing old indices, overview preferences or persisted settings. The dedicated read-only card shows three known subscription groups, two windows per row, exclusive remaining percent OR count (both non-null -> unknown), UTC reset times and cached/unknown states. The API-key scope is explicitly separate. No device commands or account actions are added.

## 精确重放 / Exact source replay

本目录是开发增量，不是完整源码 ZIP 或发布附件。将正式公开的 [329-R3 源码 ZIP](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.54/AI-bot-tab5-0.2.329-ui-source.zip) 保存在隔离目录，运行：

```sh
python docs/development/tab5-329-google-quota/replay.py /path/to/AI-bot-tab5-0.2.329-ui-source.zip /new/isolated/google-tab5
```

该脚本先核对 ZIP 摘要、CRC、全部 1159 项清单与文件，再验证覆盖层 SHA-256、`git apply --check` 并应用，最后复验 1161 项源包成员/新增文件。`overlay-manifest.json` 列出每个改动文件的原/新摘要。除 `firmware/main/ui.c`、`ui_dashboard.h`、新增 `ui_google_quota.h`，以及两份 UI 预览测试文件之外，归档源码成员不变。语言文本使用既有字体及语言切换机制；新增指针和缓存状态保存在既有 UI 工作区 PSRAM，首次进入才创建卡片，不增加静态内部 SRAM。公开版本、内部基线标记、分区、SDK/依赖锁和配置均未重编号或修改；验收以摘要而非版本名称判定，不允许将此开发镜像误作原有 R3 发布镜像。

## 离线入口与端侧交接 / Offline and native handoff

重放完成后 `source/` 是独立候选。仅使用已安装的固定 ESP-IDF 5.4.2、NimBLE 与 `dependencies.lock` 中依赖；缺任一工具或材料时记录待验，不安装。按归档流程应用已知 SDK/managed-component 补丁。勿登录 Google，勿连接或操作真机。

- Windows：在重放后的源码目录设置 `$env:TAB5_GOOGLE_QUOTA_ONLY='1'`，从 `firmware/main/tab5_ui_outline.zlib` 用 Python 标准库 zlib 解压至隔离路径并设置 `$env:TAB5_VECTOR_FONT_RAW` 为该文件的绝对路径，然后运行现有 `scripts/preview-ui.ps1 -OutputDirectory <isolated-output>`；固件构建入口 `scripts/build.ps1 -LocalArt -LocalVersion 0.2.329-ui`，**不要使用 `-Flash`**。记录日志、应用 SHA-256、实际容量和两库 SRAM 检查。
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
```

Windows/macOS 的真实装机、账号、设备三通道及用户现场验证仍待授权与具备条件，不能用云端编译或截图冒充。后续用户开通服务时，核对真实 `agy usage --json` 是否与主机规范化格式一致，验证无登录/旧版本/账号切换、自动缓存与恢复、三通道和双语言实际菜单、页面交互，不应记录账号、凭据、会话原文或完整 CLI 输出。未展示 App/IDE 私有会话或自建会话控制按钮。

## 云端合成验收 / Cloud synthetic validation

- **通过**：源包全部 1159 项校验；覆盖层重新播放及 1161 项结果校验；`TAB5_GOOGLE_QUOTA_ONLY=1` 验证真实下拉入口、全部旧 11 模型索引及原 Claude/Codex/PAYG 数值、三组两个窗口、剩余比例与计数互斥、矛盾双字段未知及独立有效重置时间、零/满值、未知、禁用、无效、重复、缓存和断链、来源不符、双语切换；`TAB5_LANGUAGE_ONLY=1`（206 次切换，原草稿/配置不变）、`TAB5_CLOUD_ACTIVITY_ONLY=1` 均通过。
- **视觉通过**：1280×720 实际离屏渲染并人工检查正常中英、缓存英文、不可用中英及旧桥接中文 6 个场景；标题、数值区、时间、底部说明无互相遮挡及文字截断。最大合法数量测试确认数值不覆盖重置标签。
- **通过**：云端已安装 SDK 的完整 Linux ESP-IDF 本地交叉编译，应用 `6,799,952` B（较已发布 `6,794,384` B 增加 `5,568` B），两个 OTA slot 各 `7,208,960` B，余 `409,008` B，超过最低 `65,536` B；画图后端、图库堆栈、显示 ISR/flash-safe ELF 检查全部通过，静态 SRAM 低/高边界仍分别为 `0x4ff2b050` / `0x4ff59730`，未扩展。首次构建发现静态 SRAM 超限 96 B，已移至既有 PSRAM 工作区，重新编译及检查通过。
- **基线已有阻塞**：完整历史 renderer 在天气测试后原有 `home_term == 秋分` 日历断言失败；重新编译并运行未改动的精确 329-R3 来源复现相同断言。未更改无关日历逻辑或将此整套测试记为通过。
- 本地应用 SHA-256 `097b039a4cb784acaf8b31782c7843d789cdae78872ff98eef387895a3b0c7cc`；仅离线构建，不是已发布二进制、无刷机，无安装，无账号，无费用。本次跨端互斥口径集成修正后已按精确 overlay 重放、重跑受影响 Google 预览与固件构建门禁；复用未受影响的语言、云端会话及历史基线测试证据，不重复成功测试。精确证据见 `acceptance.json`。原生 Windows、macOS、真实 TAB5 三通道与 Google 账号验证均待后续。
