namespace AIBotBridge;

internal static partial class UiText
{
    private sealed record Binding(WeakReference<object> Owner, string Slot, Action<object> Update);
    private static readonly List<Binding> Bindings = [];
    internal static void Bind<T>(T owner, Action<T> update, string slot = "text") where T : class
    {
        Bindings.RemoveAll(binding => !binding.Owner.TryGetTarget(out var existing) || ReferenceEquals(existing, owner) && binding.Slot == slot);
        Bindings.Add(new(new(owner), slot, target => update((T)target)));
        update(owner);
    }
    static partial void RefreshBindings()
    {
        var pending = Bindings.ToArray().Select(binding => (binding, owner: binding.Owner.TryGetTarget(out var owner) ? owner : null))
            .Where(item => item.owner is not null and not Control { IsDisposed: true } and not ToolStripItem { IsDisposed: true }).ToArray();
        var suspended = new HashSet<Control>(ReferenceEqualityComparer.Instance);
        var order = new List<Control>();
        void SuspendChain(Control? control)
        {
            if (control is null || control.IsDisposed || !suspended.Add(control)) return;
            SuspendChain(control.Parent);
            control.SuspendLayout();
            order.Add(control);
        }
        try
        {
            // Relabel existing controls in one layout batch rather than laying
            // out the same form again for every changed label and option.
            foreach (var (_, owner) in pending)
                SuspendChain(owner switch { Control control => control, ToolStripItem item => item.Owner, _ => null });
            foreach (var (binding, owner) in pending)
                if (owner is not Control { IsDisposed: true } and not ToolStripItem { IsDisposed: true }) binding.Update(owner!);
        }
        finally
        {
            for (int i = order.Count - 1; i >= 0; i--)
                if (!order[i].IsDisposed) order[i].ResumeLayout(true);
        }
        Bindings.RemoveAll(binding => !binding.Owner.TryGetTarget(out var owner) || owner is Control { IsDisposed: true } || owner is ToolStripItem { IsDisposed: true });
    }
}
