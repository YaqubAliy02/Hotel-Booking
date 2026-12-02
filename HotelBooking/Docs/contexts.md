# Hotel contexts

## Words

| Word | Meaning here | Name in our code |
|---|---|---|
| Stay | Check-in to check-out, half-open: 12–14 Nov = the nights of the 12th and 13th | DateRange |
| Reservation | Guest + room + stay + status, with an id such as R101 | Reservation |
| Confirmed | The room is promised to this guest for these nights | ReservationStatus.Confirmed |
| Guest | The person who stays; known by name and email (Maya, maya@example.com) | Guest |
| Room | A hotel room the guest sleeps in, known by its number (R7, R8) | Room (Number, Type) |
| Room type | The kind of room, for example Standard (R7) or Deluxe (R8) | Room.Type |
| Nightly price | What one night in a room costs; Deluxe costs more than Standard | not in code yet |
| Out of service | A room that cannot be sold for a time, for example R8 under repair next week | not in code yet |
| Cancelled | The promise is withdrawn; the reservation is kept as history and no longer blocks the room | ReservationStatus.Cancelled |
| Book | Ask for a room for a stay; the answer is Accepted, Unavailable or InvalidDates | BookingService.Reserve(guest, room, stay) |
| Cancel | Withdraw a reservation by its id (Maya cancels R101) | BookingService.Cancel(id) |
| Free rooms | Rooms with no Confirmed reservation sharing a night with the stay | BookingService.FindFreeRooms(stay) |
| Deposit | 30% of the stay's price, taken when the guest books | not in code yet |
| Paid | The deposit was taken successfully | not in code yet |
| Declined | The deposit could not be taken (for example the card was refused) | not in code yet |
| Confirmation message | The email or SMS telling the guest the booking is Confirmed | INotificationSender.SendConfirmation(reservation) |
| Sent | The confirmation message was delivered to the provider | not in code yet |
| Failed | The confirmation message could not be sent; the booking stays (R6) | not in code yet (today only BookingResult.NotificationFailed) |

## Rooms

Job: knows which rooms the hotel sells.

| Word | Meaning here |
|---|---|
| Room | A hotel room with its number (R7, R8), type, nightly price and whether it is in service |
| Room type | The kind of room: Standard (R7) or Deluxe (R8) |
| Nightly price | What one night in this room costs; depends on the room type |
| Out of service | The room cannot be sold for a time, for example R8 under repair next week |

Rules this context owns:
- A room that is out of service is not offered to guests.
- The nightly price depends on the room type (Deluxe costs more than Standard).

