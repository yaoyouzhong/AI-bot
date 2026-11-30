# AI-bot v1.0.45 发布验收

Windows x64 和 Apple Silicon Mac 桥接 0.6.36 于 2026-11-29 发布。两端使用候选源码 `69ce84c8bee19eb7b9ec5073d8fdb8d8ea5d74fc`，对应组件标签 `bridge-v0.6.36`。产品标签指向 PR #79 的主干合入提交 `296a0f80402755171e68d1a4f052674fe2cae969`，源码树与候选一致。联合候选 ID 为 `b95db12e8c9adbcf5ec977e759496161ebccbb7fadf00828453fc2b70d4a0803`。 [产品发布](https://github.com/yaoyouzhong/AI-bot/releases/tag/v1.0.45) · [PR #79](https://github.com/yaoyouzhong/AI-bot/pull/79)

| 原包 | 字节数 | SHA-256 |
| --- | ---: | --- |
| Windows x64 安装器 | 32,175,999 | `ec2bdfde8a1dfbd976b746b9628ca7d1622e85a0975cfdc881117b6891b4b96d` |
| Apple Silicon Mac ZIP | 20,027,844 | `9510002daf7bc414aaefe7a6bcc2fb59d6dc7faf0333af9d4036ea525800ee95` |

- Windows 用原包在隔离环境从公开版 0.6.35 覆盖安装，约 18 秒恢复运行，保留配置、历史额度和解锁记录。内部测试版升级路径通过模拟测试。正式发布后，本机安装同一原包，确认登录启动任务启用并指向实际响应 `/status` 的 0.6.36 进程。状态连续刷新，程序和程序集 SHA-256 与验收包一致。Windows 安装器未签名。
- Mac 原包通过从公开版 0.6.35 的一键升级、日常路径覆盖安装、启动及重启。配置和辅助功能权限保留。Swift 测试共 608 项，5 项跳过，0 失败。主程序和钥匙串 helper 的签名证书与 0.6.35 公开原包一致，证书 SHA-256 为 `81145298b44e566a9052854fb8ccdf6a5f4906ed96d87514c7a28d64a2f0e4db`。Mac 包为固定自签名，未经过 Apple 公证。Gatekeeper 自动评估拒绝，本轮没有复测浏览器下载后首次安装。首次打开请核对校验值并参阅[安装指南](../INSTALL.zh.md#mac)。
- MiMo 个人套餐查询及设备状态传递通过模拟测试。按本轮确认的口径，真实订阅、TAB5 和 ESP8266 上的额度显示待有账号后验证。
- 公开附件大小、GitHub 摘要、下载地址和校验清单均已核对。沿用现有截图和宣传视频，本次新增功能可从文字说明及[套餐配置指南](../DOMESTIC_QUOTA_SETUP.md)了解。
