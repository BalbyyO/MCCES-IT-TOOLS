namespace Workbench.App.Services;

/// <summary>
/// Interval timer abstraction enabling deterministic testing of Recovery Vault clipboard auto-clear.
/// </summary>
public interface ICountdownTimer : IDisposable
{
    bool IsRunning { get; }
    event EventHandler? Tick;
    void Start(TimeSpan interval);
    void Stop();
}
