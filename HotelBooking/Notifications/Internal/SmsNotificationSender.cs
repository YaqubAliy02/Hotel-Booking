namespace HotelBooking.Notifications.Internal;

public class SmsNotificationSender : INotificationSender
{
    public int Sent { get; set; }
    public void SendConfirmation(Confirmation confirmation) => Sent++;
}
