# v1.0.66 下载与索引收尾验收 / Download and index closeout

本记录承接 [#180](https://github.com/yaoyouzhong/AI-bot/pull/180) 的过时 v1.0.65 生成文件与未验清单。仅更新文档、下载目录和索引；不修改运行时、不构建产品、不改发布原包。本 PR 不关闭 #180，不执行合入。

## 发布身份与实际附件

- 基线 main：`f6b959597731376d5ee11eac3e9643aee871fbc8`。
- 产品 [v1.0.66](https://github.com/yaoyouzhong/AI-bot/releases/tag/v1.0.66)，GitHub Release ID `502461530`。
- 已发布源码：`0e8014f1f51e9a585027813b3a60eab1b5ba361a`；桥接双端 0.6.57，TAB5 0.2.337-ui / R27，ESP8266 0.5.13 / Orbit。
- 本轮文档生成来源：个人 Windows，来源钩子配置的设备别名 `yaoyouzhong`；原生验收按各维护端回执登记，不由文档提交替代。
- GitHub 新增 ESP 精简包 sidecar 由既有发布端完成：Asset ID `965599300`，98 B，SHA-256 `8a42ecd1f7ff66679f1c8ea30576d3d53fe8a6e0077d92ee6513ef177916a588`。本收尾没有修改该附件或原七件。
- GitHub 总校验表：621 B，SHA-256 `d96e2e1b99c281b14965f36c365aafe0804a58583ca58c10aced3362550584e6`，包含六个原包。
- [Gitee 正式镜像](https://gitee.com/yaoyouzhong/ai-bot/releases#release-v1.0.66)：仅五个安装原包和五条总校验表，不含 ESP 完整材料包。总表已实际匿名读回：520 B，SHA-256 `e879ca291cde29c11054c547a2024cc60535a918f6fa606669376c64d2e82982`。

| 安装原包 | 字节 | SHA-256 |
| --- | ---: | --- |
| AI-bot-bridge-v0.6.57-windows-x64-setup.exe | 33575317 | `959271b3367adec75d7f3f8d69db82e581aec8e8c39fbf3aab05be2a527e0964` |
| AI-bot-bridge-v0.6.57-macos-arm64.zip | 21283856 | `7e35d2457eadc8ca3feb50ce516e72df9019f1cc33007342267f21b305152e78` |
| AI-bot-esp8266-0.5.13-flash.zip | 419035 | `8d1e01efba19c5467fd7d7e52f3ba29de53d6f4bb9064525deaf3f3fc0e5e3f4` |
| AI-bot-tab5-0.2.337-ui-first-install.zip | 5943004 | `e8b9a670d56d44825cd4758136a12135659b43bf628147893af3963224b696ce` |
| AI-bot-tab5-0.2.337-ui-upgrade.zip | 5914782 | `9574490f685b0a9c5a374b273f5f206830ac83211aebade206cee05d73800a1b` |

Mac 维护端已回执真正匿名下载 Gitee 五包和总表并逐项校验通过；本协调收尾再次核对总表、公开链接及项目元数据校验，没有重复完整下载或传输原包。先前发行列表 API 403 属于当时的元数据访问限制，不是下载失败；本轮 Windows 读取及官方校验已通过。

## 生成与本地检查

- 未修改生成器，按实际公开发布执行 download catalog refresh、sync、check、verify-online。
- 双语首页使用 homepage_release.update / check 的项目原有实现，正文输入是 GitHub 实际公开 v1.0.66 正文；不运行会调用 GitHub CLI 的 public_body 入口。
- update-index.json 由原有 update_index 实现生成：Mac 顶层与 Windows 子索引各自摘要正确，head 均为 `502461530`，ESP 均选择已具备独立摘要的精简包。
- 项目 download catalog 现有回归 26 项全部通过，无跳过。
- 项目 verify-gitee 实际通过：`GITEE_MIRROR_METADATA_OK v1.0.66 files=5`。该检查证明稳定发布、附件清单和总表匹配，不代替完整二进制或浏览器播放验收。
- git diff --check 通过；提交来源与公开内容按 pr_preflight 检查。PR CI 结果以实际检查页为准。

## 页面和媒体范围

- 本轮对 GitHub 双语首页、双语 DOWNLOADS、Gitee 首页/发布页、五份 Gitee 安装包、两站校验文本、18 个既有截图/GIF资源及视频附件/原片/独立观看入口完成 34 项匿名 HTTP 检查，均为 200。
- 浏览器公开页面初始化超时，未取得浏览器实际渲染或播放器状态；HTTP 200 不等于图片已显示或视频已起播。
- 已实际查看现有 device-center.png、esp-gemini-mac-0652.png、tab5-control-0333.png：分别用于设备中心入口、Gemini 小屏额度预览及 TAB5 控制入口示意。它们是历史演示数据；设备中心图中可见旧固件版次，不作为 337-R27 或 0.6.57 实机截图。新增 Gemini 桌面回复、四级额度及 Orbit 的当前界面覆盖仍待媒体复核。
- 本 PR 不修改任何媒体文件。现有视频继续作为历史功能介绍，保留 [视频来源](../PRODUCT_VIDEO.md)、[截图来源](../SCREENSHOTS.md) 与原有授权/摘要；不声称视频已更新或本轮已试播。
- Gitee 镜像及 GitHub 文档最终合入后的两站中英文访客页面、截图显示与播放器起步仍待 Dot/维护端实际核对；当前 main 文档未合入本 PR，因此不能把 main 的旧目录显示当作本 PR 最终公开渲染。

## 继续待验与 #180 交接

- [ ] 两站各自中英文公开页的实际渲染、功能/安装/升级说明及最终下载跳转；中文与英文媒体入口均需核对。
- [ ] 视频起播、时间推进；若播放器集成变化，继续核对暂停、拖动、重播、独立观看及原片下载。本轮未改变播放器。
- [ ] 本索引正式进入 main 后，由双端维护端确认实际安装程序读取索引快路径、最新发布头、选包与校验；缺失/损坏/过期索引回退保留原有回归证据，不声称本轮做过新的原生运行验收。
- [ ] TAB5 物理拔插、换网与首装等既有未验边界继续保留；Windows 日用 21:28:29、HTTP 200 / 76/76 与 Mac 隔离升级回执继续有效，不重复安装或刷机。Windows 天气定位三个字段为新版提示的正常变化，不能写成全量逐字节未变。
- [ ] Dot 核对本替代 PR、CI 和上述验收后，再协调 #180 关闭且不合入；保留其历史、原 head `189f68aca5b1c71436aa0f9342af1f9568591c32` 及未验事项负责人，不在本 PR 使用自动关闭语句。

## English scope

This documentation-only closeout refreshes the bilingual managed homepage/download blocks, public catalog and native update index from the published v1.0.66 assets. GitHub carries the compact ESP package's independent checksum; Gitee keeps exactly five installer originals and its five-entry checksum list. Existing generation, online and Gitee metadata checks plus all 26 catalog regressions passed. HTTP availability and three historical image inspections do not establish browser rendering, playback or new native execution. The pending checks above remain open. This PR neither merges changes nor closes #180.
