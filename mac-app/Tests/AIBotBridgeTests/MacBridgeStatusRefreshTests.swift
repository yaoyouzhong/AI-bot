import AppKit
import XCTest
@testable import AIBotBridge

final class MacBridgeStatusRefreshTests: XCTestCase {
    @MainActor func testTimerKeepsFooterFocusSelectionAndPendingReconnect() async throws {
        _ = NSApplication.shared
        let original = UiText.language
        defer { UiText.apply(original) }
        UiText.apply("en")
        func descendants(_ view: NSView) -> [NSView] { [view] + view.subviews.flatMap(descendants) }
        func device(_ kind: String, _ enabled: Bool) -> MacBridgeStatusView.Device {
            .init(kind:kind,name:kind,enabled:enabled,state:"Online",transport:"USB",firmware:"1",detail:"Fixture")
        }
        var captures=0, actions=0
        var completion: ((Result<Void,Error>) -> Void)?
        var value=MacBridgeStatusView(devices:[device("esp8266",true),device("tab5",true)],
            data:(0..<12).map { ["Source \($0)","Available","12:34:56"] },listener:"Fixture")
        let controller=MacBridgeStatusWindow(capture:{ captures += 1; return value },
            reconnect:{ _,done in actions += 1; completion=done })
        let window=try XCTUnwrap(controller.window), content=try XCTUnwrap(window.contentView)
        defer { window.close() }
        window.setFrameOrigin(NSPoint(x:-20000,y:-20000));window.orderFront(nil)
        content.layoutSubtreeIfNeeded()
        let tables=descendants(content).compactMap { $0 as? MacSettingsTable }
        XCTAssertEqual(tables.count,2)
        let devices=tables[0], data=tables[1]
        content.layoutSubtreeIfNeeded()
        // In actual AppKit coordinates the first data row must not overlap the header.
        if let header=data.table.headerView {
            let first=data.table.convert(data.table.rect(ofRow:0),to:nil)
            let headerRect=header.convert(header.bounds,to:nil)
            XCTAssertLessThanOrEqual(first.intersection(headerRect).height, 1)
        }
        devices.select(1)
        let buttons=descendants(content).compactMap { $0 as? MacSettingsButton }
        let reconnect=try XCTUnwrap(buttons.first { $0.title==UiText.get("service_status.reconnect") })
        let export=try XCTUnwrap(buttons.first { $0.title==UiText.get("service_status.export") })
        _ = window.makeFirstResponder(export)
        let responder=window.firstResponder, bounds=export.frame, position=data.contentView.bounds.origin, before=captures
        for _ in 0..<70 {
            if captures>=before+2 { break }
            try await Task.sleep(nanoseconds:100_000_000)
        }
        XCTAssertGreaterThanOrEqual(captures,before+2)
        XCTAssertTrue(window.firstResponder === responder)
        XCTAssertEqual(export.frame,bounds)
        XCTAssertEqual(data.contentView.bounds.origin,position)
        XCTAssertEqual(devices.selectedRow,1)
        XCTAssertEqual(actions,0)
        value.data[0][2]="12:35:00";controller.refresh()
        XCTAssertEqual(data.rows[0][2],"12:35:00")
        content.layoutSubtreeIfNeeded()
        if let header=data.table.headerView {
            let first=data.table.convert(data.table.rect(ofRow:0),to:nil)
            XCTAssertLessThanOrEqual(first.intersection(header.convert(header.bounds,to:nil)).height,1)
        }
        XCTAssertEqual(devices.selectedRow,1)
        XCTAssertTrue(window.firstResponder === responder)
        reconnect.performClick(nil)
        XCTAssertEqual(actions,1);XCTAssertFalse(reconnect.isEnabled)
        controller.refresh();XCTAssertFalse(reconnect.isEnabled)
        completion?(.success(()))
        for _ in 0..<30 {
            if reconnect.isEnabled { break }
            try await Task.sleep(nanoseconds:30_000_000)
        }
        XCTAssertTrue(reconnect.isEnabled)
        value.devices=[device("tab5",false),device("esp8266",true)];controller.refresh()
        XCTAssertEqual(devices.selectedRow,0)
        XCTAssertFalse(reconnect.isEnabled)
    }
}
