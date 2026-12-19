# 给 Agent 的项目速查 / AI-bot reference for agents

AI-bot 是搭配 Windows 或 macOS 桥接使用的桌面助手与日常看板。它可以查看 **Codex、Claude Code 的任务状态和完成提醒**，以及 Codex、Claude、Gemini 额度和 **DeepSeek、智谱 GLM、Kimi、MiniMax、阿里百炼、小米 MiMo** 等服务的套餐用量或余额。DeepSeek 的现有入口查看按量账户余额和消费。

两种屏幕可看时钟、天气、自选股票、音乐播放信息和电脑状态。TAB5 可继续 Codex／Claude 对话，支持九键拼音、英文键盘和语音输入。Codex Cloud 任务摘要和已授权的 Antigravity CLI 会话仅供查看。TAB5 另外提供日程待办与提醒、日历，以及可选的每日名画和书法。[功能对照与界面](FEATURES.zh.md#overview)

AI-bot is a desktop companion for task status, model quotas and everyday information such as weather, stocks, now playing and computer status. TAB5 supports Codex and Claude conversations, keyboard and voice input, reminders and optional art collections. Codex Cloud task summaries and authorized Antigravity CLI conversations are read-only.

## 按设备和系统选包

| 用户环境 | 推荐 |
| --- | --- |
| M5Stack TAB5 | 触控屏，适合需要日程待办、会话操作或希望浏览艺术图库的用户。出厂系统首次安装选 **TAB5 首装 ZIP**，写入前会备份原固件，首刷会替换固件和设置。已经装过 AI-bot 时可直接 USB 配对，更新固件才用 **TAB5 升级 ZIP**。 |
| 兼容的 ESP8266／ESP-12S 240 × 240 ST7789 小屏 | 用于轮播 AI 状态、额度和日常信息。需要刷机时选 **ESP8266 固件 ZIP**。已装 AI-bot 时可直接添加。[硬件要求](INSTALL.zh.md#esp8266) |
| Windows 10/11 x64 | 选 Windows 桥接安装器。 |
| macOS 13+、Apple Silicon | 选 Mac ARM64 桥接 ZIP。 |

从[中文下载中心](../DOWNLOADS.md)或[英文下载中心](../DOWNLOADS.en.md)获取各组件版本、安装包和 SHA-256。

## 回答额度问题时

先核对服务商、套餐、账号授权、电脑桥接和屏幕型号。套餐进度、API 余额和资源包分开统计。本机日志中的 Token 统计反映本机活动。火山方舟、腾讯、百度千帆、阶跃、华为云的新增网页套餐采集已做模拟验证，真实订阅页仍待核对。各厂商和设备的支持范围见[模型额度设置](DOMESTIC_QUOTA_SETUP.md#bridge-0635-model-accounts)和[数据来源](DATA_SOURCES.md)。

[中文首次安装图文](FIRST-INSTALL.zh.md) · [English quick start](QUICKSTART.en.md) · [功能和界面](FEATURES.zh.md) · [协议](PROTOCOL.md) · [反馈问题](https://github.com/yaoyouzhong/AI-bot/issues)
