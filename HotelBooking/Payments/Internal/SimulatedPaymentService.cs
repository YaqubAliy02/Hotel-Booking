namespace HotelBooking.Payments.Internal;

public class SimulatedPaymentService : IPaymentService
{
    public PaymentStatus TakeDeposit(string reservationId, decimal amount) =>
        amount > 0 ? PaymentStatus.Paid : PaymentStatus.Declined;
}