import Foundation

// In-process only. The caller must supply a live local authorization check.
// No listener, Apple Events, shell, arbitrary touch or fallback to a second USB owner.
enum MacTab5ResidentCheck {
    enum Denial: String, Error {
        case local_identity, local_lock, local_state_unknown, host_unverified, usb_inactive, stale_ack
        case page_missing, wrong_page, device_mismatch, busy, target_changed
    }
    static func page(_ root: [String:Any], owner: String) -> Result<Int, Denial> {
        guard MacTab5Protocol.isBoolean(root["usbHostAuthenticated"]),
              root["usbHostAuthenticated"] as? Bool == true,
              root["currentHostId"] as? String == owner else { return .failure(.host_unverified) }
        guard let p = MacTab5Protocol.integer(root["uiPage"]) else { return .failure(.page_missing) }
        guard p == 0 || p == 1 else { return .failure(.wrong_page) }
        guard let diag = root["galleryDiag"] as? String,
              diag.split(separator:",", maxSplits:2, omittingEmptySubsequences:false).dropFirst().first == "0"
        else { return .failure(.busy) }
        return .success(Int(p))
    }
    struct Link {
        let pair: MacTab5Pairing
        let generation: Int
        let page: Int
    }
    struct Step {
        let target: String
        let from, to: Int
        let before, after: Bool
        let provider: Int?
        init(_ operation: String) throws {
            switch operation {
            case "nav.quota": target=operation; from=0; to=1; before=false; after=false; provider=1
            case "quota.open": target=operation; from=1; to=1; before=false; after=true; provider=nil
            case "quota.close": target=operation; from=1; to=1; before=true; after=false; provider=nil
            default:
                let prefix="quota.select."
                guard operation.hasPrefix(prefix), let id=Int(operation.dropFirst(prefix.count)),
                      (0..<12).contains(id), operation==prefix+String(id) else {throw MacTab5Error.invalidPacket}
                target="quota.select"; from=1; to=1; before=true; after=false; provider=id
            }
        }
    }
    static func run(_ operation:String, device:String, control:MacTab5UIAutomation,
                    live:() throws -> Link?) async throws -> MacTab5UIAutomation.Result {
        let step: Step?
        if operation=="inspect" { step=nil } else { step=try Step(operation) }
        guard let initial=try live(), initial.pair.confirmed, initial.pair.deviceId==device else {throw Denial.device_mismatch}
        guard step == nil || step?.from==initial.page else {throw Denial.wrong_page}
        func check(_ next:Int?) throws -> Int {
            try Task.checkCancellation()
            guard let link=try live(), link.pair==initial.pair, link.generation==initial.generation,
                  link.page==initial.page || link.page==next else {throw Denial.target_changed}
            return link.page
        }
        func round(_ action:Step?, ticket:String?) async throws -> MacTab5UIAutomation.Result {
            _ = try check(nil)
            let id=try control.beginCheck(owner:initial.pair, step:action, ticket:ticket)
            defer {control.cancelCheck(id)}
            let deadline=ProcessInfo.processInfo.systemUptime+5
            while ProcessInfo.processInfo.systemUptime<deadline {
                try await Task.sleep(nanoseconds:40_000_000)
                let page=try check(action?.to)
                guard let receipt=control.snapshot(), receipt.request==id, receipt.status != 1 else {continue}
                guard receipt.status==2, receipt.page==page else {throw MacTab5Error.unconfirmed}
                return receipt
            }
            throw MacTab5Error.timeout
        }
        let start=try await round(nil,ticket:nil)
        guard let step else {return start}
        guard start.page==step.from, start.open==step.before else {throw MacTab5Error.staleRevision}
        let result=try await round(step,ticket:start.request)
        guard result.page==step.to, result.open==step.after, result.provider==(step.provider ?? start.provider)
        else {throw MacTab5Error.unconfirmed}
        return result
    }
}
