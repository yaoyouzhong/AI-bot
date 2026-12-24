# 精品高清图库 / Curated HD collections

名画与书法各 366 件。名画包版本 **2026.12.23.16**，书法内容版次 **2026.3**、包版本 **2026.12.07.2**。[版次说明](GALLERY-VERSIONS.md)。每个完整 HD ZIP 含桌面高清素材、同版 TAB5 标准展示图、导读、已核实原文或明确标注的参考文本，以及来源和许可；无需先安装标准版。TAB5 使用标准展示图，不接收桌面高清原作。

<a id="download"></a>

## 下载与安装

1. 从[图库下载表](GALLERY-PACKS.md)选择标准版或精品高清版。高清名画 **2.93 GiB／2 段**，高清书法 **2.23 GiB／2 段**，每段不超过 1.76 GiB。
2. 在下方下载所选类别的 **全部两个分卷**，放入一个新文件夹；并下载该类别的校验文件与分卷清单。文件名中的资源版本必须相同，不能混用旧版分卷。
3. 逐段核对 SHA-256，再按编号合并到一个不存在的新 ZIP 路径，核对下方完整 ZIP 摘要。合并时预留至少 **6 GiB**，导入还需额外安装空间；保留分卷以便中断后重用。只需标准图时，可直接下载标准 ZIP，省去合并。
4. 使用[下载中心](../DOWNLOADS.md)对应的 Windows 或 Mac 桥接，打开 **设备中心 → 桥接设置 → 软件固件**，选择 **屏保图库 → 管理图库… → 安装图库包…**，选择完整 ZIP，无需解压；不能导入单个 `.partNNN`。

本版只提供下列精品包，不提供全量作品库的公开包或下载入口。旧版附件和链接继续保留。

## 分卷与完整哈希

<a id="painting"></a>

### 精品高清名画

[名画校验 / Painting SHA-256](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.64/AI-bot-gallery-painting-standard-2026.12.23.16.zip.sha256) · [名画分卷清单 / Painting parts manifest](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.64/HD-Gallery-parts.json)

完整 ZIP：`AI-bot-gallery-painting-hd-2026.12.23.16.zip`，**3,141,500,376 字节**。

SHA-256：`100d70ac9dd751e1f51e343ad731ecb6359b17a54fa66ac2bfb29298b6d693d5`。

- [名画第 1 段](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.64/AI-bot-gallery-painting-hd-2026.12.23.16.zip.part001)（1,887,436,800 字节） · SHA-256：`3ff3a3c669d925014e3c5dbb48f973c308eb9eecce66ca7190f94e5bbd2bae97`
- [名画第 2 段](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.64/AI-bot-gallery-painting-hd-2026.12.23.16.zip.part002)（1,254,063,576 字节） · SHA-256：`2c49ce8a3b248a2f7205c571d13470da033b3243c34b9f4e73aa1b5c81906104`

<a id="calligraphy"></a>

### 精品高清书法

[书法校验 / Calligraphy SHA-256](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.52/SHA256SUMS.txt) · [书法分卷清单 / Calligraphy parts manifest](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.52/HD-Gallery-parts.json)

完整 ZIP：`AI-bot-gallery-calligraphy-hd-2026.12.07.2.zip`，**2,394,709,185 字节**。

SHA-256：`f2130aac17d903c4bf34714685b3351c0df4095201adf39f2121218be72ad89c`。

- [书法第 1 段](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.52/AI-bot-gallery-calligraphy-hd-2026.12.07.2.zip.part001)（1,887,436,800 字节） · SHA-256：`3e76c8172708a8eeb2ac08bd66d5171c108c0a4ce5240a3e252535a6ba500389`
- [书法第 2 段](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.52/AI-bot-gallery-calligraphy-hd-2026.12.07.2.zip.part002)（507,272,385 字节） · SHA-256：`f4860f16ca94e84bdac5f9ef05a7ad33f7faf18a099c7385898a84d3a9271ddf`

## 合并示例

先确认目标 ZIP 尚不存在，再运行所选类别对应的两行命令；不要覆盖已有的不同文件。返回的完整摘要必须与上方一致。

