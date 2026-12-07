namespace HotelBooking.Notifications;

// What a queued sender has promised, refused, finished and still owes.
// Once nothing is in flight, Accepted == Completed + Queued.
public readonly record struct NotificationCounts(long Accepted, long Rejected, long Completed, int Queued);

// A sender that publishes those counters (the Api uses it in Step 4).
public interface ICountingNotificationSender : INotificationSender
{
    NotificationCounts Counts();
}