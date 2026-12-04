using System.Windows.Threading;

namespace Workbench.App.Services;

/// <summary>
/// WPF <see cref="DispatcherTimer"/> wrapper for UI-thread-safe countdown ticks.
/// </summary>
public sealed class WpfCountdownTimer : ICountdownTimer
{
    private readonly DispatcherTimer _timer = new();

    public WpfCountdownTimer()
    {
        _timer.Tick += (_, args) => Tick?.Invoke(this, args);
    }

    public bool IsRunning => _timer.IsEnabled;

    public event EventHandler? Tick;

    public void Start(TimeSpan interval)
    {
        _timer.Interval = interval;
        _timer.Start();
    }

    public void Stop() => _timer.Stop();

    public void Dispose() => _timer.Stop();
}
