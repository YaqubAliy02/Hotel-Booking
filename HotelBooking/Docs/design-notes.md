# P03 design notes

## Why design before code
Low-level design decides which classes the program has (Guest, Room, Reservation, DateRange, BookingService, ReservationStore),
what each class keeps and does (its data and its methods), and who calls whom (the website and the reception desk call BookingService,
BookingService asks DateRange.Overlaps() about clashes and saves through ReservationStore).

It helps because every rule lives in one place. Without a design, the website and the reception desk would each have their own 
copy of the overlap check. When the hotel adds a new rule, such as "one empty day after each guest for cleaning", the developer 
would update one copy and forget the other, and the two screens would give different answers for the same room. With a design,
both screens call DateRange.Overlaps(), so one change fixes both.

## Where the methods live
Cancel() lives in Reservation, because cancelling only changes the reservation's own Status, and Status has a private setter,
so the "already cancelled" rule stays in one place.
HasOverlap(room, stay) lives in ReservationStore, because only the store can see all the reservations; one Reservation knows
only its own room and dates.

## Activity traces
Omar, R7, 13–15 November (Maya has 12–14): first diamond Yes (check-out is after check-in), second diamond Yes (they share the night 
of the 13th) → Unavailable, nothing saved.
Nora, R7, 14–16 November (Maya has 12–14): first diamond Yes, second diamond No (Maya leaves on the 14th, so no shared night) →
saved as Confirmed, email sent → Accepted R102.
Omar, R8, 15–15 November: first diamond No (check-out is not after check-in) → InvalidDates, nothing saved;
the second diamond is never asked.

