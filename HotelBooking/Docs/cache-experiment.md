# Cache experiment: the free-room search

PostgreSQL is the source of truth. Redis keeps copies of search answers for 30 seconds.

## Measurements

1,000 searches for 12–14 Nov, one after another, with the measurement tool (`dotnet run tools/measure.cs`).
Times from my laptop.

| Run | Searches | Database queries | Cache hits | Average | p95 |
|---|---|---|---|---|---|
| No cache | 1,000 | 2,000 | 0 | 7.4 ms | 12.6 ms |
| Cache-aside, TTL 30 s | 1,000 | 2 | 999 | 2.4 ms | 3.8 ms |

S1 asks for p95 ≤ 1 second: both runs meet it here (12.6 ms and 3.8 ms), with two rooms and one user on one laptop.
The cache removes 1,998 of 2,000 database queries (with 40 rooms it would remove 39,960 of 40,000).

## Stale result (Step 5, before invalidation)

Empty database and empty cache (`docker compose down -v`, `docker compose up -d`), then five requests, fast:

1. Search 12–14 Nov: R7 and R8, 200 (a miss: the answer "R7,R8" is cached for 30 s).
2. Search 12–14 Nov again: R7 and R8, 200 (a hit: answered from Redis, no database query).
3. Omar books R7 for 13–15 Nov: 201 R101 (saved in PostgreSQL; the cached copy is not touched).
4. Search 12–14 Nov again, within 30 s: R7 and R8, 200. STALE: R7 is booked by R101 on the night of the 13th,
   which is inside 12–14 Nov, but the cache still shows the old copy.
5. Omar asks for R7 for 13–15 Nov again: 409 Unavailable. Booking reads PostgreSQL, not the cache, so the booking
   rule still holds: no double booking.

My first try did not show the stale answer: I ran the commands too slowly, more than 30 seconds passed, the copy's TTL
ended and the next search was a miss that asked PostgreSQL. That is the TTL limiting how long a copy can be wrong.

## After invalidation (Step 6)

Same requests as the stale test, after adding cache.Invalidate() to POST (201) and DELETE (204):
3rd answer: R8 only, 200. The booking raised availability:version from 0 to 1, so the search built a new key (v1),
missed, and asked PostgreSQL. The booking still answers 409 for a shared night.
Tests: 17 green (8 behaviour + 3 architecture + 6 API). Removing the POST invalidate line makes
A_booking_and_a_cancel_make_the_next_search_fresh fail: the stale R7 comes back.

## Hot key and the next bottleneck (Step 7)

- New Year: in December almost every guest searches 31 Dec–2 Jan, so one key answers almost every search:
  `availability:v{version}:2026-12-31:2027-01-02` — a hot key. Even with several Redis servers, one key lives on one of them.
- My run: Maya books R7 for 31 Dec–2 Jan → 201 R102; the search right after answers R8 only (fresh). KEYS then showed
  `availability:v2:2026-12-31:2027-01-02` (the new copy) next to `availability:v1:2026-12-31:2027-01-02` (the old copy).
  The booking raised availability:version from 1 to 2, so no search reads the v1 copy any more; Redis deletes it when
  its 30 seconds are over.
- So every New Year booking throws the hot copy away and the next search asks PostgreSQL again. In a busy sale the cache
  helps least for exactly the busiest key, and many guests may miss at the same moment right after a booking (a cache
  stampede; fixes for later: request coalescing, a short copy inside each app instance, several copies of the key).
- Searches now cost Redis, not PostgreSQL. What is left for PostgreSQL is mostly POST /reservations: 3 questions per
  booking, and they must be exact. Two bookings for R7 at the same moment can still both pass the check (the P03 race).
  That is the next bottleneck: P09 fixes it in PostgreSQL.
