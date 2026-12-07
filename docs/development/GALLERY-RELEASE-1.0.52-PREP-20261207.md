# Windows 0.6.43 与精品图库发布准备

当前仅准备，未合入、创建标签、上传或公开发布。拟定下一产品版本 `AI-bot v1.0.52`，Windows 桥接 `0.6.43`，图库内容版 `2026.3`；正式版本以根会话冻结结果为准。Mac 仍交付已公开的 `0.6.42`，TAB5 327 与 ESP8266 0.5.8 不变。Mac plist 仅按仓库规则镜像共用源码版本，不构建或发布 Mac。

## 已核对的证据

- PR #115 的运行代码为 `519a1fee36a18e41d49163df5c29737e68a1b4bd`，`2c6dfbe6408186b67e0826e248950e870e7c3967` 只补说明；[最新源码 CI](https://github.com/yaoyouzhong/AI-bot/actions/runs/47795437878)与[元数据检查](https://github.com/yaoyouzhong/AI-bot/actions/runs/47795527956)全部通过。未手动重跑普通回归。
- Windows 原生回执记录构建零错误／警告，公共自检、实际图库管理入口的浏览／缩放／UI 自检以及四个实际标准 ZIP 的生产导入全部通过，使用隔离 profile，未写正式图库或操作设备。截图为 Windows 原生夹具截图，真实图库另做隔离原包校验；云端收到的是回执，不冒充直接查看原截图。
- 私有元数据交接包为 2,127,232 字节，SHA-256 `10f7d9b41cb12a005173f031e61c1119cbf45e17d543e41f373749bf944e975c`。已在云端交叉核对四标准包摘要、原生回执、长篇页重组摘要、精品年度索引、63 件替换及仅精品上传白名单；完整原始元数据不提交公开仓库。
- 精品书法 366/366 件正式原文；精品名画 366 件、48 件原文（25 完整诗文题跋、6 题名、17 部分）。两精品长篇分别为 4、0 件。名画 2 件纯外文原文与 5 件仅罗马字转写不发布。
- 全量书法 929/871 件正式原文，长篇 9 件；全量名画 1765/90 件中文原文。两个全量类别的标准与 HD 均只本地使用。HD 复用 Windows 的字节／摘要及内嵌标准包一致性校验，不扩大为分别执行原生 HD 安装的结论。

## 公开资产白名单与下载兼容

名画精品资源版本 `2026.12.07.3`，书法精品 `2026.12.07.2`，标准与 HD 各 366 件。精确的精品输入白名单（文件名、大小、摘要）见 [gallery-20261207-public-assets.json](gallery-20261207-public-assets.json)，只包含两个标准 ZIP、两个精品 HD 的四个分卷、`HD-Gallery-parts.json` 和图库校验文件。

| 标准精品包 | 字节 | SHA-256 |
| --- | ---: | --- |
| `AI-bot-gallery-calligraphy-standard-2026.12.07.2.zip` | 678848913 | `15af90e5fc66e6693ca2a7d7e8ea65ed211431fc02370bb977fa3c5f9c8792bf` |
| `AI-bot-gallery-painting-standard-2026.12.07.3.zip` | 200593946 | `420c6471381ba39363b9ca83430b76ab7cac6a429e432187aa4bc61f3a1f8070` |

精品 HD 的完整归档身份分别为书法 `f2130aac17d903c4bf34714685b3351c0df4095201adf39f2121218be72ad89c`（2,394,709,185 字节）与名画 `d30fd023d729925ebcf72dbe4fce620c6acd51e11fe09d908b90e548f8105db6`（3,141,484,076 字节）；按既有精品模式提供白名单中的分卷和原有清单，不创建全量下载机制。

全量与精品可能同名，必须以来源目录、`collection=annual`、366 件及精确 SHA-256 同时确认。不得从全量目录复制同名文件，不使用通配上传。两个全量 ZIP、HD 归档、全量分卷及全量元数据都不进入公开附件或下载索引。

旧精品下载兼容保留：`painting`／`calligraphy` 两标准键、原有附件命名读取规则、两个精品 HD 键、既有 `HD-Gallery-parts.json` 结构。新增版本映射到内容版 `2026.3`。拟将两个标准及两个精品 HD 索引指向同一产品页 `v1.0.52`，各类别保留实际独立资源版本；使用已有索引格式，不改变旧版本 URL。

云端已生成并验证私有的下一版图库索引预览，未覆盖正式 `download-catalog.json` 或 `gallery-hd-downloads.json`。Windows 新安装器摘要确认后补 Windows 条目，保留 Mac／固件条目；只有附件实际公开并核验后才刷新正式索引及下载页面。

## 桥接安装器缺项与一次打包交接

交接包中没有 Windows 安装器、安装器 SHA-256、冻结候选清单或实际安装回执。当前版本已递增至 0.6.43，`release-manifest.json` 已设为 `windows`，中英文更新说明同步。除版本元数据、嵌入的更新说明及图库版本展示映射外，已验运行行为未再修改。

Windows 接收端从本 PR 的版本准备提交冻结完整 SHA，只打包 Windows 桥接一次，不重新打包图库、Mac 或固件；复用已完成的普通功能及图库验收。按现有原生打包入口生成安装器，保留该次入口自身要求的产物校验，不另行安排普通测试轮次：

```powershell
git fetch origin codex/gallery-introduction-reading-validation
git switch codex/gallery-introduction-reading-validation
git pull --ff-only
git rev-parse HEAD
python scripts/check_version.py --component bridge
powershell -NoProfile -File scripts/package_windows_local.ps1 -OutputDirectory artifacts/windows-0643-final-pr115
```

回传安装器 `AI-bot-bridge-v0.6.43-windows-x64-setup.exe` 的完整源码 SHA、大小、SHA-256、构建回执、许可证及候选清单；补实际安装／启动与资料保留检查，确认运行版本 0.6.43 和受影响简介显示。原包冻结后不为文档交接或上传再次构建。

根会话收到桥接原包身份后，将安装器加入最终公开白名单；图库输入已有 `SHA256SUMS.txt` 与桥接发布的同名校验文件须合并为一份最终清单，重新记录该清单摘要，不能互相覆盖。除这份最终汇总校验文件外，精品六个数据文件及 HD 清单继续使用现有验收摘要，图库不重打包。

下一步由根会话将冻结 SHA 与此记录转交 Windows 会话 `6b117d35-398c-83ea-bfd3-661ff4532065` 完成桥接原包交接。云端会话未提供可调用的跨会话发送工具；文件已自行核对，无需用户查文件 ID。最终发布仍只由根会话统一执行，本准备记录不执行公开操作。
