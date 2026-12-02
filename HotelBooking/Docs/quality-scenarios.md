# Quality scenarios

## Stakeholders

| Who | What they care about |
|---|---|
| Guest | Finds a free room quickly; never loses a booking |
| Receptionist | Never promises one room twice; can cancel at the desk |
| Hotel manager (domain expert) | Knows the rules; wants deposits and SMS soon |
| Development team | Can change one area without breaking the others |
| Email/SMS and payment providers | Outside systems that can be slow or down |

## S1 · Performance: room search stays fast

| Part | S1 |
|---|---|
| Source | 200 guests |
| Stimulus | They search free rooms for 12–14 Nov |
| Environment | Within one minute, on a normal evening |
| Artifact | The free-room search: BookingService.FindFreeRooms |
| Response | Every search returns the correct free rooms |
| Measure | p95 response ≤ 1 second (95 of every 100 searches answer within 1 s) |
| Checked in | P08 (cache) and P23 (load test) |

## S2 · Data integrity: no double booking

| Part | S2 |
|---|---|
| Source | 100 pairs of guests |
| Stimulus | Both guests of a pair book the same room for the same nights |
| Environment | At the same moment (concurrent requests) |
| Artifact | BookingService.Reserve and the reservation store |
| Response | Exactly one Confirmed reservation per pair; the other guest gets Unavailable |
| Measure | 0 double bookings out of 100 pairs |
| Checked in | P09 (today `--race` still gives 2 Confirmed, so S2 is not met yet) |

## S3 · Availability: a failed message keeps the booking

| Part | S3 |
|---|---|
| Source | The email provider |
| Stimulus | It stops answering |
| Environment | For 10 minutes, during normal bookings |
| Artifact | BookingService.Reserve and the notification sender |
| Response | Every valid booking is still Accepted and saved; the failed message is reported |
| Measure | 0 lost bookings; every failed message is counted |
| Checked in | P04 (R6 test, done) and P10 |

## S4 · Security: no guest sees another guest's reservation

| Part | S4 |
|---|---|
| Source | A guest |
| Stimulus | Tries to read another guest's reservation (for example R101 when it is not theirs) |
| Environment | 100 attempts, through the public API |
| Artifact | Viewing a reservation by id (R5) |
| Response | Every attempt is refused |
| Measure | 0 reservations shown to the wrong guest out of 100 attempts |
| Checked in | P21 |

## S5 · Modifiability: adding SMS does not touch the booking rules

| Part | S5 |
|---|---|
| Source | The hotel manager |
| Stimulus | Asks for SMS confirmations as well as email |
| Environment | During development, with the 8 tests in place |
| Artifact | The code base |
| Response | SMS is added as a new sender; BookingService is not edited |
| Measure | BookingService not edited; at most 2 files change |
| Checked in | P04 (SmsNotificationSender + its test, done) |

## S6 · Sustainability: less energy for the same work

| Part | S6 |
|---|---|
| Source | The development team |
| Stimulus | Changes the room search (for example adds a cache) |
| Environment | The same 1,000 completed searches, before and after the change |
| Artifact | The free-room search and the server it runs on |
| Response | The same correct answers, using less energy |
| Measure | At least 20% fewer watt-hours per 1,000 completed searches (e.g. 50 Wh → 38 Wh = 24% less) |
| Checked in | P08 and P24 |
