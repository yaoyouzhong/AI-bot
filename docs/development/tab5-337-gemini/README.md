# TAB5 337-R2

从 [336-R1 的可验证源码](../tab5-336-source/README.md) 开始，保持原始换行。在独立源码根目录依次执行下列操作，补丁路径指向本目录，仓库路径指向包含本次改动的 AI-bot 源码。不要在用户现有固件工作区上重放。

1. `git -c core.autocrlf=false -c core.whitespace=cr-at-eol apply --whitespace=nowarn <补丁路径>/336-R1-to-337-R1.patch`。保留 337-R1 的首页额度排序功能，基线共 1088 文件。
2. 用相同选项应用 `337-R1-to-R2.patch`。将仓库 `esp8266/src/GeminiOrbit.h` 按原始字节复制到 `firmware/main/GeminiOrbit.h`。两端共享同一份 RGB565 图集，独立工程不依赖外部运行时文件。
3. 用本目录的 `SOURCE-SHA256.txt` 校验 1090 个文件。Windows 原生构建使用独立工程的 `scripts/build.ps1`。本地重放已逐字节通过，源文件一致不保证不同构建环境产生相同的 ELF。
4. 除原预览套件外，设置 `TAB5_GOOGLE_OVERVIEW_ONLY=1`、`TAB5_ORBIT_ONLY=1` 与 `TAB5_VECTOR_FONT_RAW` 指向字体原件，执行独立工程的 UI 预览。核对中英文任务总览、断连、完成、额度预警和周建议。

## 设备身份

- 0.2.337-ui，R2，6,989,856 字节，OTA 分区余量 219,104 字节。
- BIN SHA-256 `ddff43fbf96384ff4e03ed1db2ddb5be716e6184a91514accca4f82df0fae487`
- ELF SHA-256 `41c1e617605b11809b469f400c827941ee791055184944763ae3c6cce5f08180`
- 素材完全由本项目的 `scripts/render_gemini_pet.ps1` 绘制。矢量图形分六帧转码，Windows 使用 `resources/gemini-orbit.png`。不包含第三方角色素材。

## TAB5 337-R5

核验完 R2 的清单后，继续按上面的换行规则依次应用 `337-R2-to-R3.patch`、`337-R3-to-R4.patch`、`337-R4-to-R5.patch`。依次包含额度预测卡片、卡片对齐和 Gemini 桌面原会话回复。最后核对 `R5-SOURCE-SHA256.txt` 中全部 1090 个文件，清单 SHA-256 为 `a9386e88099a9846dac2eea332cf5f9f58ed674ebd80b58be12b3627fcce3e10`。

## TAB5 337-R6

从上述 R5 再应用 `337-R5-to-R6.patch`，复用 Codex 输入区。按 `R6-SOURCE-SHA256.txt` 校验 1090 个文件，清单 SHA-256 为 `7b8efef97484b4d58e64588e5956ffacbcd997f2f1eb8899339ac8e0ee3b0a9e`。镜像 SHA-256 为 `04cb731878639510d8485d2aa85bb1a90d6e045fff50a32fc6bf0e3ccd0d9255`。

## TAB5 337-R7

在 R6 上应用 `337-R6-to-R7.patch`，保留后台权限核对期间的会话读取点击。用 `R7-SOURCE-SHA256.txt` 校验 1090 个文件，清单 SHA-256 为 `4f481bc44eee599f28c7cf47b297e25a40948de4863968b883fbafea4264a934`。

## TAB5 337-R8 和 337-R9

R8 为同轮双语完成播报的独立候选。已从 R7 源包与 R8 的九个文件生成完整二进制补丁 `337-R7-to-R8.patch`，包括四个新增语音资源和内部修订。仅在 R7 上使用，已合入 R8 的树无需再应用。R8 原始覆盖包 SHA-256 为 `5f1592583fd7318f75ea55b3a25b586499da4daba3794048206b191892407b5e`。

R9 基于 R8，应用 `337-R8-to-R9.patch`，只修改修订标记、额度卡渲染和两份离屏测试源文件。升级时使用 0.2.337-ui 与内嵌 R9。退格实现所在的 `firmware/main/ui.c` 与 R8 相同，SHA-256 为 `9f3a3103b55566dda9b56d83235e4cc8f9f443ad71ed01b7667fab34265d3d1b`。

在独立的无 Git 元数据的源码副本中分别执行 `git -c core.autocrlf=false apply --no-index --whitespace=nowarn <补丁绝对路径>`。每次应用后分别校验 `R8-SOURCE-SHA256.txt` 和 `R9-SOURCE-SHA256.txt`，两次均已从干净的 R7 回放并核对 1094 个文件。R9 清单 SHA-256 为 `0cb89eee77f1299c61b6db5ff939a072bb7aa64857a3ba41edc53e9a27c47714`。

## TAB5 337-R10

在干净的 R9 源码副本中执行 `git -c core.autocrlf=false apply --no-index --whitespace=nowarn <337-R9-to-R10.patch 的绝对路径>`。补丁仅涉及 `firmware/main/build_revision.h`、`firmware/main/ui_dashboard.h` 和 `tests/ui-preview/google_quota_test.h`。R10 的预警以额度等级为主，预计时间为辅，实测零额显示已耗尽。保留 R8 播报和 R9 退格手势。

已从 R9 回放并按 `R10-SOURCE-SHA256.txt` 核对 1094 个文件。清单 SHA-256 为 `e15b6c6574efad0b2f2c10461e46184efce26e68fc9bd33d58c68835797c8593`，补丁 SHA-256 为 `2d9f012bd63d5474f5ec52711e8065f58e547a21fd282f9363f5b2772543d720`。镜像版本为 0.2.337-ui，内嵌修订 R10。详见[四级额度预警交接](../QUOTA-LEVELS-HANDOFF-20261227.md)。
