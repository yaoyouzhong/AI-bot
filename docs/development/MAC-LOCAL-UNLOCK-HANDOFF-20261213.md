# 待验收：Mac｜新配对本地解锁默认选中

对应 Windows 隔离候选 d4431d72，共同基线 e5abfff8。仅修改 Mac 一键解锁设置的初始选择，不变更权限执行、凭据保存或连接协议。已确认配对且两项历史偏好均不存在时，默认勾选 USB / 蓝牙，Wi-Fi 保留原值。用户仍须验证本机密码并保存权限。关闭、删除和旧版仅允许 Wi-Fi 的用户继续保留选择。

Mac 原生复验在 mac-app 运行以下命令。合成配对和独立偏好，不接设备。可选输出为本地合成窗口 PNG。

    AIBOT_TEST_LAYOUT=1 swift test --filter 'MacUnlockPreferenceTests|MacTab5UIAutomationTests'

本轮只验证程序与模拟传输。后续由有设备的 Mac 验证真实连接、实际解锁及恢复。未发布、未安装。Windows 特有 UAC 及任务注册不移植到 Mac。
