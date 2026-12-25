import AppKit
import XCTest
@testable import AIBotBridge

final class MacUpdateCatalogTests: XCTestCase {
    private let files = ["AI-bot-bridge-v0.6.55-macos-arm64.zip", "AI-bot-esp8266-0.5.12-flash.zip",
                         "AI-bot-tab5-0.2.335-ui-upgrade.zip", "AI-bot-gallery-painting-standard-2026.12.23.16.zip",
                         "AI-bot-gallery-calligraphy-standard-2026.12.07.2.zip"]
    private func row(_ tag: String, _ names: [String]) -> [String: Any] {
        let assets = names.flatMap { [$0, $0 + ".sha256"] }.map {
            ["name": $0, "size": 123, "browser_download_url": "https://github.com/yaoyouzhong/AI-bot/releases/download/\(tag)/\($0)"] as [String: Any]
        }
        return ["draft": false, "prerelease": false, "assets": assets, "tag_name": tag]
    }
    private func index(bad: Bool = false) throws -> Data {
        let rows = [row("bridge-v0.6.55", [files[0]]), row("esp8266-v0.5.12", [files[1]]),
                    row("tab5-v0.2.335-ui", [files[2]]), row("v1.0.63", [files[3]]), row("v1.0.52", [files[4]])]
        let bytes = try JSONSerialization.data(withJSONObject: rows)
        return try JSONSerialization.data(withJSONObject: ["schema": 1, "head": 11, "files": files,
            "sha256": bad ? "broken" : MacTab5Protocol.sha256(bytes), "payload": String(decoding: bytes, as: UTF8.self)])
    }

    func testIndexAndIndependentVersions() async throws {
        var requests = 0
        let sample = try ProcessInfo.processInfo.environment["MAC_UPDATE_SAMPLE"].map { try Data(contentsOf: URL(fileURLWithPath: $0)) } ?? index()
        let id = try XCTUnwrap((try JSONSerialization.jsonObject(with: sample) as? [String: Any])?["head"] as? Int)
        let start = ProcessInfo.processInfo.systemUptime
        let result = try await MacUpdateCatalog.load(fetch: { url, _, fast in
            XCTAssertFalse(Thread.isMainThread)
            requests += 1
            if fast { return sample }
            XCTAssertEqual(url.query, "per_page=1")
            return Data("[{\"id\":\(id)}]".utf8)
        })
        print("INDEX bytes=\(sample.count) requests=\(requests) local_ms=\((ProcessInfo.processInfo.systemUptime-start)*1000)")
        XCTAssertEqual(requests, 2)
        XCTAssertEqual(result.releases["bridge"]?.version, "0.6.55")
        XCTAssertEqual(result.releases["esp8266"]?.asset.name, files[1])
        XCTAssertEqual(result.releases["tab5"]?.version, "0.2.335-ui")
        XCTAssertEqual(result.galleries["painting"]?.version, "2026.12.23.16")
        XCTAssertEqual(result.galleries["calligraphy"]?.version, "2026.12.07.2")
    }

    func testMissingDamagedAndStaleFallBackAcrossPages() async throws {
        let first = try JSONSerialization.data(withJSONObject: Array(repeating: row("v1.0.1", ["AI-bot-bridge-v0.6.11-macos-arm64.zip"]), count: 100))
        let second = try JSONSerialization.data(withJSONObject: [row("v1.0.64", files)])
        for sample in [nil, Data("{}".utf8), try index(bad: true), try index()] {
            var pages = 0
            let result = try await MacUpdateCatalog.load(fetch: { url, _, fast in
                if fast { guard let sample else { throw MacCatalogRequest.Failure.invalid }; return sample }
                if url.query == "per_page=1" { return Data("[{\"id\":12}]".utf8) }
                pages += 1
                return pages == 1 ? first : second
            })
            XCTAssertEqual(pages, 2)
            XCTAssertEqual(result.releases["bridge"]?.version, "0.6.55")
            XCTAssertEqual(result.galleries.count, 2)
        }
    }

    func testLimitsAndIncompleteHistory() async throws {
        var calls = 0
        do {
            _ = try await MacUpdateCatalog.load(fetch: { _,_,_ in calls += 1; throw MacCatalogRequest.Failure.limited })
            XCTFail()
        } catch MacCatalogRequest.Failure.limited {}
        XCTAssertEqual(calls, 1)
        let page = try JSONSerialization.data(withJSONObject: Array(repeating: row("v1.0.1", []), count: 100))
        calls = 0
        do { _ = try await MacUpdateCatalog.load(page: { _ in calls += 1; return page }); XCTFail() }
        catch { XCTAssertEqual(calls, 10) }
        for damaged in [Data("[]".utf8), Data("[{}]".utf8), Data(repeating: 32, count: 2097153)] {
            do { _ = try await MacUpdateCatalog.load(page: { _ in damaged }); XCTFail() } catch {}
        }
    }

