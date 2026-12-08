namespace AIBotBridge;

internal static class PreviewStatusPresentation
{
    internal static UiText.Value Message(Tab5ScreenPreview.Notice notice,bool stale=false) {
        UiText.Value value;
        if(notice.Code=="live"&&notice.Arguments.Length==4) {
            object quality=notice.Arguments[3] is int level&&level>0?UiText.Message(level==1?"preview.quality.standard":"preview.quality.small"):"";
            value=UiText.Message("preview.status.live",notice.Arguments[0],notice.Arguments[1],notice.Arguments[2],quality);
        } else value=new UiText.Value("preview.status."+notice.Code,notice.Arguments);
        return stale?UiText.Message("preview.status.stale",value):value;
    }
}
