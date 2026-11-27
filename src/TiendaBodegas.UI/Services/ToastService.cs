using System.Collections.ObjectModel;
using System.Windows.Threading;

namespace TiendaBodegas.UI.Services;

/// <summary>
/// Visual severity level for a floating toast notification.
/// </summary>
public enum ToastKind
{
    /// <summary>Confirmation of a completed operation.</summary>
    Success,

    /// <summary>Neutral informational status.</summary>
    Info,

    /// <summary>Validation or operational failure.</summary>
    Error
}

/// <summary>
/// Represents a single floating toast notification displayed in the main shell.
/// </summary>
public sealed class ToastItem
{
    /// <summary>Gets the unique identifier of this notification.</summary>
    public Guid Id { get; } = Guid.NewGuid();

    /// <summary>Gets the short header shown above the message.</summary>
    public string Title { get; }

    /// <summary>Gets the notification body text.</summary>
    public string Message { get; }

    /// <summary>Gets the severity category of the notification.</summary>
    public ToastKind Kind { get; }

    /// <summary>Gets whether this notification represents a success message.</summary>
    public bool IsSuccess => Kind == ToastKind.Success;

    /// <summary>Gets whether this notification represents an informational message.</summary>
    public bool IsInfo => Kind == ToastKind.Info;

    /// <summary>Gets whether this notification represents an error message.</summary>
    public bool IsError => Kind == ToastKind.Error;

    /// <summary>
    /// Initializes a new <see cref="ToastItem"/>.
    /// </summary>
    public ToastItem(string title, string message, ToastKind kind)
    {
        Title = title;
        Message = message;
        Kind = kind;
    }
}

/// <summary>
/// Manages non-intrusive floating toast notifications with automatic dismissal.
/// </summary>
public interface IToastService
{
    /// <summary>Gets the currently visible toast notifications.</summary>
    ObservableCollection<ToastItem> Toasts { get; }

    /// <summary>
    /// Displays a floating toast notification that automatically dismisses after <paramref name="duration"/> (3 seconds by default).
    /// </summary>
    ToastItem Show(string message, ToastKind kind = ToastKind.Success, string? title = null, TimeSpan? duration = null);

    /// <summary>Dismisses the specified toast notification immediately.</summary>
    void Dismiss(ToastItem? item);

    /// <summary>Dismisses all active toast notifications.</summary>
    void Clear();
}

/// <summary>
/// Default <see cref="IToastService"/> maintaining up to three simultaneous floating toasts with 3-second auto-dismissal.
/// </summary>
public sealed class ToastService : IToastService, IDisposable
{
    private const int MaxVisibleToasts = 3;
    private static readonly TimeSpan DefaultDuration = TimeSpan.FromSeconds(3);

    private readonly object _sync = new();
    private readonly Dictionary<Guid, CancellationTokenSource> _timers = new();
    private bool _disposed;

    /// <inheritdoc />
    public ObservableCollection<ToastItem> Toasts { get; } = new();

    /// <inheritdoc />
    public ToastItem Show(string message, ToastKind kind = ToastKind.Success, string? title = null, TimeSpan? duration = null)
    {
        if (string.IsNullOrWhiteSpace(message))
            throw new ArgumentException("El mensaje del toast es obligatorio.", nameof(message));

        var resolvedTitle = string.IsNullOrWhiteSpace(title)
            ? kind switch
            {
                ToastKind.Info => "Información",
                ToastKind.Error => "Atención",
                _ => "Operación completada"
            }
            : title.Trim();

        var item = new ToastItem(resolvedTitle, message.Trim(), kind);
        var effectiveDuration = duration is { TotalMilliseconds: > 0 } ? duration.Value : DefaultDuration;

        RunOnUiThread(() =>
        {
            while (Toasts.Count >= MaxVisibleToasts)
            {
                var oldest = Toasts[0];
                CancelTimer(oldest.Id);
                Toasts.RemoveAt(0);
            }

            Toasts.Add(item);
        });

        ScheduleAutoDismiss(item, effectiveDuration);
        return item;
    }

    /// <inheritdoc />
    public void Dismiss(ToastItem? item)
    {
        if (item == null)
            return;

        CancelTimer(item.Id);
        RunOnUiThread(() => Toasts.Remove(item));
    }

    /// <inheritdoc />
    public void Clear()
    {
        lock (_sync)
        {
            foreach (var cts in _timers.Values)
            {
                cts.Cancel();
                cts.Dispose();
            }

            _timers.Clear();
        }

        RunOnUiThread(() => Toasts.Clear());
    }

    /// <summary>Cancels all active toast timers on container disposal.</summary>
    public void Dispose()
    {
        lock (_sync)
        {
            if (_disposed)
                return;

            _disposed = true;
            foreach (var cts in _timers.Values)
            {
                cts.Cancel();
                cts.Dispose();
            }

            _timers.Clear();
        }
    }

    private void ScheduleAutoDismiss(ToastItem item, TimeSpan delay)
    {
        CancellationTokenSource cts;
        lock (_sync)
        {
            if (_disposed)
                return;

            cts = new CancellationTokenSource();
            _timers[item.Id] = cts;
        }

        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        _ = AutoDismissAsync(item, delay, cts, dispatcher);
    }

    private async Task AutoDismissAsync(
        ToastItem item,
        TimeSpan delay,
        CancellationTokenSource cts,
        Dispatcher? dispatcher)
    {
        try
        {
            await Task.Delay(delay, cts.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        lock (_sync)
        {
            if (_disposed || !_timers.Remove(item.Id))
                return;

            cts.Dispose();
        }

        if (dispatcher != null && !dispatcher.HasShutdownStarted && !dispatcher.HasShutdownFinished)
            _ = dispatcher.BeginInvoke(() => Toasts.Remove(item));
        else
            Toasts.Remove(item);
    }

    private void CancelTimer(Guid id)
    {
        lock (_sync)
        {
            if (_timers.Remove(id, out var cts))
            {
                cts.Cancel();
                cts.Dispose();
            }
        }
    }

    private static void RunOnUiThread(Action action)
    {
        var dispatcher = System.Windows.Application.Current?.Dispatcher;
        if (dispatcher == null || dispatcher.CheckAccess() || dispatcher.HasShutdownStarted || dispatcher.HasShutdownFinished)
        {
            action();
            return;
        }

        dispatcher.Invoke(action);
    }
}
