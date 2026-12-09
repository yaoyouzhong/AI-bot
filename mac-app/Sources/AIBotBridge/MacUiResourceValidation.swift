import Foundation
import CryptoKit

enum MacUiResourceValidation {
    // No AppDelegate or preferences. --require-app-bundle rejects a build-directory fallback.
    static func run(requireApp: Bool) throws {
        let packaged = MacAppResources.isPackagedApp(.main)
        if requireApp && !packaged { throw MacTab5LocalError.invalid("Run the executable inside the accepted .app bundle.") }
        // Validate before a static UI table can evaluate SwiftPM's fatal accessor.
        _ = try MacAppResources.resolve { Bundle.module }
        let actual = UiText.resourceBundleURL.standardizedFileURL
        if packaged {
            guard let root = Bundle.main.resourceURL,
                  actual == root.appendingPathComponent("AIBotBridge_AIBotBridge.bundle").standardizedFileURL
            else { throw MacTab5LocalError.invalid("UI resources were not loaded from this app's Contents/Resources.") }
        }
        guard let resourceRoot = Bundle(url: actual)?.resourceURL else { throw MacTab5LocalError.invalid("Resource bundle has no resource directory.") }
        let english = resourceRoot.appendingPathComponent("en.lproj/DesktopUi.strings")
        let data = try Data(contentsOf: english)
        guard let entries = try PropertyListSerialization.propertyList(from: data, format: nil) as? [String: String],
              !entries.isEmpty, entries.allSatisfy({ UiText.get($0.key, language: "en") == $0.value })
        else { throw MacTab5LocalError.invalid("Native English resource table lookup mismatch.") }
        guard UiText.get("common.save", language: "en") == "Save",
              UiText.get("common.save", language: "zh-CN") == "保存",
              UiText.get("nav.device_center", language: "en") == "Device Center"
        else { throw MacTab5LocalError.invalid("Explicit native language resource lookup failed.") }
        guard MacDeviceAscii.width("ABC", 1) > 0 else { throw MacTab5LocalError.invalid("Packaged preview font lookup failed.") }
        let digest = SHA256.hash(data: data).map { String(format: "%02x", $0) }.joined()
        let result: [String: Any] = ["result":"DESKTOP_UI_APP_RESOURCES_OK", "packagedApp":packaged, "bundle":"AIBotBridge_AIBotBridge.bundle", "englishEntries":entries.count, "englishStringsSHA256":digest]
        print(String(data: try JSONSerialization.data(withJSONObject: result, options: [.sortedKeys]), encoding: .utf8)!)
    }
}
