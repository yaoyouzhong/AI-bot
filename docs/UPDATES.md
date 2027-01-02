# 软件与固件更新 / Software and firmware updates

本页对应 Windows 桥接 0.6.60、Mac 桥接 0.6.60、TAB5 338 和 ESP8266 0.5.13。Windows 从托盘打开设备中心，Mac 从菜单栏打开。检查更新统一从「设备中心 → 桥接设置 → 软件固件」进入。旧版 v0.5.0 用户先更新电脑应用。v1.0.69 只需更新 Windows 或 Mac 桥接。没有已连接且启用天气的屏幕时，自动天气查询暂停。重连后只补缺失或到期的数据，手动测试仍可用。Windows 和风天气自动定位显示“当前位置”，手填坐标显示“指定位置”，手填城市显示输入的地名。Mac 自动定位优先显示系统地名。TAB5 和小屏均无需刷机。重启 Codex 后，在 Mac 上打开原对话，确认输入框显示“发送”，再从 TAB5 发送消息。送达待确认时请保留草稿，等待回执。找不到小屏固件时先升级桥接。需要备份时从小屏「管理 → 只备份设备」开始，确认备份完整后再刷机。部分设备的完整备份仍可能失败。

TAB5 338 在输入时显示最新回复。点「展开」可阅读全文。长按退格键连续删除，滑入提示框或明显上滑，看到红色「松手清空」后松开即可清空文字和待选拼音。滑回退格键可取消，附件保留。自动升级中途若遇到可恢复的分块传输错误，设备可通过已连接的 USB 继续接收。请保持接线和供电。

在「对话」键盘底排点中英键，可切换中文九键拼音和英文全键盘。英文离线补全需点选候选词。长按空格可启动语音输入，回车换行，点「发送」才提交。

[完整下载中心](../DOWNLOADS.md)集中提供 Windows / Mac 桥接、ESP8266 固件、TAB5 首刷与升级包、书法和名画图库。桥接 0.6.10 的「完整下载与安装说明」链接也指向此处。

## 安装与首次接入 / Setup and first device

