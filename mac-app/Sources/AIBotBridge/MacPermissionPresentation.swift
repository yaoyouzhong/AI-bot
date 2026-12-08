import AppKit

// UI projections only; authorization enums, raw diagnostics and decisions are unchanged.
extension MacPermissionSetup.Step {
    var uiID:String { switch self {
    case .location:return "location"
    case .speech:return "speech"
    case .microphone:return "microphone"
    case .notifications:return "notifications"
    case .bluetooth:return "bluetooth"
    case .localNetwork:return "localnetwork"
    case .terminal:return "terminal"
    case .music:return "music"
    case .spotify:return "spotify"
    case .systemEvents:return "systemevents"
    case .accessibility:return "accessibility"
    } }
    var uiTitleKey:String { "permission.step."+uiID+".title" }
    var uiTitle:String { UiText.get(uiTitleKey) }
    var uiDetail:String { UiText.get("permission.step."+uiID+".detail") }
}
extension MacPermissionSetup.State {
    var uiCaption:String { switch self {
    case .unused:return UiText.get("permission.state.unused")
    case .conflictingCopy:return UiText.get("permission.state.conflictingcopy")
    case .checking:return UiText.get("permission.state.checking")
    case .request:return UiText.get("permission.state.request")
    case .settings:return UiText.get("permission.state.settings")
    case .allowed:return UiText.get("permission.state.allowed")
    case .lastCheckedAllowed:return UiText.get("permission.state.lastcheckedallowed")
    case .openApp:return UiText.get("permission.state.openapp")
    case .unavailable:return UiText.get("permission.state.unavailable")
    } }
}
