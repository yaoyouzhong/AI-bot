namespace AIBotBridge;

// Keep the action separate from its current state, and acknowledge the verified result.
internal sealed class StartupSettingControl : TableLayoutPanel
{
    private readonly Func<bool> _read;
    private readonly Func<bool,Task> _change;
    private readonly Label _state=new(){Name="startup-state",AutoSize=true,Anchor=AnchorStyles.Right,Margin=new Padding(12,0,0,0)};
    private readonly Label _feedback=new(){Name="startup-feedback",AutoSize=true,Visible=false,Dock=DockStyle.Fill,Margin=new Padding(0,8,0,0)};
    private readonly CheckBox _toggle=new(){Name="startup-toggle",Text=UiText.Get("desktop.run_ai_bot_when_you_sign_in_to_windows"),AutoSize=true,AutoCheck=false,Margin=new Padding(0,10,0,0)};
    private bool _enabled,_busy;

    internal StartupSettingControl(Func<bool> read,Func<bool,Task> change)
    {
        _read=read;_change=change;Name="startup-setting";AutoSize=true;ColumnCount=3;RowCount=3;Font=new Font("Microsoft YaHei UI",9F);
        Padding=new Padding(16,6,16,6);Margin=new Padding(0,4,0,0);BackColor=Color.FromArgb(247,249,252);
        ColumnStyles.Add(new(SizeType.AutoSize));ColumnStyles.Add(new(SizeType.Percent,100));ColumnStyles.Add(new(SizeType.AutoSize));
        for(int i=0;i<3;i++)RowStyles.Add(new(SizeType.AutoSize));
        var title=new Label{Text=UiText.Get("desktop.launch_at_login"),AutoSize=true,Anchor=AnchorStyles.Left,Margin=Padding.Empty};
        title.Font=new Font(title.Font,FontStyle.Bold);
        Controls.Add(title,0,0);Controls.Add(_state,2,0);
        UiText.Bind(title,label=>label.Text=UiText.Get("desktop.launch_at_login"));
        UiText.Bind(_toggle,toggle=>toggle.Text=UiText.Get("desktop.run_ai_bot_when_you_sign_in_to_windows"));
        Controls.Add(_toggle,0,1);SetColumnSpan(_toggle,3);
        Controls.Add(_feedback,0,2);SetColumnSpan(_feedback,3);
        bool arranging=false;
        void Fit(){
            if(arranging||ClientSize.Width<=Padding.Horizontal)return;
            arranging=true;SuspendLayout();
            try{
                int width=ClientSize.Width-Padding.Horizontal;
                int gap=Math.Max(4,Font.Height/2);
                bool inline=title.GetPreferredSize(Size.Empty).Width+_state.GetPreferredSize(Size.Empty).Width+_state.Margin.Horizontal+
                    _toggle.GetPreferredSize(Size.Empty).Width+gap*2<=width;
                if(inline&&GetRow(_toggle)!=0){SetColumnSpan(_toggle,1);SetCellPosition(_toggle,new(1,0));}
                if(!inline&&GetRow(_toggle)==0){SetCellPosition(_toggle,new(0,1));SetColumnSpan(_toggle,3);}
                var margin=inline?new Padding(gap,0,gap,0):new Padding(0,Math.Max(2,gap/2),0,0);
                if(_toggle.Margin!=margin)_toggle.Margin=margin;
                if(_feedback.MaximumSize.Width!=width)_feedback.MaximumSize=new(width,0);
            }finally{ResumeLayout(true);arranging=false;}
        }
        _toggle.Anchor=AnchorStyles.Left;
        SizeChanged+=(_,_)=>Fit();FontChanged+=(_,_)=>Fit();title.TextChanged+=(_,_)=>Fit();_toggle.TextChanged+=(_,_)=>Fit();_state.TextChanged+=(_,_)=>Fit();
        _toggle.Click+=async(_,_)=>await ChangeAsync();RefreshState();
        UiText.Bind(this,control=>{if(!control._busy)control.RefreshState();Fit();});
    }

    internal void RefreshState()
    {
        if(_busy||IsDisposed)return;
        try{bool current=_read();if(current!=_enabled)Feedback("");_enabled=current;ShowState();}
        catch(Exception ex){_state.Text=UiText.Get("desktop.status_unknown");_state.ForeColor=Color.Firebrick;_toggle.Enabled=false;Feedback(UiText.Get("desktop.could_not_read")+ex.Message,true);}
    }
    private void ShowState()
    {
        _state.Text=_enabled?UiText.Get("desktop.enabled"):UiText.Get("startup.disabled_state");_state.ForeColor=_enabled?Color.FromArgb(24,123,72):Color.DimGray;
        _toggle.Checked=_enabled;_toggle.AccessibleName=UiText.Get("desktop.launch_at_login");_toggle.Enabled=true;
    }
    private void Feedback(string text,bool error=false){UiText.Bind(_feedback,label=>SetFeedback(label,text,error));}
    private void FeedbackKey(string key,bool error=false,params object?[] args){UiText.Bind(_feedback,label=>SetFeedback(label,UiText.Format(key,args),error));}
    private static void SetFeedback(Label label,string text,bool error)
    {
        label.Text=text;label.Visible=!string.IsNullOrEmpty(text);
        label.ForeColor=error?Color.Firebrick:Color.FromArgb(24,123,72);
    }
    internal async Task ChangeAsync()
    {
        if(_busy||!_toggle.Enabled||IsDisposed)return;
        bool target=!_enabled;_busy=true;_toggle.Checked=target;_toggle.Enabled=false;
        _state.Text=target?UiText.Get("desktop.enabling"):UiText.Get("desktop.disabling");_state.ForeColor=Color.DimGray;Feedback("");
        try{
            await _change(target);
            if(IsDisposed)return;
            _enabled=_read();
            if(_enabled!=target)throw new IOException(UiText.Get("desktop.the_setting_did_not_take_effect_try_again"));
            FeedbackKey(target?"startup.enabled_hint":"startup.disabled_hint");
        }catch(Exception ex){
            if(IsDisposed)return;
            try{_enabled=_read();}catch{ /* Preserve the action's error and last known state. */ }
            FeedbackKey(target?"startup.enable_failed":"startup.disable_failed",true,ex.Message);
        }finally{_busy=false;if(!IsDisposed)ShowState();}
    }
}
