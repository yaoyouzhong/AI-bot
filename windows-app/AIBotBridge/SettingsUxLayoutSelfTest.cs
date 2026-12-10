using System.Text.Json;

namespace AIBotBridge;

// The user-facing editor constructors with isolated fixture data, never a real
// device write, permission, launcher, installer, or account operation.
internal static class SettingsUxLayoutSelfTest
{
    internal static void Run(string directory,bool displayOnly=false)
    {
        Directory.CreateDirectory(directory);string original=UiText.Language;
        var records=new List<object>();int actions=0;
        var display=new Tab5DisplaySettings("12345678",75,35,false,-1,true,15,5,true,[1,1,1,1,1,1,1,1],[0,1,2,3,4,5,6,7]);
        try {
            if(displayOnly)ListContentHeightSelfTest.Run(display);
            foreach(string language in new[]{"zh-CN","en"}) {
                UiText.Apply(language);
                (string Name,Func<Form> Open)[] editors=[
                    ("computer",()=>new ComputerControlForm(new(Path.Combine(directory,"launchers.json")))),
                    ("tab5-display",()=>new Tab5DisplaySettingsForm((desired,_)=>{if(desired is not null)actions++;return Task.FromResult(display);})),
                    ("esp-display",()=>new CycleSettingsForm(()=>Task.FromResult(new UsbDeviceInfo("esp8266",1,"","auto",50,true,true,0,0,0)),_=>{actions++;return false;},_=>actions++)),
                    ("task-pins",()=>new Tab5TaskPinsForm(Enumerable.Range(0,18).Select(i=>new Tab5CodexTask("fixture-"+i,"Fixture task "+i+": 中英文说明和任务名称","Fixture",i)).ToArray()))];
                foreach(var editor in editors.Where(e=>!displayOnly||e.Name is "tab5-display" or "esp-display"))using(var form=editor.Open()) {
                    form.ShowInTaskbar=false;form.StartPosition=FormStartPosition.Manual;form.Location=new(-30000,-30000);form.Show();Settle();
                    int dpi=form.DeviceDpi;float scale=168f/dpi;
                    Capture("native-default",false);
                    var launcherDraft=editor.Name=="computer"?(TextBox)form.Controls.Find("launcher-name-0",true).Single():null;
                    string? originalName=launcherDraft?.Text;
                    if(launcherDraft is not null)launcherDraft.Text="Draft 保留";
                    if(Math.Abs(scale-1)>.0001f){
                        var fonts=All(form).Append(form).Select(c=>(Control:c,Font:c.Font)).ToArray();
                        form.AutoScaleMode=AutoScaleMode.None;form.Scale(new SizeF(scale,scale));
                        foreach(var (control,font) in fonts)control.Font=new Font(font.FontFamily,font.Size*scale,font.Style);
                    }
                    using var geometry=new BridgeSettingsLayoutSelfTest.OffscreenGeometry(form){ClampMinimumToMaximum=true};
                    bool narrowVisited=false;
                    foreach(var target in (displayOnly?new[]{new Size(1180,660),new Size(820,500),new Size(1180,660)}:new[]{new Size(1180,660),new Size(820,500)})) {
                        var actual=BridgeSettingsLayoutSelfTest.NativeClientSize(form);
                        var outer=new Size(target.Width+form.Width-actual.Width,target.Height+form.Height-actual.Height);
                        geometry.MaximumOuter=outer;geometry.Resize(outer);Settle();
                        Check(BridgeSettingsLayoutSelfTest.NativeClientSize(form)==target,"Actual native client does not match field fixture");
                        Capture(target.Width+"x"+target.Height+(displayOnly&&target.Width==1180&&narrowVisited?"-return":""),Math.Abs(scale-1)>.0001f);
                        if(displayOnly&&target.Width==820)narrowVisited=true;
                        if(launcherDraft is not null)Check(ReferenceEquals(launcherDraft,form.Controls.Find("launcher-name-0",true).Single())&&launcherDraft.Text=="Draft 保留","Responsive launcher layout replaced or lost the draft");
                    }
                    if(launcherDraft is not null)launcherDraft.Text=originalName!;
                    form.Close();

                    void Capture(string state,bool synthetic) {
                        var all=All(form).ToArray();var rotation=all.OfType<ListView>().SingleOrDefault();
                        var footer=all.OfType<Button>().Where(b=>b.Visible&&(b.Text==UiText.Get("common.save")||b.Text==UiText.Get("common.cancel")||b.Text==UiText.Get("common.close")||b.Text==UiText.Get("display.save_device")||b.Text==UiText.Get("display.read"))).ToArray();
                        Check(footer.Length>0&&footer.All(b=>Inside(form,b)),editor.Name+": bottom action clipped");
                        var viewport=all.OfType<Panel>().FirstOrDefault(p=>p.Name is "launcher-viewport" or "display-scroll" or "tab5-display-scroll");
                        if(viewport is not null){
                            Check(!viewport.HorizontalScroll.Visible,editor.Name+": horizontal form scrolling");
                            if(editor.Name=="computer"){
                                var last=all.Single(c=>c.Name=="launcher-remove-3");
                                if(state=="1180x660")Check(!viewport.VerticalScroll.Visible&&Inside(viewport,last),"Normal launcher window should show all four entries without scrolling");
                                viewport.ScrollControlIntoView(last);Settle();Check(Inside(viewport,last),"Last launcher remove not reachable");
                                var pin=all.Single(c=>c.Name=="pin-settings");Check(Inside(form,pin),"Unlock settings not reachable");
                            }else{
                                var list=all.OfType<ListView>().Single();
                                Check(!SettingsWindow.ListHorizontalScrollVisible(list)&&list.Columns[0].Width<=list.ClientSize.Width,editor.Name+": unnecessary inner horizontal scroll");
                                Check(list.Height>=SettingsWindow.ListContentHeight(list,list.Items.Count),editor.Name+": rotation rows are cramped");
                                viewport.AutoScrollPosition=new Point(0,viewport.VerticalScroll.Maximum);Settle();
                                var last=list.Items[list.Items.Count-1].Bounds;
                                Check(last.Bottom<=list.ClientSize.Height,editor.Name+": native list clips final row / requires inner scrolling");
                                int bottom=viewport.PointToClient(list.PointToScreen(new Point(0,last.Bottom))).Y;
                                Check(bottom>=0&&bottom<=viewport.ClientSize.Height+2,editor.Name+": last rotation page not reachable");
                            }
                            viewport.AutoScrollPosition=Point.Empty;Settle();
                        }
                        if(editor.Name=="task-pins"){
                            var grid=all.OfType<DataGridView>().Single();Check(grid.DisplayedRowCount(false)>0,"Task list has no complete visible row");
                            grid.FirstDisplayedScrollingRowIndex=grid.Rows.Count-1;Settle();Check(grid.Rows[grid.Rows.Count-1].Displayed,"Last task row not reachable");
                            grid.FirstDisplayedScrollingRowIndex=0;Settle();
                        }
                        string file=$"{editor.Name}-{language}-{state}.png";
                        using var image=new Bitmap(form.Width,form.Height);form.DrawToBitmap(image,new(Point.Empty,form.Size));image.Save(Path.Combine(directory,file));
                        records.Add(new{editor=editor.Name,language,state,deviceDpi=dpi,synthetic,file,client=BridgeSettingsLayoutSelfTest.NativeClientSize(form),outer=form.Size,workArea=Screen.FromControl(form).WorkingArea,viewport=viewport?.ClientSize,verticalScroll=viewport?.VerticalScroll.Visible,rotation=rotation is null?null:new{height=rotation.Height,minimum=rotation.MinimumSize.Height,client=rotation.ClientSize,required=SettingsWindow.ListContentHeight(rotation,rotation.Items.Count),columnWidth=rotation.Columns[0].Width,horizontal=SettingsWindow.ListHorizontalScrollVisible(rotation),last=rotation.Items[^1].Bounds,rows=rotation.Items.Count},footer=footer.Select(b=>new{b.Text,rect=form.RectangleToClient(b.RectangleToScreen(b.ClientRectangle))}).ToArray()});
                    }
                }
            }
            Check(actions==0,"Layout fixture invoked a device/UI business action");
        }finally{UiText.Apply(original);File.WriteAllText(Path.Combine(directory,"settings-ux-layout.json"),JsonSerializer.Serialize(records,new JsonSerializerOptions{WriteIndented=true}));}
        Console.WriteLine(displayOnly?"DISPLAY_LIST_LAYOUT_OK bilingual TAB5/ESP display native-default and fixed physical 1180x660/820x500; scroll and footer; isolated read-only callbacks":"SETTINGS_UX_LAYOUT_OK bilingual launcher/display/pins native-default and fixed physical 1180x660/820x500; scroll and footer; isolated read-only callbacks");
    }
    private static bool Inside(Control parent,Control child){var clip=parent.RectangleToScreen(parent.ClientRectangle);clip.Inflate(2,2);return clip.Contains(child.RectangleToScreen(child.ClientRectangle));}
    private static IEnumerable<Control> All(Control parent)=>parent.Controls.Cast<Control>().SelectMany(c=>new[]{c}.Concat(All(c)));
    private static void Settle(){for(int i=0;i<5;i++){Application.DoEvents();Thread.Sleep(15);}}
    private static void Check(bool pass,string reason){if(!pass)throw new InvalidOperationException(reason);}
}
