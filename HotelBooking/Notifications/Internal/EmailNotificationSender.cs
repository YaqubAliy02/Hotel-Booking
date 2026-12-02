namespace HotelBooking.Notifications.Internal
{
    public class EmailNotificationSender : INotificationSender
    {
        public int Sent { get; set; }

        public void SendConfirmation(Confirmation confirmation) => Sent++;
    }
}
