namespace AIBotBridge;

internal sealed class DeviceAppearanceForm : Form
{
    internal DeviceAppearanceForm(string animation,Action<string> selectAnimation,Action<string?> importPet,Action<string> restorePet,Action<Form>? browse=null)
    {
        SuspendLayout();UiText.SetText(this,"appearance.esp_title");
        AutoScaleDimensions=new(96,96);AutoScaleMode=AutoScaleMode.Dpi;
        Font=SettingsWindow.BodyFont();
        ClientSize=new(480,420);MinimumSize=new(440,390);StartPosition=FormStartPosition.CenterScreen;
        MaximizeBox=false;MinimizeBox=false;
        var root=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new(24),ColumnCount=1,RowCount=2};root.ColumnStyles.Add(new(SizeType.Percent,100));root.RowStyles.Add(new(SizeType.Percent,100));root.RowStyles.Add(new(SizeType.AutoSize));Controls.Add(root);
        var body=new FlowLayoutPanel{Dock=DockStyle.Fill,AutoScroll=true,Margin=Padding.Empty,FlowDirection=FlowDirection.TopDown,WrapContents=false};root.Controls.Add(body,0,0);
        Label Heading(string key)=>UiText.Localize(new Label{AutoSize=true,Font=SettingsWindow.SectionFont(),Margin=new Padding(0,4,0,8)},key);
        body.Controls.Add(Heading("appearance.weather"));
        string[] values=["robot","house","plant","pet","off"];
        var choices=new UiTextComboBox{Name="appearance-animation",DropDownStyle=ComboBoxStyle.DropDownList};
        UiText.Options(choices,"appearance.robot","appearance.house","appearance.plant","appearance.pet","appearance.off");UiText.FitOptions(choices);
        choices.SelectedIndex=Math.Max(0,Array.IndexOf(values,animation));
        choices.SelectedIndexChanged+=(_,_)=>selectAnimation(values[choices.SelectedIndex]);body.Controls.Add(choices);
        var heading=Heading("appearance.pets");heading.Margin=new Padding(3,16,3,8);body.Controls.Add(heading);
        var rows=new TableLayoutPanel{AutoSize=true,ColumnCount=3,RowCount=3,Margin=Padding.Empty};
        rows.ColumnStyles.Add(new(SizeType.AutoSize));rows.ColumnStyles.Add(new(SizeType.AutoSize));rows.ColumnStyles.Add(new(SizeType.AutoSize));
        var feedback=UiText.Localize(new Label{AutoSize=true,ForeColor=Color.DimGray,Margin=new Padding(0,10,0,0)},"appearance.autosave");
        int row=0;
        foreach(var (label,owner) in new (string,string?)[]{("通用",null),("Claude","claude"),("Codex","codex")}) {
            rows.RowStyles.Add(new(SizeType.AutoSize));
            rows.Controls.Add(owner is null?UiText.Localize(new Label{AutoSize=true,Anchor=AnchorStyles.Left,Margin=new Padding(3,6,6,6)},"appearance.general"):new Label{Text=label,AutoSize=true,Anchor=AnchorStyles.Left,Margin=new Padding(3,6,6,6)},0,row);
            var choose=DeviceCenterForm.ButtonKey("appearance.choose",()=>importPet(owner));choose.Anchor=AnchorStyles.Left;choose.Margin=new Padding(4);rows.Controls.Add(choose,1,row);
            if(owner is not null){var reset=DeviceCenterForm.ButtonKey("appearance.reset",()=>{
                try{restorePet(owner);feedback.ForeColor=Color.ForestGreen;UiText.SetText(feedback,"appearance.restored_owner",label);}
                catch(Exception ex){feedback.ForeColor=Color.Firebrick;UiText.SetRawText(feedback,ex.Message);}
            });reset.Anchor=AnchorStyles.Left;reset.Margin=new Padding(4);rows.Controls.Add(reset,2,row);}
            row++;
        }
        body.Controls.Add(rows);
        if(browse is not null)body.Controls.Add(DeviceCenterForm.ButtonKey("appearance.gallery",()=>browse(this)));
        body.Controls.Add(feedback);var close=DeviceCenterForm.ButtonKey("common.close",Close);close.Anchor=AnchorStyles.Right;close.Margin=new(0,12,0,0);root.Controls.Add(close,0,1);CancelButton=close;
        SettingsWindow.AddTitle(root,UiText.Get("appearance.title"));
        foreach(var title in root.Controls.OfType<Label>())UiText.SetText(title,"appearance.title");SettingsWindow.FitFlow(body);SettingsWindow.FitScreen(this);SettingsWindow.FitInitialContentHeight(this,body,()=>body.Controls.Cast<Control>().Where(c=>c.Visible).Select(c=>c.Bottom+c.Margin.Bottom-body.AutoScrollPosition.Y).DefaultIfEmpty(0).Max()+body.Padding.Bottom);ResumeLayout(true);
    }
}
