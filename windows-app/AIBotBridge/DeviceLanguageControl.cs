namespace AIBotBridge;

internal sealed class DeviceLanguageControl : UserControl
{
    private readonly ComboBox _choice=new(){Name="device-display-language",DropDownStyle=ComboBoxStyle.DropDownList,Dock=DockStyle.Fill,Enabled=false};
    private readonly Label _receipt=new(){AutoSize=true,Dock=DockStyle.Fill,ForeColor=Color.DimGray,MaximumSize=new(330,0)};
    private readonly Func<Task<UsbDeviceInfo>> _read;
    private readonly Func<string,Task<UsbDeviceInfo>>? _write;
    private bool _busy;
    internal DeviceLanguageControl(Func<Task<UsbDeviceInfo>> read,Func<string,Task<UsbDeviceInfo>>? write)
    {
        _read=read;_write=write;AutoSize=true;Dock=DockStyle.Top;Margin=new(0,0,0,14);
        _choice.Items.AddRange(["简体中文","English"]);
        var layout=new TableLayoutPanel{AutoSize=true,Dock=DockStyle.Top,ColumnCount=3,RowCount=2,Margin=Padding.Empty};
        layout.ColumnStyles.Add(new(SizeType.AutoSize));layout.ColumnStyles.Add(new(SizeType.Percent,100));layout.ColumnStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.AutoSize));layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.Controls.Add(UiText.Localize(new Label{AutoSize=true,Anchor=AnchorStyles.Left,Margin=new(0,0,12,0)},"device_language.title"),0,0);
        layout.Controls.Add(_choice,1,0);
        var refresh=UiText.Localize(new Button{AutoSize=true},"device_language.read");refresh.Click+=async(_,_)=>await ReadAsync();SettingsWindow.StyleButton(refresh);layout.Controls.Add(refresh,2,0);
        _receipt.Margin=new(0,6,0,0);layout.Controls.Add(_receipt,0,1);layout.SetColumnSpan(_receipt,3);Controls.Add(layout);
        UiText.SetText(_receipt,"device_language.unknown");
        _choice.SelectionChangeCommitted+=async(_,_)=>await ChangeAsync();
        UiText.Bind(_choice,c=>c.AccessibleName=UiText.Get("device_language.title"),"accessibility");
    }
    internal void Observe(UsbDeviceInfo? info)
    {
        if(IsDisposed)return;
        var state=info is null ? null : DeviceDisplayLanguage.Observe(info);
        _choice.SelectedIndex=state is null ? -1 : state.Language=="en"?1:0;
        _choice.Enabled=!_busy&&_write is not null&&state is not null;
        UiText.SetText(_receipt,state is null?"device_language.unsupported":"device_language.independent");
    }
    private async Task ReadAsync()
    {
        if(_busy)return;_busy=true;_choice.Enabled=false;
        try{Observe(await _read());}
        catch(Exception ex) when(ex is IOException or TimeoutException or InvalidOperationException or HttpRequestException or TaskCanceledException or System.Text.Json.JsonException){Observe(null);UiText.SetText(_receipt,"device_language.read_failed");}
        finally{_busy=false;if(!IsDisposed)_choice.Enabled=_write is not null&&_choice.SelectedIndex>=0;}
    }
    private async Task ChangeAsync()
    {
        if(_busy||_write is null||_choice.SelectedIndex<0)return;
        var language=_choice.SelectedIndex==1?"en":"zh-CN";_busy=true;_choice.Enabled=false;
        try{var info=await _write(language);if(IsDisposed)return;Observe(info);UiText.SetText(_receipt,"device_language.saved");}
        catch(Exception ex) when(ex is IOException or TimeoutException or InvalidOperationException or HttpRequestException or TaskCanceledException or System.Text.Json.JsonException){
            // Read-only recovery after an uncertain response; never resend the setting.
            try{Observe(await _read());}catch(Exception readError) when(readError is IOException or TimeoutException or InvalidOperationException or HttpRequestException or TaskCanceledException or System.Text.Json.JsonException){Observe(null);}
            if(!IsDisposed)UiText.SetText(_receipt,"device_language.unconfirmed");
        }
        finally{_busy=false;if(!IsDisposed)_choice.Enabled=_choice.SelectedIndex>=0;}
    }
}
