using HotelBooking.Notifications;
using HotelBooking.Notifications.Internal;
using HotelBooking.Reservations;
using HotelBooking.Reservations.Internal;
using HotelBooking.Rooms;
using System.Diagnostics;

public class BookingServiceTests
{
    private static readonly Room R7 = new("R7", "Standard");
    private static readonly Room R8 = new("R8", "Deluxe");
    private static readonly Guest Maya = new("Maya", "maya@example.com");
    private static readonly Guest Omar = new("Omar", "omar@example.com");
    private static readonly Guest Nora = new("Nora", "nora@example.com");

    private static DateRange Nov(int checkIn, int checkOut) =>
        new(new DateOnly(2026, 11, checkIn), new DateOnly(2026, 11, checkOut));


    public class FakeNotificationSender(bool fail = false) : INotificationSender
    {
        public List<string> Sent { get; } = [];

        public void SendConfirmation(Confirmation confirmation)
        {
            if (fail) throw new InvalidOperationException("The mail server is down.");
            Sent.Add(confirmation.ReservationId);
        }
    }

    // The only place that builds the service: a refactoring changes this method, not every test.
    private static (BookingService Service, InMemoryReservationStore Store, FakeNotificationSender Email) NewService(bool failingSender = false)
    {
        var store = new InMemoryReservationStore();
        var email = new FakeNotificationSender(failingSender);
        return (new BookingService([R7, R8], store, email), store, email);
    }

    [Fact]
    public void Maya_gets_R7_when_it_is_free()
    {
        var (service, _, _) = NewService();
        Assert.Equal("Accepted R101", service.Reserve(Maya, R7, Nov(12, 14)).ToString());
    }

    [Fact]
    public void Omar_is_refused_when_a_night_is_shared()
    {
        var (service, store, _) = NewService();
        service.Reserve(Maya, R7, Nov(12, 14));
        Assert.Equal("Unavailable", service.Reserve(Omar, R7, Nov(13, 15)).ToString());
        Assert.Equal(1, store.Count);
    }

    [Fact]
    public void Nora_can_arrive_on_the_day_Maya_leaves()
    {
        var (service, _, _) = NewService();
        service.Reserve(Maya, R7, Nov(12, 14));
        Assert.Equal("Accepted R102", service.Reserve(Nora, R7, Nov(14, 16)).ToString());
    }

    [Fact]
    public void Check_out_must_be_after_check_in()
    {
        var (service, store, _) = NewService();
        Assert.Equal("InvalidDates", service.Reserve(Omar, R8, Nov(15, 15)).ToString());
        Assert.Equal(0, store.Count);
    }

    [Fact]
    public void Cancelling_frees_the_room_again()
    {
        var (service, _, _) = NewService();
        service.Reserve(Maya, R7, Nov(12, 14));
        Assert.True(service.Cancel("R101"));
        Assert.Contains(R7, service.FindFreeRooms(Nov(12, 14)));
    }

    [Fact]
    public void One_confirmation_per_accepted_booking()
    {
        var (service, _, sender) = NewService();
        service.Reserve(Maya, R7, Nov(12, 14));
        service.Reserve(Omar, R7, Nov(13, 15));
        service.Reserve(Nora, R7, Nov(14, 16));
        Assert.Equal(new[] { "R101", "R102" }, sender.Sent);
    }

    [Fact]
    public void A_failed_confirmation_keeps_the_booking()
    {
        var (service, store, _) = NewService(failingSender: true);
        var result = service.Reserve(Maya, R7, Nov(12, 14));
        Assert.Equal("Accepted R101", result.ToString());
        Assert.True(result.NotificationFailed);
        Assert.Equal(1, store.Count);
    }

    [Fact]
    public void Sms_confirmations_need_no_change_to_BookingService()
    {
        var sms = new SmsNotificationSender();
        var service = new BookingService([R7, R8], new InMemoryReservationStore(), sms);
        service.Reserve(Maya, R7, Nov(12, 14));
        Assert.Equal(1, sms.Sent);
    }

    // ---------------------------------------------------------------- P10
    private static Confirmation AConfirmation(int number) =>
        new($"R{101 + number}", "guest@example.com", "R7", new DateOnly(2026, 12, 1), new DateOnly(2026, 12, 2));

    [Fact]
    public void A_booking_does_not_wait_for_a_slow_confirmation()
    {
        // The whole point of the queue: a one-second email must not cost the guest a second.
        var slow = new EmailNotificationSender(sendSeconds: 1);
        var notifications = new QueuedNotificationSender(slow, capacity: 10, workers: 1);

        var watch = Stopwatch.StartNew();
        notifications.SendConfirmation(AConfirmation(1));
        watch.Stop();

        Assert.True(watch.ElapsedMilliseconds < 100, "handing the email to the queue must be immediate");
        Assert.Equal(0, slow.Sent);
        Assert.Equal(1, notifications.Counts().Accepted);
        notifications.Close(drain: false);
    }

    [Fact]
    public void A_burst_larger_than_the_bound_is_refused_and_counted()
    {
        // Thirty confirmations into a queue of ten. The exact split depends on whether the worker
        // got a turn during the burst, which differs between runtimes, so what is asserted is what
        // the bound promises rather than a number.
        var notifications = new QueuedNotificationSender(new EmailNotificationSender(sendSeconds: 1), capacity: 10, workers: 1);

        for (var number = 0; number < 30; number++) notifications.SendConfirmation(AConfirmation(number));

        var counts = notifications.Counts();
        Assert.Equal(30, counts.Accepted + counts.Rejected);
        Assert.True(counts.Queued <= 10, "the queue never grows past its bound");
        Assert.True(counts.Rejected > 0, "and the bound really did refuse some");
        // Not an equality: a worker may be part-way through sending one job, so it is neither
        // queued nor completed yet. At most one per worker can be in flight.
        var inFlight = counts.Accepted - counts.Completed - counts.Queued;
        Assert.InRange(inFlight, 0, 1);
        notifications.Close(drain: false);
    }

    [Fact]
    public void A_drained_shutdown_finishes_everything_it_accepted()
    {
        var slow = new EmailNotificationSender(sendSeconds: 0.02);
        var notifications = new QueuedNotificationSender(slow, capacity: 10, workers: 1);
        for (var number = 0; number < 10; number++) notifications.SendConfirmation(AConfirmation(number));

        notifications.Close(drain: true);

        var counts = notifications.Counts();
        Assert.Equal(10, counts.Accepted);
        Assert.Equal(10, counts.Completed);
        Assert.Equal(0, counts.Queued);
        Assert.Equal(10, slow.Sent);
    }

}
