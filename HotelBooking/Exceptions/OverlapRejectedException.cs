namespace HotelBooking.Exceptions
{
    public class OverlapRejectedException : Exception
    {
        public OverlapRejectedException() { }

        public OverlapRejectedException(string message)
            : base(message) { }

        public OverlapRejectedException(string message, Exception innerException)
            : base(message, innerException) { }
    }
}
