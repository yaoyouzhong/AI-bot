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
        foreach (var binding in Bindings.ToArray())
            if (binding.Owner.TryGetTarget(out var owner) && owner is not Control { IsDisposed: true } && owner is not ToolStripItem { IsDisposed: true }) binding.Update(owner);
        Bindings.RemoveAll(binding => !binding.Owner.TryGetTarget(out var owner) || owner is Control { IsDisposed: true } || owner is ToolStripItem { IsDisposed: true });
    }
}
