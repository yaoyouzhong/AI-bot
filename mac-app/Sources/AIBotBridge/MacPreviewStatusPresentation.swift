import AppKit

extension MacTab5ScreenPreview.Notice {
    func uiMessage(stale:Bool=false)->UiText.Value {
        let value:UiText.Value
        if code=="live",arguments.count==4 {
            let level=arguments[3] as? Int ?? 0
            let quality:Any=level>0 ? UiText.text(level==1 ? "preview.quality.standard":"preview.quality.small") : ""
            value=UiText.text("preview.status.live",arguments[0],arguments[1],arguments[2],quality)
        } else { value=UiText.Value(key:"preview.status."+code,arguments:arguments) }
        return stale ? UiText.text("preview.status.stale",value):value
    }
}
