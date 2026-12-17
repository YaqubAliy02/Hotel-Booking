namespace HotelBooking.Reservations;

// What the server found when it tried to claim a key.
//   Claimed = true     nobody had used this key: this is a new request, so do the work
//   Claimed = false    the key is already there, with the hash and the answer stored under it
public record KeyClaim(bool Claimed, string? StoredHash = null, string? StoredReservationId = null);

// P11: the store of idempotency keys.
// It lives in the Reservations module because the key and the booking must be written
// in the SAME transaction.
public interface IIdempotencyStore
{
    // Try to claim the key. The key is the primary key of its table, so a second claim collides
    // in the database - which also makes two SIMULTANEOUS attempts safe.
    KeyClaim Claim(string key, string requestHash);

    // The booking succeeded: record which reservation this key produced.
    void Complete(string key, string reservationId);

    // The booking was refused, so the key must not stay behind: a later attempt has to be free to try again.
    void Release(string key);
}