# TAB5 0.2.329-ui R3 公开源码基线 / Published source baseline

v1.0.54 已发布的 [329-R3 source ZIP](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.54/AI-bot-tab5-0.2.329-ui-source.zip) 与 [公开 SHA256SUMS](https://github.com/yaoyouzhong/AI-bot/releases/download/v1.0.54/SHA256SUMS.txt) 是后续增量对应源码的固定基线；不得删除或替换历史附件。

| 身份 / Identity | 值 / Value |
| --- | --- |
| Public ZIP SHA-256 | `0eb19613806b49187a5f7899db0b48633be9d5a3509db02644467ddc0747a5d3` |
| Firmware build commit | `94806d46d81451b42e24813bbb221be94caf10a0` |
| Integrated release commit | `f4c541cdb72651706be916bc6d0aaa2fbd9374d4` |
| Frozen candidate handoff | `93f5f269d8428ed6b05d85b1e5a71e6c99b20e1b` |
| Application SHA-256 | `e11cf16322ce8e7e0115e84fdd43c5cf62196d4d1581f26ae508f2ade1866778` |
| ESP-IDF | `f5c3654a1c2d2a01f7f67def7a0dc48e691f63c0` |
| NimBLE | `0225775e49669cd4f070400908f73718bddce83b` |
| Generation inventory SHA-256 (manifest) | `53b27955dfe278ca937ea9eb1a993f3b8e9c54e15c1fb5129d79a11adc28f722` |

2026-12-10 云端从真实公开附件下载并核对 ZIP SHA-256、ZIP CRC、全部 1159 项 `FILES.sha256` 成员的内容；1160 个 ZIP 文件（清单自身为唯一未列成员），无缺失、额外或摘要不符。包含 `source/firmware/dependencies.lock`、`sdkconfig`、`sdkconfig.defaults`、ESP-IDF/NimBLE patch、许可证与字体/素材来源。包 README 保留开发阶段措辞；最终身份及已验收范围以 `SOURCE-MANIFEST.json` 为准。此验证不是独立完整重编、不是未来版本对应源码验证。

**后续发布门禁**：仅当下一个版本明确记录上述不可变基线、准确公开 commit 与有序 overlay（含生成器、命令、原始输入及 SHA-256）、SDK/依赖锁、配置、补丁和许可证，并在干净环境仅用公开材料重建源树、与实际构建源树完整清单逐项匹配、核对目标镜像身份及记录二进制重建结果/差异时，才可考虑不再附单独完整源码 ZIP。缺任一输入、公开 commit 不可获取、清单不符或许可要求尚未验证，继续提供必要对应源码 ZIP；不删除历史 ZIP。不能单凭 GitHub 自动源码归档或应用 SHA 宣称对应源码完整。

The published 329-R3 ZIP is the immutable baseline. All 1159 inventory hashes, exact ZIP checksum and CRC were checked from the public asset. Future omission of a separate complete source archive requires public reconstruction of the matching source tree using the exact commits, ordered overlays, generators and input hashes, SDK/dependencies, config, patches and licenses, with actual build-tree comparison and recorded rebuild/image evidence. Until that proof exists, retain the corresponding-source archive and all historical assets.

---

# 0.2.327-ui R2 对应源码 / Corresponding source

[327-R2 完整源码与 SHA-256](tab5-327-source/README.md)。基于已公开并固定哈希的 325-R9 源码，回放仓库 326-R1/326-R3/327-R1/327-R2 覆盖层；全部重放源码与原构建树逐字节相同。新归档的 1135 个清单成员全部核验；相对公开基线无成员删除、仅 17 个文本成员变化（含清单和说明），其余二进制字节不变，变化文本经过公共内容检查。原应用 SHA256 `0559ef1cbeb7f574e9aa0c37c1a19b00863bc60a855f16a1d82a8e6a4f58c266` 不变。归档仅登记精确路径和 SHA-256，不放宽其他素材门禁；独立重编逐位复现及新包装实机验收未宣称完成。

The exact archive path and SHA-256 are registered in the material inventory and public-content guard. The snapshot contains only the previously reviewed public source and the reviewed textual overlays; all replayed source bytes match the retained original build tree. The application was not rebuilt.

---

# TAB5 0.2.325-ui 对应源码 / Corresponding source

[完整 .325 工程、许可和核验说明](tab5-325-source/README.md)对应本地修订 R9。首刷和升级包使用相同的应用镜像，构建输入和镜像摘要见包内清单。

[The complete .325 project, licenses, and verification record](tab5-325-source/README.md) correspond to R9. The first-install and upgrade packages contain the same application image. The archive records its digest and build inputs.

---

# TAB5 0.2.324-ui 对应源码 / Corresponding source

[完整 .324 工程、许可和核验说明](tab5-324-source/README.md)对应本地修订 R16。首刷和升级包使用相同的应用镜像，构建输入和镜像摘要见包内清单。

[The complete .324 project, licenses, and verification record](tab5-324-source/README.md) correspond to R16. The first-install and upgrade packages contain the same application image. The archive records its digest and build inputs.

---

# 历史工程源码 / Previous project source: 0.2.313-ui

[完整 .313 工程及核验说明](tab5-313-source/README.md)包含全部 999 个项目文件、7,600 项重建输入摘要、依赖覆盖与 SDK 补丁，已逐项核对 Mac 交接的 25 项修改。无需叠加旧版本源码。对应应用 SHA-256 `e0c0981beae8525e74fc1aeb3880904aeb95df909d63f5b9a39162ec72deb587`；原生构建和 USB 真机结果来自 Mac 交接。本次同步完整源码，未重新构建、刷机或发布固件，不宣称独立逐位重建。

The complete .313 archive integrates the exact 25-file Mac firmware delta with 999 project files, 7,600 resolved-input hashes, managed overrides and SDK patches. No older source overlay is required. Native build and USB acceptance are recorded in the Mac handoff; this synchronization does not rebuild, flash or publish firmware or claim independent bit-identical output.

---

# 历史工程源码 / Previous project source: 0.2.312-ui

[完整 .312 工程及核验说明](tab5-312-source/README.md)包含全部 993 个项目文件、7,594 项重建输入摘要、依赖覆盖及 SDK 补丁。按现有归档规则排除未修改的 SDK／依赖树、主机工具和本地数据；无需叠加旧版本工程。对应应用 SHA-256 `21d78bcce33bdbdb531588b225b59a9902e53ecff620c9b614863f56cdb34d8c`。本次只同步源码，不新增固件 Release；独立逐位重建未验证。

The complete .312 project archive contains 993 project files, 7,594 resolved-input hashes, managed overrides and SDK patches. It follows the existing archive policy, excludes unmodified dependencies and private/build data, and needs no older project overlay. This source synchronization does not publish a firmware release or claim independently reproducible binary output.

---

# 已发布源码记录 / Published source record: 0.2.302-ui

[下载 .302 源码包](https://github.com/yaoyouzhong/AI-bot/releases/download/tab5-v0.2.302-ui/AI-bot-tab5-0.2.302-ui-source.zip)。其记录重建项目源码、构建树中的依赖覆盖与 SDK 补丁；应用镜像 SHA-256 `475e0bf93790a6125555f7c863f2b25aa1fc959d7734681f32441849ad17f84e`，源码包 SHA-256 `5aef244c466393e9d5705399c4903d039faf210eb0a7ea03247287cdfade1138`。首刷与升级包含相同应用。尚未独立逐位重建；保留的构建树缺少一项依赖元数据校验文件，不将其写成完整独立复现。

The .302 source archive records the reconstructed source, retained dependency overrides and SDK patches for the accepted application. Independent byte-for-byte reproduction has not been completed; one dependency metadata checksum file was absent. Older material below is historical.

---

# 最新本地交付源码归档 / Latest local delivery source: 0.2.283-ui

[完整 .283 源码归档与核验说明](tab5-283-source/README.md)已同步，含 941 个项目文件、7,542 项输入摘要、依赖覆盖文件、SDK 补丁及许可。归档对应当前交付应用 `729fb34ea484ba8025399cb736e737d229fa524aeb08a963578bc14361139569`；受影响 UI 编译单元重编译后与原构建对象逐字节一致。此次仅同步源码，不新增固件 Release；独立整固件逐位重建未验证。

The complete .283 source archive matches the current local delivery identity, includes all project/configuration/dependency changes and licenses, and verifies the affected UI object byte-for-byte with the original build. This is a source-only synchronization, with no new firmware Release or independent whole-binary reproduction claim.

# 当前发布源码 / Current release source: 0.2.282-ui

[完整 .282 源码包](https://github.com/yaoyouzhong/AI-bot/releases/download/tab5-v0.2.282-ui/AI-bot-tab5-0.2.282-ui-source.zip)基于已公开 .281 完整源码，包含本次三处界面与测试修改；其应用身份对应已刷入并经用户确认的镜像。应用 SHA-256：`158425cf823886d4ce33fcf718217cc4408d57a9c09b801bf00176f7e6e6265c`；源码包 SHA-256：`4d2ab52dcbf6d9ce2ccd6febcc22a25b179fd23af03ae0d677f822c5dce50849`。首刷与升级包使用相同应用字节；未宣称独立逐位重建。

The published .282 source archive retains the complete .281 baseline and the three changed UI and test files. Its application identity matches the installed and physically confirmed image. First-install and upgrade packages contain identical application bytes; independent bit-identical rebuilding is not claimed.

# 已发布源码 / Published release source: 0.2.281-ui

[完整 .281 源码包](https://github.com/yaoyouzhong/AI-bot/releases/download/tab5-v0.2.281-ui/AI-bot-tab5-0.2.281-ui-source.zip)包含完整 .279 基线、全部 .281 修改、恢复的测试、依赖覆盖文件、SDK/NimBLE 补丁、配置和许可证。7,531 个冻结输入与声明变更、9 个 SDK 修改文件及已刷 BIN/ELF 摘要逐项复核；不是刷机文件，不宣称独立逐位重建。

The complete .281 source archive includes the accepted baseline, all changes and restored tests, dependency overrides, SDK patches, configuration and licenses. It matches the installed application identity; independently reproducible binary output is not claimed.

# 历史开发源码 / Previous source: 0.2.279-ui

[完整 .279 项目源码、依赖修改与重建说明](tab5-279-source/README.md)已补齐。归档含 930 个项目文件、6 个已修改依赖文件、SDK/NimBLE 补丁、实际配置和许可；7,531 个冻结输入摘要已核对。无需拼接旧版本覆盖包，不包含生成镜像或本地设备状态；不宣称独立逐位重建。以下 .264 及更早记录保留为历史。

The complete .279 project archive includes source, configuration, modified dependencies, SDK patches and licenses, with 7,531 verified frozen input hashes. It requires no older source overlays. Generated firmware and private runtime state are excluded; independent bit-identical reproduction is not claimed. Earlier records below are historical.

# 历史开发基线 / Historical development baseline: 0.2.264-ui

开发分支已归档 [.264 增量源码与配置](tab5-264-source/README.md)，按其说明在 .262 覆盖包后应用。实机 Wi-Fi 安装与精确镜像启动核验通过；OTA 速度问题留待后续处理，详见[验收记录](TAB5-OTA-264-ACCEPTANCE.md)。以下 .234 链接仍是既有正式发布的源码记录。

The development baseline is .264; apply its overlay after .262. Exact Wi-Fi installation and boot verification passed. OTA performance remains a deferred issue. The .234 archive below remains the existing published source record.

# 历史 TAB5 .234 对应源码 / Historical corresponding source

[下载 .234 源码包](https://github.com/yaoyouzhong/AI-bot/releases/download/tab5-v0.2.234-ui/AI-bot-tab5-0.2.234-ui-source.zip)。包内 SOURCE-MANIFEST.json 登记实际应用 SHA-256、223 项主目录输入及全部 962 项源码／验证文件，附 SDK 基线、重建步骤和许可。不宣称已独立逐位重建相同二进制。首刷与升级包使用同一应用字节，首刷私有区域保持擦除。实机 ELF／VALID／三实时样本与电量观察见 [验收](TAB5-BLE-UPTIME-20261019.md)。

The linked .234 archive supplies all 962 corresponding-source/validation entries, exact application/main-input hashes, SDK baseline, build instructions and licenses. Independent bit-identical rebuilding is not claimed. First-install and OTA share application bytes; physical acceptance is documented separately. Earlier source records below are historical.

# TAB5 开发者源码 / Developer source

普通用户按[图文指南](../INSTALL.zh.md)选择首刷或升级包，无需源码。

## 历史版本：0.2.217-ui

下载 [TAB5 0.2.217-ui 源码与构建快照](https://github.com/yaoyouzhong/AI-bot/releases/download/tab5-v0.2.217-ui/AI-bot-tab5-0.2.217-ui-source.zip)，校验同一发布页的 [SHA256SUMS.txt](https://github.com/yaoyouzhong/AI-bot/releases/download/tab5-v0.2.217-ui/SHA256SUMS.txt)。

| 身份 | 值 |
| --- | --- |
| 源码提交 | `d31a601289dbfc4edf8da82d0f91a7f926dbd090` |
| 对应应用 SHA-256 | `bb3a94f9e1862c200a81d5176852966663b0d456559f8f59e8b1eed0714d3e96` |
| 源码 ZIP SHA-256 | `0efbc045cdb5b35e69a64ee1b4b13f756639be7fd7fec5c0f3746cefe1b73176` |
| ESP-IDF | 5.4.2，commit `f5c3654a1c2d2a01f7f67def7a0dc48e691f63c0` |

以包内 `SOURCE-MANIFEST.json`、`source/README.md`、`dependencies.lock`、实际 `sdkconfig` 和 SDK 差异记录为准。准备相应官方 ESP-IDF 环境后按工程说明构建 `source/firmware/`。源码快照不是刷机文件；依赖锁定不等于已在独立环境复现逐字节相同的 BIN，清单明确记录 `reproducibleBinaryVerified: false`。

自有源码 MIT，组件、字体与词库保留原许可。图库支持包含在固件中，艺术图像另行下载；许可和镜像验收分别见[许可范围](../TAB5-LICENSE-SCOPE.md)与[本版验证边界](../RELEASE-0.6.9.md)。

The historical 0.2.217-ui developer archive matches the source/application identities above. Check the release checksum, then follow the included manifest, README, dependency lock, sdkconfig and SDK patch with ESP-IDF 5.4.2. It is not a flashing package; byte-identical independent reproduction remains unverified. Own code is MIT, third-party terms remain intact, and artwork collections are separate.

<details>
<summary>历史 0.2.89-ui 快照 / Historical snapshot</summary>

### 0.2.89-ui 历史资料

普通用户按[图文指南](../INSTALL.zh.md)下载首刷或升级包，无需本页源码。

开发者下载：[TAB5 0.2.89-ui 源码与构建快照](TAB5-0.2.89-ui-source.zip)。精确哈希登记在 [`licenses/materials.json`](../../licenses/materials.json)，ZIP 内另有各文件 SHA-256。

该快照从已公开的 TAB5 材料包提取，608 个受 Git 管理的文件逐字节一致，未迁入其他项目 Git 历史。应用基线 `dbef9dc0bddb1b28ad444ca22ad11f5c998e5b1a`，MIT 许可补充后源码 `2c45bbbc9e5aef1c4e57576096bd15fd4a304d92`；镜像未改变。来源与身份见包内 `SOURCE-MANIFEST.json`。

## 构建资料

- 自有源码、工程脚本及 `source/README.md`；MIT 许可与第三方声明。
- `source/firmware/dependencies.lock` 和实际 `sdkconfig`；锁定组件由官方 ESP-IDF Component Manager 从原来源获取。
- ESP-IDF **5.4.2**，commit `f5c3654a1c2d2a01f7f67def7a0dc48e691f63c0`；`ESP-IDF-local-changes.patch` 保留实际 SDK 差异。
- `licenses/` 保留实际组件、字体与其他依赖的许可正文。

解压后阅读 `source/README.md`，准备对应官方 ESP-IDF 环境，核对 SDK commit 与补丁，再按工程说明构建 `source/firmware/`。本包省略下载的组件树、编译器和缓存，不包含应用 BIN；依赖锁定与配置不等于已经在独立环境复现相同二进制。

自有代码 MIT，第三方组件、字体、词库与标识保留原条款，见[许可范围](../TAB5-LICENSE-SCOPE.md)。开发快照不用于图形刷机窗口。

## English

The developer archive preserves 608 tracked TAB5 files byte-for-byte from the previously published materials package, original licenses, dependency locks, actual sdkconfig and SDK patch; no other project's Git history is imported. Own code is MIT licensed and third-party terms remain intact. Source/application commits are recorded above and in `SOURCE-MANIFEST.json`. Install the matching official ESP-IDF 5.4.2 environment, check its recorded commit and patch, and follow `source/README.md`. Locked dependencies are fetched from their original official sources. Downloaded dependency trees, compilers, caches and binaries are omitted; independently reproducible binaries are not claimed. End users should use factory-install or upgrade packages instead.

</details>
