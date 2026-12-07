// HotelBooking/Notifications/Internal/QueuedNotificationSender.cs
using System.Threading.Channels;

namespace HotelBooking.Notifications.Internal;

// Takes confirmations off the request and gives them to a background worker.
//
// It keeps the INotificationSender promise, so BookingService cannot tell the difference: the
// booking hands over a Confirmation and carries on. What changes is when the email is sent, and what
// happens when there are more of them than the worker can keep up with.
//
// The channel is bounded, and DropWrite means a write to a full channel is refused rather than
// waited for - because making the booking wait is the thing this class exists to stop. A refused
// confirmation is not a failed booking: the room is already the guest's. It is not free either, and
// the Rejected counter is what makes that cost visible instead of invisible.
public sealed class QueuedNotificationSender : ICountingNotificationSender
{
    private readonly INotificationSender _sender;
    private readonly Channel<Confirmation> _queue;
    private readonly CancellationTokenSource _stopping = new();
    private readonly Task[] _workers;
    private long _accepted, _rejected, _completed;

    public QueuedNotificationSender(INotificationSender sender, int capacity = 10, int workers = 1)
    {
        _sender = sender;
        // FullMode is Wait, and the write is always TryWrite. That pairing is what gives "refuse and
        // tell me": TryWrite on a full channel returns false straight away rather than waiting.
        // Do not reach for DropWrite here, however much its name suggests it - DropWrite silently
        // discards the item being written and still returns true, so every confirmation would be
        // counted as accepted and a fifth of them would vanish without appearing in any counter.
        _queue = Channel.CreateBounded<Confirmation>(new BoundedChannelOptions(capacity)
        {
            FullMode = BoundedChannelFullMode.Wait,
            SingleReader = workers == 1,
        });
        _workers = Enumerable.Range(0, workers).Select(_ => Task.Run(DrainAsync)).ToArray();
    }

    // Never waits and never throws: the whole point is that the booking is not held up.
    public void SendConfirmation(Confirmation confirmation)
    {
        if (_queue.Writer.TryWrite(confirmation)) Interlocked.Increment(ref _accepted);
        else Interlocked.Increment(ref _rejected);
    }

    public NotificationCounts Counts() => new(
        Interlocked.Read(ref _accepted), Interlocked.Read(ref _rejected),
        Interlocked.Read(ref _completed), _queue.Reader.Count);

    // Stop the workers. With drain the queue is emptied first, so a polite shutdown owes nobody an
    // email; without it, whatever is still queued dies with the process. Nothing here helps with a
    // process that is killed rather than asked to stop: see docs/queue-trace.md.
    public void Close(bool drain = true)
    {
        if (drain) _queue.Writer.TryComplete();
        else _stopping.Cancel();
        try { Task.WaitAll(_workers); } catch (AggregateException) { }
        _stopping.Dispose();
    }

    private async Task DrainAsync()
    {
        try
        {
            while (await _queue.Reader.WaitToReadAsync(_stopping.Token))
            {
                while (!_stopping.IsCancellationRequested && _queue.Reader.TryRead(out var confirmation))
                {
                    try
                    {
                        _sender.SendConfirmation(confirmation);
                        Interlocked.Increment(ref _completed);
                    }
                    catch (Exception)
                    {
                        // A confirmation that could not be sent is lost, and saying so is the point: it
                        // stays counted as accepted but never completed, so Accepted != Completed +
                        // Queued, which is exactly the signal that work went missing.
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Asked to stop without draining.
        }
    }
}