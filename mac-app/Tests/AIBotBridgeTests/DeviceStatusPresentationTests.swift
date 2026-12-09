import XCTest
@testable import AIBotBridge

final class DeviceStatusPresentationTests: XCTestCase {
    func testOwnedStatesAndOpaqueFirmware() {
        let previous=UiText.language;defer { UiText.initialize(previous) }
        for language in ["zh-CN","en"] {
            UiText.initialize(language)
            for (raw,key) in MacDeviceStatusText.keys {
                XCTAssertEqual(MacDeviceStatusText.status(raw),UiText.get(key))
                if language=="zh-CN" { XCTAssertEqual(MacDeviceStatusText.status(raw),raw) }
                else { XCTAssertNotEqual(MacDeviceStatusText.status(raw),raw) }
            }
            for raw in ["用户设备 · 正在寻找已配对 TAB5 {0}","原始诊断：等待设备连接 / 音乐 {1}","0.2.327-ui","未知"] {
                XCTAssertEqual(MacDeviceStatusText.firmware(raw),raw)
                if raw != "未知" { XCTAssertEqual(MacDeviceStatusText.status(raw),raw) }
            }
            XCTAssertEqual(MacDeviceStatusText.firmware(nil),UiText.get("tab5.connection.unknown"))
        }
    }
}
