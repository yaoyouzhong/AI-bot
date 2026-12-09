# Windows 桥接设置页增量交接

原候选 `b66b349eb3abb8daab257a90c3fd211756bdf3ca` 保持原样，改动在独立分支，由协调端合入统一修复候选后交 Windows Work。Mac正式包资源修复由协调端处理；本提交没有 Mac、固件、协议、版本或安装行为修改。

实现：开机启动空/等待反馈隐藏并释放自动行高；成功/失败按原颜色显示，长反馈限制为卡片内宽自动换行；刷新清空时替换旧语言绑定，避免下一次语言切换把过期反馈重新显示。原滚动区域、卡片列数和操作顺序保留。

云端实际检查：`git diff --check` 通过；专用workflow的 YAML、仅目标分支/Windows路径触发、固定action摘要、定向入口及无全量自测静态核对通过。云端没有 .NET SDK/Windows桌面，未编译、未运行 WinForms、未检查实际渲染图；这些不能记为通过。

集成后专用 `.github/workflows/windows-bridge-layout.yml` 只执行 Release build、`--status-once`、`--self-test-bridge-settings <output>`，保留未签名开发publish原件、BUILD-IDENTITY、布局PNG及几何JSON，不执行安装/签名/全量常规测试。原始来源SHA从实际集成提交生成，不能沿用本中间提交SHA代表最终包。

Windows增量验收：从最终集成SHA构建/核对开发产物，仅运行：

```powershell
dotnet build windows-app/AIBotBridge/AIBotBridge.csproj -c Release
dotnet run --no-build -c Release --project windows-app/AIBotBridge/AIBotBridge.csproj -- --status-once
dotnet run --no-build -c Release --project windows-app/AIBotBridge/AIBotBridge.csproj -- --self-test-bridge-settings artifacts/bridge-settings-layout/ui
```

入口调用 `AppPaths.BeginPublicSelfTest`，异常转非零退出，使用实际 DeviceCenterForm 和离线回调。既有开机启动状态回归复用，状态大窗等无关检查不执行。新增图覆盖中英、正常1180×660逻辑客户区/最小尺寸、合成175%字体与几何、长错误换行和滚动访问、关于卡片访问、放大后无滚动、语言切换控件身份及零业务动作。JSON明确记录实际 `DeviceDpi` 与独立 `syntheticScale`，合成结果不替代真实175%验收。

真实Windows Work仅补本次入口：核对用户实际175%工作区和窗口尺寸，中英文正常窗口不留空回执行；小窗口/工作区实际不足时允许滚动，关于和错误完整可达；放大恢复；离线回执图无裁切。若正常工作区仍需滚动，回报实际几何，不能用隐藏滚动条或扩列掩盖。无需重做旧普通功能、安装、权限或设备检查。实机截图与CI截图均需视觉核查后再声称布局验收通过。


## 首次定向 CI 的夹具几何修正

集成 `30235a1` 的 Windows Release 构建零警告/零错误，status通过；定向夹具100%正常/长错误/最小滚动/恢复均通过，中文合成175%在“正常窗口无需滚动”处失败。下载的PNG实际分别为1044×699和1044×788，但WinForms客户区缓存声称1180×660和2065×1155，175%真实容器只有925×616。故不能把该图视为1180×660逻辑客户区的缩放结果，也不能据此扩大生产修复。

夹具现在显式将顶级离屏窗MaximumSize设为固定1180×660逻辑客户区与其原生边框对应的外尺寸，覆盖CI小桌面的默认Win32 MaxTrackSize限制；通过GetClientRect验证实际原生客户区精确等于目标后，继续原有无滚动/可达性断言。正常逻辑目标未放大、无滚动断言未放宽、生产代码未再改。JSON新增nativeClient/outer/workArea，避免把缓存尺寸当成真实容器。此修正仍待Windows定向CI实际运行核实。


第二轮 `939a1a6` 原生几何预检仍失败：请求1180×660，GetClientRect仅1028×660、外窗1044×699。撤除无效MaximumSize属性方案。查明[.NET8 Form.SetBoundsCore](https://github.com/dotnet/winforms/blob/v8.0.0/src/System.Windows.Forms/src/System/Windows/Forms/Form.cs#L4690)在发出原生尺寸请求前直接按SystemInformation.MaxWindowTrackSize限制窗口，因此仅改属性或仅覆写原生消息均不足。

最新夹具为该测试创建的HWND附加NativeWindow：在原WinForms消息处理之后将WM_GETMINMAXINFO的maxSize/maxTrackSize设为原固定逻辑目标对应的外尺寸，再直接对该HWND调用SetWindowPos，跳过托管SetBoundsCore的屏幕限制。真实DeviceCenterForm仍接收原WM_SIZE、执行原Layout与所有控件事件；最小外尺寸仍取原MinimumSize，客户区继续GetClientRect精确验证。范围仅夹具，无全局显示变更、生产子类、生产尺寸放宽或无滚动断言变更。等待本次原生定向运行，不把静态实现记为通过。


## 现场物理客户区补充用例

现场只读回执确认旧候选b66b349在真实DPI168（175%）、中文、物理客户区1180×660/外窗1204×724时有纵滚、无横滚，七卡含关于可见；源PNG未落盘，不据此臆测空白原因。已通过的原20图是正常逻辑1180×660及其合成175%（物理2065×1155），不能替代该现场尺寸。

新增 `--self-test-bridge-settings-field <output>` 仅执行一个中文物理1180×660、合成175%字体/几何模型，不重跑原开机启动与20图。输出闲置、长中英错误、滚到底关于、扩至2065×1155恢复四图，以及 `bridge-settings-field-layout.json`：GetClientRect实际客户区、实际DeviceDpi、独立syntheticScale与fieldObservationDpi、viewport/display、滚动位置/范围、反馈行高度/可见性、最后有意义控件bottom、display尾部留白及所有直接子项边界/边距。合成模型与真实175%主机仍严格区分。

现场尺寸允许合理纵滚，不新增“此尺寸必须无纵滚”断言；保留错误/关于可达、无横滚和放大恢复等实际要求。原20图全部断言原样保留，原入口仍可复现；专用CI本次仅改用新增field入口。当前只有夹具改动，未新增生产布局修复。等待本次原生PNG/几何后才能判定是否还有仅由空白造成的溢出，再提出最小修复；不以合成推测替代真实Windows Work验收。


现场入口缩放保护：固定目标168 DPI，以 `168 / form.DeviceDpi` 计算modelScale；CI原生96时仅补1.75，真实168时modelScale=1且完全跳过Form.Scale与字体乘法，避免重复缩放。其他原生DPI也仅补目标与实际之比。物理1180×660目标始终不变；JSON分别记录actualDpi/desiredDpi/modelScale/manualScaleApplied，文件名带实际modelScale，真实168结果不得标为synthetic175。原逻辑尺寸20图压力用例不变。


现场补充CI的精确几何预检失败（requested1180×660、actual1180×679）来自合成模型放大的原生MinTrackSize。仅field用例显式启用NativeWindow最小跟踪限幅，将当前MinTrackSize最多限制为目标外窗尺寸，允许已观察的物理客户区；不改Form/生产MinimumSize，也不触及原20图最小尺寸断言。JSON记录合成前originalMinimumOuter、合成后modeledMinimumOuter及限幅标记；若仍不匹配，在精确断言失败前保留geometry-mismatch图与几何。固定目标未放大，生产无变更，仍待定向原生验证。
