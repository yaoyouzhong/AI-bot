# TAB5 338-R1 · Gemini 活动会话

## 交互设计

1280×720 总览沿用 337-R27 原有任务卡。左上 Gemini / Antigravity 标识与右侧工作状态、蓝绿状态色、112×112 动画不动。单一活动主会话的安全标题放回现有标题区（x=8、y=72、宽 480、高 82、30 px 字体、两行省略），保留原 706 px 宽查看按钮，三客户端统计视图继续只显示数量。没有可信标题或多个任务时保留原状态提示。空闲、断线、隐藏及切换时不保留旧标题。

从该卡点击查看时仅跟随点按时的活动身份，在同一主机、同一连接和有效目录授权内定位对应项目与会话，沿用只读回复页、加载提示、返回和列表触区。身份不明、变更、失效或等候超时则停在目录。普通 Gemini 标签仍进列表，手动操作优先。不得自动发送、开启新任务或绕过草稿保护。

## 开发输入与复验

Windows 交接的独立 337-R27 来源为 `774e475c8e7c92fe3996e91b3c9654099c951f8a`。仅使用已核对 1094 文件的脱敏开发副本，未还原脱敏数据。对该副本单独应用 [337-R27-to-338-R1.patch](337-R27-to-338-R1.patch)。不用叠加 R26、R27 或其他历史补丁。开发补丁包含版本、修订、3 个 UI 源文件和预览测试，六文件重放逐字节一致。Mac 本地的工具路径、构建包装、预览计时与解压适配均不随补丁分发。

- 使用相同的 ESP-IDF 5.4.2 `f5c3654a1c2d2a01f7f67def7a0dc48e691f63c0`、NimBLE `0225775e49669cd4f070400908f73718bddce83b` 及对应补丁。两个工作副本的 SDK 差异与 R27 相同，6611 个组件文件一致。目标 ESP32-P4，ESP32-C6 经 SDIO 连接。
- 在独立固件工程运行既有 `ui-preview`，设置 `TAB5_GEMINI_REVIEW_ONLY=1`。依次将 `TAB5_GEMINI_FOCUS_ONLY` 设为 `warm`、`cold`、`untitled`、`unknown`、`deferred`、`switch`、`idle`、`offline`、`timeout`、`interrupted`、`previous`、`host`。取消该变量再跑原完整 Gemini 套件。另设 `TAB5_GEMINI_REVIEW_EN=1` 复跑 warm、previous 及原套件。Mac 上实际运行以上 16 次均通过，测试使用合成状态和 RPC 回复。
- 已查看 1280×720 离屏渲染。中文标题一行，较长英文标题两行，与状态和动画分离。详情标题按原布局省略，轮次、回复与返回均可辨认。点按总览进入第五组第十行，对应内容可读，第一组同名条目未被选中。返回后无自动提交。未在实体屏幕确认。
- `previous` 先实际点击第二行 B，保留恢复行号后回到首页。活动会话 A 的标题显示在 `orbit_home`，展开 `orbit_overview` 确认 Gemini 排第一、运行中、1 个任务，返回卡片后只点一次查看。断言请求行号 9、未携带消息，阅读器显示 A，返回后提交次数不变。中英文均检查了展开视图。另测 `host` 在导航等待中切换主机代次，迟到的原授权及行号不能打开 A。

## 本地构建结果

桥接与独立工程补丁所在提交 `818268e53f2d1b94fd396b648c73df50589593fb`，补丁 SHA-256 为 `c4279bddd18086d62019f12bba6b240a7121cd57abb1852d2691fb140b10a66d`。仅作 338-R1 开发验证，未安装或刷机。

| 检查 | 结果 |
| --- | --- |
| 镜像身份 | `0.2.338-ui`，唯一内嵌 `AIBOT_INTERNAL_REVISION=R1`，App 内嵌 ELF 摘要及镜像尾部摘要一致 |
| App 与最小 OTA 槽 | 7,185,888 / 7,208,960 B，余 23,072 B。较同工具链 R27 增加 2,064 B，分区未改 |
| 相机 SRAM | 低区余 48 B、高区余 0 B，与 R27 相同。仅静态通过，尚无真机最小空闲量及最大连续块测量 |
| Gallery 栈 | 通过，worker 1120 B |
| Draw | 363 个编译单元，6 个灰度入口排除、6 个彩色入口保留 |
| ELF | 显示中断、UI 内存、BLE 接收栈和执行保护检查通过 |
| MAP | `esp_idf_size --diff` 对比组件与对象，`ui.c.obj` 净增 2,023 B，静态 D/IRAM 总计仍为 280,268 B |

