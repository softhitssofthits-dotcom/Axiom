using System.Windows;
using System.Windows.Threading;

namespace Axiom.Ide.Services.Input;

internal sealed class WpfInputWaitScheduler(Dispatcher? dispatcher = null) : IInputWaitScheduler
{
    private Dispatcher Owner => dispatcher ?? Application.Current?.Dispatcher ?? Dispatcher.CurrentDispatcher;

    public bool CheckAccess() => Owner.CheckAccess();
    public T Invoke<T>(Func<T> action) => Owner.Invoke(action);
    public IInputWaitFrame CreateFrame() => new WpfInputWaitFrame();

    private sealed class WpfInputWaitFrame : IInputWaitFrame
    {
        private readonly DispatcherFrame _frame = new();
        public void Wait() => Dispatcher.PushFrame(_frame);
        public void Complete() => _frame.Continue = false;
    }
}
