# 独立图库发布工具准备（2026-12-04）

## 范围与通过标准

来源：#109 已合入的 24 件书法资料及 #111 后的实际 main
`d1d7610438b61968f0104034b1d36c1d8c0e5228`。用户要求仅更新受影响的资源，不重建名画、年选或已经固定的桌面包。此 PR 仅改发布索引工具/测试/开发说明；不会改变运行产品源码、版本、公开下载索引、旧下载工具、现有公开链接或原附件。独立工具 PR 不作为 0.6.42 的桌面打包来源；仍使用上述真实 SHA。

现状：标准图库原已按类别独立选择但发现器忽略 gallery-日期标签；HD 原 schemaVersion 1 共用 version/tag/manifest，不能仅切换书法。旧在线校验只确认完整 ZIP 的元数据。

## 兼容实现

- 标准索引保持 schemaVersion 1 及各类别独立字段；接受稳定的 `gallery-<包版本>`，仅允许匹配包版本的图库附件，忽略草稿、预发布、错误 tag/版本和混入的桌面包。历史组件/产品 tag 仍可读。未公开的 gallery tag 不生成下载链接。
- HD 索引读支持 schemaVersion 1 和 2。旧索引在内存转换，每收藏保留 **version, tag, manifestFile, file, size, parts, sha256**；旧 gallery tag 使用既有 HD-Gallery-parts-3.json，旧非 gallery tag 沿用 HD-Gallery-parts.json。schemaVersion 2 不再使用全局版本/标签。渲染两语言独立显示对应包版本；两种 schema 均按实际 tag/manifestFile 读取清单，共用同一历史清单时仅取一次。在线校验每个完整归档 SHA、大小、实际段数、分段名顺序/大小及哈希；校验清单和段的公开 SHA256SUMS、资产大小及 GitHub 摘要（历史资产无 digest 时沿用公开校验清单）。只请求小清单和发布元数据，不下载大段。
- `prepare_gallery_hd_index.py` 读取现有索引，只替换指定类别。基于原 ZIP 已确认的字节数及 SHA，读取实际本地分段，逐段哈希并流式验证按顺序串接后的完整 SHA；只生成新命名的本地预览文件，禁止直接覆盖公开索引。另一个类别按原正规化身份完整保留。不会生成未发布的下载 URL。此预览没有任何发布授权含义。
- README/下载中心校验必须现在零差异；现有 `gallery-hd-downloads.json`、`download-catalog.json`、主页、图库文档、历史下载器、旧原包/年度选集以及已固定的 bridge SHA 不变。

## 实际原件持有方下一步（尚未执行）

#109 Windows 回执（非云端重新计算）：标准书法
`AI-bot-gallery-calligraphy-standard-2026.12.04.1.zip` 1,626,194,902 字节，
SHA256 `bcbded6b0540dac261ae56edf10db372b64f709a1156b80684ab1b4fd0d50fdb`；
高清书法 `AI-bot-gallery-calligraphy-hd-2026.12.04.1.zip` 6,319,924,890 字节，
SHA256 `2a438c6f4e96b8072266bcf8d0b9f1ba9a663710b23afde6301d2eb61b51737e`。

持有原包的 Windows 在此工具源码工作树使用新的空输出路径，不传 Mac、不重打原包：

```powershell
python scripts/upload_release_resumable.py split <实际HD原包> --output <新分段目录> --chunk-mib 1024
python scripts/prepare_gallery_hd_index.py --category calligraphy --version 2026.12.04.1 --tag gallery-2026.12.04.1 --original-size 6319924890 --original-sha256 2a438c6f4e96b8072266bcf8d0b9f1ba9a663710b23afde6301d2eb61b51737e --manifest <新分段目录>/HD-Gallery-parts.json --output <新目录>/hd-index-preview.json
```

实际 CLI 限制 1–1024 MiB，不能用 1536；预计 .part001–.part006，前五段各 1,073,741,824 字节，最后 951,215,770 字节。新分段 SHA 必须来自实际原件，不能预先填写。复核标准 ZIP 的大小和 SHA。预览 JSON 不进入公开索引；仅在另行授权、真实独立 Release 已公开且全套远端资产通过校验后，才能把预览中的书法项用于索引变更，运行 refresh/sync/check/verify-online。实际发布校验清单须包含标准 ZIP、HD-Gallery-parts.json、每个 HD 段以及实际分发工具（如有）的摘要。

下载工具和文档：历史 2026.3 工具及下载地址继续服务原名画和历史书法，不替换、不上传。新书法使用自己的 manifest/校验清单和实际六段；正式独立发布前准备并验收新书法专用或按收藏路由的下载器、逐段下载/合并校验，允许手动按本地实际分段清单合并并验证全 SHA；旧固定两段 Mac 验证脚本是历史路径，不用于新书法，不在本 PR 改成下载大包。公开 GALLERY-HD.md、GALLERY-PACKS.md、README/安装索引仅在真实新附件可用后更新书法对应项，保留旧名画和年度精选链接、校验、旧下载器及旧发布。新工具原生 Windows/Mac 下载/合并验收和新高清素材导入独立于本次代码验证，不能从合成测试推断。

## 验证及交接

云端：本次用独立回归覆盖书法单独发现、错误 tag、草稿/预发布、旧 schema 正规化、混合版本按类别显示、其他行不变、六段真实小文件分割/流式复核及同大小破坏拒绝、不同在线清单与校验。当前公开索引仍 schemaVersion 1，check 零差异；verify-online 核对实际公开下载和两套历史 HD 清单与公开分段摘要；不下载图库。正常 tooling CI、独立审核待原 PR 回填；真实书法原件分段/验收由现有 Windows 事项承接，Mac 不接收大包。本 PR 不合并、不发布、不创建 tag/Release、不刷机。
