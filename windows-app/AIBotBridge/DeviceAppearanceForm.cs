namespace AIBotBridge;

internal sealed class DeviceAppearanceForm : Form
{
    internal DeviceAppearanceForm(string animation,Action<string> selectAnimation,Action<string?> importPet,Action<string> restorePet,Action<Form>? browse=null,PetAnimationStore? store=null)
    {
        SuspendLayout();UiText.SetText(this,"appearance.esp_title");
        AutoScaleDimensions=new(96,96);AutoScaleMode=AutoScaleMode.Dpi;
        Font=SettingsWindow.BodyFont();
        ClientSize=new(600,610);MinimumSize=new(470,490);StartPosition=FormStartPosition.CenterScreen;
        MaximizeBox=false;MinimizeBox=false;
        var root=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new(24),ColumnCount=1,RowCount=2};
        root.ColumnStyles.Add(new(SizeType.Percent,100));root.RowStyles.Add(new(SizeType.Percent,100));root.RowStyles.Add(new(SizeType.AutoSize));Controls.Add(root);
        var body=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoScroll=true,Margin=Padding.Empty,FlowDirection=FlowDirection.TopDown,WrapContents=false};
        root.Controls.Add(body,0,0);
        void Section(string key,Control? action,Padding margin)
        {
            var row=new TableLayoutPanel{AutoSize=true,ColumnCount=2,RowCount=1,Margin=margin};
            row.ColumnStyles.Add(new(SizeType.Percent,100));row.ColumnStyles.Add(new(SizeType.AutoSize));
            row.Controls.Add(UiText.Localize(new Label{AutoSize=true,Font=SettingsWindow.SectionFont(),Anchor=AnchorStyles.Left,Margin=Padding.Empty},key),0,0);
            if(action is not null){action.Anchor=AnchorStyles.Right;action.Margin=Padding.Empty;row.Controls.Add(action,1,0);}
            body.Controls.Add(row);
        }

        var guide=new PetGuidePreview(store??PetAnimationStore.Shared);
        VisibleChanged+=(_,_)=>guide.UpdatePlayback();
        var hint=UiText.Localize(new Label{AutoSize=true,ForeColor=SettingsWindow.Muted},"appearance.guide_hint");
        Section("appearance.guide",hint,new(0,0,0,10));
        body.Controls.Add(guide);
        body.Controls.Add(Playback(guide));

        var gallery=browse is null?null:DeviceCenterForm.ButtonKey("appearance.gallery",()=>{browse(this);guide.Invalidate();});
        Section("appearance.pets",gallery,new(0,18,0,6));
        var rows=new TableLayoutPanel{AutoSize=true,ColumnCount=3,RowCount=3,Margin=Padding.Empty};
        rows.ColumnStyles.Add(new(SizeType.Percent,100));rows.ColumnStyles.Add(new(SizeType.AutoSize));rows.ColumnStyles.Add(new(SizeType.AutoSize));
        var feedback=UiText.Localize(new Label{AutoSize=true,ForeColor=SettingsWindow.Muted,Anchor=AnchorStyles.Left,Margin=Padding.Empty},"appearance.autosave");
        int row=0;
        foreach(var (label,owner) in new (string,string?)[]{("通用",null),("Claude","claude"),("Codex","codex")}) {
            rows.RowStyles.Add(new(SizeType.AutoSize));
            var name=new Label{Text=label,AutoSize=true,Anchor=AnchorStyles.Left,Margin=new Padding(0,6,6,6)};
            if(owner is null)UiText.SetText(name,"appearance.general");
            rows.Controls.Add(name,0,row);
            var choose=DeviceCenterForm.ButtonKey("appearance.choose",()=>{importPet(owner);guide.Invalidate();});
            choose.Anchor=AnchorStyles.Left;choose.Margin=new Padding(0,4,8,4);rows.Controls.Add(choose,1,row);
            if(owner is not null){
                var reset=DeviceCenterForm.ButtonKey("appearance.reset",()=>{
                    try{restorePet(owner);guide.Invalidate();feedback.ForeColor=Color.ForestGreen;UiText.SetText(feedback,"appearance.restored_owner",label);}
                    catch(Exception ex){feedback.ForeColor=Color.Firebrick;UiText.SetRawText(feedback,ex.Message);}
                });
                reset.Anchor=AnchorStyles.Right;reset.Margin=new Padding(0,4,0,4);rows.Controls.Add(reset,2,row);
            }
            row++;
        }
        body.Controls.Add(rows);
        string[] values=["robot","house","plant","pet","off"];
        var choices=new UiTextComboBox{Name="appearance-animation",DropDownStyle=ComboBoxStyle.DropDownList};
        UiText.Options(choices,"appearance.robot","appearance.house","appearance.plant","appearance.pet","appearance.off");UiText.FitOptions(choices);
        choices.SelectedIndex=Math.Max(0,Array.IndexOf(values,animation));
        choices.SelectedIndexChanged+=(_,_)=>selectAnimation(values[choices.SelectedIndex]);
        Section("appearance.weather",choices,new(0,16,0,4));

        var footer=new TableLayoutPanel{Dock=DockStyle.Fill,AutoSize=true,ColumnCount=2,RowCount=1,Margin=new(0,12,0,0)};
        footer.ColumnStyles.Add(new(SizeType.Percent,100));footer.ColumnStyles.Add(new(SizeType.AutoSize));
        var close=DeviceCenterForm.ButtonKey("common.close",Close);close.Margin=Padding.Empty;CancelButton=close;
        footer.Controls.Add(feedback,0,0);footer.Controls.Add(close,1,0);root.Controls.Add(footer,0,1);
        SettingsWindow.AddTitleKey(root,"appearance.title");
        SettingsWindow.FitFlow(body,_=>!body.VerticalScroll.Visible);
        SettingsWindow.RepairStaleHorizontalExtent(body);
        SettingsWindow.FitScreen(this,ClientSize);
        SettingsWindow.FitInitialContentHeight(this,body,()=>body.Controls.Cast<Control>().Where(c=>c.Visible).Select(c=>c.Bottom+c.Margin.Bottom-body.AutoScrollPosition.Y).DefaultIfEmpty(0).Max()+body.Padding.Bottom);
        ResumeLayout(true);
    }

    private static TableLayoutPanel Playback(PetGuidePreview guide)
    {
        var bar=new TableLayoutPanel{ColumnCount=4,RowCount=1,Margin=Padding.Empty,AutoSize=true};
        foreach(var state in Enum.GetValues<PetGuidePreview.Pose>()){
            bar.ColumnStyles.Add(new(SizeType.Percent,1));
            var key=state.ToString().ToLowerInvariant();
            var button=UiText.Localize(new RadioButton{
                Name="guide-"+key,Appearance=Appearance.Button,FlatStyle=FlatStyle.Flat,AutoSize=true,
                TextAlign=ContentAlignment.MiddleCenter,Cursor=Cursors.Hand,MinimumSize=new(0,34),
                Dock=DockStyle.Fill,Margin=Padding.Empty,UseVisualStyleBackColor=false
            },"appearance."+key);
            button.CheckedChanged+=(_,_)=>{
                button.ForeColor=button.Checked?Color.White:SettingsWindow.Ink;
                button.FlatAppearance.BorderColor=button.Checked?SettingsWindow.Accent:SettingsWindow.Border;
                button.FlatAppearance.MouseOverBackColor=button.Checked?SettingsWindow.Accent:SettingsWindow.Surface;
                if(button.Checked)guide.SelectPose(state);
            };
            button.FlatAppearance.BorderColor=SettingsWindow.Border;
            button.FlatAppearance.CheckedBackColor=SettingsWindow.Accent;
            bar.Controls.Add(button,(int)state,0);
            button.Checked=state==PetGuidePreview.Pose.Idle;
        }
        bar.ColumnStyles.Add(new(SizeType.AutoSize));
        var pause=new Button{Name="guide-pause",Margin=new(12,0,0,0),Dock=DockStyle.Fill};
        void Caption()=>UiText.SetText(pause,guide.Paused?"appearance.resume":"appearance.pause");
        pause.Click+=(_,_)=>{guide.TogglePause();Caption();};
        Caption();bar.Controls.Add(pause,3,0);
        return bar;
    }
}
