# L05 notes

1. Invariant: a room never has two Confirmed reservations covering the same night (if Maya has R7 for 12–14 November,
   nobody else may have R7 on the nights of the 12th or the 13th).
2. Anomaly: write skew. Maya and Omar both read "no clash for R7, 12–14 Nov" and each inserts a different, new row, so no row
   is changed twice; Repeatable Read only refuses a second write to the same row (a lost update), so it has nothing to detect.
   Only Serializable (40001 at COMMIT) or a constraint stops it.
3. Repair for P09: an exclusion constraint on reservations,
   `EXCLUDE USING gist (room WITH =, daterange(check_in, check_out) WITH &&) WHERE (status = 'Confirmed')`, because no code
   path can bypass it (a second app instance, an import, an admin typing SQL). Cost: it needs the btree_gist extension and
   only covers rules inside one table; two inserts at the same instant can deadlock (40P01), so the booking needs a retry,
   and the BookingService pre-check stays for a clean 409 "Unavailable" message.