    @MainActor func testSlowOpenJoinCancelCacheAndOffline() async throws {
        _ = NSApplication.shared
        let language = UiText.language
        defer { UiText.apply(language) }
        UiText.apply("zh-CN")
        let id = UUID().uuidString
        let root = FileManager.default.temporaryDirectory.appendingPathComponent(id)
        let defaults = try XCTUnwrap(UserDefaults(suiteName: id))
        defer { defaults.removePersistentDomain(forName: id); try? FileManager.default.removeItem(at: root) }
        let registry = MacDeviceRegistry(directory: root)
        let service = MacTab5Service(port: 0, host: { nil }, gallery: .init(directory: root), load: { nil }, save: { _ in })
        defer { service.stop() }
        let good = try JSONSerialization.data(withJSONObject: [row("v1.0.64", files)])
        var calls = 0, slow = true, offline = false, clock = Date(), downloads = 0
        func make() -> MacUpdateWindow {
            MacUpdateWindow(tab5: service, registry: registry, defaults: defaults, upgradeTools: { XCTFail() },
                espTools: { _,_,_,_ in XCTFail() }, installDesktop: { _,_ in XCTFail() }, now: { clock },
                catalogPage: { _ in
                    calls += 1
                    if slow { try await Task.sleep(nanoseconds: 10_000_000_000) }
                    if offline { throw URLError(.notConnectedToInternet) }
                    return good
                }, downloadPackage: { _,_ in
                    downloads += 1
                    try await Task.sleep(nanoseconds: 10_000_000_000)
                    throw CancellationError()
                }, installedBridgeVersion: { "0.6.54" })
        }
        func views(_ view: NSView) -> [NSView] { [view] + view.subviews.flatMap(views) }
        func button(_ window: NSWindow, _ key: String) throws -> NSButton {
            try XCTUnwrap(views(window.contentView!).compactMap { $0 as? NSButton }.first { $0.title == UiText.get(key) })
        }
        func wait(_ predicate: () -> Bool) async throws {
            for _ in 0..<200 where !predicate() { try await Task.sleep(nanoseconds: 10_000_000) }
            XCTAssertTrue(predicate())
        }
        func tick() -> Double { ProcessInfo.processInfo.systemUptime * 1000 }
        offline = true
        slow = false
        let disconnectedStart = tick()
        let disconnected = make()
        disconnected.open(component: "gallery")
        XCTAssertTrue(try button(disconnected.window!, "updates.manage_gallery").isEnabled)
        try await wait { !disconnected.busy }
        print("OFFLINE_FIRST_MS=\(tick()-disconnectedStart)")
        disconnected.close()
        XCTAssertEqual(calls, 1)
        calls = 0
        offline = false
        slow = true
        let start = tick()
        let updates = make(), w = updates.window!
        defer { w.close() }
        updates.open(component: "gallery")
        w.contentView?.layoutSubtreeIfNeeded()
        let check = try button(w, "updates.check"), manage = try button(w, "updates.manage_gallery")
        XCTAssertTrue(check.isEnabled && manage.isEnabled && updates.busy && !updates.installing)
        let first = tick() - start
        try await wait { calls == 1 }
        check.performClick(nil)
        check.performClick(nil)
        let galleryStart = tick()
        manage.performClick(nil)
        let manager = try XCTUnwrap(NSApp.windows.first { $0.isVisible && $0.title == "AI-bot · 屏保图库" })
        XCTAssertTrue(try button(manager, "gallery.import").isEnabled)
        XCTAssertTrue(try button(manager, "gallery.browser").isEnabled)
        let gallery = tick() - galleryStart
        try button(manager, "updates.check").performClick(nil)
        manager.close()
        XCTAssertEqual(calls, 1)
        let cancelStart = tick()
        try button(w, "updates.cancel_check").performClick(nil)
        try await wait { !updates.busy }
        let cancel = tick() - cancelStart
        slow = false
        updates.open(component: "bridge")
        try await wait { !updates.busy }
        XCTAssertTrue(try button(w, "updates.upgrade").isEnabled)
        XCTAssertEqual(calls, 2)
        w.close()
        let hotStart = tick()
        updates.open(component: "bridge")
        XCTAssertFalse(updates.busy)
        XCTAssertEqual(calls, 2)
        let hot = tick() - hotStart
        w.close()
        clock.addTimeInterval(301)
        slow = true
        let cacheStart = tick()
        let restored = make(), window = restored.window!
        defer { window.close() }
        restored.open(component: "bridge")
        let upgrade = try button(window, "updates.upgrade")
        XCTAssertFalse(upgrade.isHidden || upgrade.isEnabled)
        let cached = tick() - cacheStart
        print("OPEN_MS cold=\(first) gallery=\(gallery) cancel=\(cancel) hot=\(hot) restored=\(cached)")
        try await wait { calls == 3 }
        for lang in ["zh-CN","en"] {
            UiText.apply(lang)
            window.setContentSize(NSSize(width: 600, height: 570))
            if let output = ProcessInfo.processInfo.environment["MAC_UPDATE_PREVIEW"] {
                try MacTab5UIValidation.render(window.contentView!, to: URL(fileURLWithPath: output).appendingPathComponent("slow-\(lang).png"))
            }
        }
        UiText.apply("zh-CN")
        try button(window, "updates.cancel_check").performClick(nil)
        try await wait { !restored.busy }
        slow = false
        offline = true
        try button(window, "updates.check").performClick(nil)
        try await wait { !restored.busy }
        XCTAssertEqual(calls, 4)
        XCTAssertFalse(upgrade.isEnabled || upgrade.isHidden)
        XCTAssertEqual(downloads, 0)
        offline = false
        try button(window, "updates.check").performClick(nil)
        try await wait { !restored.busy }
        XCTAssertTrue(upgrade.isEnabled)
        slow = true
        try button(window, "updates.check").performClick(nil)
        try await wait { calls == 6 }
        XCTAssertTrue(upgrade.isEnabled)
        upgrade.performClick(nil)
        try await wait { downloads == 1 }
        XCTAssertTrue(restored.installing)
        XCTAssertFalse(try button(window, "updates.check").isEnabled)
        XCTAssertFalse(upgrade.isEnabled)
        try button(window, "updates.cancel").performClick(nil)
        try await wait { !restored.busy }
        XCTAssertEqual(downloads, 1)
    }
}

