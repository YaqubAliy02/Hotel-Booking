# ADR-005: A booking can be retried safely

Status: Accepted (P11)
Extends ADR-003 (the booking rule in the database). Supersedes nothing.

## Context
A client that does not receive a reply cannot tell whether its booking was made. L06 showed the
three cases it cannot tell apart: the request was lost, the server crashed before COMMIT, or the
booking committed and the reply was lost. Only the third leaves a reservation, and nothing the
client can see says which one happened.

Retrying blindly is right twice and wrong once. In the third case P09's exclusion constraint
(`reservations_no_overlap`) refuses the retry with `409 Unavailable`, because the room is already
booked - by the same guest. Maya is told R7 is taken while the hotel holds it for her. The Step 1
test (`The_same_key_twice_makes_one_booking_and_returns_the_same_id`) reproduced exactly that.

## Decision
A client may send an `Idempotency-Key` header with `POST /reservations`. The key names the guest's
intention to book: the client makes it once, when the guest taps Book, and sends it unchanged on
every attempt at that booking. A new intention (another room, other dates) gets a new key.

- The server **claims the key and makes the booking in ONE transaction** (`UnitOfWork` in
  `Program.cs`). The key is the primary key of `idempotency_keys`, so a repeat collides there with
  SQLSTATE `23505`. Exactly that error is caught (`PostgresIdempotencyStore.Claim`), nothing broader.
- With the key the server stores `request_hash`: md5 of `guestName|guestEmail|room|checkIn|checkOut`.
  Nothing that changes between attempts (time, attempt number) is in the hash.
- On a collision the server compares the hashes:
  - **same hash** -> `201` with the reservation stored under the key; nothing is booked
  - **different hash** -> `422 IdempotencyKeyReused`; the key was reused for a different request
- A refused booking (`409`) releases its key and the transaction rolls back, so a later attempt is
  free to try again.
- Two requests with the same key at the same moment cannot both book: the second INSERT of the key
  waits for the first transaction, then finds the key taken and is answered like any retry.
- A request **without** the header behaves exactly as in P10.
- The repeat answers with the stored reservation id and the status of a successful booking. It does
  not replay the first answer from storage: if the reservation was cancelled in between, the repeat
  still says Confirmed, and `DELETE` (or a future `GET`) is how a client learns the current state.
- Clients retry with exponential backoff from 100 ms, doubling to a 3200 ms cap, with full jitter,
  and stop at the caller's deadline (`Retry.WithBackoff` in `Api/Retry.cs`). Only failures that may
  succeed next time are retried (a timeout, a refused connection, a `503`), never a `400` or `422`.

The contract says so too: `docs/openapi.yaml` version 1.3.0 lists the header and the `422`.

## Consequences
- A retry after a lost reply is answered with the booking the first attempt made, so the guest is
  never told her own room is taken, and a client never has to work out what happened.
- It costs a table, a row per booking attempt, and a cleanup job: keys are kept **24 hours**, chosen
  to comfortably exceed how long any client keeps retrying. **A key deleted too early turns a retry
  back into a new booking** (or a 409), so the lifetime must not be shortened to save space. The
  cleanup job itself is not written yet.
- Every booking with a key now runs inside an explicit transaction. EF Core sets a savepoint around
  each `SaveChanges` in it, so a refused INSERT (`23505`, `23P01`) does not poison the transaction.
- The guarantee covers only what happens inside one database. If a future step calls a payment
  provider, no transaction spans both: the attempt will have to be recorded before the call and
  marked complete after it, and the provider needs its own key.
- It does not replace the exclusion constraint from ADR-003. That stops two bookings of one room for
  the same nights; this makes a repeated request get the answer the first one got. Both are needed,
  and neither does the other's job.

## Rejected
- **Checking whether a matching booking already exists.** The check travels over the same network
  that just failed, and "a booking like this" is not well defined when a guest may genuinely want two
  rooms for the same nights.
- **Making the client ask before retrying.** It has nobody to ask that it can reach more reliably
  than the booking endpoint itself - which is the situation that started this.
- **Writing and committing the key before the booking.** A crash between the two leaves a key that
  points at a booking that was never made, and every retry is then told it has a reservation.
- **Making the booking anyway when the hash differs.** The key would no longer mean anything, and a
  client bug would ship and do worse under load. A `422` names the bug.
- **Generating the key on the server.** The server cannot tell a retry from a new request; only the
  client knows that two attempts are the same tap.
