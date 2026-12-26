using System.Collections;
using System.Runtime.ExceptionServices;

namespace UIFramework.Mvvm;

internal sealed partial class BindingScope
{
    internal sealed class ListSource
    {
        internal readonly Path Path;
        private object[]? _snapshot;

        internal ListSource(BindingScope scope, string source)
        {
            Path = new Path(scope, source, true);
            Path.Changed += () => _snapshot = null;
        }

        internal IReadOnlyList<object>? Read(TypedConnection _)
        {
            return Path.Read(true) switch
            {
                null => null,
                IReadOnlyList<object> items => items,
                // Engine assets can expose only IEnumerable. Snapshot once per replacement.
                IEnumerable source => _snapshot ??= source.Cast<object>().ToArray(),
                _ => throw new InvalidOperationException("A list source must be enumerable.")
            };
        }

        internal void Suspend()
        {
            _snapshot = null;
            Path.UnsubscribeFrom(1);
        }
    }

    private void BindList(BindingRule rule, object target, bool preview)
    {
        if (target is not ISerializedListViewport view)
            throw new InvalidCastException("A serialized collection requires a ListView with row bindings.");
        if (view.State.Binding != null) throw new InvalidOperationException("The ListView is already bound.");
        if (string.IsNullOrWhiteSpace(rule.ItemKey)) throw new ArgumentException("Specify a stable item key.");

        object Key(object item)
        {
            if (item is not IMvvmObject model)
                throw new InvalidOperationException("List item must be a woven ViewModel: " + item.GetType().FullName);
            return model.Read(rule.ItemKey)!;
        }

        void Setup(IUINode node, BindingSource<object> source)
        {
            var scope = MvvmExtensions.Scope(node.Node);
            bool initialized = false;
            ((IReplaceableSource)source).Changed += _ =>
            {
                if (source.Value == null)
                {
                    Exception? first = null;
                    scope.Present(true, ref first);
                    scope._sources.Remove("Item");
                    if (first != null) ExceptionDispatchInfo.Capture(first).Throw();
                    return;
                }
                scope.Set("Item", source.Value);
                scope.PrepareRow();
                if (!initialized)
                {
                    scope.ApplyRows(view.GetRowBindings(node), preview, null, null);
                    initialized = true;
                }
                else scope.RefreshPending();
            };
        }

        var source = new ListSource(this, rule.Source);
        var list = new ListBinding<object, object>(this, view, source.Read, Key, Setup, source);
        view.State.IsPreview = preview;
        Connect([new(rule.Source)], BindingUpdateTiming.EndOfFrame, list.Update, list: list);

        // A row template is applied after native row initialization. Its visible children
        // still belong to the opening window's first presentation.
        if (ListRow == null) return;
        var owner = ListRow.ParentScope;
        while (owner.ListRow is { } row) owner = row.ParentScope;
        if (owner.Node.State == NodeState.Initializing && list.PrepareVisible() is { } ready)
            owner.ObserveCollection(ready);
    }
}
