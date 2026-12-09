# 桌面双语收尾：安装器与系统用途说明

接续PR #118/f12e7a0，仅补展示资源，不改变安装、安全、权限、签名与卸载动作；不执行安装/卸载、系统授权、正式或临时签名，不发布。此前两缺陷的固定Work复验继续独立进行。

## 语言与交互设计

Windows沿用Inno Setup原生Select Language：默认简体中文，可选English；保留原生UsePreviousLanguage记忆，命令行/LANG只选本次安装器语言。安装器语言不覆写程序ui_language。卸载器按Inno原生机制沿用安装时选定语言，不增设自定义卸载入口或改变卸载参数。语言名、标准向导/卸载说明、项目状态/错误、快捷方式/启动说明均分别提供中英资源；原始系统异常和日志不猜译。文件名、注册表、安装目录、命令参数、旧快捷方式标识不翻译。

原有modern向导、原生按钮顺序/默认项/确认与取消保留；两语言使用相同内容层级，中文Microsoft YaHei 9、英文Segoe UI 9。长说明使用原生换行区域，主操作与安全说明不缩短语义。共享包层资源目录生成ISL/自定义消息和Mac用途说明，检查占位符及换行，不重复维护字面文案。

Mac七条UsageDescription提供zh-Hans/en的InfoPlist.strings，置于.app/Contents/Resources根下语言目录，而不是SwiftPM模块资源内部。Info.plist保留中文默认用途说明，声明zh-Hans默认及en可用；包标识、权限键、entitlements、ATS、版本及签名步骤不变。macOS依据系统/按应用的语言偏好选择系统提示内容；这不等同应用UiText的即时切换，不写AppleLanguages或改变授权状态。

## 验证与安全边界

静态合同检查资源键/占位符完整、默认值、安装Pascal控制流及命令/路径与f12e7a0保持相同、Info.plist非本地化字段保持。Windows原生使用既有固定哈希Inno 6.4.3：以非可执行占位载荷编译生产脚本，只运行原有SELFTEST/CHECKONLY退出入口；另建无Files/Run/Registry/Icons、lowest权限且安装路由不可进入的独立资源预览脚本，加载同一语言文件，验证编译后标准/自定义消息并在CI独立桌面显示/捕获原生VCL资源预览（离屏API在该运行器返回空图，保留非空像素断言）。预览不证明真实安装/卸载完成。

Mac仅组装未签名、无可执行文件的临时资源.app，调用同一资源stager；分进程用显式AppleLanguages参数验证Foundation localizedInfoDictionary读取，并用AppKit离屏展示七条实际资源。只测试资源查找/文字可读，不调用任何权限API、不启动临时.app、不执行构建脚本里的签名链。

完成后查看两语言实际原生预览，核对长说明、按钮/文本宽度与换行。真实安装、卸载与已签名.app资源加载仍留最终发布候选一次办理；物理托盘/菜单正常退出重启、真实会话/录音草稿、真实系统通知继续沿用最小人工清单，不重复已通过布局。

依据：Inno [Languages](https://jrsoftware.org/inno-setup/documentation/topic_languagessection.htm)、[CustomMessages](https://jrsoftware.org/inno-setup/documentation/topic_custommessagessection.htm)、[LanguageDetectionMethod](https://jrsoftware.org/inno-setup/documentation/topic_setup_languagedetectionmethod.htm)；Apple [InfoPlist.strings本地化](https://developer.apple.com/library/archive/documentation/General/Reference/InfoPlistKeyReference/Articles/AboutInformationPropertyListFiles.html#//apple_ref/doc/uid/TP40009203-SW9)。只复用现有许可/固定版本编译器，不引入未授权第三方翻译。

## Mac命令行宿主的定向诊断

首次原生探针在中文查询失败，但旧日志没有区分两个Bundle API的实际返回值。不能据此认定某条用途说明错误，亦不能把源文件匹配算作原生查询通过。命令行宿主没有本地化声明时，外部Bundle语言检索可能受主Bundle限制；Apple将CFBundleAllowMixedLocalizations明确用于需要检索其他Bundle资源的Foundation工具。

仅修正测试宿主：为独立探针嵌入临时、唯一标识的Info.plist，声明两语言及CFBundleAllowMixedLocalizations；生产Info.plist、用途资源和stager不改。仍通过原生Bundle(url:)查询完整根.app，不直接读取指定lproj替代验证、不写AppleLanguages偏好。每个进程先保存主/目标Bundle语言、系统选择的资源路径、七键两个API实际值及精确比较结果；两语言都执行后才汇总失败，所有原断言保留并增加首选语言检查。可选诊断模式另外保留原无声明命令行宿主的两语言结果，用于同一资源的前后对照；它不计作修正后的通过结果。图像只在修正宿主严格通过后绘制实际返回值，原版面保持。

仅需补这两语言七键与两图，不重测桌面程序或Windows。没有实际Mac返回和渲染前不宣称根因或修正已原生证实。依据：[Apple主Bundle](https://developer.apple.com/library/archive/documentation/CoreFoundation/Conceptual/CFBundles/AccessingaBundlesContents/AccessingaBundlesContents.html)、[Foundation工具的混合本地化](https://developer.apple.com/library/archive/documentation/General/Reference/InfoPlistKeyReference/Articles/CoreFoundationKeys.html#//apple_ref/doc/uid/TP40009249-SW17)。
