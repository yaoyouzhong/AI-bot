# TAB5 无损压缩容量候选 / TAB5 lossless capacity candidate

来源：cloud / codex-cloud-aibot。独立分支 `codex/tab5-lossless-capacity`，从设备语言源码 `3b04764deea9861af7855c0fef057895624355b6` 建立。两端原生验收继续使用已经推送并核对远端的 `codex/device-display-language`，该分支保持在精确3b04764，不混入本容量候选。

本分支只增加可复现的数据重压缩工具、原生回归和证据；原桌面代码、正式TAB5快照、组件版本、分区和`latest`均不修改。没有实机操作、刷写、签名、合并或发布。

## 达到的容量门槛

| 项目 | 正式327-R2基线 | 字体+词典无损重压缩 |
|---|---:|---:|
| 每个OTA槽 | 7208960 B | 7208960 B |
| 应用BIN | 7205168 B | 7114112 B |
| 应用减少 | — | 91056 B |
| OTA余量 | 3792 B | **94848 B** |
| 保留64KiB后可增长预算 | 未达到 | **29312 B** |
| 静态D/IRAM | 280316 B | 280316 B |
| .data / .bss | 47817 / 137636 B | 完全相同 |

因此本容量候选达到至少65536 B余量的工程门槛。它没有实现TAB5双语；以后完整语言表、状态和设置代码只能在剩余29312 B增长预算内重新编译验算，不能先消耗64KiB保留区，也不承诺完整双语必然能放下。跨系统重编应重新检查真实BIN大小；不声称不同构建环境BIN逐位一致。

## 为什么没有损失字形或词条

只改变两个原有zlib压缩流：

- UI字体：2069416→2042287 B，压缩流减少27129 B；展开2401188 B逐字节一致，SHA256 `e8490e7da8dad53702d70b26dd693bd44766648c9c119aad0cad90778008a3a4`。
- 拼音词典：701111→637183 B，压缩流减少63928 B；展开1293559 B逐字节一致，SHA256 `f857f7ccdf1aa5da59d69859b37d25bb26b9b1763e46bb7f5f82cf5e2d99d93d`。

两个压缩流合计减少91057 B，BIN实际减少91056 B，差1 B来自镜像对齐。未删除字符、词条、权重、分词边界或任何现有功能；未重排原始数据、重绘字体、改字距/覆盖表或改查找算法。`PINYIN_KEYS_BYTES=301142`、`WORDS_BYTES=383402`、`ROWS=55365`、`RAW_BYTES=1293559`均保留，`sizeof(pinyin_packed)`自然反映更小的压缩数据，诊断里的压缩字节数随之变化。

使用zopfli0.2.3、15次迭代生成标准zlib流，确定输入/输出摘要都在工具内检查。生产解压函数、一次性输出分配、不可变存储及键入路径完全不改；不新增每键解压、缓存、查找表或运行时缓冲。只存在更小的压缩输入，不把内存收益当作实机堆水位。

## 实际验证

证据摘要见 [MEASUREMENTS.json](MEASUREMENTS.json)：

- 正式327-R2完整源码ZIP先按SHA256核对。重建输入与实际编译候选逐字节匹配；`firmware/main`只有`tab5_ui_outline.zlib`与`tab5_pinyin_dict.inc`不同。解压代码、IME代码、字体代码、CMake、依赖锁、sdkconfig及分区字节相同。
- 锁定原ESP-IDF5.4.2、NimBLE、现有补丁和原功能开关构建成功；SDK分区大小检查通过。
- 原图库栈、绘图后端、相机SRAM和显示flash-safe检查全部通过，内部SRAM保护边界未动。
- 原生ASan/UBSan回归读取实际生产`tab5_pinyin_data.c`与`tab5_ime.c`：全部55365条记录、204754次查询（不同容量、大小写、分词边界、前缀、非法输入）的结果共64489328 B，基线与候选逐字节一致。结果SHA256 `7f8f6fa57344fb0aa89e399131ea5b67ba6e59c0918deb0c74ca3b9b8f943c5a`。
- 复用原项目数据初始化生命周期检查：两次分配失败、损坏、截断、尾随字节、输出长度不符均拒绝，失败不发布数据/不遗留分配，成功只保留一份不可变词典，查询不引入分配。
- 原生解压使用项目既有zlib `uncompress2` shim模拟tinfl合同；**没有执行实体ESP32-P4 ROM解压**。实际冷启动时间、ROM实现、PSRAM启动、功耗、长时间输入/显示与OTA链路仍待未来明确安排的设备验收。本次不部署。

## 可复现源码与回退

原完整源码仍在仓库 `docs/development/tab5-327-source/AI-bot-tab5-0.2.327-ui-source.zip`，SHA256 `e4789e239e6a076ce67b21f194f9f9c1dc158d159835851c5d5e4df9e60695b3`。工具只接受这份输入，并拒绝覆盖已有输出目录。

```sh
# 在独立Python环境安装锁定的构建期工具；它不是固件运行依赖。
python -m pip install zopfli==0.2.3
python tools/tab5-lossless-capacity/repack.py \
  docs/development/tab5-327-source/AI-bot-tab5-0.2.327-ui-source.zip \
  artifacts/tab5-lossless-capacity/source-package
```

输出保留全部源码及授权文件，把原`SOURCE-MANIFEST.json`另存为`BASELINE-SOURCE-MANIFEST.json`，写入明确的容量实验清单并重算`FILES.sha256`。生产构建在输出的`source/`使用原工程脚本及相同SDK/组件锁；Linux本次沿用既有`build-linux.sh`，只用2个编译作业。不要用实验包覆盖正式快照或`latest`。

原生比较入口（需要已有原生LVGL头、IDF头、cc和zlib）：

```sh
python tools/tab5-lossless-capacity/verify-native.py \
  <baseline-source> <optimized-source> \
  --idf <pinned-idf> --lvgl <native-lvgl> --output <new-check-directory>
```

完整源码实验包、应用/ELF、全部日志、SHA清单保存在本工作树 `artifacts/tab5-lossless-capacity/`，其容量候选清单绑定原编译BIN与新工具源码提交。回退就是继续使用原归档或恢复原两个压缩流，不涉及分区迁移、NVS变更或用户数据转换。

## 下一步约束

两端优先完成3b04764的定向原生验收，此容量分支独立，不要求一起换包。TAB5若继续语言实现，先以真实增量构建证明BIN仍不超过7143424 B（槽大小减65536），然后再完成对应LVGL渲染与设备验收。若增量超过29312 B，应继续无损资源组织优化，或明确讨论独立外置语言资源的缓存/迁移约束；不得删功能、削减字库、改分区或挪用安全余量。

English: Two existing zlib streams are repacked with identical decompressed bytes. The measured image saves91056 bytes and leaves94848 bytes in the unchanged OTA slot, exceeding the65536-byte reserve by29312 bytes. All55365 dictionary rows and204754 lookup queries match byte-for-byte under the original native shim and sanitizers. Runtime code and allocations are unchanged. This is a reproducible capacity candidate, not full localization or device acceptance; no deployment occurred. The desktop acceptance branch remains frozen at3b04764.
