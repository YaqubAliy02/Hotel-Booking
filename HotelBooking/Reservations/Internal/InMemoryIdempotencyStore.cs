namespace HotelBooking.Reservations.Internal;

// Keeps idempotency keys in a dictionary. The tests use it; the real app uses PostgresIdempotencyStore.
public class InMemoryIdempotencyStore : IIdempotencyStore
{
    private record Entry(string RequestHash, string? ReservationId);

    private readonly Dictionary<string, Entry> _keys = [];

    // Checking and adding under one lock is this store's version of the primary key.
    private readonly Lock _gate = new();

    public KeyClaim Claim(string key, string requestHash)
    {
        lock (_gate)
        {
            if (_keys.TryGetValue(key, out var stored)) return new KeyClaim(false, stored.RequestHash, stored.ReservationId);
            _keys[key] = new Entry(requestHash, null);
            return new KeyClaim(true);
        }
    }

    public void Complete(string key, string reservationId)
    {
        lock (_gate) _keys[key] = _keys[key] with { ReservationId = reservationId };
    }

    // In PostgreSQL the rolled-back transaction removes the key; here it is explicit.
    public void Release(string key)
    {
        lock (_gate) _keys.Remove(key);
    }
}