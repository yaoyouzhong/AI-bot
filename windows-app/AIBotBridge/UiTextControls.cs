namespace AIBotBridge;

internal static partial class UiText
{
    internal static void DeviceTitle(Form window,Func<string> deviceName,string key)=>Bind(window,target=>target.Text=deviceName()+" · "+Get(key));
    internal static void SetText(Control control, Value value) => SetText(control, value.Key, value.Arguments);
    // Explicit app-owned text only. No discovery by control text or content lookup.
    internal static T Localize<T>(T control, string key, params object?[] arguments) where T : Control
    {
        SetText(control, key, arguments);
        return control;
    }
    internal static void SetText(Control control, string key, params object?[] arguments) =>
        Bind(control, target => target.Text = Format(key, arguments));
    internal static void SetRawText(Control control, string text)
    {
        Unbind(control);
        if(control.Text!=text)control.Text = text;
    }
    internal static void BindPlaceholder(TextBox control, string key) =>
        Bind(control, target => target.PlaceholderText = Get(key), "placeholder");
    internal static void Options(UiTextComboBox control, params string[] keys)
    {
        control.Items.AddRange(keys.Select(key => (object)new Option(key)).ToArray());
        // Items retain identity/index; repainting cannot fire selection or reset drafts.
        Bind(control, target => target.Relabel(), "options");
    }
    internal static void FitOptions(UiTextComboBox control,int minimum=100)
    {
        void Fit(UiTextComboBox target) {
            int width=target.Items.Cast<object>().Select(item=>TextRenderer.MeasureText(item.ToString()??"",target.Font).Width).DefaultIfEmpty(0).Max()+SystemInformation.VerticalScrollBarWidth+20;
            target.Width=Math.Max(minimum,width);target.DropDownWidth=target.Width;
        }
        Bind(control,Fit,"option-width");control.FontChanged+=(_,_)=>Fit(control);
    }
    internal static void FitButton(Button control)
    {
        void Fit(){if(!control.IsDisposed)control.Width=Math.Max(control.MinimumSize.Width,TextRenderer.MeasureText(control.Text,control.Font).Width+control.Font.Height*2);}
        control.TextChanged+=(_,_)=>Fit();control.FontChanged+=(_,_)=>Fit();Fit();
    }
    private sealed record Option(string Key) { public override string ToString() => Get(Key); }
    internal static void Column(ColumnHeader column, string key) => Bind(column, target => target.Text = Get(key));
    internal static void Column(DataGridViewColumn column, string key) => Bind(column, target => target.HeaderText = Get(key));
    internal static void ToolTip(ToolTip tip, Control control, string key)
    {
        var weak = new WeakReference<ToolTip>(tip);
        Bind(control, target => { if (weak.TryGetTarget(out var value)) value.SetToolTip(target, Get(key)); }, "tooltip");
    }
    private static void Unbind(object owner, string slot = "text") =>
        Bindings.RemoveAll(binding => !binding.Owner.TryGetTarget(out var existing) || ReferenceEquals(existing, owner) && binding.Slot == slot);
}

internal sealed class UiTextComboBox : ComboBox
{
    private bool _relabeling;
    internal void Relabel()
    {
        int selected = SelectedIndex;
        _relabeling = true;
        BeginUpdate();
        try { RefreshItems(); SelectedIndex = selected; }
        finally { EndUpdate(); _relabeling = false; }
    }
    protected override void OnSelectedIndexChanged(EventArgs e) { if (!_relabeling) base.OnSelectedIndexChanged(e); }
    protected override void OnSelectedValueChanged(EventArgs e) { if (!_relabeling) base.OnSelectedValueChanged(e); }
    protected override void OnTextChanged(EventArgs e) { if (!_relabeling) base.OnTextChanged(e); }
}