Windows 安装器会请求正在运行的 AI-bot 正常退出，安装完成后自动重启。刷机中或暂时无法退出时，按安装器提示处理后重试。第一次添加设备时，看设备屏幕选择直接添加或先安装 AI-bot 固件。[首次安装图文指南](FIRST-INSTALL.zh.md#windows-first-device)

Windows Setup closes a running AI-bot and starts it again after the upgrade. If the bridge cannot close safely or a flash is in progress, follow the installer prompt before retrying. First-time setup guides you to add a device already showing AI-bot or install AI-bot firmware on a factory device. [Illustrated guide](FIRST-INSTALL.zh.md#windows-first-device)

Windows 下载并校验后会显示更新确认窗口。点 **立即安装**（0.6.37 及较早版本为 **安装并重启**） 即可在后台安装，完成后 AI-bot 会自动回到托盘。点 **稍后** 可继续使用，下一次点「一键升级」会先校验并复用已下载的同一版本安装包。

Starting with Windows 0.6.29, AI-bot asks whether to install after checking the download. Choose **Install now** (**Install and restart** in 0.6.37 and earlier) to install in the background and return to the system tray, or **Later** to keep working. The next update attempt checks the saved installer and reuses it if it still matches the release.

从 Mac 0.6.31 起，点「一键升级」后也会先下载并校验应用。点「安装并重启」会替换并重新打开 AI-bot。点「稍后」或按 Escape 可继续使用，下次尝试同一更新时会重新校验并复用已保存的安装包。

Starting with Mac 0.6.31, choosing **Upgrade** downloads and verifies the app before asking whether to install. Choose **Install and restart** to replace and reopen AI-bot. Choose **Later** or press Escape to keep working. The next attempt for the same version verifies and reuses the saved package.

<img src="assets/screens/windows-desktop-upgrade-0638.png" width="480" alt="Windows bridge confirmation with Later and Install now">

<sub>Windows 0.6.38 原生窗口，版本号为演示数据。 / Native Windows 0.6.38 dialog with sample version numbers.</sub>

Mac 0.6.33 改用固定签名。已有用户优先用内置更新；重启后如有权限缺失，从「设备中心 → 桥接设置 → 系统授权」补办。后续使用同一证书签名的版本可保留辅助功能授权；从浏览器重新下载的未公证 ZIP 仍可能需要「仍要打开」。

Mac 0.6.33 uses a fixed signing certificate. Use the in-app updater if AI-bot is already installed. After restart, reapprove only missing permissions from **Device Center → Bridge settings → System permissions**. Later updates signed with the same certificate retain Accessibility permission. A fresh browser download is not notarized and may still require **Open Anyway**.

Mac 0.6.34 将通知授权放在其它权限之后；不点通知提示也不耽误其它授权，之后可从「系统授权」单独开启。

Mac 0.6.34 asks about notifications after other permissions. You can leave the notification prompt unanswered and finish the rest, or enable notifications later in System Permissions.

## 通用升级入口 / One-Click Update

有更新时，「桥接设置 → 软件固件」卡片右上角显示小号绿底白箭头，标题下方显示更新数量。在版本表选中软件或固件，表格下方显示对应版本的更新说明。点「一键升级」开始下载和校验，按应用或设备提示继续安装。下载中可以取消，重试时可沿用已下载的数据。

- macOS 在可写的位置替换现有应用并重新打开。需要系统授权或手动替换时按提示操作。
- Windows 在旧桥接退出后运行安装器，再重新启动 AI-bot。便携版会打开安装器。
- 支持电脑端升级的 TAB5 会收到升级请求，先保存草稿，再传输并写入固件。重启后按原流程核验运行镜像和启动分区。旧固件可从设备的「设置 → 固件升级」确认。
- ESP8266 需连接 USB。识别到目标小屏及其版本后，按需勾选刷机前备份，默认关闭。勾选后备份失败会停止写入。版本或 USB 身份未知时，使用刷机窗口手动确认。

When updates are available, a small green update badge appears in the upper-right corner of the Software and firmware card, with the update count below the title. Select an item to see its release notes, then click **Upgrade** to download and verify the package, then follow the app or device prompt. Cancel a download to resume it later. The Mac bridge restarts after the update. macOS may require system approval or a manual replacement for protected locations. Windows closes the installed bridge, runs the installer, and starts AI-bot again. Portable copies open the installer. Supported TAB5 devices save drafts before writing and verify the running image and boot partition after restarting. Connect ESP8266 over USB for flashing. Backup is optional and off by default. Older TAB5 firmware or an ESP8266 with an unknown version or USB identity still requires manual confirmation.

<img src="assets/screens/windows-bridge-update-badge-0632.png" width="650" alt="Windows Device Center with the update badge in the upper-right corner of the Software and firmware card">

上图为历史原生截图，仅用于示意绿色更新标记；[Windows 0.6.47 桥接设置布局](FEATURES.zh.md)。 / Historical native capture illustrating the green update badge; see the [Windows 0.6.47 Bridge Settings layout](FEATURES.zh.md).

<sub>Windows 0.6.32 原生界面，更新数量为演示数据。 / Native Windows 0.6.32 with a sample update count.</sub>

## 日常使用

1. 打开「设备中心 → 桥接设置 → 软件固件」。列表显示电脑软件、已添加设备的固件和屏保图库，可查看版本及更新状态。
2. 点「检查更新」，选择要更新的一行，查看「所选更新说明」。设备版本来自已连接设备，不能根据电脑端版本猜测。支持版本上报的小屏按真实固件版本判断更新。
3. 从 0.6.26 起，点「一键升级」。旧版使用「下载并安装电脑端」或「下载并准备升级」，再按界面提示操作。程序自动选择适用包并核对 SHA-256。下载可以取消。更新电脑桥接时，校验通过后 Windows 点「立即安装」，Mac 点「安装并重启」。
4. 桥接更新后，确认运行版本。设备更新后，等设备重启并重新连接。TAB5 可在升级窗口点「核验启动」，检查运行镜像与启动分区。电脑端和两种固件各自按需更新。

勾选「自动检查并提醒」后，Windows 和 Mac 桥接首次后台检查约在启动后 30 秒进行，Mac 从启动授权检查结束后计时。成功后约 1 小时再查，失败约 15 分钟后重试。同一更新版本只提醒一次。Windows 提醒遵守静默时段，合并提醒多项更新时会打开第一项。点击提醒可选中对应项目。设备已添加、启用且成功读取当前版本时，才参与更新判断。

打开「软件固件」时，首次打开或上次成功检查已满 5 分钟会自动刷新。查询失败时页面保留上次成功结果，1 分钟后再次打开可自动重试。「检查更新」可直接刷新。

0.6.2 修复：已连接的旧版 ESP8266 如果未上报固件版本，显示「版本未知（旧固件未上报）」，可以点「手动准备小屏升级」。这不表示发现了更新，不触发自动更新提醒。下载并校验最新正式固件包后，程序会说明无法排除同版本或降级，由用户确认进入 USB 刷机工具；仍需连接该小屏并点击开始刷机，按选择备份后写入和校验。离线、版本上报无效、下载期间设备或版本改变都会阻止继续。新版固件通过 USB 和已认证的 Wi-Fi 请求上报自身版本。0.6.1 及更早的安装包不包含此修复。

TAB5 自动模式下，升级优先选择 Wi-Fi，其次 USB，最后蓝牙。接收和写入结束后，设备先校验固件，通过后才切换启动分区并重启。

In automatic mode, TAB5 prefers Wi-Fi for updates, followed by USB and then Bluetooth. After receiving and writing the image, TAB5 validates it before selecting the boot partition and restarting.

TAB5 日常更新只下载升级 ZIP；新购设备首次安装仍使用设备中心的首刷流程。下载包与首次安装说明见[安装指南](INSTALL.zh.md)。本地与公开版功能统一，名画和书法图库独立下载；在本窗口“屏保图库”中导入 ZIP，程序升级保留图库。详见[图库说明](GALLERY-PACKS.md)。

## 验证与范围

查询来自本项目 GitHub 正式 Release，忽略草稿和预发布。下载校验清单与安装包必须属于对应发布记录。下载后校验文件、固件类型、内置版本和必要元数据，再调用原安装工具。下载期间设备移除、关闭或版本改变，会阻止继续升级。网络失败保留本次运行中最近一次成功结果并显示错误，不宣称更新成功。

此入口负责发现、下载和交接。安装后的真实运行版本、TAB5 精确镜像启动结果和实体屏效果仍需分别核验；下载成功不等于升级完成。自动后台检查不会下载安装器或刷写设备。

<a id="windows-0624"></a>
## 0.6.24：软件固件入口 / Software and Firmware

- 「桥接设置」的「软件固件」卡片会显示更新数量。Mac 菜单栏也会显示数量。
- 在「软件固件 → 屏保图库 → 管理图库…」查看新版、下载或导入 ZIP。两套图库都有新版时合计为一项。安装时点退出会回到图库窗口。设备卡片的「屏保图库」用于浏览。
- 两类设备从「管理 → 固件升级」打开手动升级。TAB5 的 Wi-Fi、USB 配对与测速保留在连接设置。小屏可单独选择「管理 → 只备份设备」。重置 Wi-Fi 仍使用「连接设置 → 重置网络…」。

- The Software and firmware card in Bridge settings shows the available update count. The Mac menu bar also shows it.
- In Software and firmware → Screensaver galleries → Manage galleries…, you can view versions, download, or import a ZIP. Two collection updates count as one item. Quitting during installation returns you to the collection window. The device's artwork card opens the browser.
- For either device, open Manage → Firmware upgrade. TAB5 Connection Settings includes Wi-Fi, USB pairing and speed tests. For ESP8266, choose Manage → Back up only to save a local backup or Connection Settings → Reset Network to clear saved Wi-Fi.

## English

The [complete download center](../DOWNLOADS.en.md) lists both desktop apps, ESP8266 firmware, TAB5 first-install/upgrade packages and both artwork collections. Bridge 0.6.10's manual-download link opens this center.

TAB5 338 shows the latest reply while you type. Tap Expand to read it in full. Hold Backspace to delete repeatedly. Slide into the prompt or swipe up, then release when the prompt turns red to clear text and pending Pinyin. Slide back to Backspace to cancel. Attachments stay in the draft. If a later block fails during an automatic upgrade, the device can resume over USB after a recoverable transfer error. Keep power and USB connected.

Use the language key on the bottom row in chat to switch between nine-key Chinese Pinyin and the full English keyboard. Tap a suggestion to complete a word offline. Hold the space bar for voice input. Enter inserts a line break and Send submits the message.

This guide covers Windows bridge 0.6.60, Mac bridge 0.6.60, TAB5 338 and ESP8266 0.5.13. Open Device Center from the Windows tray or Mac menu bar, then go to Bridge settings → Software and firmware. Check for updates and select an item to read its notes. Starting with 0.6.26, choose **Upgrade**. On earlier versions, choose the download action and follow the installer or device prompts. The bridge verifies SHA-256, package identity, and compatibility before installing. Choose Install now on Windows or Install and restart on Mac after verification, or Later to defer. After updating, check the running version and reconnect the device if needed. For TAB5, use **Verify startup** to check the running image and boot partition again. Use the first-install package from Device Center for a first flash and the upgrade package for a TAB5 that already runs AI-bot. Each component can be updated independently. For v1.0.69, update only your Windows or Mac bridge. Automatic weather requests pause when no connected display has weather enabled. Reconnecting fetches only missing or expired data. Manual tests remain available. For QWeather on Windows, automatic location shows “当前位置”, manual coordinates show “指定位置”, and a typed city keeps its name. Mac prefers the system place name for automatic location. No firmware update is needed. After restarting Codex, open the original conversation on your Mac and check that the composer shows Send before sending from TAB5. If delivery is uncertain, keep the draft and wait for the receipt. Upgrade the bridge first if the ESP8266 update is missing. Full backups can fail on some devices. If you need a backup, use Manage → Back up only and verify the result before flashing.

Enable **Check automatically and notify** to start background checks after about 30 seconds. On Mac, the delay starts when the launch permission review finishes. The bridge checks again in about an hour after a successful check and retries after about 15 minutes on failure. Each update version is announced once. Windows notifications respect quiet hours. Click a notification to open the relevant item. A grouped Windows notification opens the first item. Use the installer, boot check, and physical display to confirm the update after download.

For local files, choose Manage → Firmware upgrade. On ESP8266, Manage → Back up only needs no firmware file. Pre-flash backup is off by default and blocks the write on failure when enabled.

Opening Software and firmware starts the first check or refreshes a catalog that is at least five minutes old. The window keeps the last successful results through an error and can retry when reopened a minute later. Use **Check for updates** to refresh immediately.

0.6.2 fix: connected legacy ESP8266 devices that omit their firmware version offer a clearly labeled manual preparation action. This does not assert that a newer version exists and never generates an automatic update notification. After downloading and verifying the latest stable package, the user must acknowledge that the version cannot be compared and may be equal or older. The existing USB tool still requires an explicit start, optional backup, write and verification, bound to the selected screen's USB identity when available. Offline devices, malformed versions and target/version changes block continuation. New firmware reports its component version over USB and authenticated Wi-Fi requests. The 0.6.1 and earlier installers do not include this fix.

## 0.6.8：下载续传 / Resumable downloads

Windows 安装包和固件下载中断或取消后，已下载内容保存在本机；再次选择同一更新可继续，程序重启后也可恢复。缓存按组件、版本、文件名、大小和完整 SHA-256 隔离。完整文件仍需校验固件类型、内置版本、协议与最低桥接版本；下载成功不等于已安装。服务器不支持续传时从头安全下载，损坏断点清除后重新下载。本项已公开发布。

Windows 0.6.8 retains interrupted/cancelled installer and firmware downloads across app sessions. Resume only the same component, version, filename, size and checksum. Complete packages still require identity, protocol and minimum-bridge validation; download completion is not installation. Servers ignoring Range safely restart the transfer; corrupt partial files are discarded. This version is publicly released.

## Mac 0.6.15 授权与升级 / Mac permissions and upgrade

Mac 可用功能默认开启并保留明确关闭的选择。正常退出旧桥接后，将已校验的 App 放到“应用程序”；备份使用 ZIP 或外部目录。跟随原生引导允许当前应用；旧辅助功能条目已勾选仍失效时，移除并重新添加 `/Applications/AIBotBridge.app`。统一钥匙串资料一次读取后复用，旧资料首迁仍可能逐项询问。Windows 保留 0.6.14，设备固件按实际版本单独判断，无需因 Mac 更新重新刷机。[安装步骤](INSTALL.zh.md#mac) · [本轮说明](RELEASE-0.6.15.md)

Quit before replacing the Mac app in Applications; keep backups as ZIPs or outside Applications. Follow the app-owned guide and re-add an ineffective old Accessibility entry. Consolidated credential reads are reused, while legacy-first migration may require per-item approval. Windows retains 0.6.14 and firmware updates independently.

## 0.6.19：ESP8266 精简包 / Compact ESP8266 package

从 Windows 和 Mac 桥接 0.6.19 起，在「软件固件」检查更新并选择 ESP8266 时，桥接会优先使用最新正式固件发布里的精简刷机 ZIP；同一发布需要提供对应的 SHA-256 校验文件。缺少可用精简包时，仍支持同版本的完整固件材料包。下载成功后按现有流程打开刷机工具，只有明确确认才会写入设备。若只更新电脑桥接，无需重刷设备。

Starting with Windows and Mac bridge 0.6.19, Software and Firmware Updates prefers the compact ESP8266 flash ZIP from the latest stable firmware release when it has a matching SHA-256 file. The full materials package for the same version remains supported if the compact package is unavailable. The existing flash tool still requires confirmation before writing. A bridge-only update does not require reflashing.
