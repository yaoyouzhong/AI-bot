# AI-bot v1.0.52 发布与收尾

## 正式发布身份

- [AI-bot v1.0.52](https://github.com/yaoyouzhong/AI-bot/releases/tag/v1.0.52)，Release ID `472243464`，公开时间 **2026-12-07 13:15:01 UTC**；GitHub `releases/latest` 返回本版本，公开页显示 Latest。
- 唯一最终发布负责人为云端。Windows 仅原生构建、验收并上传已验原包，保持同一草稿；云端独立核对全部服务端摘要后公开并维护下载入口。没有重新打包、重复上传或将 6.45 GB 素材迁移到云端。
- 实际验收／构建源码：`9d25f35d100d27d6595de5c130aa6d0ddb63f3ea`。产品标签 `v1.0.52` 与组件标签 `bridge-v0.6.43` 均为带注释标签，解析到该源码；两个标签校验 CI 通过，只检查元数据，不构建产品。
- 功能 [PR #115](https://github.com/yaoyouzhong/AI-bot/pull/115) 合入提交为 `178814327497dab2ae4d598a3956723ad7f9a0f7`；[冻结 HEAD CI](https://github.com/yaoyouzhong/AI-bot/actions/runs/47797890427) 通过 Windows 原生构建、状态、公共回归及必需检查。说明／索引收尾不改变原包来源或标签目标。

## 范围与原包验收

- 本次公开 **Windows 0.6.43**、名画及书法精品标准／HD，各类别各版 366 件；名画资源版本 `2026.12.07.3`，书法 `2026.12.07.2`，内容版 **2026.3**。
- Mac 保持已发布 `0.6.42`，TAB5 `0.2.327-ui`、ESP8266 `0.5.8` 保持原入口，没有新附件或重打包。全量类别的包、分卷、原始数据与下载入口始终排除在公开资产之外。
- Windows 最新正常安装升级回执状态为 passed：111 个程序文件一致，运行版本 `0.6.43+9d25f35…`，安装／启动、简介及实际名画原包阅读通过，资料无缺失。启动后的天气坐标刷新已由原有自动定位行为解释，不将运行时正常写入误判为资料损坏；无私人值进入公开记录。最终私有安装回执 SHA-256：`351c4ec750b35f1421871026ab3b3a2cd2a8846b6e1b590513a563a93248ad46`，替代早期沙盒 pending 回执。
- 安装器 `AI-bot-bridge-v0.6.43-windows-x64-setup.exe`：32,267,803 字节，SHA-256 `9db52a0b1c4904cfbc42d4f568da23ea068b61b668e6b172a8f054332661dab7`。
- 图库沿用 Windows 已验证原包。书法精品 366 件全部有正式原文，调整 63 件、仅保留两件简短石刻，动态长篇 4 件；名画精品 48 件原文（25 完整诗文题跋、6 题名、17 部分）。纯外文研究记录和仅罗马字转写不充当本次原文。HD 证据为原包摘要、原图及内嵌标准包一致性，不扩大成分别执行原生 HD 安装的结论。

## 附件与公开下载核验

- 最终精确清单：[gallery-20261207-public-assets.json](gallery-20261207-public-assets.json)。**9 件、6,447,906,220 字节**：一份 Windows 安装器、两个标准 ZIP、四个精品 HD 分卷、HD 清单和合并校验文件。GitHub 页面的 Assets 另外自动显示源码 ZIP／tar.gz，不是额外上传的图库附件。
- 公开前后两次通过 Release API 核对完整资产集合、每项 uploaded 状态、大小和 `sha256:` 摘要，全部与白名单一致，无额外资产。
- 9 个公开附件 URL 的匿名 HTTP HEAD 全部为 **200**，Content-Length 分别与白名单一致；未重新下载大文件。公开 `SHA256SUMS.txt` 和 `HD-Gallery-parts.json` 的实际字节、长度和摘要也核对通过。
- 最终合并 `SHA256SUMS.txt` 为 **919 字节**，保留原 Windows CRLF 字节，SHA-256 `ed289c12a2ceebbd858eb9a3ee2b5e1477a955ccb185aa00eb8ab7ef66d225b4`；HD 清单为 1,378 字节，SHA-256 `5f0b2c8026ef9b767236f64f1c2b2a725abe07ef0e8fd9dcd069fe84539bb551`。
- `download_catalog.py refresh / sync / check / verify-online` 通过：标准包发现 Windows 0.6.43 与两精品独立版本，HD 仍使用已有按类别索引及 `HD-Gallery-parts.json`，逐项校验归档、顺序分卷和公开校验文件。Mac／ESP8266／TAB5 的旧条目与 URL 保留且在线可用；旧标准及 Curated 附件识别继续兼容。

## 文档与素材

- 同步中英文主页亮点、下载中心及下载表，版本文档、安装／首次安装指南、精品包页面、内容版次及 HD 分卷说明。高清指南保留历史下载工具入口并明确它使用旧内置清单；本版提供精确新分卷、原包摘要和合并步骤，避免把旧工具误称为本版下载器。
- 浏览界面截图沿用已登记的历史原生素材；已实际查看图片，浏览布局与本次功能仍相符，阅读区未展开，不会误示新段落修复。图中旧资料版本明确标为历史示例，以当前下载表为准。没有修改图片字节或补造新截图验收。
- 宣传视频、封面和顺序均复用现有已登记版本，未改媒体本体。本次只修复阅读换行、更新资料，不使原有硬件／浏览展示失效。云端在未登录的中英文公开主页分别点击内嵌视频：中文时间由 20.67 秒推进至 54.01 秒，英文由 0 秒推进至 25.17 秒并最终到达 128 秒，确认播放器可用。发布页已实际打开，标题、Latest、双语正文和精品范围匹配。
- 不重跑普通产品回归、原生安装或硬件验收。收尾差异仅为公开元数据与文档，复用已经绑定源码／文件摘要的功能证据；下载链接、索引生成及资料保留属于本次定向核验。

## English

AI-bot v1.0.52 was published by the cloud coordinator at 2026-12-07 13:15:01 UTC and verified as Latest. Windows uploaded the accepted original bytes to the same draft; the cloud coordinator independently checked every server digest before publication. Both annotated tags resolve to accepted source `9d25f35d100d27d6595de5c130aa6d0ddb63f3ea`.

The release contains Windows 0.6.43 and curated painting/calligraphy standard and HD editions only. Nine uploaded assets total 6,447,906,220 bytes. All public URLs return HTTP 200 with matching lengths; all server SHA-256 digests and the actual public checksum/HD-manifest bytes match the exact allowlist. No rebuild or repeated upload was performed. Mac 0.6.42 and existing firmware entries remain unchanged and available; full-library archives, parts and download entries are excluded.

Bilingual downloads, highlights, installation guidance, curated content versions and HD merge instructions are synchronized. Accurate historical screenshots and the existing promotional video are reused with their original provenance; both signed-out homepage video players were exercised and their timelines advanced. Historical downloader links remain available with their older manifest scope explicitly stated. This closeout changes metadata and documentation only and preserves the original native acceptance boundaries.
