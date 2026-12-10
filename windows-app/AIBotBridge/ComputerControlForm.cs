namespace AIBotBridge;

internal sealed class ComputerControlForm : Form
{
    private readonly ComputerLauncherStore _store;
    private readonly List<(TextBox Name,TextBox Path,string Id)> _rows=[];
    private readonly Label _message=new(){AutoSize=true,Dock=DockStyle.Fill,ForeColor=SettingsWindow.Muted,Margin=new(0,0,0,16)};
    internal string EditFingerprint=>System.Text.Json.JsonSerializer.Serialize(_rows.Select(x=>new{x.Id,Name=x.Name.Text,Path=x.Path.Text}));
    internal ComputerControlForm(ComputerLauncherStore? store=null) {
        _store=store??new();UiText.SetText(this,"computer.window");Font=SettingsWindow.BodyFont();AutoScaleMode=AutoScaleMode.Dpi;AutoScaleDimensions=new(96,96);
        ClientSize=new(720,700);MinimumSize=new(640,560);StartPosition=FormStartPosition.CenterParent;BackColor=Color.White;ForeColor=SettingsWindow.Ink;
        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new(24),ColumnCount=1,RowCount=4};layout.ColumnStyles.Add(new(SizeType.Percent,100));
        layout.RowStyles.Add(new(SizeType.AutoSize));layout.RowStyles.Add(new(SizeType.AutoSize));layout.RowStyles.Add(new(SizeType.Percent,100));layout.RowStyles.Add(new(SizeType.AutoSize));Controls.Add(layout);
        var header=new TableLayoutPanel{AutoSize=true,Dock=DockStyle.Top,ColumnCount=2,RowCount=2,Margin=new(0,0,0,12)};
        header.ColumnStyles.Add(new(SizeType.Percent,100));header.ColumnStyles.Add(new(SizeType.AutoSize));header.RowStyles.Add(new(SizeType.AutoSize));header.RowStyles.Add(new(SizeType.AutoSize));layout.Controls.Add(header,0,0);
        var title=UiText.Localize(SettingsWindow.Title(""),"computer.title");title.Margin=new(0,0,12,0);title.Anchor=AnchorStyles.Left;header.Controls.Add(title,0,0);
        var pinSettings=UiText.Localize(new Button{Name="pin-settings",Text="",Anchor=AnchorStyles.Right,Margin=Padding.Empty},"computer.unlock");SettingsWindow.StyleButton(pinSettings);pinSettings.MinimumSize=new(140,34);pinSettings.Click+=(_,_)=>{using var form=new Tab5PinForm();form.ShowDialog(this);};header.Controls.Add(pinSettings,1,1);
        bool fittingHeader=false;
        void FitHeader() {
            if(fittingHeader||header.ClientSize.Width<1)return;fittingHeader=true;header.SuspendLayout();
            try {
                int buttonWidth=pinSettings.GetPreferredSize(Size.Empty).Width+pinSettings.Margin.Horizontal;
                int titleWidth=TextRenderer.MeasureText(title.Text,title.Font).Width+title.Margin.Horizontal;
                bool inline=header.ClientSize.Width>=titleWidth+buttonWidth;
                if(!inline&&header.GetRow(pinSettings)!=1)header.SetRow(pinSettings,1);
                if(header.GetColumnSpan(title)!=(inline?1:2))header.SetColumnSpan(title,inline?1:2);
                if(inline&&header.GetRow(pinSettings)!=0)header.SetRow(pinSettings,0);
                var maximum=new Size(Math.Max(1,header.ClientSize.Width-title.Margin.Horizontal-(inline?buttonWidth:0)),0);
                if(title.MaximumSize!=maximum)title.MaximumSize=maximum;
            }finally{header.ResumeLayout(true);fittingHeader=false;}
        }
        header.SizeChanged+=(_,_)=>FitHeader();title.TextChanged+=(_,_)=>FitHeader();title.FontChanged+=(_,_)=>FitHeader();pinSettings.TextChanged+=(_,_)=>FitHeader();pinSettings.FontChanged+=(_,_)=>FitHeader();
        UiText.SetText(_message,"computer.shortcuts");_message.Margin=new(0,0,0,12);layout.Controls.Add(_message,0,1);
        layout.SizeChanged+=(_,_)=>_message.MaximumSize=new(Math.Max(1,layout.ClientSize.Width-layout.Padding.Horizontal-_message.Margin.Horizontal),0);
        var viewport=new Panel{Name="launcher-viewport",Dock=DockStyle.Fill,AutoScroll=true,Margin=Padding.Empty};layout.Controls.Add(viewport,0,2);
        var list=new TableLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Dock=DockStyle.Top,ColumnCount=1,RowCount=4,Margin=Padding.Empty};list.ColumnStyles.Add(new(SizeType.Percent,100));viewport.Controls.Add(list);
        var cards=new List<(TableLayoutPanel Card,TextBox Name,TextBox Path,FlowLayoutPanel Actions)>();
        SettingsWindow.FitScrollTable(viewport,list);
        ComputerLauncher[] items=[];try{items=_store.Load();}catch(Exception ex) when(ex is IOException or System.Text.Json.JsonException or UnauthorizedAccessException){UiText.SetText(_message,"computer.read_failed");}
        for(int index=0;index<4;index++) {
            int slot=index;var item=items.ElementAtOrDefault(index);var row=new TableLayoutPanel{AutoSize=true,AutoSizeMode=AutoSizeMode.GrowAndShrink,Dock=DockStyle.Top,Padding=new(10,8,10,6),BackColor=SettingsWindow.Surface,ColumnCount=2,RowCount=3,Margin=new(0,0,0,index==3?0:8)};
            row.ColumnStyles.Add(new(SizeType.AutoSize));row.ColumnStyles.Add(new(SizeType.Percent,100));for(int i=0;i<3;i++)row.RowStyles.Add(new(SizeType.AutoSize));
            var name=new TextBox{Name="launcher-name-"+index,Text=item?.Name??"",MaxLength=16,Dock=DockStyle.Fill,PlaceholderText=UiText.Get("computer.name_placeholder"),Margin=Padding.Empty};
            var path=new TextBox{Name="launcher-path-"+index,Text=item?.Path??"",ReadOnly=true,Dock=DockStyle.Fill,TabStop=false,BorderStyle=BorderStyle.None,BackColor=SettingsWindow.Surface,ForeColor=SettingsWindow.Muted,PlaceholderText=UiText.Get("computer.path_placeholder"),Margin=new(0,4,0,4)};
            row.Controls.Add(UiText.Localize(new Label{Name="launcher-number-"+index,AutoSize=true,Anchor=AnchorStyles.Left,TextAlign=ContentAlignment.MiddleLeft,Margin=new(0,0,8,0)},"computer.entry",index+1),0,0);row.Controls.Add(name,1,0);row.Controls.Add(path,0,1);row.SetColumnSpan(path,2);
            var actions=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Top,Margin=Padding.Empty,WrapContents=true};
            void Button(string text,Action action){var button=UiText.Localize(new Button{Name="launcher-"+text.Split('.').Last()+"-"+slot,AutoSize=true,Margin=new(0,0,8,4)},text);SettingsWindow.StyleButton(button);button.Click+=(_,_)=>action();actions.Controls.Add(button);}
            Button("computer.choose_app",()=>{using var picker=new OpenFileDialog{Title=UiText.Get("computer.app_picker"),Filter=UiText.Get("computer.exe_filter"),CheckFileExists=true};if(picker.ShowDialog(this)==DialogResult.OK)Choose(slot,picker.FileName);});
            Button("computer.choose_folder",()=>{using var picker=new FolderBrowserDialog{Description=UiText.Get("computer.folder_picker"),UseDescriptionForTitle=true};if(picker.ShowDialog(this)==DialogResult.OK)Choose(slot,picker.SelectedPath);});
            Button("computer.remove",()=>{name.Clear();path.Clear();_rows[slot]=(name,path,Guid.NewGuid().ToString("D"));});

            row.Controls.Add(actions,0,2);row.SetColumnSpan(actions,2);list.RowStyles.Add(new(SizeType.AutoSize));list.Controls.Add(row,0,index);cards.Add((row,name,path,actions));_rows.Add((name,path,item?.Id??Guid.NewGuid().ToString("D")));UiText.BindPlaceholder(name,"computer.name_placeholder");UiText.BindPlaceholder(path,"computer.path_placeholder");
        }
        bool arrangingCards=false;
        void FitCards(){
            if(arrangingCards||cards.Count!=4||list.Width<1)return;arrangingCards=true;
            list.SuspendLayout();
            try{
                int gap=Math.Max(6,Font.Height/3);
                int minCard=cards.Max(c=>c.Card.Padding.Horizontal+c.Actions.Controls.Cast<Button>().Sum(b=>b.GetPreferredSize(Size.Empty).Width+b.Margin.Horizontal));
                int columns=list.Width>=2*minCard+gap?2:1,rows=(cards.Count+columns-1)/columns;
                int width=(list.Width-(columns-1)*gap)/columns;
                // Remove and reinsert only on a breakpoint change; controls and
                // event handlers retain their identity and draft text.
                if(list.ColumnCount!=columns){
                    list.Controls.Clear();list.ColumnStyles.Clear();list.ColumnCount=columns;list.RowCount=rows;
                    for(int i=0;i<columns;i++)list.ColumnStyles.Add(new(SizeType.Percent,100f/columns));
                    for(int i=0;i<cards.Count;i++)list.Controls.Add(cards[i].Card,i%columns,i/columns);
                }
                list.RowCount=rows;
                while(list.RowStyles.Count<rows)list.RowStyles.Add(new(SizeType.Absolute,1));
                while(list.RowStyles.Count>rows)list.RowStyles.RemoveAt(list.RowStyles.Count-1);
                int[] heights=new int[rows];
                for(int i=0;i<cards.Count;i++){
                    var (card,name,path,actions)=cards[i];
                    card.Margin=new Padding(i%columns==0?0:gap/2,0,i%columns==columns-1?0:gap-gap/2,i/columns==rows-1?0:gap);
                    int inner=Math.Max(1,width-card.Padding.Horizontal);
                    actions.MaximumSize=new(inner,0);
                    int actionHeight=0,lineWidth=0,lineHeight=0;
                    foreach(Button button in actions.Controls){
                        var pref=button.GetPreferredSize(Size.Empty);
                        int bw=pref.Width+button.Margin.Horizontal,bh=pref.Height+button.Margin.Vertical;
                        if(lineWidth>0&&lineWidth+bw>inner){actionHeight+=lineHeight;lineWidth=0;lineHeight=0;}
                        lineWidth+=bw;lineHeight=Math.Max(lineHeight,bh);
                    }
                    actionHeight+=lineHeight;
                    int nameHeight=Math.Max(name.PreferredHeight,card.GetControlFromPosition(0,0)!.GetPreferredSize(Size.Empty).Height);
                    int pathHeight=path.PreferredHeight+path.Margin.Vertical;
                    int[] rowHeights=[nameHeight,pathHeight,actionHeight];
                    for(int r=0;r<3;r++){
                        var style=card.RowStyles[r];style.SizeType=SizeType.Absolute;if(style.Height!=rowHeights[r])style.Height=rowHeights[r];
                    }
                    int height=card.Padding.Vertical+rowHeights.Sum();
                    card.AutoSize=false;card.Dock=DockStyle.Fill;
                    heights[i/columns]=Math.Max(heights[i/columns],height+card.Margin.Vertical);
                }
                for(int i=0;i<rows;i++){var style=list.RowStyles[i];style.SizeType=SizeType.Absolute;if(style.Height!=heights[i])style.Height=heights[i];}
            }finally{list.ResumeLayout(true);arrangingCards=false;}
        }
        list.SizeChanged+=(_,_)=>FitCards();FontChanged+=(_,_)=>FitCards();Shown+=(_,_)=>FitCards();FitCards();
        var footer=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,FlowDirection=FlowDirection.RightToLeft,Margin=new(0,12,0,0)};
        var save=UiText.Localize(new Button{Name="save-launchers",Text="",AutoSize=true},"common.save");SettingsWindow.StyleButton(save,true);footer.Controls.Add(save);
        var cancel=UiText.Localize(new Button{Text="",AutoSize=true,DialogResult=DialogResult.Cancel},"common.cancel");SettingsWindow.StyleButton(cancel);footer.Controls.Add(cancel);CancelButton=cancel;
        cancel.CausesValidation=false;cancel.Click+=(_,_)=>Close();
        footer.Controls.SetChildIndex(cancel,0); // Right-to-left flow: Save, Cancel visually.
        save.Click+=(_,_)=>{try{_store.Save(_rows.Where(x=>x.Path.Text.Length>0).Select(x=>new ComputerLauncher(x.Id,x.Name.Text.Trim(),x.Path.Text)).ToArray());DialogResult=DialogResult.OK;Close();}catch(Exception ex) when(ex is IOException or UnauthorizedAccessException or ArgumentException){UiText.SetRawText(_message,ex.Message);_message.ForeColor=Color.Firebrick;}};
        layout.Controls.Add(footer,0,3);SettingsWindow.FitScreen(this);SettingsWindow.FitInitialContentHeight(this,viewport,()=>list.Height);
        UiText.Bind(this,_=>{FitHeader();header.PerformLayout();FitCards();list.PerformLayout();},"launcher-layout");UnsavedChanges.Track(this);
    }
    private void Choose(int index,string path) {
        var row=_rows[index];row.Path.Text=path;if(string.IsNullOrWhiteSpace(row.Name.Text))row.Name.Text=Path.GetFileNameWithoutExtension(path.TrimEnd(Path.DirectorySeparatorChar))[..Math.Min(16,Path.GetFileNameWithoutExtension(path.TrimEnd(Path.DirectorySeparatorChar)).Length)];
        _rows[index]=(row.Name,row.Path,Guid.NewGuid().ToString("D"));
    }
}
