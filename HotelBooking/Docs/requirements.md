# Requirements: hotel booking app, version 1

Stays are half-open: we count nights, not dates. 12–14 November means the nights of the 12th and 13th;
the check-out day is free for the next guest.

Proof lines = the output line of the program that shows the requirement works. They are filled with the course's expected
output; after you write and run the program, check that your output prints exactly the same lines.

## R1 · Search
A guest or receptionist can list the rooms that are free for given dates.
Check: empty hotel, 12–14 November → R7, R8.
Proof: Free rooms 12-14 Nov: R7, R8

## R2 · Book
A guest or receptionist can book a free room. The app answers with a reservation id.
Check: Maya books R7 for 12–14 November → Accepted R101.
Proof: Maya books R7 12-14 Nov: Accepted R101

## R3 · No clash
A room never has two Confirmed bookings on the same night. Check-out must be after check-in.
Check: Omar asks for R7 on 13–15 November → Unavailable. A request for 15–15 November → InvalidDates.

More examples:
- Maya R7 12–14 → Confirmed (nights of the 12th and 13th)
- Omar R7 13–15 → Unavailable (both need the night of the 13th)
- Nora R7 14–16 → Accepted (no shared night; Maya leaves on the 14th)

My examples (R8 is already booked for 20–22 November = nights of the 20th and 21st):
- Ali R8 22–24 → Accepted (he arrives on the check-out day; no shared night)
- Sara R8 21–23 → Unavailable (both need the night of the 21st)

Proof: Omar books R7 13-15 Nov: Unavailable
Proof: Nora books R7 14-16 Nov: Accepted R102
Proof: Omar books R8 15-15 Nov: InvalidDates
Not yet true for two requests at the same moment: `--race` shows 2 Confirmed reservations for R7 (fixed in P09).

## R4 · Cancel
A booking can be cancelled. It is kept as Cancelled and no longer blocks the room.
Check: Maya cancels R101 → R7 is free again for 12–14 November.
Proof: Maya cancels R101: True
Proof: Free rooms 12-14 Nov: R7, R8 (after the cancel; before it, only R8)

## R5 · View
A booking can be looked up by its id.
Check: R101 → Maya, R7, 12–14 November, Confirmed.
Proof: Maya cancels R101: True (Cancel starts with store.Find("R101"), which found Maya's booking; the demo prints no
separate View line)

## R6 · Failed message
If the confirmation cannot be sent, the booking stays saved and Accepted, and the failure is reported.
Check: the mail server is down when Maya books R7 for 12–14 November → Accepted R101, NotificationFailed = true,
the store still holds 1 reservation.
Proof: test A_failed_confirmation_keeps_the_booking passes (FakeNotificationSender(fail: true) throws
"The mail server is down."; Reserve catches it after store.Save, so R101 is kept).
