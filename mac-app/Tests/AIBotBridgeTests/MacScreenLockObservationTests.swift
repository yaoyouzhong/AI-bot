import XCTest
@testable import AIBotBridge

final class MacScreenLockObservationTests: XCTestCase {
    func testColdStartRequiresLiveDesktopAndNeverCreatesAnUnlockNotification() {
        let o = MacScreenLockObservation()
        for hint: Bool? in [nil,false] {
            XCTAssertEqual(o.interactionState(console:{true},hint:{hint},verifyDesktop:{false}), .unknown)
            XCTAssertEqual(o.interactionState(console:{true},hint:{hint},verifyDesktop:{true}), .available)
            XCTAssertNil(o.value(onConsole:true))
            XCTAssertNil(MacScreenLockObservation.credentialState(focus:false, observed:o.value(onConsole:true)))
        }
        XCTAssertEqual(o.interactionState(console:{false},hint:{nil},verifyDesktop:{true}), .unknown)
        XCTAssertEqual(o.interactionState(console:{true},hint:{true},verifyDesktop:{true}), .locked)
        var console = true
        XCTAssertEqual(o.interactionState(console:{console},hint:{nil},verifyDesktop:{
            console = false; return true
        }), .unknown)
    }

    func testInteractionRejectsLockOrSessionChangesDuringInspection() {
        let o = MacScreenLockObservation()
        func check() -> MacScreenLockObservation.InteractionState {
            o.interactionState(console:{true},hint:{nil},verifyDesktop:{true})
        }
        XCTAssertEqual(o.interactionState(console:{true},hint:{nil},verifyDesktop:{
            o.receive(.locked,onConsole:true); return true
        }), .locked)
        XCTAssertEqual(check(), .locked)
        o.receive(.unlocked,onConsole:true)
        XCTAssertEqual(check(), .available)
        XCTAssertEqual(o.interactionState(console:{true},hint:{true},verifyDesktop:{true}), .locked)
        o.receive(.invalidate,onConsole:false)
        XCTAssertEqual(check(), .unknown)
        o.receive(.unlocked,onConsole:true)
        XCTAssertEqual(check(), .available)
        let other = MacScreenLockObservation()
        XCTAssertEqual(other.interactionState(console:{true},hint:{nil},verifyDesktop:{
            other.receive(.invalidate,onConsole:false); return true
        }), .unknown)
    }

    func testSessionChangesInvalidateUnlockedEvidenceButRetainObservedLock() {
        let observation = MacScreenLockObservation()
        XCTAssertNil(observation.value(onConsole: true))
        observation.receive(.locked, onConsole: true)
        XCTAssertEqual(observation.value(onConsole: true), true)
        observation.receive(.unlocked, onConsole: true)
        XCTAssertEqual(observation.value(onConsole: true), false)
        observation.receive(.invalidate, onConsole: true)
        XCTAssertNil(observation.value(onConsole: true))
        observation.receive(.locked, onConsole: false)
        XCTAssertNil(observation.value(onConsole: true))
        observation.receive(.locked, onConsole: true)
        XCTAssertNil(observation.value(onConsole: false))
        XCTAssertEqual(observation.value(onConsole: true), true)
        observation.receive(.invalidate, onConsole: false)
        XCTAssertEqual(observation.value(onConsole: true), true)
        observation.receive(.unlocked, onConsole: true)
        XCTAssertEqual(observation.value(onConsole: true), false)
    }
    func testDisplayObservationCannotEnableCredentialPreparation() {
        let suite = "MacScreenLockObservationTests-" + UUID().uuidString
        let defaults = UserDefaults(suiteName: suite)!
        defer { defaults.removePersistentDomain(forName: suite) }
        defaults.set(true, forKey: MacTab5Computer.enabledKey)
        let computer = MacTab5Computer(defaults: defaults, backend: .init(read: { ["locked": true] }, perform: { _, _, _ in true }))
        let state = computer.handle(["op": "status"])
        XCTAssertEqual(state.body["locked"] as? Bool, true)
        XCTAssertEqual(state.body["oneClickUnlock"] as? Bool, false)
        let preparation = computer.handle(["op": "lock-screen"])
        XCTAssertTrue(preparation.body["locked"] is NSNull)
        XCTAssertTrue(preparation.body["displayState"] is NSNull)
        XCTAssertTrue(preparation.body["lockScreenCover"] is NSNull)
    }
}