private final class CatalogFixtureProtocol: URLProtocol {
    override class func canInit(with request: URLRequest) -> Bool { true }
    override class func canonicalRequest(for request: URLRequest) -> URLRequest { request }
    override func startLoading() {
        let url = request.url!
        if url.path == "/slow" { return }
        let code = Int(url.lastPathComponent) ?? 200
        let http = HTTPURLResponse(url: url, statusCode: code, httpVersion: nil, headerFields: nil)!
        client?.urlProtocol(self, didReceive: http, cacheStoragePolicy: .notAllowed)
        client?.urlProtocol(self, didLoad: Data("123".utf8))
        client?.urlProtocol(self, didLoad: Data("456".utf8))
        client?.urlProtocolDidFinishLoading(self)
    }
    override func stopLoading() {}
}

extension MacUpdateCatalogTests {
    func testChunkLimitsCancellationAndBadHTTP() async throws {
        func read(_ path: String, limit: Int = 6) async throws -> Data {
            let config = URLSessionConfiguration.ephemeral
            config.protocolClasses = [CatalogFixtureProtocol.self]
            return try await MacCatalogRequest.read(URL(string: "https://api.github.com/" + path)!, maximum: limit, configuration: config)
        }
        let value = try await read("200")
        XCTAssertEqual(value, Data("123456".utf8))
        do { _ = try await read("200", limit: 5); XCTFail() } catch MacCatalogRequest.Failure.invalid {}
        do { _ = try await read("404"); XCTFail() } catch MacCatalogRequest.Failure.invalid {}
        do { _ = try await read("429"); XCTFail() } catch MacCatalogRequest.Failure.limited {}
        XCTAssertFalse(MacUpdateRedirects.allowed(URL(string: "https://github.com.example.org/a")!))
        let pending = Task { try await read("slow") }
        try await Task.sleep(nanoseconds: 50_000_000)
        pending.cancel()
        do { _ = try await pending.value; XCTFail() } catch is CancellationError {}
    }

    func testPublicReadOnlyWhenRequested() async throws {
        guard ProcessInfo.processInfo.environment["MAC_UPDATE_PUBLIC_CHECK"] == "1" else { return }
        let start = ProcessInfo.processInfo.systemUptime
        let result = try await MacUpdateCatalog.load(progress: { print("GITHUB_HISTORY page=\($0)") })
        print("GITHUB_CHECK seconds=\(ProcessInfo.processInfo.systemUptime-start) versions=\((result.releases.values.map(\.version) + result.galleries.values.map(\.version)).sorted())")
        XCTAssertEqual(result.releases.count, 3)
        XCTAssertEqual(result.galleries.count, 2)
    }
}
