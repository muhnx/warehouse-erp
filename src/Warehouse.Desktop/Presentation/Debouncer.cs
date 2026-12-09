using System;
using System.Threading;
using System.Threading.Tasks;

namespace Warehouse.Desktop.Presentation;

/// <summary>
/// Изпълнява действие едва след като потребителят спре да пише за зададеното време.
/// Всяко ново извикване отменя предишното чакащо (и още незавършилото) действие.
/// Използва се за търсене в реално време, за да не се прави заявка към базата при всеки натиснат клавиш.
/// </summary>
public sealed class Debouncer
{
    private readonly TimeSpan _delay;
    private CancellationTokenSource? _pending;

    public Debouncer(TimeSpan delay)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(delay, TimeSpan.Zero);
        _delay = delay;
    }

    /// <summary>Стандартното закъснение при търсене в реално време.</summary>
    public static TimeSpan SearchDelay { get; } = TimeSpan.FromMilliseconds(300);

    /// <summary>Планира действието. Връща задача, която завършва след изпълнението или отмяната му.</summary>
    public Task RunAsync(Func<CancellationToken, Task> action)
    {
        ArgumentNullException.ThrowIfNull(action);
        Cancel();
        var current = new CancellationTokenSource();
        _pending = current;
        return ExecuteAsync(action, current);
    }

    /// <summary>Отменя чакащото действие (например при изрично търсене с бутон).</summary>
    public void Cancel()
    {
        CancellationTokenSource? previous = _pending;
        _pending = null;
        if (previous is not null)
        {
            previous.Cancel();
            previous.Dispose();
        }
    }

    private async Task ExecuteAsync(Func<CancellationToken, Task> action, CancellationTokenSource source)
    {
        CancellationToken token;
        try
        {
            token = source.Token;
        }
        catch (ObjectDisposedException)
        {
            return;
        }

        try
        {
            await Task.Delay(_delay, token).ConfigureAwait(true);
            await action(token).ConfigureAwait(true);
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Заменено от по-ново въвеждане.
        }
        finally
        {
            if (ReferenceEquals(_pending, source))
            {
                _pending = null;
                source.Dispose();
            }
        }
    }
}
