using System.Windows.Threading;

namespace Axiom.Ide.Services.Threading;

public sealed class WpfHostDispatcher(Dispatcher owner, bool supportsDeferredRefresh) : IHostDispatcher
{
    private readonly Dispatcher _owner = owner ?? throw new ArgumentNullException(nameof(owner));
    public bool SupportsDeferredRefresh { get; } = supportsDeferredRefresh;
    public bool CheckAccess() => _owner.CheckAccess();

    public void Invoke(Action action, HostDispatchPriority priority = HostDispatchPriority.Send)
    {
        ArgumentNullException.ThrowIfNull(action);
        if (CheckAccess()) action();
        else _owner.Invoke(action, Map(priority));
    }

    public void Post(Action action, HostDispatchPriority priority = HostDispatchPriority.Normal)
    {
        ArgumentNullException.ThrowIfNull(action);
        _ = _owner.BeginInvoke(Map(priority), action);
    }

    public IHostTimer CreateTimer(TimeSpan interval, HostDispatchPriority priority, Action tick)
    {
        ArgumentNullException.ThrowIfNull(tick);
        var timer = new DispatcherTimer(Map(priority), _owner) { Interval = interval };
        timer.Tick += (_, _) => tick();
        return new WpfHostTimer(timer);
    }

    private static DispatcherPriority Map(HostDispatchPriority priority) => priority switch
    {
        HostDispatchPriority.Send => DispatcherPriority.Send,
        HostDispatchPriority.Normal => DispatcherPriority.Normal,
        HostDispatchPriority.Background => DispatcherPriority.Background,
        _ => throw new ArgumentOutOfRangeException(nameof(priority))
    };

    private sealed class WpfHostTimer(DispatcherTimer timer) : IHostTimer
    {
        public void Start() => timer.Start();
        public void Stop() => timer.Stop();
    }
}
