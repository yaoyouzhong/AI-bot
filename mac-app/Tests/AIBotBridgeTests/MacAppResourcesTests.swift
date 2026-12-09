import XCTest
@testable import AIBotBridge

final class MacAppResourcesTests: XCTestCase {
    func testDevelopmentUsesLazyFallback() throws {
        var calls = 0
        let result = try MacAppResources.resolve(main: Bundle(for: Self.self)) { calls += 1; return Bundle(for: Self.self) }
        XCTAssertEqual(result.bundleURL, Bundle(for: Self.self).bundleURL)
        XCTAssertEqual(calls, 1)
    }

    func testStandardAppNeverFallsBackAndRejectsResourceAlias() throws {
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(UUID().uuidString)
        defer { try? FileManager.default.removeItem(at: root) }
        let app = root.appendingPathComponent("Renamed.app")
        let contents = app.appendingPathComponent("Contents")
        let resources = contents.appendingPathComponent("Resources")
        try FileManager.default.createDirectory(at: resources, withIntermediateDirectories: true)
        let info: [String: Any] = ["CFBundleExecutable":"AIBotBridge", "CFBundleIdentifier":"test.resources.\(UUID().uuidString)", "CFBundlePackageType":"APPL"]
        try PropertyListSerialization.data(fromPropertyList: info, format: .xml, options: 0).write(to: contents.appendingPathComponent("Info.plist"))
        let main = try XCTUnwrap(Bundle(url: app))
        XCTAssertTrue(MacAppResources.isPackagedApp(main))
        var calls = 0
        func fallback() -> Bundle { calls += 1; return Bundle(for: Self.self) }
        XCTAssertThrowsError(try MacAppResources.resolve(main: main, developmentBundle: fallback))
        let module = resources.appendingPathComponent(MacAppResources.name)
        let outside = root.appendingPathComponent("outside.bundle")
        try FileManager.default.createDirectory(at: outside, withIntermediateDirectories: true)
        try FileManager.default.createSymbolicLink(at: module, withDestinationURL: outside)
        XCTAssertThrowsError(try MacAppResources.resolve(main: main, developmentBundle: fallback))
        try FileManager.default.removeItem(at: module)
        try FileManager.default.createDirectory(at: module, withIntermediateDirectories: true)
        let resolved = try MacAppResources.resolve(main: main, developmentBundle: fallback)
        XCTAssertEqual(resolved.bundleURL.standardizedFileURL, module.standardizedFileURL)
        XCTAssertEqual(calls, 0)
    }
}
