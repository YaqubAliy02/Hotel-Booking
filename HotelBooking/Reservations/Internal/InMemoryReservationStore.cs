using HotelBooking.Exceptions;
using HotelBooking.Rooms;

namespace HotelBooking.Reservations.Internal;

public class InMemoryReservationStore : IReservationStore
{
    private readonly List<Reservation> _rows = [];

    public int Count => _rows.Count;
    private readonly object _gate = new();

    public bool HasOverlap(Room room, DateRange stay) => _rows.Any(row => row.Blocks(room, stay));

    // Safe here because it counts under a lock.
    public string NextReservationId()
    {
        lock (_gate) return $"R{101 + _rows.Count}";
    }

    public void Save(Reservation reservation)
    {
        lock (_gate)
        {
            if (_rows.Any(row => row.Blocks(reservation.Room, reservation.Stay)))
            {
                throw new OverlapRejectedException($"{reservation.Room.Number} already has a confirmed reservation for these nights.");
            }
            _rows.Add(reservation);
        }
    }

    public Reservation? Find(string id) => _rows.FirstOrDefault(row => row.Id == id);

    public int CountConfirmed(Room room, DateRange stay) => _rows.Count(row => row.Blocks(room, stay));
}