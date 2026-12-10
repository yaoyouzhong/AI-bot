namespace AIBotBridge;

// Native Forms and synthetic callbacks: never change the Windows startup registration.
internal static class BridgeUiSelfTest
{
    internal static void Run(string directory,bool settingsOnly=false,bool fieldOnly=false,bool englishField=false,bool statusOnly=false)
    {
        Directory.CreateDirectory(directory);Exception? failure=null;
        using var loop=new Form{ShowInTaskbar=false,StartPosition=FormStartPosition.Manual,Location=new(-30000,-30000),Size=new(1,1)};
        loop.Shown+=async(_,_)=>{try{if(statusOnly){StatusInitialization();await StatusRefreshAsync();StatusLayout();}else if(fieldOnly)await BridgeSettingsLayoutSelfTest.RunFieldAsync(directory,englishField?"en":"zh-CN");else{await StartupAsync();if(settingsOnly)await BridgeSettingsLayoutSelfTest.RunAsync(directory);else{StatusInitialization();StatusLayout();await StatusRefreshAsync();}}}catch(Exception ex){failure=ex;}finally{loop.Close();}};
        Application.Run(loop);if(failure is not null)throw new InvalidOperationException("Bridge UI validation failed",failure);
        Console.WriteLine(statusOnly?"BRIDGE_STATUS_UI_OK status layout, bilingual cells, real timer and reconnect success/failure":fieldOnly?"BRIDGE_SETTINGS_FIELD_UI_OK only added 1180x660 physical/synthetic175 layout, isolated callbacks":settingsOnly?"BRIDGE_SETTINGS_UI_OK startup idle/pending/reentry/verified enable/disable/failure/readback; bilingual normal/minimum/synthetic175 layouts; isolated callbacks only":"BRIDGE_UI_OK startup pending/reentry/reload/verified enable/disable/failure/readback; status default shows at least eight complete rows; minimum/scaled layouts and footer checked; synthetic settings only");

        async Task StartupAsync()
        {
            bool enabled=false,fail=false,mismatch=false;int writes=0;bool? requested=null;
            var gate=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var store=new DeviceRegistryStore(Path.Combine(directory,"devices.json"));store.Migrate(null,false,false);
            using var form=new DeviceCenterForm(store,_=>new(false,"离线","",""),(_,_)=>{},(_,_)=>Task.CompletedTask,()=>{},_=>{},_=>enabled,async target=>{
                writes++;requested=target;await gate.Task;if(fail)throw new IOException("演示：系统拒绝保存。");if(!mismatch)enabled=target;
            });
            Show(form);form.ShowPage("bridge-settings");Application.DoEvents();Save(form,"startup-off");
            foreach(var card in Descendants(form).OfType<DeviceActionButton>().Where(c=>c.Visible)){
                var viewport=card.Parent!.Parent!;Check(viewport.ClientRectangle.Contains(viewport.RectangleToClient(card.RectangleToScreen(card.ClientRectangle))),"Default bridge settings hide a settings card");
            }
            var control=(StartupSettingControl)form.Controls.Find("startup-setting",true).Single();
            var toggle=(CheckBox)form.Controls.Find("startup-toggle",true).Single();
            var state=(Label)form.Controls.Find("startup-state",true).Single();
            var feedback=(Label)form.Controls.Find("startup-feedback",true).Single();
            Check(!feedback.Visible,"Idle startup reserves an empty feedback row");
            Check(state.Text=="已关闭"&&!state.Visible&&!toggle.Checked,"Initial startup state/action are unclear");
            toggle.AccessibilityObject.DoDefaultAction();Application.DoEvents();
            Check(!feedback.Visible,"Pending startup reserves an empty feedback row");
            Check(requested==true&&writes==1&&!toggle.Enabled&&toggle.Checked&&state.Visible&&state.Text=="正在开启…","No immediate pending feedback");
            await control.ChangeAsync();Check(writes==1,"Repeated click changed startup while pending");
            form.Reload();Application.DoEvents();Check(ReferenceEquals(control,form.Controls.Find("startup-setting",true).Single())&&!toggle.Enabled,"Reload lost the pending startup action");
            Save(form,"startup-pending");gate.SetResult();
            var deadline=DateTime.UtcNow.AddSeconds(5);while(!toggle.Enabled){if(DateTime.UtcNow>deadline)throw new TimeoutException("Startup acknowledgement timed out");await Task.Delay(10);}
            Check(enabled&&state.Text=="已开启"&&!state.Visible&&toggle.Checked&&feedback.Text.StartsWith("已开启"),"Enable did not acknowledge its verified result");Save(form,"startup-on");
            await control.ChangeAsync();Check(requested==false&&!enabled&&feedback.Text.StartsWith("已关闭"),"Disable did not use an explicit target/acknowledgement");Save(form,"startup-disabled");
            fail=true;await control.ChangeAsync();Check(!enabled&&!toggle.Checked&&state.Text=="已关闭"&&toggle.Enabled&&feedback.Text.StartsWith("未能开启"),"Failure appeared successful or left the checkbox stuck");Save(form,"startup-error");
            fail=false;mismatch=true;await control.ChangeAsync();Check(!enabled&&feedback.Text.Contains("未生效"),"Unchanged system state appeared successful");
            enabled=true;control.RefreshState();Check(state.Text=="已开启"&&toggle.Checked&&feedback.Text=="","External state was not refreshed or retained a stale acknowledgement");
            foreach(float scale in new[]{1.5f,2f}){form.Scale(new SizeF(scale/(scale==2?1.5f:1f),scale/(scale==2?1.5f:1f)));form.Size=form.MinimumSize;Application.DoEvents();Save(form,$"startup-on-{scale:0.0}-minimum");}
            form.Close();
        }

        void StatusInitialization()
        {
            string original=UiText.Language;
            try{
                foreach(string locale in new[]{"zh-CN","en"}){
                    UiText.Apply(locale);
                    var view=new BridgeStatusView([],[],0,null);
                    using var form=new BridgeStatusForm(()=>view);
                    var content=(TableLayoutPanel)form.Controls.Find("status-content",true).Single();
                    var error=(Label)form.Controls.Find("status-error",true).Single();
                    var health=(Label)form.Controls.Find("status-health",true).Single();
                    Check(!form.Visible&&content.RowStyles[5].Height==0&&content.RowStyles[7].Height==0,"Status constructor reserved empty optional rows");
                    // The immediate UiText binding also runs before the form's
                    // first layout; exercise language and geometry while hidden.
                    UiText.Apply(locale=="en"?"zh-CN":"en");UiText.Apply(locale);
                    form.Size=form.MinimumSize;
                    Show(form);
                    Check(!error.Visible&&!health.Visible&&content.RowStyles[5].Height==0&&content.RowStyles[7].Height==0,"Empty status rows became visible");
                    view=view with{Error="Fixture capture error with a longer message to measure."};
                    form.RefreshStatus();Application.DoEvents();
                    Check(error.Visible&&error.Height>0&&content.RowStyles[5].Height>=error.GetPreferredSize(new Size(error.Width,0)).Height+error.Margin.Vertical,"Visible error row was not measured");
                    view=view with{Devices=[new("Fixture","在线","USB","v1","fixture",true,new ConnectionObservation(DateTimeOffset.Now,null,"",0,0),Advice:ConnectionAdvice.Healthy)],Enabled=1};
                    form.RefreshStatus();
                    var devices=(DataGridView)form.Controls.Find("status-devices",true).Single();
                    devices.CurrentCell=devices[0,0];Application.DoEvents();
                    Check(health.Visible&&health.Height>0&&content.RowStyles[7].Height>=health.GetPreferredSize(new Size(health.Width,0)).Height+health.Margin.Vertical,"Visible health row was not measured");
                    // Both labels had local Visible=true; clearing while the
                    // parent is hidden must not leave an invisible-state trap.
                    form.Hide();
                    view=new BridgeStatusView([],[],0,null);
                    form.RefreshStatus();UiText.Apply(locale);Application.DoEvents();
                    form.Show();Application.DoEvents();
                    Check(!error.Visible&&!health.Visible&&content.RowStyles[5].Height==0&&content.RowStyles[7].Height==0,"Cleared hidden rows retained space/visibility on reopen");
                    form.Close();Application.DoEvents();
                }
            }finally{UiText.Apply(original);}
            Console.WriteLine("STATUS_INITIALIZATION_OK both languages constructor/hidden rows/show/reopen/close");
        }

        async Task StatusRefreshAsync()
        {
            int captures=0,actions=0;string? calledId=null;var gate=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            var health=new ConnectionObservation(DateTimeOffset.Now,null,"",0,0);
            var view=new BridgeStatusView([new("Device A","在线","USB","v1","a",true,health,HostWriteOnly:true,Advice:ConnectionAdvice.Healthy),
                    new("Device B","在线","Wi-Fi","v2","b",true,health,Advice:ConnectionAdvice.Healthy),
                    new("Device C","连接异常","USB","v3","c",false),new("Device D","已停用","—","—","d",false)],
                Enumerable.Range(0,12).Select(i=>new BridgeDataStatus("Source "+i,i==10?"旧缓存":i==11?"暂无数据":i==9?"未启用":"数据可用","10-08 14:23:21")).ToArray(),2,null);
            using var form=new BridgeStatusForm(()=>{captures++;return view;},async id=>{actions++;calledId=id;await gate.Task;},_=>actions++);
            Show(form);form.Size=form.MinimumSize;Application.DoEvents();
            var reconnect=(Button)form.Controls.Find("status-reconnect",true).Single();
            var export=(Button)form.Controls.Find("status-export",true).Single();
            var viewport=(Panel)form.Controls.Find("status-viewport",true).Single();
            var devices=(DataGridView)form.Controls.Find("status-devices",true).Single();
            var data=(DataGridView)form.Controls.Find("status-data",true).Single();
            devices.CurrentCell=devices[0,1];viewport.AutoScrollPosition=new Point(0,viewport.VerticalScroll.Maximum);form.ActiveControl=export;Application.DoEvents();
            foreach(var grid in new[]{devices,data})foreach(DataGridViewRow row in grid.Rows) {
                var cell=row.Cells[1];Check(cell.Style.ForeColor==cell.Style.SelectionForeColor,"Status colour changed with row selection");
            }
            Check(data[1,10].Style.ForeColor==Color.FromArgb(146,88,0),"Cached data warning lacks readable dark amber");
            Check(devices[1,0].Style.ForeColor==data[1,0].Style.ForeColor&&data[1,10].Style.ForeColor!=data[1,0].Style.ForeColor&&data[1,11].Style.ForeColor!=data[1,0].Style.ForeColor,"Status categories lost semantic colour");
            var updated=form.Controls.Find("status-updated",true).Single();
            var note=form.Controls.Find("status-health",true).Single();
            string language=UiText.Language;
            try {
                foreach(string locale in new[]{"zh-CN","en"}){
                    UiText.Apply(locale);
                    Check(data[1,10].ToolTipText==UiText.Get("service_status.cached_tip"),"Cached status tooltip did not relabel");
                    Check((string)devices[1,0].Value==UiText.Get("device_status.online")&&(string)devices[1,2].Value==UiText.Get("device_status.connection_error")&&(string)devices[1,3].Value==UiText.Get("devices.disabled_state"),"Device status cells did not relabel");
                    Check((string)data[1,0].Value==UiText.Get("service_status.data_available")&&(string)data[1,9].Value==UiText.Get("service_status.data_disabled")&&(string)data[1,10].Value==UiText.Get("service_status.data_cached")&&(string)data[1,11].Value==UiText.Get("service_status.data_empty"),"Data status cells did not relabel");
                    Check(data[1,10].Style.ForeColor==Color.FromArgb(146,88,0)&&devices[1,2].Style.ForeColor==devices[1,2].Style.SelectionForeColor,"Relabeling changed warning semantics");
                    Check(updated.Text.Contains(UiText.Format("service_status.times_communication","00:00:00",health.LastCommunication!.Value.ToString("HH:mm:ss")).Split(" · ")[1])&&
                        note.Text==UiText.Format("service_status.counts",0,0)+" · "+UiText.Get("service_status.healthy_short")&&!note.Text.Contains('\n'),"Compact normal status receipt is incomplete");
                }
            }finally{UiText.Apply(language);}
            devices.CurrentCell=devices[0,0];Check(updated.Text.Contains(UiText.Get("service_status.times_sent").Split("{1}")[0].Split("{0}")[1]),"Write-only connection lost last-sent wording");
            devices.CurrentCell=devices[0,1];viewport.AutoScrollPosition=new Point(0,viewport.VerticalScroll.Maximum);form.ActiveControl=export;Application.DoEvents();
            var pos=viewport.AutoScrollPosition;var bounds=export.Bounds;var handle=export.Handle;
            int first=data.FirstDisplayedScrollingRowIndex;int changes=0;
            reconnect.EnabledChanged+=(_,_)=>changes++;
            int before=captures;
            // Exercise the actual 2s timer and allow two ticks without user actions.
            long deadline=Environment.TickCount64+6500;
            while(captures<before+2&&Environment.TickCount64<deadline)await Task.Delay(25);
            Check(captures>=before+2,"Status timer did not run twice");
            Check(export.Handle==handle&&export.Bounds==bounds&&form.ActiveControl==export&&viewport.AutoScrollPosition==pos&&data.FirstDisplayedScrollingRowIndex==first&&devices.CurrentCell?.RowIndex==1&&changes==0&&actions==0,"Idle status refresh disturbed controls, focus, selection, or scroll");
            view=view with {Data=view.Data.Select((row,i)=>i==0?row with {Updated="10-08 14:23:23"}:row).ToArray()};
            form.RefreshStatus();Application.DoEvents();
            Check((string)data[2,0].Value=="10-08 14:23:23"&&viewport.AutoScrollPosition==pos&&form.ActiveControl==export,"Changed row was not updated or scroll/focus moved");
            reconnect.PerformClick();Check(actions==1&&calledId=="b"&&!reconnect.Enabled,"Reconnect click did not disable while pending");
            form.RefreshStatus();Check(!reconnect.Enabled&&actions==1,"Status timer disturbed pending action");
            gate.SetResult();deadline=Environment.TickCount64+4000;
            while(!reconnect.Enabled&&Environment.TickCount64<deadline)await Task.Delay(20);
            Check(reconnect.Enabled&&actions==1,"Reconnect did not recover after completion");
            Console.WriteLine("STATUS_RECONNECT_SUCCESS_OK actual UI loop");
            gate=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            reconnect.PerformClick();Check(actions==2&&!reconnect.Enabled,"Second reconnect was not pending");
            devices.CurrentCell=devices[0,0];Check(!reconnect.Enabled,"Switching selection enabled pending action");
            gate.SetException(new InvalidOperationException("Fixture reconnect failed"));
            deadline=Environment.TickCount64+4000;
            while(!reconnect.Enabled&&Environment.TickCount64<deadline)await Task.Delay(20);
            Check(reconnect.Enabled&&actions==2&&devices.CurrentCell?.RowIndex==0,"Failed reconnect did not restore current device availability");
            Console.WriteLine("STATUS_RECONNECT_FAILURE_OK selected alternate device while pending");
            devices.CurrentCell=devices[0,1];
            view=view with{Devices=view.Devices.Select(row=>row.Id=="b"?row with{Enabled=false}:row).ToArray(),Enabled=1};
            form.RefreshStatus();Check(!reconnect.Enabled,"Actual selected device availability did not refresh");
            view=view with{Devices=view.Devices.Select(row=>row.Id=="b"?row with{Health=health with{LastDisconnected=DateTimeOffset.Now,Reason="Fixture failure"},Advice="保留异常处理建议。"}:row).ToArray()};
            form.RefreshStatus();Check(note.Text.Contains("Fixture failure")&&note.Text.Contains("保留异常处理建议。"),"Compact receipt hid disconnect reason or advice");
            devices.CurrentCell=devices[0,0];
            Check(!note.Text.Contains("Fixture failure"),"Selected device receipt retained previous warning until next tick");
            devices.CurrentCell=devices[0,1];
            Check(note.Text.Contains("Fixture failure")&&note.Text.Contains("保留异常处理建议。"),"Selected device warning was delayed");
            await Task.Delay(100);viewport.AutoScrollPosition=new Point(0,viewport.VerticalScroll.Maximum);await Task.Delay(100);
            Check(note.Height>=note.GetPreferredSize(new Size(note.Width,0)).Height&&note.Height>0&&viewport.ClientRectangle.Contains(viewport.RectangleToClient(note.RectangleToScreen(note.ClientRectangle))),"Minimum status viewport clips the warning even at scroll bottom");
            Save(form,"status-warning-minimum-bottom");
            Console.WriteLine($"STATUS_MINIMUM_WARNING_OK outer={form.Size} note={note.Height} viewport={viewport.ClientSize} extent={viewport.AutoScrollMinSize} scroll={viewport.AutoScrollPosition}");
            form.Close();Console.WriteLine("STATUS_REFRESH_STABLE_OK timer2 changed row focus scroll controls pending action and availability");
        }

        void StatusLayout()
        {
            string[] sources=["天气","股票","Codex 额度","Claude 额度","通义千问 额度","Kimi 额度","MiniMax 额度","DeepSeek 额度","智谱 额度","阶跃星辰 额度","百度 额度","小米 额度"];
            var health=new ConnectionObservation(DateTimeOffset.Now,null,"",0,0);
            BridgeDeviceStatus[] devices=[new("M5Stack TAB5","在线","Wi-Fi","0.2.150-ui",Enabled:true,Health:health,Advice:ConnectionAdvice.For(true,new(false,"离线","","",Wifi:"已联网 · 桥接未通"))),new("ESP8266 小屏","在线","USB","0.5.0",Enabled:true,Health:health,Advice:ConnectionAdvice.For(true,new(false,"离线","","",Wifi:"已联网 · 桥接未通")))];
            foreach(float scale in new[]{1f,1.5f,2f})foreach(int count in new[]{0,2,8}){
                var view=new BridgeStatusView(Enumerable.Range(0,count).Select(i=>devices[i%2] with{Name=i<2?devices[i].Name:$"演示设备 {i+1}"}).ToArray(),sources.Select(s=>new BridgeDataStatus(s,"数据可用","10-08 14:23:21")).ToArray(),count,null);
                using var form=new BridgeStatusForm(()=>view);Show(form);if(scale!=1)form.Scale(new SizeF(scale,scale));form.RefreshStatus();Application.DoEvents();
                var data=(DataGridView)form.Controls.Find("status-data",true).Single();
                var viewport=(Panel)form.Controls.Find("status-viewport",true).Single();
                var content=(TableLayoutPanel)form.Controls.Find("status-content",true).Single();
                var normalSize=form.Size;
                CheckViewport("normal");
                Save(form,$"status-{count}-devices-{scale:0.0}");
                Check(data.DisplayedRowCount(false)>=8,$"Default status window shows only {data.DisplayedRowCount(false)} whole rows at scale {scale}, devices {count}");
                form.Size=form.MinimumSize;form.RefreshStatus();Application.DoEvents();
                CheckViewport("minimum");
                Save(form,$"status-{count}-devices-{scale:0.0}-minimum");CheckViewport("minimum-after-scroll");Check(data.DisplayedRowCount(false)>=3,$"Minimum status window shows {data.DisplayedRowCount(false)} rows at scale {scale}, devices {count}");
                if(count==2){
                    // Repeat the exact resize while the previous Save has
                    // scrolled to the bottom. Both directions must reflow.
                    form.Size=normalSize;form.RefreshStatus();Application.DoEvents();CheckViewport("return");
                    form.Size=form.MinimumSize;form.RefreshStatus();Application.DoEvents();CheckViewport("minimum-again");
                    Save(form,$"status-{count}-devices-{scale:0.0}-minimum-again");CheckViewport("minimum-again-after-scroll");
                }
                form.Close();
                void CheckViewport(string state){
                    Check(!viewport.HorizontalScroll.Visible&&content.Width<=viewport.ClientSize.Width,
                        $"Status outer horizontal scroll {state} scale={scale} devices={count} root={content.Bounds} client={viewport.ClientSize} extent={viewport.AutoScrollMinSize} display={viewport.DisplayRectangle}");
                    Console.WriteLine($"STATUS_RESIZE_GEOMETRY_OK {state} scale={scale} devices={count} client={viewport.ClientSize} root={content.Bounds} extent={viewport.AutoScrollMinSize} vertical={viewport.VerticalScroll.Visible}");
                }
            }
        }
        void Save(Form form,string name)
        {
            using var bitmap=new Bitmap(form.Width,form.Height);form.DrawToBitmap(bitmap,new(Point.Empty,form.Size));bitmap.Save(Path.Combine(directory,name+".png"));
            // Other Device Center cards deliberately scroll; the complete startup row must remain visible.
            Control scope=form.Controls.Find("startup-setting",true).SingleOrDefault()??form;
            foreach(var control in Descendants(scope).Append(scope).Where(c=>c.Visible&&c is Button or CheckBox or Label or StartupSettingControl)){
                // Status now has an explicit scrolling viewport. Validate each footer/label
                // through that actual route rather than requiring an unbounded minimum window.
                if(form is BridgeStatusForm) {
                    for(Control? parent=control.Parent;parent is not null;parent=parent.Parent)
                        if(parent is ScrollableControl {AutoScroll:true} scroll){
                            // WinForms may only partially scroll a nested auto-sized label.
                            // At the bottom use the actual scroll extent, not label focus.
                            if(control.Name=="status-health"){scroll.AutoScrollPosition=new Point(0,scroll.VerticalScroll.Maximum);Check(control.Height>0&&control.Height>=control.GetPreferredSize(new Size(control.Width,0)).Height,"Status warning height is not measurable");}
                            else scroll.ScrollControlIntoView(control);
                        }
                    Application.DoEvents();
                }
                var bounds=control.RectangleToScreen(control.ClientRectangle);
                for(Control? parent=control.Parent;parent is not null;parent=parent.Parent){var clip=parent.RectangleToScreen(parent.ClientRectangle);clip.Inflate(2,2);Check(clip.Contains(bounds),$"Clipped {control.Text} {bounds} by {clip} in {name}");}
            }
        }
    }
    private static void Show(Form form){form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;form.Location=new(-30000,-30000);form.Show();Application.DoEvents();}
    private static IEnumerable<Control> Descendants(Control parent){foreach(Control child in parent.Controls){yield return child;foreach(var nested in Descendants(child))yield return nested;}}
    private static void Check(bool ok,string message){if(!ok)throw new InvalidOperationException(message);}
}
