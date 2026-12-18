# TAB5 0.2.333-ui R15

以 [332-R6 清单](../tab5-332-source/provenance.md) 验证的 1,083 个文件为基线，保留 LF。进入独立源码根目录，对本目录 333.patch 运行 git -c core.autocrlf=false apply --check，再运行同一命令去掉 --check。用 sha256sum -c 核对本目录 SOURCE-SHA256.txt。SDK 沿用 332 的 ESP-IDF 和 NimBLE。构建参数为 USB HID 开启、图库支持开启、版本 0.2.333-ui，图库另行下载。

仅集成 333 对话阅读和键盘、USB 状态取时、自动升级分块续传及对应测试。R8 诊断字段和 R9 至 R14 的无线、SDIO 和 C6 试验均不进本包。首装与升级使用同一 P4 应用，已有设备请使用升级包。