### Windows

```powershell
cmd /c copy /b "AI-bot-gallery-calligraphy-hd-2026.12.07.2.zip.part001"+"AI-bot-gallery-calligraphy-hd-2026.12.07.2.zip.part002" "AI-bot-gallery-calligraphy-hd-2026.12.07.2.zip"
Get-FileHash "AI-bot-gallery-calligraphy-hd-2026.12.07.2.zip" -Algorithm SHA256
cmd /c copy /b "AI-bot-gallery-painting-hd-2026.12.23.16.zip.part001"+"AI-bot-gallery-painting-hd-2026.12.23.16.zip.part002" "AI-bot-gallery-painting-hd-2026.12.23.16.zip"
Get-FileHash "AI-bot-gallery-painting-hd-2026.12.23.16.zip" -Algorithm SHA256
```

### macOS

```bash
cat "AI-bot-gallery-calligraphy-hd-2026.12.07.2.zip.part001" "AI-bot-gallery-calligraphy-hd-2026.12.07.2.zip.part002" > "AI-bot-gallery-calligraphy-hd-2026.12.07.2.zip"
shasum -a 256 "AI-bot-gallery-calligraphy-hd-2026.12.07.2.zip"
cat "AI-bot-gallery-painting-hd-2026.12.23.16.zip.part001" "AI-bot-gallery-painting-hd-2026.12.23.16.zip.part002" > "AI-bot-gallery-painting-hd-2026.12.23.16.zip"
shasum -a 256 "AI-bot-gallery-painting-hd-2026.12.23.16.zip"
```

<details>
<summary>历史 2026.2 下载工具</summary>

此前的[下载工具 ZIP](https://github.com/yaoyouzhong/AI-bot/releases/download/gallery-2026.11.12.1/AI-bot-HD-Gallery-Downloader-2026.3.zip)与其内置的旧版清单一同保留。它的原名称不表示已包含本次新资源；请使用上方已经核对的分卷、摘要和合并步骤。历史包见[版次说明](GALLERY-VERSIONS.md)。

</details>

## 画质与内容边界

导入失败或取消保留旧图库；图像、资料和对应预览一起更新。高清素材采用有界解码，放大能力受解码尺寸限制。分发版《汉宫春晓图》使用处理后的 JPEG，不含 1.2 GB TIFF；处理和来源记录随包保留。作品图像的原许可独立适用。

图库 2026.3 发布时的 Windows 验证覆盖真实标准原包的隔离导入、浏览和阅读；HD 核对归档摘要、原图及内嵌同版标准包，不扩大为分别执行原生 HD 安装的结论。Mac 没有新安装包或本轮补验。

## English

Each HD package contains 366 works, desktop originals, matching TAB5 previews, guides, reviewed readings and source/license records. The painting package is version 2026.12.23.16 (2.93 GiB). The calligraphy package is version 2026.12.07.2 (2.23 GiB), content edition 2026.3. Each category has two parts. Download both matching parts above, verify them against the checksum file for the selected collection, merge them in order to a new ZIP, then compare its SHA-256 with the complete archive digest above. Do not mix older parts or overwrite a different existing ZIP. Reserve at least 6 GiB for download and merging, plus import space.

Use the Windows or macOS commands above for your chosen category. In the [Windows or Mac bridge](../DOWNLOADS.en.md), open **Device Center → Bridge settings → Software and firmware** and choose **Screensaver galleries → Manage galleries… → Install gallery package…**. Import the complete ZIP. Individual parts cannot be imported. Standard packages are also available if desktop originals are unnecessary. Older downloads remain available; the historical downloader retains its embedded older manifest and does not imply support for these new resources.

Only curated collections are public. Full-library archives and links are excluded. Windows acceptance for the 2026.3 release covered real standard-package import, browsing and reading. HD evidence covers archive hashes, original images and the matching embedded standard package; it is not a claim of separate native HD installation. The 2026.3 artwork release included no new Mac app or Mac acceptance run. Bounded decoding, distribution derivatives and individual licenses retain their stated limits.
