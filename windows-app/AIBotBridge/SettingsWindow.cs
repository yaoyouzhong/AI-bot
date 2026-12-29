namespace AIBotBridge;

internal static class SettingsWindow
{
    internal static readonly Color Ink=Color.FromArgb(32,43,59),Muted=Color.FromArgb(88,101,119),Accent=Color.FromArgb(34,109,215),Surface=Color.FromArgb(246,248,251),Border=Color.FromArgb(211,218,228);
    internal static Font BodyFont()=>new("Microsoft YaHei UI",9.5f);
    internal static Padding DialogActionPadding => new(24, 14, 24, 24);
    internal static Font TitleFont()=>new("Microsoft YaHei UI",17,FontStyle.Bold);
    internal static Font SectionFont()=>new("Microsoft YaHei UI",10.5f,FontStyle.Bold);
    private sealed class ButtonStyle {internal bool Primary;internal bool Listening;}
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Button,ButtonStyle> ButtonStyles=new();
    internal static Label Title(string text)=>new(){Name="page-title",Text=text,AutoSize=true,Font=TitleFont(),ForeColor=Ink,Margin=new(0,0,0,16)};
    internal static void AddTitle(TableLayoutPanel layout,string title)
    {
        layout.SuspendLayout();
        foreach(Control control in layout.Controls)layout.SetRow(control,layout.GetRow(control)+1);
        layout.RowCount++;layout.RowStyles.Insert(0,new(SizeType.AutoSize));
        var heading=Title(title);layout.Controls.Add(heading,0,0);layout.SetColumnSpan(heading,layout.ColumnCount);layout.ResumeLayout(true);
    }
    internal static void AddTitleKey(TableLayoutPanel layout,string key)
    {
        AddTitle(layout,UiText.Get(key));
        UiText.SetText(layout.Controls.OfType<Label>().Single(c=>c.Name=="page-title"),key);
    }
    internal static Form? DialogOwner(Form? form)=>form is {IsDisposed:false,Disposing:false,Visible:true}?form:null;
    internal static void Present(Form form)
    {
        if (form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
        if (!form.Visible) form.Show();
        // A hidden tray launch can supply SW_HIDE through STARTUPINFO. The
        // first native ShowWindow honors that startup value, so explicitly
        // show again after WinForms has created/shown this user-requested form.
        ShowWindow(form.Handle, 5 /* SW_SHOW: preserve maximized size */);
        form.BringToFront();
        form.Activate();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr window, int command);
    [System.Runtime.InteropServices.DllImport("user32.dll")]
    internal static extern bool IsWindowVisible(IntPtr window);

    internal static void StyleButton(Button button, bool primary = false)
    {
        var style=ButtonStyles.GetOrCreateValue(button);style.Primary=primary;
        button.AutoSize = true;
        button.AutoSizeMode = AutoSizeMode.GrowAndShrink;
        button.MinimumSize = new Size(64, 30);
        button.Size = new Size(64, 30);
        button.Padding = new Padding(8, 0, 8, 0);
        button.Cursor = Cursors.Hand;
        button.UseVisualStyleBackColor=false;
        button.FlatStyle = FlatStyle.Flat;
        button.FlatAppearance.BorderColor=Border;
        button.FlatAppearance.MouseOverBackColor=primary?Color.FromArgb(29,95,190):Surface;
        button.FlatAppearance.MouseDownBackColor=primary?Color.FromArgb(24,81,163):Color.FromArgb(233,242,255);
        void Refresh(){bool active=style.Primary&&button.Enabled;button.BackColor=active?Accent:button.Enabled?Color.White:Surface;button.ForeColor=active?Color.White:button.Enabled?Ink:Muted;button.FlatAppearance.BorderSize=active?0:1;}
        if(!style.Listening){style.Listening=true;button.EnabledChanged+=(_,_)=>Refresh();}Refresh();
    }

    private static void StyleControls(Control parent)
    {
        foreach(Control child in parent.Controls) {
            if(child.GetType()==typeof(Button)) {
                var button=(Button)child;
                StyleButton(button,ButtonStyles.TryGetValue(button,out var style)?style.Primary:button.FlatStyle==FlatStyle.Flat&&button.ForeColor==Color.White);
            }
            if(child is LinkLabel link)link.LinkColor=Accent;
            if(child is DataGridView grid) {
                grid.BackgroundColor=Color.White;grid.BorderStyle=BorderStyle.None;grid.GridColor=Color.FromArgb(235,239,245);
                grid.EnableHeadersVisualStyles=false;grid.ColumnHeadersBorderStyle=DataGridViewHeaderBorderStyle.Single;
                grid.CellBorderStyle=DataGridViewCellBorderStyle.SingleHorizontal;
                grid.ColumnHeadersDefaultCellStyle.BackColor=grid.ColumnHeadersDefaultCellStyle.SelectionBackColor=Surface;
                grid.ColumnHeadersDefaultCellStyle.ForeColor=grid.ColumnHeadersDefaultCellStyle.SelectionForeColor=Muted;
                grid.DefaultCellStyle.BackColor=Color.White;grid.DefaultCellStyle.ForeColor=Ink;
                grid.DefaultCellStyle.SelectionBackColor=Color.FromArgb(233,242,255);grid.DefaultCellStyle.SelectionForeColor=Ink;
                grid.AlternatingRowsDefaultCellStyle.BackColor=Surface;
            }
            StyleControls(child);
        }
    }

    internal static void FitScreen(Form form,Size? initialLogicalClientSize=null)
    {
        if(form is not MirrorForm) {form.BackColor=Color.White;form.ForeColor=Ink;}
        StyleControls(form);
        if(form.StartPosition!=FormStartPosition.Manual)form.StartPosition=FormStartPosition.CenterScreen;
        // Called once after WinForms has applied DPI scaling. Use the actual
        // monitor work area, so the taskbar and bottom actions stay reachable.
        form.Shown += (_, _) => {
            var area = (form.StartPosition==FormStartPosition.Manual?Screen.FromControl(form):Screen.FromPoint(Cursor.Position)).WorkingArea;
            int width = Math.Max(320, area.Width - 32), height = Math.Max(240, area.Height - 32);
            form.MinimumSize = new Size(Math.Min(form.MinimumSize.Width,width), Math.Min(form.MinimumSize.Height,height));
            if(initialLogicalClientSize is Size logical&&form.StartPosition!=FormStartPosition.Manual&&form.WindowState==FormWindowState.Normal){
                int chromeWidth=form.Width-form.ClientSize.Width,chromeHeight=form.Height-form.ClientSize.Height;
                form.ClientSize=new Size(Math.Max(1,Math.Min(form.LogicalToDeviceUnits(logical.Width),width-chromeWidth)),Math.Max(1,Math.Min(form.LogicalToDeviceUnits(logical.Height),height-chromeHeight)));
            }
            form.Size = new Size(Math.Min(form.Width,width),Math.Min(form.Height,height));
            if(form.StartPosition!=FormStartPosition.Manual)
                form.Location=new Point(area.Left+(area.Width-form.Width)/2,area.Top+(area.Height-form.Height)/2);
        };
    }

    // Opt in only for settings with a measurable scrollable content area.
    // Fit once on normal opening; never override a user's subsequent resize or
    // the explicit geometry of an offscreen fixture. Preserve required scroll.
    internal static void FitInitialContentHeight(Form form,Control viewport,Func<int> contentHeight)
    {
        form.Shown+=(_,_)=>{
            if(form.StartPosition==FormStartPosition.Manual||form.WindowState!=FormWindowState.Normal)return;
            form.PerformLayout();viewport.PerformLayout();
            var area=Screen.FromControl(form).WorkingArea;
            int height=SettingsContentSizing.InitialHeight(form.Height,Math.Max(240,area.Height-32),viewport.ClientSize.Height,contentHeight());
            if(height<=form.Height)return;
            form.Height=height;
            form.Top=Math.Max(area.Top,Math.Min(area.Bottom-form.Height,area.Top+(area.Height-form.Height)/2));
        };
    }

    private const int LvmGetItemCount=0x1004;
    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="SendMessageW",ExactSpelling=true)]
    private static extern IntPtr ListViewMessage(IntPtr window,int message,IntPtr wParam,IntPtr lParam);

    internal static int ListContentHeight(ListView list,int count,bool measureNative=true)
    {
        if(count<=0||list.IsDisposed||list.Disposing)return 0;
        // Managed Items can already contain rows during OnHandleCreated, while
        // the native common control still has none. Reserve a DPI-aware row
        // estimate without creating a handle or querying missing native rows.
        int row=list.Font.Height+Math.Max(4,list.LogicalToDeviceUnits(4)), top=0;
        if(measureNative&&list.IsHandleCreated&&list.Created&&list.Items.Count>0
            &&ListViewMessage(list.Handle,LvmGetItemCount,IntPtr.Zero,IntPtr.Zero).ToInt64()>0) {
            try {
                var rect=list.GetItemRect(0);
                if(rect.Height>0){row=Math.Max(list.Font.Height,rect.Height);top=Math.Max(0,rect.Top);}
            }catch(ArgumentException){ /* Native row may still be rebuilding; keep estimate. */ }
             catch(InvalidOperationException){ /* Handle/layout no longer ready. */ }
        }
        return row*count+top+Math.Max(4,list.Height-list.ClientSize.Height);
    }

    // Bind both display editors to the same safe height lifecycle. Handle/font
    // events can occur before WinForms inserts the native items. Defer the real
    // measurement until the UI message loop, and remeasure once data is loaded.
    [System.Runtime.InteropServices.DllImport("user32.dll",ExactSpelling=true)]
    private static extern bool GetClientRect(IntPtr window,out Rectangle rectangle);
    [System.Runtime.InteropServices.DllImport("user32.dll",EntryPoint="GetWindowLongW",ExactSpelling=true)]
    private static extern int WindowStyle(IntPtr window,int index);
    internal static bool ListHorizontalScrollVisible(ListView list)=>list.IsHandleCreated&&(WindowStyle(list.Handle,-16)&0x00100000)!=0;

    internal static Action BindListContentHeight(ListView list,Func<int> count,Action<int>? fitRow=null,bool fitColumn=false)
    {
        int epoch=0,queuedEpoch=-1;bool fitting=false;
        bool available()=>!list.IsDisposed&&!list.Disposing;
        void Fit(bool measureNative){
            if(!available()||fitting)return;
            fitting=true;
            try {
                // Width first: a stale column after a DPI/viewport resize can
                // create a native horizontal bar and steal a whole item row.
                // Read the final common-control client rect, not its parent width.
                if(fitColumn&&list.IsHandleCreated&&list.Columns.Count==1&&GetClientRect(list.Handle,out var client)&&client.Width>0){
                    int width=Math.Max(1,client.Width-Math.Max(2,list.LogicalToDeviceUnits(2)));
                    if(list.Columns[0].Width!=width)list.Columns[0].Width=width;
                }
                int height=ListContentHeight(list,count(),measureNative);
                if(list.MinimumSize.Height!=height)list.MinimumSize=new(list.MinimumSize.Width,height);
                fitRow?.Invoke(height);
            }finally{fitting=false;}
        }
        void Queue(){
            if(!available()||!list.IsHandleCreated||queuedEpoch==epoch)return;
            int scheduled=epoch;queuedEpoch=scheduled;
            try {
                list.BeginInvoke((Action)(()=>{
                    if(queuedEpoch==scheduled)queuedEpoch=-1;
                    if(available()&&scheduled==epoch&&list.IsHandleCreated)Fit(true);
                }));
            }catch(InvalidOperationException){if(queuedEpoch==scheduled)queuedEpoch=-1;}
        }
        list.HandleCreated+=(_,_)=>Queue();
        list.HandleDestroyed+=(_,_)=>{epoch++;queuedEpoch=-1;};
        list.FontChanged+=(_,_)=>{Fit(false);Queue();};
        if(fitColumn){
            list.SizeChanged+=(_,_)=>Queue();
            list.ClientSizeChanged+=(_,_)=>Queue();
            // Native column widths can also be scaled after managed Resize.
            list.ColumnWidthChanged+=(_,_)=>Queue();
        }
        Fit(false);
        return ()=>{Fit(true);Queue();};
    }

    // Auto-sized table editors share a single bounded scrolling viewport.
    // The action footer belongs outside this viewport.
    internal static void FitScrollTable(Panel viewport,TableLayoutPanel content)
    {
        bool arranging=false,queued=false;
        void Fit(){
            if(arranging||viewport.IsDisposed||viewport.Width<=viewport.Padding.Horizontal+SystemInformation.VerticalScrollBarWidth)return;arranging=true;
            try {
                int width=Math.Max(1,viewport.Width-viewport.Padding.Horizontal-SystemInformation.VerticalScrollBarWidth);
                var fixedWidth=new Size(width,0);
                if(content.MinimumSize!=fixedWidth)content.MinimumSize=fixedWidth;
                if(content.MaximumSize!=fixedWidth)content.MaximumSize=fixedWidth;
                if(content.Width!=width)content.Width=width;
                int height=Math.Max(content.Height,content.Controls.Cast<Control>().Where(c=>c.Visible).Select(c=>c.Bottom+c.Margin.Bottom+content.Padding.Bottom).DefaultIfEmpty(0).Max())+viewport.Padding.Vertical;
                if(viewport.AutoScrollMinSize.Height!=height)viewport.AutoScrollMinSize=new(0,height);
            }finally{arranging=false;}
        }
        void Queue(){
            if(arranging||queued||!viewport.IsHandleCreated||viewport.IsDisposed||viewport.Disposing)return;queued=true;
            try{viewport.BeginInvoke((Action)(()=>{queued=false;if(!viewport.IsDisposed&&!viewport.Disposing)Fit();}));}catch(InvalidOperationException){queued=false;}
        }
        viewport.SizeChanged+=(_,_)=>Fit();content.SizeChanged+=(_,_)=>Fit();viewport.HandleCreated+=(_,_)=>Fit();
        content.Layout+=(_,_)=>Queue();viewport.Layout+=(_,_)=>Queue();
        Fit();
    }

    // A vertical, scrollable layout must follow the viewport, not its virtual
    // scroll extent. Reserve the scrollbar gutter even before it appears.
    // WinForms can retain the previous, wider flow-layout scroll extent after
    // FitFlow has already resized every child. Recalculate only when the real
    // bounds fit: never suppress an actual horizontal overflow or change size.
    internal static void RepairStaleHorizontalExtent(FlowLayoutPanel body)
    {
        bool queued=false,repairing=false;
        int repairedWidth=-1;
        void QueueRepair()
        {
            if(queued||repairing||body.IsDisposed||!body.IsHandleCreated)return;
            queued=true;
            body.BeginInvoke((Action)(()=>{
                queued=false;
                if(body.IsDisposed||repairing)return;
                if(!body.HorizontalScroll.Visible){repairedWidth=-1;return;}
                if(repairedWidth==body.Width)return;
                int x=body.AutoScrollPosition.X;
                int available=body.ClientSize.Width-body.Padding.Right;
                if(body.Controls.Cast<Control>().Any(c=>c.Visible&&c.Right+c.Margin.Right-x>available))return;
                int y=Math.Max(0,-body.AutoScrollPosition.Y);
                repairedWidth=body.Width;repairing=true;
                try{
                    // Recompute the native virtual extent before restoring
                    // the prior vertical scroll; retain real vertical scrolling.
                    body.AutoScroll=false;body.PerformLayout();
                    body.AutoScroll=true;body.PerformLayout();
                    body.AutoScrollPosition=new Point(0,y);
                }finally{repairing=false;}
            }));
        }
        body.Layout+=(_,_)=>QueueRepair();
        body.SizeChanged+=(_,_)=>QueueRepair();
        body.HandleCreated+=(_,_)=>QueueRepair();
    }

    internal static void FitFlow(FlowLayoutPanel panel,Func<int,bool>? fitsWithoutScroll=null)
    {
        bool arranging = false,queued=false;
        void Fit()
        {
            if (arranging || panel.IsDisposed) return;
            arranging = true;
            try
            {
                int fullWidth=Math.Max(100,panel.Width-panel.Padding.Horizontal-4);
                int width=fitsWithoutScroll?.Invoke(fullWidth)==true?fullWidth:Math.Max(100,fullWidth-SystemInformation.VerticalScrollBarWidth);
                foreach (Control child in panel.Controls)
                {
                    int available = Math.Max(80, width-child.Margin.Horizontal);
                    if (child is Label label) { if(label.MaximumSize.Width!=available)label.MaximumSize = new Size(available, 0); }
                    else if (child is TableLayoutPanel or FlowLayoutPanel) {
                        if(child.MinimumSize.Width!=available)child.MinimumSize = new Size(available, 0);
                        if(child.MaximumSize.Width!=available)child.MaximumSize = new Size(available, 0);
                        if(child.Width!=available)child.Width = available;
                    }
                    else if (child is not Button&&child.Width!=available) child.Width = available;
                }
            }
            finally { arranging = false; }
        }
        panel.SizeChanged += (_, _) => Fit();
        // Parent scaling can resize children after SizeChanged. Fit once more
        // after that layout completes, using the final viewport and padding.
        panel.Layout+=(_,_)=>{
            if(arranging||queued||!panel.IsHandleCreated||panel.IsDisposed)return;queued=true;
            panel.BeginInvoke((Action)(()=>{queued=false;if(!panel.IsDisposed)Fit();}));
        };
        panel.ControlAdded += (_, _) => Fit();
        panel.HandleCreated += (_, _) => Fit();
        if(fitsWithoutScroll is not null)panel.VisibleChanged+=(_,_)=>Fit();
        Fit();
    }
}
