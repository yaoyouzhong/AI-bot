using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace AIBotBridge;

internal sealed class QuotaTrendForm : Form
{
    private readonly QuotaHistory _history;
    private readonly UiTextComboBox _range = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 100 };
    private readonly UiTextComboBox _metric = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 210 };
    private readonly Label _updated = new() { AutoSize = true, Dock = DockStyle.Fill, ForeColor = Color.DimGray };
    private readonly Label _note = new() { AutoSize = true, Dock = DockStyle.Fill };
    private readonly TabControl _views = new() { Dock = DockStyle.Fill };
    private readonly DataGridView _table = new() { Dock = DockStyle.Fill, ReadOnly = true, AllowUserToAddRows = false, AllowUserToDeleteRows = false, RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BackgroundColor = Color.White, BorderStyle = BorderStyle.None };
    private readonly TrendCanvas _chart = new() { Dock = DockStyle.Fill };
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 30000 };
    internal QuotaTrendForm(QuotaHistory? history = null,bool presentationOnly=false)
    {
        _history = history ?? QuotaHistory.Shared;
        SuspendLayout();
        UiText.SetText(this,"history.codex_title");AutoScaleDimensions=new SizeF(96,96);AutoScaleMode=AutoScaleMode.Dpi;
        Font = SettingsWindow.BodyFont();
        ClientSize = new Size(850, 500); MinimumSize = new Size(640, 420); BackColor = Color.White;
        StartPosition = FormStartPosition.Manual;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(24), RowCount = 4, ColumnCount = 1 };
        layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        for (int i = 0; i < 2; i++) layout.RowStyles.Add(new(SizeType.AutoSize));
        layout.RowStyles.Add(new(SizeType.Percent, 100)); layout.RowStyles.Add(new(SizeType.AutoSize));
        var controls = new FlowLayoutPanel { Dock = DockStyle.Fill, AutoSize = true, WrapContents = true, Margin = new Padding(0, 0, 0, 8) };
        UiText.Options(_range,"history.range7","history.range30");UiText.FitOptions(_range,100); _range.SelectedIndex = 0;
        _metric.Width = 220;
        _metric.Margin = new Padding(0, 0, 10, 0); _range.Margin = Padding.Empty;
        UiText.Options(_metric,"history.daily_metric","history.hourly_metric");UiText.FitOptions(_metric,220); _metric.SelectedIndex = 0;
        controls.Controls.AddRange([_metric, _range]);
        var chartPage = UiText.Localize(new TabPage { BackColor = Color.White, Padding = new Padding(8) },"history.chart");
        var tablePage = UiText.Localize(new TabPage { BackColor = Color.White, Padding = new Padding(8) },"history.details");
        chartPage.Controls.Add(_chart); tablePage.Controls.Add(_table); _views.TabPages.AddRange([chartPage, tablePage]);
        layout.Controls.Add(controls, 0, 0); layout.Controls.Add(_updated, 0, 1); layout.Controls.Add(_views, 0, 2); layout.Controls.Add(_note, 0, 3); Controls.Add(layout);
        _updated.Margin = new Padding(0, 0, 0, 10);
        _note.Margin = new Padding(0, 10, 0, 0);
        _note.ForeColor = Color.DimGray;
        layout.SizeChanged += (_, _) => {
            var maximum = new Size(Math.Max(1, layout.ClientSize.Width - layout.Padding.Horizontal), 0);
            _note.MaximumSize = maximum; _updated.MaximumSize = maximum;
        };
        _table.SelectionMode = DataGridViewSelectionMode.FullRowSelect; _table.MultiSelect = false;
        _table.AutoSizeRowsMode = DataGridViewAutoSizeRowsMode.AllCells;
        _table.DefaultCellStyle.Padding = new Padding(6); _table.ColumnHeadersDefaultCellStyle.Padding = new Padding(6);
        _table.AlternatingRowsDefaultCellStyle.BackColor = Color.FromArgb(245, 248, 250);
        _table.EnableHeadersVisualStyles = false; _table.ColumnHeadersDefaultCellStyle.BackColor = Color.FromArgb(235, 241, 244);
        _table.ColumnHeadersDefaultCellStyle.SelectionBackColor = Color.FromArgb(235, 241, 244);
        _table.ColumnHeadersDefaultCellStyle.SelectionForeColor = Color.FromArgb(45, 63, 72);
        _table.DefaultCellStyle.SelectionBackColor = Color.FromArgb(220, 239, 241);
        _table.DefaultCellStyle.SelectionForeColor = Color.FromArgb(23, 85, 106);
        _table.CellBorderStyle = DataGridViewCellBorderStyle.SingleHorizontal;
        _table.GridColor = Color.FromArgb(225, 232, 235);
        _table.AllowUserToResizeRows = false;
        _table.ColumnHeadersHeightSizeMode = DataGridViewColumnHeadersHeightSizeMode.AutoSize;
        _range.SelectedIndexChanged += (_, _) => RefreshHistory(); _metric.SelectedIndexChanged += (_, _) => RefreshHistory();
        VisibleChanged += (_, _) => {
            if (!Visible) { _timer.Stop(); return; }
            if(!presentationOnly) {
                var area = Screen.FromPoint(Cursor.Position).WorkingArea;
                Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
                Location = new Point(area.Left + (area.Width - Width) / 2, area.Top + (area.Height - Height) / 2);
            }
            RefreshHistory(); _timer.Start();
        };
        _timer.Tick += (_, _) => RefreshHistory();
        _chart.Selected += i => { if (i >= 0 && i < _table.Rows.Count) { _views.SelectedIndex = 1; _table.ClearSelection(); _table.Rows[i].Selected = true; _table.FirstDisplayedScrollingRowIndex = i; } };
        RefreshHistory();
        AutoScaleDimensions = new SizeF(96, 96); AutoScaleMode = AutoScaleMode.Dpi;
        SettingsWindow.AddTitle(layout,UiText.Get("history.title"));UiText.SetText(layout.Controls.OfType<Label>().Single(c=>c.Name=="page-title"),"history.title");
        UiText.Bind(this,form=>form.PresentHistory(),"history");SettingsWindow.FitScreen(this);
        ResumeLayout(true);
    }
    internal void SetTestView(int metric, int range, bool details) { _metric.SelectedIndex = metric; _range.SelectedIndex = range; _views.SelectedIndex = details ? 1 : 0; }
    internal string DetailText => _updated.Text;
    internal int DisplayedDays => _table.Rows.Count;
    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")]
    private static extern bool ShowWindow(IntPtr window, int command);

    internal void ShowForUser()
    {
        Show();
        // STARTUPINFO/SW_HIDE from a background launcher can suppress the first
        // native ShowWindow even though WinForms has already set Visible=true.
        if (!IsWindowVisible(Handle)) ShowWindow(Handle, 5 /* SW_SHOW */);
        Activate();
    }
    private QuotaObservation[] _cachedRows=[];
    private DateTimeOffset _cachedNow;
    private string? _cachedError;
    private void RefreshHistory() { _cachedRows=_history.Read();_cachedNow=TimeZoneInfo.ConvertTime(DateTimeOffset.UtcNow,QuotaHistory.StatisticsZone);_cachedError=_history.Error;PresentHistory(); }
    private void PresentHistory()
    {
        int days = _range.SelectedIndex == 0 ? 7 : 30;
        var rows = _cachedRows; var now = _cachedNow;
        var today = DateOnly.FromDateTime(now.DateTime);
        var daily = QuotaHistory.Daily(rows, today, days, QuotaHistory.StatisticsZone);
        // Do not draw dates before recording began; gaps inside the recorded period stay unknown.
        if (rows.FirstOrDefault() is { } first)
            daily = daily.Where(x => x.Day >= DateOnly.FromDateTime(TimeZoneInfo.ConvertTime(first.At, QuotaHistory.StatisticsZone).DateTime)).ToArray();
        var latest = rows.LastOrDefault();
        _updated.Text = latest is not null
            ? UiText.Format("history.recorded_at",TimeZoneInfo.ConvertTime(rows[0].At,QuotaHistory.StatisticsZone).ToString("MM-dd HH:mm"),TimeZoneInfo.ConvertTime(latest.At,QuotaHistory.StatisticsZone).ToString("MM-dd HH:mm"))
            : UiText.Get("history.baseline");
        var selected = _table.SelectedRows.Count > 0 ? _table.SelectedRows[0].Index : -1;
        var scroll = _table.FirstDisplayedScrollingRowIndex;
        _table.Columns.Clear(); _table.Rows.Clear();
        if (_metric.SelectedIndex == 0)
        {
            var average = QuotaHistory.AverageRecorded(daily, today);
            _updated.Text += average.Value is double mean
                ? UiText.Format("history.daily_average",mean.ToString("0.##"),average.Days)
                : UiText.Get("history.no_average");
            foreach (var title in new[] { UiText.Get("history.date"), UiText.Get("history.recorded"), UiText.Get("history.samples"), UiText.Get("history.notes") }) _table.Columns.Add(title, title);
            var widths = new[] { 80, 115, 75 };
            for (int i = 0; i < widths.Length; i++) {
                _table.Columns[i].AutoSizeMode = DataGridViewAutoSizeColumnMode.None;
                _table.Columns[i].Width = Math.Max((int)Math.Round(widths[i] * DeviceDpi / 96f),TextRenderer.MeasureText(_table.Columns[i].HeaderText,_table.ColumnHeadersDefaultCellStyle.Font??_table.Font).Width+24);
                _table.Columns[i].DefaultCellStyle.Alignment = i == 0 ? DataGridViewContentAlignment.MiddleLeft : DataGridViewContentAlignment.MiddleRight;
                _table.Columns[i].HeaderCell.Style.Alignment = _table.Columns[i].DefaultCellStyle.Alignment;
            }
            _table.Columns[1].ToolTipText = UiText.Get("history.unit_tip");
            foreach (var day in daily) _table.Rows.Add(day.Day.ToString("MM-dd"), day.Growth?.ToString("0.##") ?? "--", day.Samples,
                string.Join("；", new[] {
                    day.CarryOver > 0 ? UiText.Format("history.carry",day.CarryOver.ToString("0.##")) : null,
                    day.Resets > 0 ? UiText.Format("history.resets",day.Resets) : null,
                    day.UncertainResets > 0 ? UiText.Format("history.uncertain",day.UncertainResets) : null,
                    day.WindowChanges > 0 ? UiText.Format("history.windows_changed",day.WindowChanges) : null,
                    day.Gaps > 0 ? (day.Partial ? UiText.Get("history.gaps_partial") : UiText.Get("history.gaps_covered")) : null,
                    day.Samples == 0 ? UiText.Get("history.not_collected") : day.Day == today ? UiText.Get("history.in_progress") : day.Partial ? UiText.Get("history.partial") : UiText.Get("history.complete")
                }.Where(x => x is not null)));
            _table.Columns[3].DefaultCellStyle.WrapMode = DataGridViewTriState.True;
            _table.Columns[3].FillWeight = 190;
            _chart.Set(daily.Select(x => x.Growth).ToArray(), daily.Select(x => x.Day.ToString("MM-dd")).ToArray(), false);
        }
        else
        {
            foreach (var title in new[] { UiText.Get("history.sample_at"), UiText.Get("history.used"), UiText.Get("history.reset_at") }) _table.Columns.Add(title, title);
            var samples = rows.Where(x => x.At >= now.AddDays(-days) && x.FiveHour.HasValue).ToArray();
            // Show bounded hourly last samples; actual daily totals use every stored observation.
            var hourly = samples.GroupBy(x => x.At.ToUnixTimeSeconds() / 3600).Select(x => x.Last()).ToArray();
            foreach (var item in hourly) _table.Rows.Add(item.At.ToLocalTime().ToString("MM-dd HH:mm"), item.FiveHour!.Value.ToString("0.##"), item.FiveHourReset?.ToLocalTime().ToString("MM-dd HH:mm") ?? "--");
            _chart.Set(hourly.Select(x => x.FiveHour).ToArray(), hourly.Select(x => x.At.ToLocalTime().ToString("MM-dd HH:mm")).ToArray(), true);
        }
        foreach (DataGridViewColumn column in _table.Columns) column.SortMode = DataGridViewColumnSortMode.NotSortable;
        if (_table.Rows.Count > 0) {
            if (selected >= 0) _table.CurrentCell = _table.Rows[Math.Min(selected, _table.Rows.Count - 1)].Cells[0];
            else { _table.CurrentCell = null; _table.ClearSelection(); }
            if (scroll >= 0) _table.FirstDisplayedScrollingRowIndex = Math.Min(scroll, _table.Rows.Count - 1);
        }
        _note.Text = _cachedError ?? (_metric.SelectedIndex == 0
            ? UiText.Get("history.daily_note")
            : UiText.Get("history.hourly_note"));
    }
    protected override void Dispose(bool disposing) { if (disposing) _timer.Dispose(); base.Dispose(disposing); }
    private sealed class TrendCanvas : Control
    {
        private double?[] _values = []; private string[] _labels = []; private bool _points;
        internal event Action<int>? Selected;
        internal TrendCanvas() { DoubleBuffered = true; BackColor = Color.White; }
        internal void Set(double?[] values, string[] labels, bool points) { _values = values; _labels = labels; _points = points; Invalidate(); }
        protected override void OnMouseClick(MouseEventArgs e) { float scale = DeviceDpi / 96f, x = e.X / scale, width = Width / scale; if (_values.Length > 0 && x >= 48 && x < width - 28) Selected?.Invoke(Math.Clamp((int)((x - 48) / Math.Max(1f, (width - 76f) / _values.Length)), 0, _values.Length - 1)); }
        protected override void OnPaint(PaintEventArgs e)
        {
            base.OnPaint(e); var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            if (!_values.Any(x => x.HasValue)) { TextRenderer.DrawText(g, UiText.Get("history.empty_chart"), Font, ClientRectangle, Color.DimGray, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter); return; }
            float scale = DeviceDpi / 96f; g.ScaleTransform(scale, scale);
            using var chartFont = new Font("Microsoft YaHei UI", 13, FontStyle.Regular, GraphicsUnit.Pixel);
            float left = 48, top = 36, h = Math.Max(20, Height / scale - (_points ? 100 : 78)), width = Math.Max(1, Width / scale - 76);
            g.DrawString(_points ? UiText.Get("history.used_axis") : UiText.Get("history.recorded_axis"), chartFont, Brushes.DimGray, left, 0);
            double max = _points ? 100 : Math.Max(4, Math.Ceiling(_values.Max(x => x ?? 0) / 4) * 4);
            using var grid = new Pen(Color.FromArgb(220, 228, 231)); using var fill = new SolidBrush(Color.FromArgb(28, 139, 147));
            for (int tick = 0; tick <= 4; tick++) { float y = top + h * tick / 4; g.DrawLine(grid, left, y, left + width, y); g.DrawString((max * (4 - tick) / 4).ToString("0.#"), chartFont, Brushes.DimGray, 0, y - 9); }
            float step = width / _values.Length;
            for (int i = 0; i < _values.Length; i++)
            {
                float x = left + step * i;
                if (_values[i] is double value) { float size = (float)(value / max * h); if (_points) g.FillEllipse(fill, x + step / 2 - 2, top + h - size - 2, 4, 4); else { float barWidth = Math.Clamp(step * .6f, 2, 44); g.FillRectangle(fill, x + (step - barWidth) / 2, top + h - Math.Max(1, size), barWidth, Math.Max(1, size)); } }
                else if (!_points) g.DrawString("--", chartFont, Brushes.Gray, x + step * .2f, top + h - 18);
                if (!_points && _values[i] is double amount && step >= 32) {
                    using var valueFormat = new StringFormat { Alignment = StringAlignment.Center };
                    g.DrawString(amount.ToString("0.##"), chartFont, Brushes.DimGray,
                        new RectangleF(x - 4, top + h - (float)(amount / max * h) - 21, step + 8, 20), valueFormat);
                }
                int labelEvery = Math.Max(1, (int)Math.Ceiling(_values.Length / Math.Max(1f, width / 78)));
                if (i % labelEvery == 0) {
                    var label = _points ? _labels[i].Replace(" ", "\n") : _labels[i];
                    using var format = new StringFormat { Alignment = StringAlignment.Center };
                    g.DrawString(label, chartFont, Brushes.DimGray, new RectangleF(x + step / 2 - 35, top + h + 8, 70, 44), format);
                }
            }
        }
    }
}
