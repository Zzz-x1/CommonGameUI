namespace UIFramework.Mvvm;

internal sealed partial class BindingScope
{
    internal sealed partial class TypedConnection
    {
        private Action? _unsubscribe;
        private int _inputVersion;
        private bool _committing;

        internal void EnsureInput<TTarget, TEdit>(TTarget target, Func<TTarget, Action<TEdit>, Action> subscribe,
            Action<TEdit> commit)
        {
            if (_unsubscribe != null || !Active) return;
            AttachInput(target, subscribe, commit);
        }

        private void AttachInput<TTarget, TEdit>(TTarget target, Func<TTarget, Action<TEdit>, Action> subscribe,
            Action<TEdit> commit)
        {
            int version = ++_inputVersion;
            var detach = subscribe(target, edit =>
            {
                if (version != _inputVersion || _unsubscribe == null || Updating || _committing ||
                    !Active || !Ready || !Scope.AcceptsInput) return;
                CommitInput(commit, edit);
            }) ?? throw new InvalidOperationException("Input subscription must return a disconnect action.");
            // Subscribing can synchronously close the view.
            if (version != _inputVersion || !Active) detach();
            else _unsubscribe = detach;
        }

        private void CommitInput<TEdit>(Action<TEdit> commit, TEdit edit)
        {
            Scope.Node.Context.Host.VerifyAccess();
            int start = MvvmNotifications.BeginEdit(Scope._runtime);
            _committing = true;
            Exception? first = null;
            try
            {
                try { commit(edit); }
                catch (Exception error) { first = error; Report(error); }
                try { RequestRefresh(); }
                catch (Exception error) { MvvmRuntime.Failure(ref first, error); }
            }
            finally
            {
                _committing = false;
                MvvmNotifications.EndEdit(start, first);
            }
        }

        private void DisconnectInput()
        {
            _inputVersion++;
            var detach = _unsubscribe;
            _unsubscribe = null;
            detach?.Invoke();
        }
    }
}