开发 BIN SHA-256 为 `ad175716536278f4acb8089bc59c851ad579a253f49deb168be46d1d197b3491`，ELF 为 `7b0b8882acdee27c74a8a66c686fec3649d607ac00bb7ab7125e4f4698e80fda`。未更改正式镜像、版本登记或最新固件入口。

## 338-R2 空间优化

在经核验的 R1 开发树上用 `git apply --check` 检查 [R1 到 R2 增量补丁](338-R1-to-338-R2.patch)，再以 `git apply` 应用一次。若从 337-R27 脱敏开发副本开始，先应用上文 R1 补丁。增量补丁 SHA-256 为 `dec2aebc95745cfbff1fda79253fa7adf30c7fffb13e1426ec9129f4d89e42dc`。从 1,094 文件的原始开发清单重放两步补丁，四处文件差异与工作副本逐字节核对。R1 原包与证据单独保留。两个版本均为 0.2.338-ui，按 BIN 内嵌的唯一修订标识区分。此处只记录开发验证。

| 同一 Mac 工具链实测 | R1 | R2 | R2 新增余量 |
| --- | ---: | ---: | ---: |
| App 镜像字节 | 7,185,888 | 7,082,896 | 减少 102,992 B |
| 最小 OTA 槽可用空间 | 23,072 B | 126,064 B | 102,992 B |
| 相机 SRAM 低区距门槛 | 48 B | 3,568 B | 3,520 B |
| 相机 SRAM 高区距门槛 | 0 B | 6,208 B | 6,208 B |
| 静态 D/IRAM 占用 | 280,268 B | 270,540 B | 减少 9,728 B |

- 两个 OTA 槽仍各为 7,208,960 B。R2 可用约 1.75%，ESP-IDF 仍提示低于 5%，若要达到 5% 还需减少 234,384 B。保留原预警与原分区。启动程序、分区表、SDK 配置、依赖锁和 15 个 RTC 符号一致。1,599 条目标编译命令中只有 `ui.c` 的有效优化选项从 `-O2` 变为 `-Os`。LVGL 绘制、JPEG、相机驱动和无线驱动的编译选项保持原样。
- 将项目下拉列表的 4,096 B 暂存和 32 条翻页索引的 5,632 B 存储移到已有 UI 任务 PSRAM 工作区。目标文件的 DWARF 记录显示 `ui_voice_workspace` 从 48,040 B 增至 57,768 B。启动时同一次 PSRAM 分配需多容纳 9,728 B。相机、DMA、ISR 路径不借用这些缓冲区。以最终 MAP 计，低区堆起点从 `0x4ff2b020` 移到 `0x4ff2a260`，高区从 `0x4ff59730` 移到 `0x4ff57ef0`。两区分别按原门槛检查，不能把相加值当作可分配的连续内存。
- 镜像摘要、ELF 绑定、分区容量、相机 SRAM、Gallery 栈、绘制后端 363 个编译单元、显示中断、UI 内存、BLE 接收栈、执行保护均通过。UI 编译器报告的单函数最大栈帧仍为 2,992 B。`gemini_session_refresh` 从 688 增至 896 B，`ui_start` 从 1,392 增至 1,408 B，需在设备上核对线程栈余量。
- R2 开发 BIN SHA-256 为 `d0622483e4316529c9ac064bef82e832d3d5ebc900b9e0526c9a1d471c3340c0`，ELF 为 `a06fbd2328f1d834197d967b301048f38edcf85f7d538daed71af5cf182767a5`，MAP 为 `7f5341a3595e815c34e112ec606e6c5939be323ad899a5b77e07b65e5134b148`。

### 功能与性能复验

Mac 原生链路、语音控制和 OTA 性能记录测试通过。预览使用同一 LVGL、字体和合成数据，检查项目切换、对话翻页、Gemini 总览及详情。另已查看项目下拉列表、跨页滚动列表、总览标题和对应详情的离屏渲染。

