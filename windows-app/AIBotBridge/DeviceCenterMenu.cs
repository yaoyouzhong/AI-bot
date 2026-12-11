namespace AIBotBridge;

internal static class DeviceCenterMenu
{
    internal static ContextMenuStrip Build(DeviceRegistry registry,Action<string,string> deviceAction,Action<string> common) {
        var menu=new ContextMenuStrip{ShowImageMargin=false,ShowItemToolTips=false};
        void Dispatch(Action action){if(!menu.IsHandleCreated){action();return;}menu.Close(ToolStripDropDownCloseReason.ItemClicked);menu.BeginInvoke(()=>{if(!menu.IsDisposed)action();});}
        ToolStripMenuItem Entry(string label,string key,Action action){var item=new ToolStripMenuItem(label){Name=key};item.Click+=(_,_)=>Dispatch(action);return item;}
        ToolStripMenuItem EntryKey(string labelKey,string key,Action action){var item=Entry(UiText.Get(labelKey),key,action);UiText.Bind(item,entry=>entry.Text=UiText.Get(labelKey));return item;}
        menu.Items.Add(EntryKey("nav.device_center","devices",()=>common("devices")));
        var previews=registry.Devices.Where(d=>d.Enabled).OrderBy(d=>d.Kind).ToArray();
        if(previews.Length==1)menu.Items.Add(EntryKey("preview.title","mirror",()=>deviceAction(previews[0].Id,"mirror")));
        else if(previews.Length>1) {
            var preview=new ToolStripMenuItem(UiText.Get("preview.title")){Name="mirror"};
            UiText.Bind(preview,item=>item.Text=UiText.Get("preview.title"));
            ((ToolStripDropDownMenu)preview.DropDown).ShowImageMargin=false;
            foreach(var device in previews)preview.DropDownItems.Add(Entry(device.Name.Replace("&","&&"),"preview:"+device.Id,()=>deviceAction(device.Id,"mirror")));
            menu.Items.Add(preview);
        }
        if(registry.Devices.Length>0)menu.Items.Add(new ToolStripSeparator());
        foreach(var device in registry.Devices.OrderBy(d=>d.Kind)) {
            string name=device.Name.Length>24?device.Name[..23]+"…":device.Name;
            var group=new ToolStripMenuItem(name.Replace("&","&&")+(device.Enabled?"":UiText.Get("desktop.disabled"))){Name="device:"+device.Id,Enabled=device.Enabled,AutoToolTip=false};
            UiText.Bind(group,item=>item.Text=name.Replace("&","&&")+(device.Enabled?"":UiText.Get("desktop.disabled")));
            ((ToolStripDropDownMenu)group.DropDown).ShowImageMargin=false;
            (string Key,string Label)[] actions=device.Kind==HardwareKind.Esp8266
                ?[("cycle",UiText.Get("desktop.display_settings")),("appearance",UiText.Get("desktop.appearance")),("data",UiText.Get("desktop.data_settings")),("legacy-settings",UiText.Get("desktop.connection_settings"))]
                :[("gallery-browser",UiText.Get("desktop.screensaver_gallery")),("voice",UiText.Get("desktop.voice_settings")),("birthday-settings",UiText.Get("desktop.calendar_and_birthdays")),("computer-control",UiText.Get("desktop.computer_control")),("data",UiText.Get("desktop.data_settings")),("tab5",UiText.Get("desktop.connection_settings"))];
            foreach(var (key,label) in actions)group.DropDownItems.Add(EntryKey(key switch{"cycle"=>"desktop.display_settings","appearance"=>"desktop.appearance","data"=>"desktop.data_settings","legacy-settings"=>"desktop.connection_settings","gallery-browser"=>"desktop.screensaver_gallery","voice"=>"desktop.voice_settings","birthday-settings"=>"desktop.calendar_and_birthdays","computer-control"=>"desktop.computer_control","tab5"=>"desktop.connection_settings",_=>"desktop.data_settings"},key,()=>deviceAction(device.Id,key)));
            menu.Items.Add(group);
        }
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add(EntryKey("antigravity.session.title","antigravity-session",()=>common("antigravity-session")));
        menu.Items.Add(EntryKey("common.quit","exit",()=>common("exit")));
        return menu;
    }
}
