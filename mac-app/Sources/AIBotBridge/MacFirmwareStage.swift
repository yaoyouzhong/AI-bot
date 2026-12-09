import Foundation

/// Local UI metadata; never serialized or used to choose a device action.
struct MacFirmwareStage {
    let code: String
    var arguments: [Any] = []
    var presentation: UiText.Value {
        UiText.Value(key: "flash.stage." + code, arguments: arguments.map { value -> Any in if let stage=value as? MacFirmwareStage { return stage.presentation };return value })
    }
}