#### R1 与 R2 逐项对比

在 Mac 上分别用 `-O2` 和 `-Os` 编译包含 UI 实现的离屏预览，复用同一 LVGL 和主机适配。每项在独立临时目录运行。按场景和文件名对照退出状态、断言与 PPM 的 SHA-256。两个长测项延长主机超时后重跑，图库字幕补齐同一组 RGB565 合成图和目录数据后重跑。图片数含断言前已写出的帧，失败场景只比较到原失败点。

| 预览场景 | 两版均通过 | 两版字节一致的画面 |
| --- | ---: | ---: |
| 项目、工作区与会话 | 6/9 | 47/47 |
| 对话、翻页与语音 | 10/10 | 30/30 |
| 相机、图库与缓存 | 6/6 | 197/197 |
| 升级与草稿恢复 | 5/5 | 6/16 |
| 云端、USB 与额度 | 3/3 | 23/23 |
| Gemini 解析与会话页 | 2/2 | 10/10 |
| Gemini 中英文总览与详情 | 16/16 | 498/498 |
| **合计** | **48/51** | **811/821** |

- 10 张差异均来自升级页的修订显示。仅在另建的 R1 离屏对照程序中用 Clang 文件映射读取 R2 的 `build_revision.h`，保留 R1 其他源码及优化选项，5 项升级测试的 16 张图与 R2 逐字节一致。未改动两份固件。
- 共同失败点为 `workspace_parity_ui_test.h:43` 的工作区按钮隐藏断言、`session_source_test.h:38` 和 `session_unread_test.h:48` 的会话页绘制缓存就绪断言。两版均在相同位置停止，后续步骤未覆盖。
- 另在加入专项测试后的 R2 预览程序中设置 `TAB5_UI_STORAGE_ONLY=1`。24 个项目占 3,663 B，32 条翻页索引在重绘后逐一命中，反方向不命中，第 33 条淘汰最旧项，切换会话清空索引及页面，未触发提交。该测试未计入上表。
- R2 独立主机测试 17/18 通过。相机 7/7，包含 128 次模拟低内存拍摄和重开、51 项合成检查与 92 轮视口检查。图库与 JPEG 7/7，OTA 分段和性能记录 2/2，读取回执 1/1。Mac 测试在主机侧适配 Windows 计时、线程、解压和 LCD 诊断接口，OTA 测试使用原有错误枚举。这些结果不涵盖相机传感器和实际总线。
- 两版的 `draw-cache-seed-test` 均出现整缓冲区比较失败（第 49 或 50 行）。独立诊断保留原断言，缩放到 1,000 × 500 时，失败样本的两个方向各 1,000,000 B 像素都一致，差异位于分配长度 1,000,064 B 的末尾对齐空间。原测试仍计为失败。
- 对比未发现 R2 新增失败。真机连续分配、最小剩余栈、取景和交互速度未测，按[真机交接清单](../GEMINI-OVERVIEW-HANDOFF-20261230.md#真机与回执)补验。开发镜像不进入正式固件目录。

## 338-R3 · 并发会话轮换和任务行直达

R2 在 Mac 真机并发时首页只显示 Codex，展开后只看到 Gemini 运行计数。R3 保留原有卡片的标题、头像和查看按钮，多个客户端同时工作时按 5 秒间隔轮换。任务总览沿用 1280×720 横屏的三行布局，行距 68 px，透明触区 720×62 px。模型名与状态之间使用 356 px 单行浅蓝标题，长标题省略，缺少可信标题时保留计数。点击后重新核对身份，Gemini 沿用同一主机、连接、目录授权和会话键校验。普通标签页仍可浏览列表。

在 R2 上应用 [338-R2-to-338-R3.patch](338-R2-to-338-R3.patch)，补丁 SHA-256 为 `ed15306c08ad0db4f57dff0df9ef7960075e5a9d2d47bbcbbda8a926047e71a2`。从原脱敏副本逐次重放，按原 1094 文件清单核验，排除原有 Mac 构建包装脚本差异。沿用 0.2.338-ui、原 SDK、配置、依赖锁与分区，四个请求处理和回复文档编译单元使用 -Os，新增轮换状态在 UI 的 PSRAM 工作区内。相机、绘制与传输驱动未改。

| 静态项目 | R2 | R3 | 变化 |
| --- | ---: | ---: | ---: |
| App 字节 | 7,082,896 | 7,074,336 | −8,560 |
| 最小 OTA 槽余量 | 126,064 | 134,624 | +8,560 |
| 相机 SRAM 低段余量 | 3,568 | 3,568 | 0 |
| 相机 SRAM 高段余量 | 6,208 | 6,208 | 0 |

- BIN SHA-256 为 `d5ac9688fbcae8003534389ca955fc4437b7e8773b92d5a680ab9c0f0d909e27`，ELF SHA-256 为 `e20459ea9fe4af1b263c8342c4f5817bf7b38b0e9dbb79831485159085eb6e03`。仅作本机开发验收。OTA 余量仍低于 5%，静态 SRAM 门槛不代表实际最大连续块。
- 原生链接后通过 Gallery 栈、绘制后端、相机 SRAM、显示 Flash 安全、UI 内存、BLE 接收栈及可执行地址检查。Mac 主机 link_state、voice-control、ota_performance 三项通过。
- LVGL 预览 28/28，检查中英文卡片、三行布局、点击详情与返回。设置 TAB5_GEMINI_REVIEW_ONLY=1，TAB5_GEMINI_FOCUS_ONLY 分别选 parallel、parallel-home、parallel-host、parallel-claude、parallel-codex、renew。英文加 TAB5_GEMINI_REVIEW_EN=1。冷目录按正常授权流程加载，热目录在轮换期间响应续期请求，过期时不复用失效行号。
- 其他对照场景 R2 与 R3 均为 32/35，WORKSPACE_PARITY、SESSION_SOURCE、SESSION_UNREAD 两版均在相同断言失败，单列保留。图库说明测试使用相同本地样本和页脚指引。上述为模拟和本地原生检查，真机回执另列。

## 338-R4 首次打开与并发轮换

R3 真机 USB 启动核验通过，用户确认相机连续 5 次正常。Gemini 标题正确，但首页与电脑状态交替，首次打开提示无法读取，手动重试可见目录。R3 未通过总览验收。

沿用 R3 的横屏布局、触区、字体、颜色和 5 秒间隔。Codex 仅有桌宠工作信号时也计入展示，不扩大操作权限。切页后重新读取单调时钟，避免用早于请求启动的时间判断超时。首次打开无需手动重试。无唯一身份时保留列表入口。

从 R3 追加 [338-R3-to-338-R4.patch](338-R3-to-338-R4.patch)，SHA-256 为 `bddba3eddcfbaaca1ffe37a7b5d8d58a7acda5864ba2be0378bf761966996366`。原 1094 项重放、SDK、配置、分区、内嵌修订、Gallery 栈、绘制后端、相机 SRAM 检查通过。开发 BIN SHA-256 为 `a168c35fdc578c778e4748be60f3b86ad9f762ada6f122f0cbb2ab646b124407`。镜像 7,074,208 B，最小 OTA 槽余 134,752 B，比 R3 增加 128 B。相机静态 SRAM 低段余 3,568 B，高段余 6,208 B，均持平。

LVGL 定向回归 34/34，含切页时钟推进与仅有工作展示信号的并发场景。原生 link_state、voice-control、ota_performance 通过。真机结果另记。

R2 与 R4 各运行 35 个附加场景，均通过 32 个。WORKSPACE_PARITY、SESSION_SOURCE、SESSION_UNREAD 的失败断言相同。323 张配对预览中 313 张一致，另 10 张仅有升级面板修订号区域差异（x=1097–1112，y=129–145）。R4 比 R3 额外对 display_settings.c、runtime_diagnostics.c 启用 -Os。真机回执见[交接记录](../GEMINI-OVERVIEW-HANDOFF-20261230.md)。

## 338-R5 唤醒后预加载与 Wi-Fi 待命

在 R4 上应用 [338-R4-to-338-R5.patch](338-R4-to-338-R5.patch)，补丁 SHA-256 为 `04d7749224cfa80c58958b04f3409a8669f6aad55f56d7445c945e15f730d540`。按原顺序从 1094 项开发副本重放核验。开发 BIN SHA-256 为 `57770e7db0515bcd51f245de387144daf4b09c40b37f601ee797a36ed21228b1`，ELF SHA-256 为 `f1a277255b144fb68684cbd79f0630338784267db821e422dad05b1ec3d1a733`。

| 静态项目 | R4 | R5 | 变化 |
| --- | ---: | ---: | ---: |
| 应用字节 | 7,074,208 | 7,070,064 | −4,144 |
| 最小 OTA 槽余量 B | 134,752 | 138,896 | +4,144 |
| 相机 SRAM 低段余量 B | 3,568 | 3,568 | 0 |
| 相机 SRAM 高段余量 B | 6,208 | 6,208 | 0 |

使用原 SDK、配置、7,208,960 B 分区和门槛。对 tab5_keyboard.c、wifi_link.c、device.c 使用 -Os。第一轮高段少 16 B，未用于交付。最终用已有的数值 IP 格式化地址，待命记录使用原地址字符串的 16 B 空间。修订、Gallery 栈、相机、绘制、显示安全、UI 内存、BLE 栈和可执行区检查通过。静态余量不代表真机运行时最低值。

横屏 1280×720 的会话行、输入框、点击区域和间距不变。唤醒或目录版本恢复后重新申请标题，不沿用过期目录，不读取正文。等待中的首次点击加入进行中的请求，拿到目录前保留同步提示。USB 主用且确认有效待命时，沿用状态栏浅蓝色，连接诊断原位置同色显示“待命 · USB 优先”。新鲜数据、等待数据和断开状态保持绿色、黄色和灰色。已检查 LVGL 列表、图标及诊断面板实际渲染。

- R4 在新增的恢复后预取断言失败。R5 中英文定向检查 34/34，包含首击无额外目录请求、撤销后停用、切换主机、失效、USB 回退和无后台发送。网络布局、link_state、voice-control、ota_performance 通过。用模拟 HTTP 和签名函数测试固件回执检查，含断线、错值、旧主机和 8 秒过期。
- R4、R5 附加测试均为 32/35，原 WORKSPACE_PARITY、SESSION_SOURCE、SESSION_UNREAD 断言仍失败。配对预览 323 张中 313 张完全一致，10 张仅升级面板版本号区域有变化。
- Swift 套件执行 927 项，跳过 8 项，无失败，Release 通过。补充真实本机 HTTP 测试时过早关闭监听器影响后续断线断言，修正测试生命周期后复跑 MacAntigravityReviewedShareTests 共 27 项通过。Windows x64 交叉编译通过，原生与设备检查需另验。参见[交接记录](../GEMINI-OVERVIEW-HANDOFF-20261230.md)。

## 338-R6 总览直达与任务结束后更新

在已验 R5 上重放 [338-R5-to-338-R6.patch](338-R5-to-338-R6.patch)，SHA-256 为 `a58e93c33436ad1b9f2d6b8aefa34a943c0612a721d34e00292a452a543e6083`。Mac 桥接基线 `4059a77f35ef84f35cd38e5323701fccd0135e5d` 未修改。沿用 R27 脱敏开发源，按 R1 至 R6 顺序逐步重放，核查 1,094 个路径，Mac 构建入口仍为隔离包装脚本。Windows R2 原会话中的修复代码、测试和交接说明已对读。私人 Library 网页未登录，未独立核验 Windows 5,374 B ZIP。未直接应用 R2 补丁。

| 静态项目 | R5 | R6 | 变化 |
|---|---:|---:|---:|
| App 字节 | 7,070,064 | 7,068,960 | −1,104 |
| 最小 OTA 槽余量 | 138,896 | 140,000 | +1,104 |
| 相机 SRAM 低区余量 | 3,568 | 3,568 | 0 |
| 相机 SRAM 高区余量 | 6,208 | 6,208 | 0 |

在原有编译选项基础上对 wifi_profiles.c、wifi_probe.c 和 battery_status.c 使用 `-Os`。ESP-IDF 5.4.2 增量构建，配置、分区、依赖锁与 R5 一致。嵌入 R6、ELF 绑定、C6/SDIO、Gallery 栈、相机 SRAM、绘制后端、显示中断、UI 内存、BLE 接收栈、执行保护检查通过。BIN SHA-256 为 `9d746fce6d5ef6b46d54b5724dbfccf099c1075f16b3d80bb1bd0729c0a3f19b`，ELF SHA-256 为 `a2a0fe10ca29fcd9711de1f5fbe128ef972146c637d3f31e8ffaf830a4a7ee24`。

- LVGL 离屏中文 36、英文 26 项通过。运行 ui-preview 时设置 TAB5_VECTOR_FONT_RAW、TAB5_GEMINI_REVIEW_ONLY=1 和 TAB5_GEMINI_FOCUS_ONLY，英文另设 TAB5_GEMINI_REVIEW_EN=1。新增模式为 follow、follow-ready、follow-empty、follow-stale、follow-scroll、follow-multi、follow-running、follow-revoke、follow-draft、follow-id、follow-host、follow-offline、follow-back、cancel。核看双语加载、只读、同页更新截图。见[交接记录](../GEMINI-OVERVIEW-HANDOFF-20261230.md)。
- R6 另跑 35 项，32 通过。WORKSPACE_PARITY、SESSION_SOURCE、SESSION_UNREAD 和 R5 留存结果的失败断言相同。323 张配对图中 313 张相同，另 10 张为升级界面，仅替换预览修订号为 R5 即与基线一致。
- Wi-Fi 配置、电量估计和电池恢复测试通过。传输测试原入口依赖 Windows BCrypt，在 Mac 离屏副本以 CommonCrypto 适配后用候选 BIN 跑通 RAM 和 BLE OTA 模拟。未在 Windows 原生跑本候选。未刷机、安装或发送，未测实际无线链路、动态堆或相机。

## 338-R7 统一内部升级包

基于 `eb2a0ba6ebeb634f24381a1921944905eab41962` 的 R6，应用 [R6 → R7](338-R6-to-338-R7.patch)。保留 R6 总览直达和结束后读取新快照，增加列表自动恢复。已核对隔离目录中 Library 上传原件 TAB5-338-Gemini-List-Recovery-source-only.zip（241,177 B），在 R5、R6 上分别重放列表补丁并核对三份文件前后摘要。包内 64 项为 macOS LVGL 离屏记录，未在 Windows 真机执行。R6 与列表补丁无重复应用，R7 从脱敏开发源逐步重放核对 1,094 项，Mac 构建入口保留隔离包装脚本。

| 文件 | SHA-256 |
|---|---|
| 收到的列表源码 ZIP | `e1552d24d332b9d0ec4980af727412337400e10aeccde83bb9784d69d87e89da` |
| list-recovery.patch | `9316e34c99d5c8ae50084e5557e43d75cbaa0909c14f4caffd553d64aa0c85d7` |
| R6 → R7 增量 | `9abbecd1a4f5dded64c16eb8731f3b6f48c631ff34b0992f88f51eb34c8bdcfc` |
| AI-bot-tab5-338-R7-upgrade.zip（5,838,004 B） | `fd25bb1d60a9a521dc5a0d8174e8956a6d98dd510c3e366c839fb63f946e2582` |
| aibot_tab5.bin（7,068,224 B） | `57b017cf9a17092f8c4ea5ff16f957a2367016de55ea496e2987b6c9412d5734` |
| aibot_tab5.elf | `c87467b879076159b17962aa368260367a4bdf4d2ad8bd172fc9fbd65ff04514` |

- ESP-IDF 5.4.2 增量编译。相对 R6，tab5_ime.c 与 art_orientation.c 加入原有 -Os 列表。OTA 余量 140,736 B（增加 736 B），相机 SRAM 低区 3,568 B、高区 6,208 B 持平。镜像版本、ELF、分区、C6/SDIO、Gallery 栈、绘制后端、相机、显示中断、UI 内存、BLE 栈和执行保护均通过。
- 本轮重新跑 R6 全集并增加 recover，中文 37 项、英文 27 项均通过。另以 backoff-test-only.patch 在离屏测试副本做中英文连续失败、心跳间隔、恢复复位检查。已查看双语等待与恢复界面。附加回归 32/35，WORKSPACE_PARITY、SESSION_SOURCE、SESSION_UNREAD 仍在 R6 同一断言失败。323 张配对图中 313 张完全相同，其余 10 张仅替换预览修订号后也一致。
- 键盘、拼音、画面方向、候选 BIN 的模拟传输检查通过。未配置原始未压缩字典基线，历史 pinyin-lossless-test 不可用。以 Mac 主机对同一版查词代码分别用 -O2 与 -Os 编译，55,365 条查询的候选、顺序、权重及消耗长度输出摘要一致。
- 在隔离工作树用 prepare_tab5_firmware.ps1 归档并更新本地 latest，保留旧包。使用项目升级包结构和写包校验函数，只含升级应用及说明、许可、校验信息。MacTab5FirmwareImage.load 读取 ZIP 与解压 BIN 一致。Mac 加载 Windows Release 校验 DLL 复验解压 BIN 与说明通过。实际说明在 LVGL 首屏及滚动后已检查。未安装、刷机、推送或发布，真实收发、断线恢复、相机和动态堆仍需实机验证。

## 338-R8 详情更新私测

在 R7 提交 `c91fd3d0d3280f01c29bfcc5083942727acc5270` 上对照 Windows 实机回执。接收的 R7-detail-refresh.patch 为 11,439 B，SHA-256 为 `c8bd2f64822e5b76170a7bb38851ccfe5188eed2ad328bfb0969b04353921308`，单独重放两文件后逐字节一致。[R7 → R8 统一增量](338-R7-to-338-R8.patch) 包含该补丁，无需叠加。对空闲时省略 running、直接或续期中的手动重读、重新进入仍运行的会话和延迟落盘按[交接步骤](../GEMINI-OVERVIEW-HANDOFF-20261230.md)复核。

- LVGL 离屏中文 49 项、英文 39 项通过，覆盖交接记录中的全部 80 项和新增的 follow-active、follow-late、follow-late-scroll、follow-late-back 双语场景。补充两种语言的列表退避和补读上限压力测试。第二次仍是旧内容时，连续 12 次续期未再请求正文。内容摘要只用于减少多余请求，授权与身份检查仍由原读取流程完成。
- 35 项附加对照通过 32 项。WORKSPACE_PARITY、SESSION_SOURCE、SESSION_UNREAD 失败断言与 R7 相同。323 张配对图中 313 张一致，另 10 张在仅替换预览修订号后也一致。中英文阅读面板、忙碌和更新后实际渲染已检查。
- 为保持空间，对 voice_remote.c 使用 -Os 并保留栈报告。相对 R7，capture_task、run_session、run_task 的静态局部栈帧分别减少 16、32、16 B。语音控制、ADPCM、语音恢复、BLE 语音、权限提示、来源标签、停止触控七项通过。实际声音采集、相机、动态内存、原生 Windows 和硬件更新仍待验证。
- 固件在现有隔离缓存增量编译，配置、依赖锁与分区和 R7 相同。最小 OTA 槽余量 141,888 B，比 R7 多 1,152 B。相机低、高区静态余量保持 3,568 B 和 6,208 B。修订号、ELF、C6/SDIO、相机、Gallery 栈、绘制后端、显示中断、UI 内存、BLE 接收栈、执行保护及模拟传输均通过。
- 使用 prepare_tab5_firmware.ps1 归档，保留 R7。Mac 原生加载器直接读 ZIP，Windows Release 校验 DLL 在 Mac 读取解压 BIN 和同目录说明，与原始编译产物一致。已检查实际 sidecar 的 LVGL 首屏和滚动预览。仅限已安装 AI-bot 的 TAB5，Windows 解压后选 aibot_tab5.bin，保留同目录说明文件。

| 私测文件 | SHA-256 |
|---|---|
| 338-R7-to-338-R8.patch | `a6dd8358ecde3d9d5664136bd5659496e284835c40ca27ae0bb3f1cb2d62d3d3` |
| AI-bot-tab5-338-R8-upgrade.zip（5,837,116 B） | `35592e584f5ed6451f4e4c9654e7a418e43e1f7a25056db1924dde15e7a125bf` |
| aibot_tab5.bin（7,067,072 B） | `3212929bdd593ba054d41b0bf02a4dee72b9769e59e1ae1f34bb9b8854cf7a2f` |
| aibot_tab5.elf | `c01dd6c792ecb0d08ee59e13f5e4cfd2424eedf7cddfd852feac4908b7208196` |
