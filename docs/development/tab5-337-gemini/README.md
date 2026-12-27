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
