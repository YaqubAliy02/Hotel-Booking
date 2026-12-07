# ADR-003: Protect the booking rule in the database

Status: Accepted, 7 December 2026
Extends ADR-001 (modular monolith) and ADR-002 (cache). Supersedes nothing.

## Context
The booking rule: a room never has two Confirmed reservations covering the same night.
Until now it lived only in `BookingService.Reserve`, which checks for an overlap and then saves.
With one request at a time it holds. With two requests at the same moment both read "no clash",
both insert, both commit, and the room is double-booked. `Race-http.cs` reproduces it on every run
(with `HOTEL_SLOW_STEP=1`), and `interleaving.md` has the statement-by-statement trace.

The anomaly is write skew: each request reads an empty set and inserts a different row. Repeatable
Read does not stop it, and `SELECT ... FOR UPDATE` on the reservations does not either, because at
check time there is no overlapping row to lock.

## Decision
Enforce the rule in PostgreSQL with an exclusion constraint:

```sql
CREATE EXTENSION IF NOT EXISTS btree_gist;

ALTER TABLE reservations
    ADD CONSTRAINT reservations_no_overlap
    EXCLUDE USING gist (
        room WITH =,
        daterange(check_in, check_out, '[)') WITH &&
    ) WHERE (status = 'Confirmed');
```

Keep the pre-check in `BookingService.Reserve`: it answers the ordinary case with a readable
`409 Unavailable`. The constraint is what makes the rule true. When it fires (SQLSTATE 23P01 on
`reservations_no_overlap`), `PostgresReservationStore` raises `OverlapRejectedException` and
`BookingService` answers the same `Unavailable`, so a guest never sees a database error.
`InMemoryReservationStore` keeps the same promise with a check under its lock.

## Alternatives considered
- In-process lock: a lock around check-then-save. Correct with one instance, worthless with two:
  each process has its own lock. Seen in Step 4: with a second instance on 5081 the double booking
  came back. Rejected, because capacity.md already plans for more than one instance.
- `SELECT ... FOR UPDATE` on a guard row (`room_booking_guard`, one row per room): correct.
  Measured cost: Omar waited 0.91 seconds at his `FOR UPDATE` for a room he was never going to get.
  Every booking for a room queues behind the one in front, for as long as its transaction lasts,
  and every room needs a guard row forever, including rooms added later. Rejected here; it is the
  repair to use when a rule is too complicated for a constraint.
- Optimistic version checking (the same guard row with a `version` column, `UPDATE ... WHERE
  version = 0`): correct. Measured cost: nobody waited, but the loser's UPDATE matched 0 rows, so
  it rolled back and did its whole work again, including the overlap check. Cheap when clashes are
  rare. Rejected because every write path needs the version step and a bounded retry, and the rule
  still holds only in code that remembers to do it.
- Serializable isolation: correct and needs no schema change. Rejected for now, because every
  transaction in the app would have to catch 40001 and retry, which is a bigger change than one rule needs.

## Consequences
+ The rule is true whichever code path writes a reservation: the API, a second instance, a future
  endpoint or background job, or an `INSERT` typed into psql (tried: refused with 23P01).
+ The race tool now gives one `201` and one `409`, also across two instances, and the room keeps one
  Confirmed reservation. Two tests keep it that way (19 green).
- A booking can now fail at the INSERT, and the app must map that one violation to `409`.
  Any other database error is still a real fault and is not mapped.
- The constraint only covers a rule that fits inside the `reservations` table.
- Every reservation write also updates a GiST index, so writes cost a little more. At the booking
  rate in capacity.md this is not measurable.
- `init.sql` and the running database both had to change, because `init.sql` runs only when the
  database is created.
- The constraint would not switch on while R7 still had two overlapping Confirmed reservations from
  Step 1 ("could not create exclusion constraint"). One had to be cancelled first. Any future
  constraint over live data needs the same clean-up, and in a real hotel someone would have to call a guest.

## Revisit when
A rule must hold across more than one table (or more than one service), or bookings become frequent
enough for the GiST index writes to show up in a measurement.
