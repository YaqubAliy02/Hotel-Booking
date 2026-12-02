# L04 notes

## Today in four lines
1. System design decides the programs, stores and connections of a system from its requirements and its numbers; every choice is a trade-off.
2. Capacity: write the assumptions, then requests per day, average and peak per second, storage and bandwidth. An estimate is not a benchmark.
3. An API is a contract between programs. A web API names resources with paths, actions with HTTP methods and results with status codes.
4. A cache answers fast from copies and can be stale; scaling out needs stateless instances and one shared store; after each fix the bottleneck moves.

## Exit check
1. The hotel's peak is 3.33 searches per second (200 a minute): 1,440 visitors × 20 searches = 28,800 a day; ÷ 86,400 seconds = 0.33 a second on average; × a peak factor of 10 = 3.33 a second.
2. Today each instance keeps reservations in its own in-memory list, so two instances could both accept R7 for the same nights (even both as R101); with the reservations in one shared PostgreSQL database every instance sees every booking.
3. Risk: a stale result — after Maya books R7, a cached free-room search can still show R7 as free for up to 30 seconds; the rule that keeps bookings correct: booking never reads the cache, it always checks PostgreSQL (and every booking raises the cache version).

## Beyond the course (my extra notes)
- Average hides slow requests; watch p95/p99 (tail latency). With 6% slow searches: average 95 ms, p95 571 ms, p99 1019 ms.
- Little's Law: requests in progress = arrival rate × time per request (hotel peak: 3.33/s × 0.095 s ≈ 0.3; messenger: 46,000/s × 0.1 s = 4,600).
- Network round trips dominate: 40 queries per search × ~0.5 ms ≈ 20 ms of round trips — the N+1 query problem; one query for all rooms fixes it.
- Plan servers for ~60–70% utilization at peak: waiting time grows like 1 / (1 − utilization).
