# ADR-004: Send confirmation emails from a bounded queue

Status: Accepted, 7 December 2026
Extends ADR-003 (the booking rule in the database). Supersedes nothing.

## Context
Sending the confirmation email inside the booking request made every booking wait for the mail
server. With `HOTEL_EMAIL_SECONDS=1`, 30 bookings took 31.9 s, about one second each, although the
room was already the guest's the moment the reservation committed (`queue-trace.md`). A mail-server
outage would have been a booking outage.

Taking the email out of the request needs somewhere to put it, and the obvious first answer, an
unbounded queue, trades a slow request for a memory leak. A burst of 30 bookings left 29 jobs in
memory with nothing refused; a burst of 30,000 would leave 30,000, and the process would die taking
the bookings down with the emails.

## Decision
Send confirmations from a **bounded in-memory queue** (`QueuedNotificationSender`, a bounded
`Channel<Confirmation>`) drained by a background worker. `BookingService` did not change: it still
calls `INotificationSender.SendConfirmation`.

- The queue holds 10 jobs and there is 1 worker (`HOTEL_QUEUE_CAPACITY`, `HOTEL_WORKERS`).
- When the queue is full a job is **refused and counted** (`TryWrite`), never waited for. The
  booking still succeeds: a refused email is not a refused room (R6).
- Four counters are published on `GET /stats`: `notificationsAccepted`, `notificationsRejected`,
  `notificationsCompleted` and `notificationsQueued`, with the invariant
  Accepted = Completed + Queued + in flight (at most one per worker).
- Stopping the app (`ApplicationStopping`) drains the queue before the worker stops
  (`HOTEL_DRAIN=0` turns the drain off, for the experiment only).

Measured: a booking now answers in 141 ms (warm), and the bounded burst ended with 11 accepted,
19 rejected, at most 10 queued, then 11 completed.

## Alternatives considered
- **No queue: keep sending inside the request.** Rejected by the measurement: every guest waits a
  second for a mail server, and a mail-server outage becomes a booking outage.
- **An unbounded queue.** One line shorter, and no answer to "what happens when the worker is
  slower than the bookings for long enough": memory grows until the process dies. A queue without a
  limit means the limit is the machine, chosen by accident.
- **An actor per room.** It would serialise work per room, but the booking rule already lives in the
  database (ADR-003) and the email needs no per-room ordering. A much bigger change than one email
  needs.
- **A reactive pipeline.** Backpressure is built into the protocol between stages, but there is only
  one stage, so it has nothing to connect; the library is a lot to take on for one email.
- **Fork-join.** Wrong shape: it splits one piece of work into parts and waits for all of them. The
  email is not a part of the booking, and nobody waits for it.
- **Structured concurrency.** It keeps a task inside the scope that started it. That is exactly why it
  does not fit: this work must outlive the request.
- **Software transactional memory.** It composes changes to shared in-memory state. There is no such
  state here; the queue is the only shared thing and it is already thread-safe.

## Consequences
- A booking answers in milliseconds and no longer depends on the mail server being up.
- **Under a burst, some guests get a room and no email.** 19 of 30 in the experiment. It is accepted
  only because it is counted and visible (`notificationsRejected`), not silent.
- The counters are the monitoring. `notificationsRejected` above zero in normal running means the
  bound, the worker count or the sender is wrong.
- **The queue is in memory.** A clean stop drains it (3 sent / 7 queued became 11 / 0). A killed
  process (`kill -9`, a crashed container, a power cut) runs no shutdown hook and loses every queued
  confirmation, with no counter change and no log line. The reservation survives in PostgreSQL;
  its email does not.
- The booking and the confirmation now succeed and fail independently.
- The course's worker loop (`await foreach ... ReadAllAsync(token)`) ignored cancellation while jobs
  were queued; the worker loops on `WaitToReadAsync(token)` and checks the token before each
  `TryRead`, so "no drain" really stops and no job vanishes from the counters.

## When to revisit
- When a lost confirmation stops being acceptable: write the job in the same transaction as the
  booking (transactional outbox, P17).
- When `notificationsRejected` is regularly above zero: raise the bound or the workers, or fix the
  sender, as the counters show.
- When a second kind of background job appears: two hand-rolled queues and workers is the point where
  a real job runner or a message broker becomes cheaper than our own.
