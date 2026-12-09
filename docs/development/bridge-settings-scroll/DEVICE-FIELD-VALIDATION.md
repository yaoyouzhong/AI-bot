# Windows 实际设备页布局增量验收

基线43f6db5。根会话实现卡片标题完整、说明至多两行、自适应2/3列及真实内容底部滚动范围；本提交仅定向夹具、入口和CI，不改生产、资源、Mac或设备行为。依赖根新增的 `DeviceActionButton.ContentFits`，禁止在夹具里用较小文字或任意列数绕过该属性。

既有英文物理现场入口保持：真实168 DPI/model1时精确1180×660、7卡完整、无纵横滚；合成模型仍不冒称等价原生布局。文本检测由单行PreferredCardWidth切换为生产实际测量ContentFits，以严格检查标题和按宽度换行后的说明是否完整，适应获批的两行说明设计，不降低完整可见要求。

新增 `--self-test-device-center-field-layout <output>`：AppPaths隔离后创建实际DeviceCenterForm、工厂合法GUID/TAB5硬件ID001122334455及ESP空硬件ID；仅注入静态DeviceView，不创建串口、网络服务、权限流程或安装动作。两设备中文名和固件字面占位符保持原文。分别中英检查TAB5 Online/Connected、ESP Online及USB · Connected/Wi-Fi · Standby，对应中文保持中文；不是重复全量状态映射。

中英各两页：1180×660物理客户区初始、滚至实际底部、820×500小客户区底部，共12图及几何JSON。精确GetClientRect检查、全部卡片ContentFits、无横滚、最后Connection settings完整可达，保留原窗口身份、opaque名称/固件、零业务回调。desired168/实际DPI计算补缩放；真实168不手动缩放，其他DPI清楚标为非等价合成，不据其纵滚数量推断现场。小窗口允许必要纵滚，文字与末卡仍应完整可达。

专用CI仅英文现场delta和My Devices delta；两个独立步骤即使另一失败也执行并保留失败结果。已通过status3帧和旧20图不重复。发布原包保留机制不变，无签名/安装/上传Release。云端未执行Windows构建或看新图；由根集成生产布局后运行定向原生CI，再交固定Windows Work只做真实168受影响路径。未通过前不声称场景验收完成。
