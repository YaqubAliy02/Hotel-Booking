using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace HotelBooking.Reservations.Internal;

// One row of the idempotency_keys table in db/init.sql.
public class IdempotencyKeyRow
{
    public required string Key { get; set; }
    public required string RequestHash { get; set; }
    public string? ReservationId { get; set; }
}

// Keeps idempotency keys in PostgreSQL, on the SAME DbContext as the reservations -
// which is what puts the key and the booking in one transaction.
public class PostgresIdempotencyStore(ReservationsDb db) : IIdempotencyStore
{
    // PostgreSQL's SQLSTATE for "this row already exists". It is the signal that this is a retry.
    private const string UniqueViolation = "23505";

    public KeyClaim Claim(string key, string requestHash)
    {
        var row = new IdempotencyKeyRow { Key = key, RequestHash = requestHash };
        var entry = db.IdempotencyKeys.Add(row);
        try
        {
            db.SaveChanges(); // INSERT now: the primary key answers here
            return new KeyClaim(true);
        }
        catch (DbUpdateException error) when (error.InnerException is PostgresException { SqlState: UniqueViolation })
        {
            // EF Core still tracks this row as Added; detaching it forgets the refused INSERT.
            entry.State = EntityState.Detached;
            var stored = db.IdempotencyKeys.AsNoTracking().Single(existing => existing.Key == key);
            return new KeyClaim(false, stored.RequestHash, stored.ReservationId);
        }
    }

    public void Complete(string key, string reservationId)
    {
        var row = db.IdempotencyKeys.Single(existing => existing.Key == key);
        row.ReservationId = reservationId;
        db.SaveChanges();
    }

    public void Release(string key)
    {
        var row = db.IdempotencyKeys.Find(key);
        if (row is null) return;
        db.IdempotencyKeys.Remove(row);
        db.SaveChanges();
    }
}