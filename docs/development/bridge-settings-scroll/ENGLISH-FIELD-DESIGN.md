# Windows 英文桥接设置现场增量

基线9a3fa79。真实现场DPI168、物理客户区1180×660、外窗1204×724：中文已无滚动且7卡可见；英文因最长说明增加卡片首选宽度，回退2列4行，About最初裁切。来源Library `libfile_fde3_f-fcdb17d6f6488191a716cce461140207_e7441d288f20819193e3827b6d2324cb`，已materialize并读取FIELD-ACCEPTANCE.json和NORMAL-HOST-GEOMETRY.json；原正常宿主图片仅在该端CUA回执，未伪称本云端见过该图。

最小设计只缩短3个Windows专用卡片英文说明：Check voice permissions；Quiet hours and history；Version, licenses, project。保留权限检查、勿扰/记录、版本/许可/项目语义；原按钮标题和用户入口不变。更新/备份说明为Mac共享资源，不改；中文、字体、间距、卡片绘制、最少宽度计算、自适应列数、滚动能力和其他页面不改。不强制三列，不改设备状态、安全或业务行为。

新增 `--self-test-bridge-settings-english-field <output>` 仅跑增量：物理1180×660、desiredDpi168/actualDpi比例（真实168跳过手动缩放）；英文7卡完整、无纵横滚、每卡宽度足够实际文字；原控件切中文同尺寸无退化、切回英文；长错误和底部About可达；820×500小客户区About可达；放大恢复。记录各卡首选宽度和实际宽度及原几何，供实际预览检查。原20图断言保留，CI本次仅调用新增英文入口。

云端无.NET/WinForms，不将静态修改视为尺寸或视觉通过。最终由协调端统一生成native资源，构建本增量与Mac状态修复同一候选；只跑新增定向入口和真实Windows175%英文/中文/小窗口增量验收，不重复安装签名/固件/旧20图，不合并发布。


## 原生与合成验收边界收口

已逐项比对下载几何：e0c8ee6 CI实际96/model1.75的1180×660客户区，viewport1077×527，英文lastBottom704且2列，最长剩余更新说明preferred425px；相同合成模型中文lastBottom617，也需纵滚。真正DPI168/model1中文回执则viewport1128×561、lastBottom524且无纵滚。两者客户区相同但动态树字体/间距及视口几何不同，合成不能证明真实168的无滚动，也不能据此继续压缩Mac共享文案或改生产布局。

仅夹具收口：actualDpi==168且modelScale==1时，严格断言精确1180×660、7卡同时可见、无纵横滚以及每卡实际宽度不少于首选文字宽度，包含同控件切中文和切回。其他DPI合成仍精确检查客户区、7卡存在、文字宽度无截断、无横滚、长错误与About可滚动到、小窗可达、语言切换同控件、放大恢复；不强断该非等价模型无纵滚或全卡同时可见。新增三处新英文与旧文案用同一实际字体TextRenderer测宽，要求确实变窄。JSON和stdout明确nativeFieldChecksRun及modelLimitations；true表示启用严格原生断言，只有整个入口退出0才算通过，不把CI合成通过写成真实现场无滚通过。

生产仍仅此前三处Windows专用英文短语；原20图未改、未重复执行。本云端只完成差异检查和几何对照，原生增量由根CI及Windows固定Work继续；不得等待或重复已成功Mac状态/.app探针。
