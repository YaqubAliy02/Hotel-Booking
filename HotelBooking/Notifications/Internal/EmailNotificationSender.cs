namespace HotelBooking.Notifications.Internal
{
    public class EmailNotificationSender(double sendSeconds = 0) : INotificationSender
    {
        private int _sent;
        public int Sent => Volatile.Read(ref _sent);

        public void SendConfirmation(Confirmation confirmation)
        {
            if (sendSeconds > 0) Thread.Sleep(TimeSpan.FromSeconds(sendSeconds));
            Interlocked.Increment(ref _sent);
        }
    }
}