## Prediction
Before running: Nora books R7 for 14–16 November → Accepted R102. She shares no night with Maya (Maya's nights are the
12th and 13th, Nora's are the 14th and 15th), and R101 is already Maya's, so the next id is R102.
After running: my program printed "Nora books R7 14-16 Nov: Accepted R102", which matches my prediction.
(My first version printed "Unavailable" for Nora, because Overlaps() compared the two check-out days
(`CheckOut < other.CheckOut`) instead of `other.CheckIn < CheckOut`. The Proof lines caught it: Omar was still refused,
but Nora, the free-room search and the email count were wrong.)

## The race
Prediction: if Maya and Omar book R7 for 12–14 November at the same moment, R7 will end with 2 Confirmed reservations,
because both requests can check before either one saves.
After running `dotnet run -- --race`: "Maya: Accepted R101", "Omar: Accepted R102",
"Confirmed reservations for R7 on 12-14 Nov: 2", which matches my prediction (double booking).

What happened: both requests called HasOverlap() while the store was still empty, so both got "false", and then each one
saved its own reservation based on that old answer. The problem appears in Reserve between the check
`store.HasOverlap(room, stay)` and the act `store.Save(reservation)`: this check-then-act gap is a race condition, and a
C# lock would only fix it inside one process, so P09 fixes it in the database.

# P04 design notes

## Refactoring
A refactoring changes how the code is organised (names, files, which class depends on what) while what the app does for
the guest stays exactly the same; a bug fix or a new feature is not a refactoring and is done as a separate step.

Must stay the same:
- The tests from Step 2: all 6 still pass after every move.
- The demo output: the same nine lines as in P03.
- The race demo: still "Double booking!" (refactoring does not fix bugs; the race is fixed in P09).

## What our code breaks
- BookingService asks for exactly ReservationStore (D: dependency inversion).
  In P07 we would have to edit BookingService just to use a database.
- BookingService asks for exactly EmailSender (D and O: dependency inversion, open/closed).
  To add SMS confirmations we would have to open and edit BookingService, and a test can never make the email fail,
  so we cannot prove that a failed email keeps the booking.
- All nine types live in one Program.cs (S: single responsibility): hard to find code, and every change touches the same file.
- Noted, not fixed: the demo pause (Thread.Sleep(slowStepMs)) sits inside Reserve(). It stays on purpose so the race can
  still be shown; it goes when the database arrives.

## Proof
- Tests: after the refactor (Step 5) all 6 tests passed with no test body changed; after Step 7 there are 8 and all
  8 pass (`dotnet test HotelBooking.Tests` → Passed: 8, Failed: 0).
- Demo: the same nine lines as in P03 (Free rooms 12-14 Nov: R7, R8 … Confirmation emails sent: 2).
- Race: still double-booked (`--race` → "Confirmed reservations for R7 on 12-14 Nov: 2", "Double booking!").
  Correct for a refactoring: it changes structure, not behaviour; P09 fixes the race in the database.

## The benefit (Step 7)
- Fake sender: FakeNotificationSender lives only in the tests. It records which ids it would confirm (R101, R102) or
  throws on purpose, which the real email sender could not do in a test.
- R6: written as a failing test first (red), then Reserve got a try/catch around SendConfirmation (green). Because
  Save comes before SendConfirmation, a failed email can never lose a booking.
- SMS: SmsNotificationSender is one new class that implements INotificationSender; BookingService was not edited
  (O: open/closed). Only the place that builds the service chooses SMS instead of email.
- Bug I hit: NewService(bool failingSender) never passed the flag to the fake, so the fake never failed and the R6 test
  stayed red; fixed with `new FakeNotificationSender(failingSender)`.

# P06 design notes

## Before
- Tests: `dotnet test HotelBooking.Tests` → Passed: 8, Failed: 0.
- Demo: the nine lines from P03/P04 (Free rooms 12-14 Nov: R7, R8 … Confirmation emails sent: 2).
- Race: `--race` → "Confirmed reservations for R7 on 12-14 Nov: 2", "Double booking!" (still there; P09 fixes it).

## Modules

| Module | Public contract (others may use) | Internal code (only the module, the wiring and the tests) |
|---|---|---|
| Rooms | Room, the room catalog promise (IRoomCatalog) | InMemoryRoomCatalog |
| Reservations | BookingService, BookingResult, Reservation, DateRange, Guest, ReservationStatus, the store promise (IReservationStore) | InMemoryReservationStore |
| Payments | PaymentStatus, the payment service promise (IPaymentService) | SimulatedPaymentService |
| Notifications | Confirmation, the notification sender promise (INotificationSender) | EmailNotificationSender, SmsNotificationSender |

## Wiring
Program.cs is the only app file that names Internal classes: it creates InMemoryRoomCatalog (R7, R8), InMemoryReservationStore
and EmailNotificationSender and passes catalog.All(), the store and the sender into BookingService. The tests may name
Internal classes too, because they build the app for one situation, just like the wiring. To switch to SMS, or in P07 to a
PostgreSQL store, only Program.cs changes.

## Architecture rules
1. Reservations uses only the public contracts of other modules: BookingService may use INotificationSender, never
   EmailNotificationSender, so Notifications can change how it sends without touching booking.
2. Rooms does not depend on any other module: it knows nothing about reservations, money or messages; it is the base.
3. Payments and Notifications do not depend on Reservations: the arrows point one way, from Reservations outwards, so there
   is never a dependency circle.

They run as ArchitectureTests.cs (NetArchTest.Rules 1.3.2) with the same `dotnet test` command: 8 behaviour tests + 3 checks = 11.

## Broken on purpose
Added `using HotelBooking.Notifications.Internal;` and `private readonly EmailNotificationSender _shortcut = new();` to
BookingService. Result: Failed 1, Passed 10. The failing check was rule 1,
`Reservations_uses_only_the_public_contracts_of_other_modules`, and its message named `HotelBooking.Reservations.BookingService`.
The 8 booking tests stayed green (the app still worked; only the structure was wrong). Removing the two lines: 11 green again.

## After
- Tests: `dotnet test HotelBooking.Tests` → Passed: 11 (the 8 behaviour tests from P04 + 3 architecture checks), Failed: 0.
- Demo: the same nine lines as in "Before" (Free rooms 12-14 Nov: R7, R8 … Confirmation emails sent: 2).
- Race: still "Confirmed reservations for R7 on 12-14 Nov: 2", "Double booking!". Same as "Before": the move into modules was
  a pure refactoring; P09 fixes the race.

# P07 design notes

## API decisions
The contract (Docs/openapi.yaml) has three operations: GET /rooms/availability (200; 400 InvalidDates or InvalidRequest),
POST /reservations (201; 409 Unavailable, 400 InvalidDates, UnknownRoom or InvalidRequest), DELETE /reservations/{id}
(204; 404 NotFound). Every error is problem details (RFC 9457) with three keys, title, status and detail, sent as
application/problem+json. Three more decisions it writes down:
- Order of the free rooms: text order of the room number, so R10 comes before R7; the cursor `after` compares text the same
  way, and `next` is the last room of the page (null when there is no next page).
- What a client compares: the `title` (Unavailable, InvalidDates, UnknownRoom, InvalidRequest, NotFound); `detail` is a
  sentence for people and may change.
- Room type is not a fixed list: it is catalog data from the rooms table (Standard, Deluxe, ...), not an enum in the contract.

## API tests
ApiTests.cs runs the web app on ASP.NET Core's test server with the in-memory store: no network, no database.
- Search: GET /rooms/availability?checkIn=2026-11-12&checkOut=2026-11-14 → 200 and exactly R7 Standard, R8 Deluxe, next null.
- Book, then book again: POST Maya R7 12–14 Nov → 201 {"id":"R101","status":"Confirmed","notificationFailed":false}; POST Omar R7 13–15 Nov → 409 Unavailable.
- Wrong dates: POST with checkOut = checkIn (2026-11-12) → 400 InvalidDates as application/problem+json.
- Cancel twice: POST Maya, DELETE /reservations/R101 → 204, then again → 404 NotFound.
Result: 8 behaviour + 3 architecture + 4 API = 15 green. Changing the expected 409 to 201 makes the second test fail ("Expected: Created, Actual: Conflict").

## After
- Checks: `dotnet test HotelBooking.Tests` → Passed: 15 (8 behaviour + 3 architecture + 4 API), Failed: 0. `--demo` still prints the nine
  lines and `--race` still double-books (2 Confirmed for R7; P09 fixes it).
- Seven answers against PostgreSQL (Docs/api-check.md, 30 Nov 2026): 200 R7+R8 · 201 R101 · 409 Unavailable · 400 InvalidDates ·
  200 only R8 · 204 · 404 NotFound — all seven ✓. The reservations table then holds R101 Cancelled and R102 Confirmed.
- Restart check: Maya booked R7 again (201 R102); after stopping and starting the app, the search for 12–14 Nov shows only R8
  (to confirm: write ✓ in api-check.md step 10). The booking survives because it is a row in PostgreSQL, not a list in the app.
- Lesson: the app needs HOTEL_DB_PORT=15432 (Docker's PostgreSQL); without it, it connects to the Windows PostgreSQL on 5432 and
  fails with 28P01 "password authentication failed for user hotel".

# P08 design notes

## Cache rule
Booking never reads the cache: POST /reservations (and DELETE) go through BookingService, which asks PostgreSQL. A cached
search can be up to 30 seconds behind, but it can never decide who gets a room.

## After
- Checks: `dotnet test HotelBooking.Tests` → Passed: 17 (8 behaviour + 3 architecture + 6 API), Failed: 0. `--demo` still prints
  the nine lines and `--race` still double-books (2 Confirmed for R7; P09 fixes it).
- Search with the cache: 1,000 searches cost 2 database queries instead of 2,000; average 7.4 → 2.4 ms, p95 12.6 → 3.8 ms
  (cache-experiment.md). A booking or cancel raises availability:version, so the next search is fresh.
- The decision and its costs are in adr-002-cache-availability.md.
- Open question for P09: searches no longer load the database, bookings now decide its limit, and two bookings for R7 at
  exactly the same moment can still both pass the check (the race from P03).

# P10 design notes

## Concurrency model
The work: send one confirmation email after the booking is saved. The request causes it but does not own it, nobody
waits for it, it is one stage, it needs a limit, and it shares no mutable state except the queue itself.

- Rejected: actor. It would serialise work per room, but the booking rule already lives in the database (ADR-003) and
  the email needs no per-room ordering.
- Rejected: reactive pipeline. There is only one stage, so protocol-level backpressure between stages has nothing to connect.
- Rejected: fork-join. The email is not a part of the booking, and nobody waits for it to finish.
- Rejected: structured concurrency. It keeps work inside the scope that started it, and this work must outlive the request.
- Rejected: software transactional memory. There is no shared in-memory state to compose; the queue is the only shared
  thing and it is already thread-safe.
- Kept: a bounded in-memory queue with one worker and counted rejections, because it is the simplest shape that takes
  the email out of the request and still has a limit.
- It still cannot survive the process dying: `kill -9` or a crash loses every queued confirmation without a trace
  (the transactional outbox, P17, fixes that).

# P11 design notes

The test sends the same booking twice with `Idempotency-Key: k-7f3a` and expects 201 twice with the same body and one reservation; today the retry gets 409 Unavailable for Maya's own room.

A duplicate-key error (23505) on the idempotency key now means "this request was handled before": the server books nothing and answers 201 with the reservation stored under the key.
