# Codex 昨日额度与重置次数

Mac 发起，Windows 原生复核。基线 `8ecd58e5c3a6b5b4471a906493c5e8d50c5508cf`，双端修复 `8eb9254245a055b64c530b7590e31c0e20793b73`，分支 `codex/quota-history-1068-1230`。仅本地准备 v1.0.68、桥接 0.6.59（all），未推送或发布。最终源码与 tree 随冻结回执登记。TAB5 338、小屏、图库、协议和历史文件不变。

## Windows 昨日用量

待验收：Windows｜重置后短暂回传旧窗口

原独立补丁 SHA-256 为 `2d0748d5b91ad3a0b87cd70af53fe177b310180ab5e7cc44091702101dc449ab`。两个文件均与已验证补丁一致。Mac 上交叉编译后用脱敏数值回放，经过 QuotaHistory.Daily 和 Tab5QuotaTrend.Build 得到 73，保留记录不全。Windows 在隔离目录运行以下命令并回填原始样本结果。不要将历史、账号或凭据写入交接包。

```powershell
dotnet build windows-app/AIBotBridge/AIBotBridge.csproj -c Release
dotnet run -c Release --no-build --project windows-app/AIBotBridge/AIBotBridge.csproj -- --self-test-quota-history
dotnet run -c Release --no-build --project windows-app/AIBotBridge/AIBotBridge.csproj -- --status-once
```

对照本机保留的 1,248 条采样，核对 12 月 29 日的旧窗口重复 32 点被排除，105 变为 73，重置 2 次变为 1 次，记录不全。73 是已记录的周额度百分点，无法推出全天准确用量。新窗口内真实增长仍应累计。只读比较，不写用户数据，不刷机。

## Mac 额度明细和 TAB5 摘要

Mac 原先已排除这 32 点，但多计一次重置。MacQuotaHistory.build 保留全部观测，跳过旧窗口回传并从归零基准继续计算。12 月 29 日本机当天 733 条样本回放前后均为 73，重置由 2 次变为 1 次，记录不全。原生 `swift test --filter MacQuotaHistoryTests` 13 项通过，覆盖跨账户、不同数值、连续回传和实际累计超过 100 的场景。Windows 同一计算路径由上一节复核。未重新安装或验证真机显示。
