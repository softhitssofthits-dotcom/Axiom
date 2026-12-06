namespace Axiom.Ide.Services.Threading;

/// <summary>Порядок доставки операций в потоке-владельце хоста.</summary>
public enum HostDispatchPriority { Send, Normal, Background }

public interface IHostDispatcher
{
    bool CheckAccess();
    bool SupportsDeferredRefresh { get; }
    void Invoke(Action action, HostDispatchPriority priority = HostDispatchPriority.Send);
    void Post(Action action, HostDispatchPriority priority = HostDispatchPriority.Normal);
    IHostTimer CreateTimer(TimeSpan interval, HostDispatchPriority priority, Action tick);
}

/// <summary>Периодический таймер потока-владельца, изначально остановлен.</summary>
public interface IHostTimer
{
    void Start();
    void Stop();
}
