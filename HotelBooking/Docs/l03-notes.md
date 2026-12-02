# L03 notes

1. Reservations owns the booking rule ("a room never has two Confirmed reservations that share a night"), because it is the only context that keeps every reservation of a room, so only it can check a new stay against all of them and refuse Omar.
2. P06 forbids Reservations from creating or calling EmailNotificationSender directly (that class is internal to Notifications); Reservations uses the INotificationSender contract and passes a Confirmation (Notifications' own copy of the fields) instead.
3. Start as a modular monolith because one team with one release rhythm runs one app more simply, and the booking rule (S2) is checked in one place; revisit ADR-001 when one module needs its own releases or its own scaling, shown by measurements.
