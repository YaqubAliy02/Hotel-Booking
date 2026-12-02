namespace HotelBooking.Payments;

public interface IPaymentService
{
    PaymentStatus TakeDeposit(string reservationId, decimal amount);
}