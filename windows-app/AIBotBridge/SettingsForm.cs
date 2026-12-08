using System.Globalization;

namespace AIBotBridge;

internal sealed class SettingsForm : Form
{
    private TableLayoutPanel? _selectedStocksPane;
    private bool _fittingStockColumns;
    private readonly BridgeSettings _settings;
    private readonly bool _includeDeviceSettings;
    private readonly TextBox _stockInput = new() { Name="stock-code", Dock=DockStyle.Fill, PlaceholderText="代码、中文名称或拼音" };
    private readonly UiTextComboBox _market = new() { Name="stock-market", DropDownStyle=ComboBoxStyle.DropDownList, Width=100 };
    private readonly ListView _stocks = new() { Name="stock-list", Dock=DockStyle.Fill, View=View.Details, FullRowSelect=true, HideSelection=false, MultiSelect=false, BorderStyle=BorderStyle.FixedSingle };
    private readonly Label _stockStatus = new() { AutoSize=true, Dock=DockStyle.Fill };
    private readonly Label _stockCount = new() { AutoSize=true, Margin=new(14,7,0,0) };
    private readonly IReadOnlyList<StockQuote> _quotes;
    private readonly StockSearchService _search;
    private readonly System.Windows.Forms.Timer _searchTimer=new(){Interval=350};
    private CancellationTokenSource? _searchStop;
    private int _searchGeneration;
    private bool _disposed;
    private readonly ListView _suggestions=new(){Name="stock-search-results",View=View.Details,FullRowSelect=true,MultiSelect=false,HideSelection=false,Dock=DockStyle.Fill,Height=110};
    private readonly TableLayoutPanel _suggestionPane=new(){AutoSize=true,Dock=DockStyle.Fill,ColumnCount=1,Visible=false,Margin=new(0,0,0,14)};
    private readonly Dictionary<string,string> _names=new(StringComparer.OrdinalIgnoreCase);
    private readonly NumericUpDown _screenSaver = new() { Minimum = 0, Maximum = 1440, Width = 100 };
    private readonly TextBox _serialPort = new() { Width = 120, CharacterCasing = CharacterCasing.Upper };