Needs from other contexts: nothing.
Tells other contexts: nothing (it only answers Reservations' question "which rooms exist?").

## Reservations

Job: decides whether a guest gets a room for some nights, and keeps every reservation.

| Word | Meaning here |
|---|---|
| Stay | Check-in to check-out, half-open: 12–14 Nov = the nights of the 12th and 13th |
| Reservation | Guest + room number + stay + status, with an id such as R101 |
| Confirmed | The room is promised to this guest for these nights |
| Cancelled | The promise is withdrawn; the nights are free again |
| Guest | The person who stays, known by name and email |
| Book | Ask for a room for a stay; the answer is Accepted, Unavailable or InvalidDates |
| Cancel | Withdraw a reservation by its id; it is kept as Cancelled |
| Free rooms | Rooms with no Confirmed reservation sharing a night with the stay |

Rules this context owns:
- A room never has two Confirmed reservations that share a night.
- Check-out must be after check-in.
- Cancelling a reservation frees its nights for new bookings.

Needs from other contexts: the list of rooms (Rooms); from P17, a deposit taken (Payments).
Tells other contexts: ReservationConfirmed (Notifications).

## Payments

Job: takes deposits and records whether they were paid.

| Word | Meaning here |
|---|---|
| Deposit | 30% of the stay's price, taken when the guest books |
| Paid | The deposit was taken successfully |
| Declined | The deposit could not be taken (for example the card was refused) |

Rules this context owns:
- The deposit is 30% of the stay's price.
- Only a Paid deposit can be refunded.

Needs from other contexts: the nightly price (Rooms), to work out 30% of the stay's price.
Tells other contexts: nothing (it answers Reservations with Paid or Declined).

## Notifications

Job: tells guests what happened, by email or SMS.

| Word | Meaning here |
|---|---|
| Confirmation message | The email or SMS telling the guest the booking is Confirmed |
| Sent | The message was delivered to the email/SMS provider |
| Failed | The message could not be sent; the booking is not affected |

Rules this context owns:
- A failed message is recorded as Failed and never changes the reservation.

Needs from other contexts: nothing (it only reacts to ReservationConfirmed).
Tells other contexts: nothing.

## Same word, different meaning

| Word | Rooms | Reservations | Payments | Notifications |
|---|---|---|---|---|
| Room | R8 with its type (Deluxe), nightly price and in/out of service | Only the room number R8 on a reservation | Not used | Text in the message: "Room R8" |
| Status | In service / out of service | Confirmed / Cancelled | Paid / Declined | Sent / Failed |
| Cancel | Take a room off sale | Withdraw a reservation | Refund a deposit | Not used |

If Notifications could change a reservation's status to Failed, a failed SMS to Maya would turn her Confirmed R101 into
Failed and she would lose room R7 because of a message, which breaks rule R6 (a failed message keeps the booking).

## Rule owners

| Card | Rule | Owner | Why this owner |
|---|---|---|---|
| 1 | A room never has two Confirmed reservations that share a night. | Reservations | It keeps every reservation of the room, so it can check them all together. |
| 2 | Check-out must be after check-in. | Reservations | The stay is its word, and it refuses wrong dates before anything else. |
| 3 | Cancelling a reservation frees its nights for new bookings. | Reservations | It keeps the reservation status; only Confirmed reservations block, Cancelled ones do not. |
| 4 | A room that is out of service is not offered to guests. | Rooms | It knows which rooms are on sale and which are under repair. |
| 5 | The nightly price depends on the room type. | Rooms | It keeps each room's type and price. |
| 6 | The deposit is 30% of the stay's price. | Payments | Money rules belong to Payments; it asks Rooms for the nightly price. |
| 7 | Only a Paid deposit can be refunded. | Payments | It keeps each deposit's payment status. |
| 8 | A failed message is recorded as Failed and never changes the reservation. | Notifications | It keeps the message status, separate from the reservation status (R6). |

## Between contexts

### Reservations → Rooms: which rooms exist? (question)

Sent when: Reservations searches free rooms (R1) or checks a room before booking (R2).

What Reservations sends: nothing but the question (later: the stay, so Rooms can leave out rooms that are out of service).

The answer and its fields:
- each room's number: R7, R8
- each room's type: Standard, Deluxe

Never crosses: Reservations' reservations. Rooms never asks who booked a room; there is no arrow back.

### Reservations → Payments: take a deposit (question, from P17)

Sent when: a booking needs its deposit (from P17, as one step of the booking saga).

What Reservations sends:
- reservationId: R101
- amount: the deposit, 30% of the stay's price

The answer and its fields:
- status: Paid or Declined

Reservations waits for the answer and decides what it means for the booking; Payments never decides whether R7 is free.

Never crosses: Reservations' list of reservations, and Payments' card or bank details.

### Reservations → Notifications: ReservationConfirmed (event)

Sent when: a reservation is saved as Confirmed.

Fields:
- reservationId: R101
- guestEmail: maya@example.com
- roomNumber: R7
- checkIn: 2026-11-12
- checkOut: 2026-11-14

Reservations does not wait for an answer. A failed message never changes R101 (rule R6).

Never crosses: Reservations' list of reservations. Notifications never reads it.
