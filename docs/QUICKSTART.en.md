# AI-bot quick start

[Downloads and SHA-256 checksums](../DOWNLOADS.en.md) · [Illustrated first-install guide (简体中文)](FIRST-INSTALL.zh.md)

[v1.0.61](https://github.com/yaoyouzhong/AI-bot/releases/tag/v1.0.61) updates the Mac bridge to 0.6.52. Windows remains at 0.6.51, TAB5 at 0.2.333-ui and ESP8266 at 0.5.12. No firmware update is needed for this release. Update the bridge first if it cannot find the small display update.

## 1. Install the desktop bridge

Open the [download center](../DOWNLOADS.en.md) and choose your computer. Compare the download’s SHA-256 with the checksum listed there before installing.

- **Windows 10/11 x64:** Run the Windows installer and open **Device Center** from the AI-bot tray icon. The installer is unsigned and can fetch missing .NET 8 Desktop Runtime and WebView2 components. Setup installs to `C:\Program Files\AI-bot\`, restarts the bridge in the tray, and preserves your settings. Windows may request location access once when migrating to the fixed path.
- **macOS 13 or later on Apple Silicon:** Extract the ZIP, move the app to **Applications**, open it and choose **Device Center** from the AI-bot menu bar icon. The app uses a fixed self-signed certificate and lacks Apple notarization. If macOS blocks the verified download on first launch, follow [Apple’s instructions](https://support.apple.com/102445).

## 2. Connect your display

Use a **USB data cable**. On Tab5, use the USB-C data port. A lit screen only confirms power.

- **Already running AI-bot:** Add the device in **Device Center**. On Windows, choose **Connect an AI-bot device**. On Mac, choose the model and save. For Tab5 on Mac, open **USB pairing**, refresh the port list and pair the device. You can connect an existing installation without flashing it.
- **Tab5 on factory firmware:** Choose **M5Stack TAB5** in **Device Center** and open the first-install flow. With USB connected, hold **RESET** for about two seconds and release when the internal green LED flashes rapidly. Windows can fetch the firmware in the app. On Mac, open first install from **USB pairing** and select the **TAB5 first-install ZIP** from the download center. First installation backs up the original firmware, then replaces the firmware and settings. Use the upgrade package if TAB5 already runs AI-bot. Wait for verification, keep the backup, then press **RESET** briefly. On Windows choose **Verify and add**. On Mac refresh and select the booted device’s port, then pair it. [Illustrated Tab5 steps (简体中文)](FIRST-INSTALL.zh.md#tab5-setup)
- **Compatible ESP8266 display without AI-bot:** Use the ESP8266 option in **Device Center**. On Windows, choose **Install AI-bot on device** and let the app fetch the firmware. On Mac, add the display, open **Manage → Firmware upgrade** and choose the **ESP8266 ZIP**. Check the target, wait for the write to finish and confirm the display is connected. [Illustrated ESP8266 steps (简体中文)](FIRST-INSTALL.zh.md#esp8266-setup)

**ESP8266 backup.** Use **Manage → Back up only** and choose a local folder. Back up before flashing is optional and off by default. If selected, a failed backup stops the write.

## 3. Confirm it works

Check that Device Center shows the device online over USB and the clock on the physical screen updates. Configure model accounts or wireless access after the USB connection works. If the device is missing, check the cable, port and device mode first. [Troubleshooting](INSTALL.zh.md#troubleshooting)

For a **later Tab5 firmware upgrade**, open **Device Center → Bridge settings → Software and firmware**. For a manual upgrade, open **TAB5 → Manage → Firmware upgrade**, extract the **TAB5 upgrade ZIP** and select its `aibot_tab5.bin` with the notes file alongside it. After restart, choose **Verify startup** on the firmware upgrade page. [Update guide](UPDATES.md#english)