    internal SettingsForm(BridgeSettings? settings=null,bool includeDeviceSettings=true,IReadOnlyList<StockQuote>? quotes=null,StockSearchService? search=null)
    {
        SuspendLayout();
        // Reopened editors must see restores and edits made by other windows.
        _settings = settings ?? BridgeSettings.Load();settings=_settings;_includeDeviceSettings=includeDeviceSettings;
        _quotes=quotes??[];
        _search=search??new();
        UiText.SetText(this,includeDeviceSettings ? "stocks.window_device" : "stocks.window");UiText.BindPlaceholder(_stockInput,"stocks.input_placeholder");UiText.Bind(this,form=>form.RefreshStockLabels(),"stock-labels");
        AutoScaleDimensions = new SizeF(96, 96);
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = SettingsWindow.BodyFont();
        BackColor=Color.White;ForeColor=Color.FromArgb(32,43,59);
        MinimumSize = new Size(620, includeDeviceSettings ? 720 : 610);
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterScreen;
        ClientSize = new Size(720, includeDeviceSettings ? 760 : 620);

        UiText.Options(_market,"stocks.all_markets","stocks.market_sh","stocks.market_sz","stocks.market_bj","stocks.market_hk","stocks.market_us");_market.SelectedIndex=0;
        _stocks.Columns.Add(UiText.Get("stocks.name"),240);_stocks.Columns.Add(UiText.Get("stocks.market"),100);_stocks.Columns.Add(UiText.Get("stocks.symbol"),140);UiText.Column(_stocks.Columns[0],"stocks.name");UiText.Column(_stocks.Columns[1],"stocks.market");UiText.Column(_stocks.Columns[2],"stocks.symbol");
        foreach(string raw in settings.GetList("stock_symbols","sh000001").Distinct(StringComparer.OrdinalIgnoreCase)){string symbol=StockService.Normalize(raw);AddStock(symbol.Length>0?symbol:raw);}
        _stocks.SizeChanged+=(_,_)=>FitStockColumns();
        _stocks.FontChanged+=(_,_)=>FitStockColumns();
        if (int.TryParse(settings.Get("screensaver_timeout_minutes"), out var minutes))
            _screenSaver.Value = Math.Clamp(minutes, 0, 1440);
        _serialPort.Text = settings.Get("serial_port");

        var layout=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=8,Padding=new(24,24,24,8),Margin=Padding.Empty};layout.ColumnStyles.Add(new(SizeType.Percent,100));
        for(int i=0;i<8;i++)layout.RowStyles.Add(new(i==5?SizeType.Percent:SizeType.AutoSize,i==5?100:0));
        layout.Controls.Add(UiText.Localize(new Label{Text=UiText.Get("stocks.title"),AutoSize=true,Font=SettingsWindow.TitleFont(),Margin=new(0,0,0,8)},"stocks.title"),0,0);
        layout.Controls.Add(UiText.Localize(new Label{Text=UiText.Get("stocks.subtitle"),AutoSize=true,ForeColor=Color.FromArgb(88,101,119),Margin=new(0,0,0,20)},"stocks.subtitle"),0,1);
        var entry=new TableLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,ColumnCount=3,Margin=new(0,0,0,8)};entry.ColumnStyles.Add(new(SizeType.AutoSize));entry.ColumnStyles.Add(new(SizeType.Percent,100));entry.ColumnStyles.Add(new(SizeType.AutoSize));
        var add=UiText.Localize(new Button{Text=UiText.Get("stocks.search"),Name="search-stock",Margin=new(12,0,0,0)},"stocks.search");SettingsWindow.StyleButton(add);
        _market.Margin=new(0,2,10,0);_stockInput.Margin=new(0,2,0,0);entry.Controls.Add(_market,0,0);entry.Controls.Add(_stockInput,1,0);entry.Controls.Add(add,2,0);layout.Controls.Add(entry,0,2);
        _stockStatus.ForeColor=Color.FromArgb(88,101,119);_stockStatus.Margin=new(0,0,0,16);UiText.SetText(_stockStatus,"stocks.search_hint");layout.Controls.Add(_stockStatus,0,3);
        _suggestionPane.ColumnStyles.Add(new(SizeType.Percent,100));_suggestions.Columns.Add(UiText.Get("stocks.name"),240);_suggestions.Columns.Add(UiText.Get("stocks.market"),100);_suggestions.Columns.Add(UiText.Get("stocks.symbol"),140);UiText.Column(_suggestions.Columns[0],"stocks.name");UiText.Column(_suggestions.Columns[1],"stocks.market");UiText.Column(_suggestions.Columns[2],"stocks.symbol");_suggestions.Margin=Padding.Empty;_suggestionPane.Controls.Add(_suggestions,0,0);
        var pick=UiText.Localize(new Button{Text=UiText.Get("stocks.add_watchlist"),Name="add-stock",Enabled=false,Margin=new(0,6,0,0)},"stocks.add_watchlist");SettingsWindow.StyleButton(pick);
        _suggestionPane.Controls.Add(pick,0,1);layout.Controls.Add(_suggestionPane,0,4);
        _suggestions.SizeChanged+=(_,_)=>FitStockColumns();
        _suggestions.FontChanged+=(_,_)=>FitStockColumns();
        _suggestions.SelectedIndexChanged+=(_,_)=>pick.Enabled=_suggestions.SelectedItems.Count>0;
        void Pick(){if(_suggestions.SelectedItems.Count==0)return;var result=(StockSearchResult)_suggestions.SelectedItems[0].Tag!;if(!TryAddStocks(result.Symbol,0,out var error)){UiText.SetRawText(_stockStatus,error);return;}_names[result.Symbol]=result.Name;foreach(ListViewItem item in _stocks.Items)if((string)item.Tag! ==result.Symbol)item.Text=result.Name;_stockInput.Clear();UiText.SetText(_stockStatus,"stocks.added_pending");}
        pick.Click+=(_,_)=>Pick();_suggestions.DoubleClick+=(_,_)=>Pick();_suggestions.KeyDown+=(_,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;Pick();}};
        var selectedStocks=_selectedStocksPane=new TableLayoutPanel{Dock=DockStyle.Fill,ColumnCount=1,RowCount=2,Margin=Padding.Empty};selectedStocks.ColumnStyles.Add(new(SizeType.Percent,100));selectedStocks.RowStyles.Add(new(SizeType.AutoSize));selectedStocks.RowStyles.Add(new(SizeType.Percent,100));
        _stockCount.Margin=new(0,0,0,8);_stockCount.Font=new(Font,FontStyle.Bold);selectedStocks.Controls.Add(_stockCount,0,0);_stocks.Margin=Padding.Empty;selectedStocks.Controls.Add(_stocks,0,1);layout.Controls.Add(selectedStocks,0,5);
        var listActions=new FlowLayoutPanel{AutoSize=true,Dock=DockStyle.Fill,Margin=new(0,10,0,12)};
        var remove=UiText.Localize(new Button{Text=UiText.Get("common.remove_selected"),Name="remove-stock",Enabled=false,Margin=Padding.Empty},"common.remove_selected");SettingsWindow.StyleButton(remove);
        var up=UiText.Localize(new Button{Text=UiText.Get("stocks.up"),Name="up-stock",Enabled=false,Margin=new(10,0,0,0)},"stocks.up");var down=UiText.Localize(new Button{Text=UiText.Get("stocks.down"),Name="down-stock",Enabled=false,Margin=new(10,0,0,0)},"stocks.down");SettingsWindow.StyleButton(up);SettingsWindow.StyleButton(down);
        var batch=UiText.Localize(new LinkLabel{Text=UiText.Get("stocks.batch"),AutoSize=true,Margin=new(16,7,0,0)},"stocks.batch");batch.LinkClicked+=(_,_)=>ShowBatch();
        listActions.Controls.AddRange([remove,up,down,batch]);layout.Controls.Add(listActions,0,6);
        void QueueSearch(){if(_disposed)return;_searchGeneration++;_searchStop?.Cancel();_searchTimer.Stop();_suggestionPane.Visible=false;if(!string.IsNullOrWhiteSpace(_stockInput.Text))_searchTimer.Start();}
        _stockInput.TextChanged+=(_,_)=>QueueSearch();_market.SelectedIndexChanged+=(_,_)=>QueueSearch();_searchTimer.Tick+=async(_,_)=>{_searchTimer.Stop();await SearchStocksAsync();};
        add.Click+=async(_,_)=>{_searchTimer.Stop();await SearchStocksAsync();};_stockInput.KeyDown+=async(_,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;_searchTimer.Stop();await SearchStocksAsync();}else if(e.KeyCode==Keys.Down&&_suggestions.Items.Count>0&&_suggestionPane.Visible){e.SuppressKeyPress=true;_suggestions.Focus();_suggestions.Items[0].Selected=true;}};
        void SelectionActions(){int index=_stocks.SelectedIndices.Count>0?_stocks.SelectedIndices[0]:-1;remove.Enabled=index>=0;up.Enabled=index>0;down.Enabled=index>=0&&index<_stocks.Items.Count-1;}
        _stocks.SelectedIndexChanged+=(_,_)=>SelectionActions();
        void Move(int direction){if(_stocks.SelectedIndices.Count==0)return;int index=_stocks.SelectedIndices[0],next=index+direction;if(next<0||next>=_stocks.Items.Count)return;var item=_stocks.Items[index];_stocks.BeginUpdate();try{_stocks.Items.RemoveAt(index);_stocks.Items.Insert(next,item);item.Selected=true;item.Focused=true;item.EnsureVisible();}finally{_stocks.EndUpdate();}SelectionActions();}
        up.Click+=(_,_)=>Move(-1);down.Click+=(_,_)=>Move(1);
        remove.Click+=(_,_)=>{if(_stocks.SelectedItems.Count>0)_stocks.Items.Remove(_stocks.SelectedItems[0]);UpdateCount();};
        layout.SizeChanged+=(_,_)=>_stockStatus.MaximumSize=new(Math.Max(100,layout.ClientSize.Width-layout.Padding.Horizontal),0);
        if(includeDeviceSettings){
            var device=new TableLayoutPanel{AutoSize=true,ColumnCount=2,Margin=new(0,0,0,12)};device.ColumnStyles.Add(new(SizeType.AutoSize));device.ColumnStyles.Add(new(SizeType.Percent,100));
            device.Dock=DockStyle.Fill;AddRow(device,0,"stocks.screensaver",_screenSaver);AddRow(device,1,"stocks.serial_port",_serialPort);
            var note=UiText.Localize(new Label{Text=UiText.Get("stocks.device_note"),AutoSize=true,ForeColor=Color.FromArgb(88,101,119),Dock=DockStyle.Fill},"stocks.device_note");device.Controls.Add(note,0,2);device.SetColumnSpan(note,2);
            device.SizeChanged+=(_,_)=>note.MaximumSize=new(Math.Max(100,device.ClientSize.Width),0);layout.Controls.Add(device,0,7);
        }

        var save = UiText.Localize(new Button { Text = UiText.Get("common.save"), Name="save", AutoSize = true },"common.save");
        var cancel = UiText.Localize(new Button { Text = UiText.Get("common.cancel"), AutoSize = true, DialogResult = DialogResult.Cancel },"common.cancel");
        cancel.Click+=(_,_)=>Close();
        save.Click += (_, _) => SaveAndClose();
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
        buttons.Controls.Add(save);
        buttons.Controls.Add(cancel);
        var root = new TableLayoutPanel { Dock=DockStyle.Fill, ColumnCount=1, RowCount=2 };
        root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent,100));
        root.RowStyles.Add(new RowStyle(SizeType.Percent,100));root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        buttons.Dock=DockStyle.Fill;buttons.Padding=SettingsWindow.DialogActionPadding;buttons.Margin=Padding.Empty;
        SettingsWindow.StyleButton(save,true);SettingsWindow.StyleButton(cancel);
        var viewport=new Panel{Dock=DockStyle.Fill,AutoScroll=true,Name="stock-editor-viewport",Margin=Padding.Empty};
        layout.Dock=DockStyle.Top;layout.AutoSize=true;layout.AutoSizeMode=AutoSizeMode.GrowAndShrink;viewport.Controls.Add(layout);
        bool fittingViewport=false;
        void FitViewport() {
            if(fittingViewport||viewport.IsDisposed)return;fittingViewport=true;
            try {
                int width=Math.Max(100,viewport.Width-SystemInformation.VerticalScrollBarWidth);
                var minimum=new Size(width,Math.Max(0,viewport.ClientSize.Height));
                if(layout.MinimumSize!=minimum)layout.MinimumSize=minimum;
                if(layout.MaximumSize.Width!=width)layout.MaximumSize=new(width,0);
                if(layout.Width!=width)layout.Width=width;
                if(viewport.AutoScrollMinSize.Height!=layout.Height)viewport.AutoScrollMinSize=new(0,layout.Height);
            }finally{fittingViewport=false;}
        }
        viewport.SizeChanged+=(_,_)=>FitViewport();layout.SizeChanged+=(_,_)=>FitViewport();viewport.HandleCreated+=(_,_)=>FitViewport();
        root.Controls.Add(viewport,0,0);root.Controls.Add(buttons,0,1);Controls.Add(root);
        AcceptButton = save;
        CancelButton = cancel;
        cancel.CausesValidation=false;
        cancel.Click+=(_,_)=>Close();
        SettingsWindow.FitScreen(this);
        ResumeLayout(true);
    }

    internal void FocusSection(string? section)
    {
        if (section == "stocks") { _stockInput.Focus(); }
    }

    private static void AddRow(TableLayoutPanel layout, int row, string label, Control control)
    {
        layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        layout.Controls.Add(UiText.Localize(new Label { AutoSize = true, Anchor = AnchorStyles.Left },label), 0, row);
        control.Dock = DockStyle.Fill;
        control.Margin = new Padding(3, 8, 3, 8);
        layout.Controls.Add(control, 1, row);
    }

    private void SaveAndClose()
    {
        if(!TrySave(out var error)){Warn(error);return;}
        MessageBox.Show(this,UiText.Get("stocks.saved"), "AI-bot",MessageBoxButtons.OK, MessageBoxIcon.Information);
        DialogResult = DialogResult.OK;Close();
    }

    internal bool TrySave(out string error,string? directoryOverride=null)
    {
        if(!string.IsNullOrWhiteSpace(_stockInput.Text)){
            error=UiText.Get("stocks.pick_first");return false;
        }
        var symbols = StockSymbols;
        if (symbols.Length > 20 || symbols.Any(s=>!StockSearchService.ValidSymbol(s)))
        {
            error=UiText.Get("stocks.invalid_symbols");
            return false;
        }

        var port = _serialPort.Text.Trim().ToUpperInvariant();
        if (_includeDeviceSettings && port.Length > 0 && !(port.Length > 3 && port.StartsWith("COM", StringComparison.Ordinal) &&
                               port[3..].All(char.IsDigit)))
        {
            error=UiText.Get("stocks.invalid_port");
            return false;
        }

        var values = new Dictionary<string, string>(StringComparer.Ordinal)
        {
            ["stock_symbols"] = string.Join(',', symbols.Distinct(StringComparer.OrdinalIgnoreCase)),
            ["screensaver_timeout_minutes"] = decimal.ToInt32(_screenSaver.Value).ToString(CultureInfo.InvariantCulture),
            ["serial_port"] = port
        };
        if(!_includeDeviceSettings){values.Remove("screensaver_timeout_minutes");values.Remove("serial_port");}
        return _settings.SaveEditable(values,out error,directoryOverride);
    }

    private void RefreshStockLabels()
    {
        foreach(ListViewItem item in _stocks.Items) {
            string symbol=(string)item.Tag!;
            item.SubItems[1].Text=MarketTitle(symbol);
            if(!_names.ContainsKey(symbol)&&!_quotes.Any(q=>q.Symbol.Equals(symbol,StringComparison.OrdinalIgnoreCase)))item.Text=UiText.Get("stocks.name_pending");
        }
        foreach(ListViewItem item in _suggestions.Items)if(item.Tag is StockSearchResult result)item.SubItems[1].Text=MarketTitle(result.Symbol);
        FitStockColumns();
    }
    private void FitStockColumns()
    {
        if(_fittingStockColumns)return;_fittingStockColumns=true;
        try {
        foreach(var list in new[]{_stocks,_suggestions}) {
            if(list.Columns.Count<3)continue;
            int height=list.Font.Height*2+SystemInformation.HorizontalScrollBarHeight+16;
            if(list.IsHandleCreated&&list.Items.Count>0) {
                var first=list.Items[0].Bounds;
                if(first.Top>=0)height=Math.Max(height,first.Bottom+Math.Max(SystemInformation.HorizontalScrollBarHeight+2,list.Height-list.ClientSize.Height)+4);
            }
            var minimum=new Size(0,height);
            if(list.MinimumSize!=minimum)list.MinimumSize=minimum;
            string[] keys=["stocks.market","stocks.market_sh","stocks.market_sz","stocks.market_bj","stocks.market_hk","stocks.market_us","stocks.pending"];
            int market=keys.Max(key=>TextRenderer.MeasureText(UiText.Get(key),list.Font).Width)+Math.Max(12,list.Font.Height);
            if(list.Columns[1].Width!=market)list.Columns[1].Width=market;
            int width=Math.Max(200,list.ClientSize.Width-SystemInformation.VerticalScrollBarWidth-4);
            list.Columns[0].Width=Math.Max(100,width-market-list.Columns[2].Width);
        }
        if(_selectedStocksPane is {} pane) {
            var minimum=new Size(0,_stockCount.GetPreferredSize(Size.Empty).Height+_stockCount.Margin.Vertical+_stocks.MinimumSize.Height);
            if(pane.MinimumSize!=minimum)pane.MinimumSize=minimum;
        }
        }finally{_fittingStockColumns=false;}
    }
    private static string MarketTitle(string symbol)=>UiText.Get(symbol.Length>2?symbol[..2] switch {"sh"=>"stocks.market_sh","sz"=>"stocks.market_sz","bj"=>"stocks.market_bj","hk"=>"stocks.market_hk","us"=>"stocks.market_us",_=>"stocks.pending"}:"stocks.pending");
    internal string EditFingerprint=>System.Text.Json.JsonSerializer.Serialize(new {Symbols=StockSymbols,Query=_stockInput.Text,Market=_market.SelectedIndex,ScreenSaver=_screenSaver.Value,Port=_serialPort.Text});
    internal string[] StockSymbols=>_stocks.Items.Cast<ListViewItem>().Select(item=>(string)item.Tag!).ToArray();
    internal bool TryAddStocks(string input,int marketIndex,out string error)
    {
        string[] prefixes=["","sh","sz","bj","hk","us"];
        var raw=input.Replace('，',',').Replace('\r',',').Replace('\n',',').Split(',',StringSplitOptions.RemoveEmptyEntries|StringSplitOptions.TrimEntries);
        var symbols=new List<string>();
        foreach(string item in raw){
            string candidate=item.Trim();bool prefixed=candidate.Length>2&&prefixes.Skip(1).Contains(candidate[..2],StringComparer.OrdinalIgnoreCase);
            if(!prefixed){
                if(marketIndex>0&&marketIndex<prefixes.Length)candidate=prefixes[marketIndex]+candidate;
                else if(candidate.Length==5&&candidate.All(char.IsDigit))candidate="hk"+candidate;
                else if(candidate.Any(char.IsLetter)&&candidate.All(c=>char.IsAsciiLetterOrDigit(c)||c is '.' or '^' or '-'))candidate="us"+candidate;
            }
            string symbol=StockService.Normalize(candidate);
            if(!StockSearchService.ValidSymbol(symbol)){error=UiText.Format("stocks.unrecognized",item);return false;}
            symbols.Add(symbol);
        }
        if(symbols.Count==0){error=UiText.Get("stocks.enter_symbol");return false;}
        var additions=symbols.Distinct(StringComparer.OrdinalIgnoreCase).Except(StockSymbols,StringComparer.OrdinalIgnoreCase).ToArray();
        if(StockSymbols.Length+additions.Length>20){error=UiText.Get("stocks.limit");return false;}
        foreach(string symbol in additions)AddStock(symbol);
        error=string.Empty;return true;
    }
    private void AddStock(string symbol)
    {
        string market=symbol.Length>2?symbol[..2] switch{"sh"=>UiText.Get("stocks.market_sh"),"sz"=>UiText.Get("stocks.market_sz"),"bj"=>UiText.Get("stocks.market_bj"),"hk"=>UiText.Get("stocks.market_hk"),"us"=>UiText.Get("stocks.market_us"),_=>UiText.Get("stocks.pending")}:UiText.Get("stocks.pending");
        string name=_names.GetValueOrDefault(symbol)??_quotes.FirstOrDefault(q=>q.Symbol.Equals(symbol,StringComparison.OrdinalIgnoreCase))?.Name??UiText.Get("stocks.name_pending");
        _stocks.Items.Add(new ListViewItem([name,market,StockService.DisplayCode(symbol)]){Tag=symbol});UpdateCount();
    }
    private void UpdateCount()=>UiText.SetText(_stockCount,"stocks.count",_stocks.Items.Count);

    internal async Task SearchStocksAsync()
    {
        if(_disposed)return;
        _searchTimer.Stop();string query=_stockInput.Text.Trim();if(query.Length==0)return;
        _searchStop?.Cancel();_searchStop?.Dispose();var stop=_searchStop=new();int generation=++_searchGeneration;int market=_market.SelectedIndex;
        _stockStatus.ForeColor=Color.FromArgb(88,101,119);UiText.SetText(_stockStatus,"stocks.searching");
        try{
            var results=await _search.SearchAsync(query,stop.Token);
            if(_disposed||IsDisposed||stop.IsCancellationRequested||generation!=_searchGeneration)return;
            string[] prefixes=["","sh","sz","bj","hk","us"];
            if(market>0)results=results.Where(r=>r.Symbol.StartsWith(prefixes[market],StringComparison.Ordinal)).ToArray();
            _suggestions.Items.Clear();foreach(var result in results)_suggestions.Items.Add(new ListViewItem([result.Name,MarketTitle(result.Symbol),StockService.DisplayCode(result.Symbol)]){Tag=result});
            int rowHeight=_suggestions.Font.Height+(int)Math.Ceiling(6*_suggestions.DeviceDpi/96d);
            _suggestions.Height=rowHeight*(Math.Clamp(results.Length,1,4)+1)+8;
            _suggestionPane.Visible=results.Length>0;
            if(results.Length>0)UiText.SetText(_stockStatus,"stocks.found",results.Length);else UiText.SetText(_stockStatus,"stocks.no_results");
        }catch(OperationCanceledException) when(stop.IsCancellationRequested){}
        catch(Exception ex) when(ex is HttpRequestException or IOException or System.Text.Json.JsonException or ArgumentException or OperationCanceledException){if(!_disposed&&!IsDisposed&&generation==_searchGeneration){_suggestionPane.Visible=false;_stockStatus.ForeColor=Color.Firebrick;UiText.SetText(_stockStatus,"stocks.search_failed");}}
    }
    private void ShowBatch()
    {
        using var form=UiText.Localize(new Form{Text=UiText.Get("stocks.batch_window"),Font=Font,ClientSize=new(480,270),StartPosition=FormStartPosition.CenterParent},"stocks.batch_window");
        var root=new TableLayoutPanel{Dock=DockStyle.Fill,Padding=new(16),ColumnCount=1,RowCount=3};root.ColumnStyles.Add(new(SizeType.Percent,100));root.RowStyles.Add(new(SizeType.AutoSize));root.RowStyles.Add(new(SizeType.Percent,100));root.RowStyles.Add(new(SizeType.AutoSize));
        var hint=UiText.Localize(new Label{Text=UiText.Get("stocks.batch_note"),AutoSize=true,Dock=DockStyle.Fill},"stocks.batch_note");var input=new TextBox{Multiline=true,Dock=DockStyle.Fill,ScrollBars=ScrollBars.Vertical};var add=UiText.Localize(new Button{Text=UiText.Get("birthday.add")},"birthday.add");SettingsWindow.StyleButton(add,true);
        root.Controls.Add(hint,0,0);root.Controls.Add(input,0,1);root.Controls.Add(add,0,2);form.Controls.Add(root);
        add.Click+=(_,_)=>{if(!TryAddStocks(input.Text,_market.SelectedIndex,out var error)){UiText.SetRawText(hint,error);return;}form.Close();};SettingsWindow.FitScreen(form);form.ShowDialog(this);
    }
    protected override void Dispose(bool disposing){if(disposing&&!_disposed){_disposed=true;_searchTimer.Dispose();_searchStop?.Cancel();_searchStop?.Dispose();_searchStop=null;}base.Dispose(disposing);}

    private static void Warn(string message) => MessageBox.Show(message, UiText.Get("stocks.settings"),
        MessageBoxButtons.OK, MessageBoxIcon.Warning);
}
