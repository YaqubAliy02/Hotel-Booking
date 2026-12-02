# L02 notes

1. Cancel() belongs in Reservation, because Status belongs to the reservation and has a private setter, so the "already cancelled" 
rule lives in one place and nobody can change Status from outside.
2. Maya can have zero, one or many reservations, and each reservation belongs to exactly one guest.
3. Open–closed (with dependency inversion): BookingService depends on the INotificationSender interface, so SMS is just a new class
registered in Program.cs, and BookingService is not edited.