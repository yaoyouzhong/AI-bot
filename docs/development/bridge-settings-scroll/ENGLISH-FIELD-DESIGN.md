# Windows 英文桥接设置现场增量

基线9a3fa79。真实现场DPI168、物理客户区1180×660、外窗1204×724：中文已无滚动且7卡可见；英文因最长说明增加卡片首选宽度，回退2列4行，About最初裁切。来源Library `libfile_fde3_f-fcdb17d6f6488191a716cce461140207_e7441d288f20819193e3827b6d2324cb`，已materialize并读取FIELD-ACCEPTANCE.json和NORMAL-HOST-GEOMETRY.json；原正常宿主图片仅在该端CUA回执，未伪称本云端见过该图。

最小设计只缩短3个Windows专用卡片英文说明：Check voice permissions；Quiet hours and history；Version, licenses, project。保留权限检查、勿扰/记录、版本/许可/项目语义；原按钮标题和用户入口不变。更新/备份说明为Mac共享资源，不改；中文、字体、间距、卡片绘制、最少宽度计算、自适应列数、滚动能力和其他页面不改。不强制三列，不改设备状态、安全或业务行为。

新增 `--self-test-bridge-settings-english-field <output>` 仅跑增量：物理1180×660、desiredDpi168/actualDpi比例（真实168跳过手动缩放）；英文7卡完整、无纵横滚、每卡宽度足够实际文字；原控件切中文同尺寸无退化、切回英文；长错误和底部About可达；820×500小客户区About可达；放大恢复。记录各卡首选宽度和实际宽度及原几何，供实际预览检查。原20图断言保留，CI本次仅调用新增英文入口。

云端无.NET/WinForms，不将静态修改视为尺寸或视觉通过。最终由协调端统一生成native资源，构建本增量与Mac状态修复同一候选；只跑新增定向入口和真实Windows175%英文/中文/小窗口增量验收，不重复安装签名/固件/旧20图，不合并发布。
