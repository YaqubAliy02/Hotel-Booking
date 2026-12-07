# The confirmation email, taken out of the request

## What the email was costing the guest

The app ran with `HOTEL_EMAIL_SECONDS=1`, so the confirmation sender is as slow as a real mail
server, and the email is still sent inside the request. The burst tool sent 30 legal bookings
(R7 and R8, one night each, 1-15 December), one after another.

```
Sending 30 bookings, one after another...

Accepted: 30
Rejected: 0
Slowest booking: 1610 ms
Total: 31.9 s

GET /stats
{"searches":0,"databaseQueries":90,"cacheHits":0,"cacheMisses":0}
```

Every booking waited for the email before it answered, although the room was already the guest's
the moment the reservation committed. Thirty seconds for about thirty milliseconds of real work.
The slowest booking (1610 ms) was the first one after start: one second of email plus warm-up.

## With a queue in front of the sender

Same app, same `HOTEL_EMAIL_SECONDS=1`. `BookingService` now hands the confirmation to
`QueuedNotificationSender`, which puts it on a bounded `Channel<Confirmation>` and returns at once;
one background worker takes it off the queue and calls the slow email sender. `BookingService` did
not change: it still calls `INotificationSender.SendConfirmation`.

One booking with `curl.exe`, timed with `Measure-Command`:

```
First booking after start (warm-up):  621 ms
Second booking:                       141 ms
```

The request no longer waits for the mail server. The email has not been sent when the guest gets
`201`: it is on the queue, and the worker sends it about a second later. The 141 ms is starting
`curl.exe`, HTTP, three database questions and the cache invalidation; none of it is the email.

## Why an unbounded queue is not the answer

Same app, same `HOTEL_EMAIL_SECONDS=1`, but started with `HOTEL_QUEUE_CAPACITY=10000`, so the queue
is big enough that nothing is ever refused. The burst tool sent the same 30 bookings.

```
Sending 30 bookings, one after another...

Accepted: 30
Rejected: 0
Slowest booking: 806 ms
Total: 1.4 s

GET /stats
{"searches":0,"databaseQueries":90,"cacheHits":0,"cacheMisses":0,"notificationsAccepted":30,"notificationsRejected":0,"notificationsCompleted":0,"notificationsQueued":29}
```

Accepted: 30   Rejected: 0   Queued: 29 (the 30th was in the worker's hands, being sent)

Every guest was answered at once, and the emails the worker had not reached yet were sitting in
memory, waiting for a worker that sends one a second. Nothing refused them.

A burst of thirty thousand would put thirty thousand jobs in memory with `Rejected` still at 0, so
nothing would warn us until the process ran out of memory and took the bookings down with the
emails: a mail-server problem would become a booking outage.

## With a bound, and counted rejections

Same app, same `HOTEL_EMAIL_SECONDS=1`, with the default `HOTEL_QUEUE_CAPACITY` of 10 and one
worker. The burst tool sent the same 30 bookings.

Right after the burst:

```
Sending 30 bookings, one after another...

Accepted: 30
Rejected: 0
Slowest booking: 529 ms
Total: 1.1 s

GET /stats
{"searches":0,"databaseQueries":90,"cacheHits":0,"cacheMisses":0,"notificationsAccepted":11,"notificationsRejected":19,"notificationsCompleted":0,"notificationsQueued":10}
```

About eleven seconds later, `GET /stats`:

```
{"searches":0,"databaseQueries":90,"cacheHits":0,"cacheMisses":0,"notificationsAccepted":11,"notificationsRejected":19,"notificationsCompleted":11,"notificationsQueued":0}
```

11 and not 10 were accepted because over HTTP the worker took one job off the queue during the
burst and freed a slot.

What is always true, whatever the exact split:

1. `notificationsQueued` never goes above the bound of 10.
2. Every booking succeeds: a refused email is not a refused room (R6).
3. Accepted = Completed + Queued + whatever is in flight (at most one per worker). Once nothing is
   in flight the two sides balance exactly; if they still do not, work was lost.

A refused confirmation is not free: those guests have a reservation nobody told them about. It is
acceptable only because it is counted and visible on `GET /stats`.

Rejected above zero in normal running tells me the queue cannot keep up even without a real burst:
the bound is too small, there are too few workers, or the sender has become slow. `Queued` sitting
at the bound points at the worker or the sender; `Queued` low with `Rejected` climbing points at a
bound that is too small for ordinary traffic.

## What stopping the app does

The queue lives in memory. When the app is asked to stop (Ctrl+C, a normal deploy),
`ApplicationStopping` calls `QueuedNotificationSender.Close`. With the drain, the writer is
completed, the worker sends everything still queued, and only then does it stop. Without the drain,
the worker stops between two jobs and whatever is still queued dies with the process.

Burst, then Ctrl+C in terminal 1, with the drain:

```
Application is shutting down...
Stopping with NotificationCounts { Accepted = 11, Rejected = 19, Completed = 3, Queued = 7 }
Draining the notification queue...
Notification worker stopped. NotificationCounts { Accepted = 11, Rejected = 19, Completed = 11, Queued = 0 }
```

The same, started with `HOTEL_DRAIN=0`:

```
Application is shutting down...
Stopping with NotificationCounts { Accepted = 11, Rejected = 19, Completed = 5, Queued = 5 }
(no drain)
Notification worker stopped. NotificationCounts { Accepted = 11, Rejected = 19, Completed = 6, Queued = 5 }
```

With the drain, the app waited about eight seconds while the worker sent the rest: nobody was owed
an email. Without it, the worker finished the email it was already sending and stopped. Accepted
11 = Completed 6 + Queued 5 still balances when the counters are read, so nothing looks lost. The 5
are lost a moment later, when the process exits and the queue goes with it, and no counter changes
and nothing is logged.

Two fixes were needed beyond the slides to get these numbers. With the slide's
`await foreach (... ReadAllAsync(token))`, cancelling did not stop the worker until the queue was
empty, so "no drain" behaved like a drain. Checking the token after `ReadAllAsync` had already
taken the next job made one job vanish from every counter. The worker now loops on
`WaitToReadAsync(token)` and checks for cancellation before each `TryRead`.

## What this design still loses

A polite stop (Ctrl+C, a normal deploy) now costs nothing: the drain sends every queued
confirmation before the process exits. A process that is killed rather than asked to stop
(`kill -9`, a crashed container, a power cut) runs no shutdown hook, so every queued confirmation
is gone, and no counter changes and nothing is logged to say how many guests were owed an email.
The reason is an asymmetry: the reservation is committed to PostgreSQL and survives, while its
confirmation job exists only in memory. The honest fix is a transactional outbox: write the job
into the database in the same transaction as the booking, so the two are saved or lost together,
and let the worker read it from there (P17).
