# API check: seven requests against PostgreSQL

Run everything from the project folder `hotel-booking\HotelBooking\HotelBooking` (where `docker-compose.yml` and `Docs\` are).
My PostgreSQL in Docker uses port **15432** (port 5432 is taken by the Windows PostgreSQL service), so the app needs `HOTEL_DB_PORT`.

Start from an empty database:

```text
docker compose down -v
docker compose up -d
```

Start the app in a second terminal (same folder):

```text
$env:HOTEL_DB_PORT = "15432"
dotnet run
```

curl.exe prints the body, then the status code. Write ✓ after a request when your answer is exactly the expected one.

## 1. Search 12–14 Nov: R7 and R8 are free

```text
curl.exe -s -w "\n%{http_code}\n" "http://localhost:5080/rooms/availability?checkIn=2026-11-12&checkOut=2026-11-14"
```

Expected:

```text
{"checkIn":"2026-11-12","checkOut":"2026-11-14","rooms":[{"number":"R7","type":"Standard"},{"number":"R8","type":"Deluxe"}],"next":null}
200
```

Result: ✓ 200 with R7 Standard and R8 Deluxe, next null (run 30 Nov 2026 against PostgreSQL in Docker, port 15432).

## 2. Maya books R7 for 12–14 Nov

```text
curl.exe -s -w "\n%{http_code}\n" -X POST -H "Content-Type: application/json" --data "@Docs/requests/maya-r7.json" http://localhost:5080/reservations
```

Expected:

```text
{"id":"R101","status":"Confirmed","notificationFailed":false}
201
```

Result: ✓ 201 {"id":"R101","status":"Confirmed","notificationFailed":false}

## 3. Omar asks for R7 for 13–15 Nov: the night of the 13th is Maya's

```text
curl.exe -s -w "\n%{http_code}\n" -X POST -H "Content-Type: application/json" --data "@Docs/requests/omar-r7.json" http://localhost:5080/reservations
```

Expected:

```text
{"title":"Unavailable","status":409,"detail":"The room is booked for at least one night of this stay."}
409
```

Result: ✓ 409 Unavailable

## 4. Omar asks for R8 for 15–15 Nov: no night at all

```text
curl.exe -s -w "\n%{http_code}\n" -X POST -H "Content-Type: application/json" --data "@Docs/requests/omar-r8.json" http://localhost:5080/reservations
```

Expected:

```text
{"title":"InvalidDates","status":400,"detail":"checkOut must be after checkIn."}
400
```

Result: ✓ 400 InvalidDates

## 5. Search 12–14 Nov again: only R8 is free

```text
curl.exe -s -w "\n%{http_code}\n" "http://localhost:5080/rooms/availability?checkIn=2026-11-12&checkOut=2026-11-14"
```

Expected:

```text
{"checkIn":"2026-11-12","checkOut":"2026-11-14","rooms":[{"number":"R8","type":"Deluxe"}],"next":null}
200
```

Result: ✓ 200 with only R8 Deluxe

## 6. Cancel R101

```text
curl.exe -s -w "\n%{http_code}\n" -X DELETE http://localhost:5080/reservations/R101
```

Expected:

```text

204
```

Result: ✓ 204, no body

## 7. Cancel R101 a second time

```text
curl.exe -s -w "\n%{http_code}\n" -X DELETE http://localhost:5080/reservations/R101
```

Expected:

```text
{"title":"NotFound","status":404,"detail":"There is no confirmed reservation R101."}
404
```

Result: ✓ 404 NotFound

## Restart check: the booking survives

### 8. Maya books R7 for 12–14 Nov again

```text
curl.exe -s -w "\n%{http_code}\n" -X POST -H "Content-Type: application/json" --data "@Docs/requests/maya-r7.json" http://localhost:5080/reservations
```

Expected:

```text
{"id":"R102","status":"Confirmed","notificationFailed":false}
201
```

Result: ✓ 201 {"id":"R102","status":"Confirmed","notificationFailed":false}

### 9. Stop the app (Ctrl+C in its terminal) and start it again (`dotnet run`, HOTEL_DB_PORT still set in that terminal)

### 10. After the restart, search 12–14 Nov: R7 is still booked

```text
curl.exe -s -w "\n%{http_code}\n" "http://localhost:5080/rooms/availability?checkIn=2026-11-12&checkOut=2026-11-14"
```

Expected:

```text
{"checkIn":"2026-11-12","checkOut":"2026-11-14","rooms":[{"number":"R8","type":"Deluxe"}],"next":null}
200
```

Result: (after the restart: write ✓ here)

R7 is still booked after the restart: the reservation lives in PostgreSQL, not in the app's memory.

## The reservations table after the restart check

```text
docker compose exec db psql -U hotel -d hotel -c "SELECT id, guest_name, room, check_in, check_out, status FROM reservations ORDER BY id;"
```

Expected:

```text
  id  | guest_name | room |  check_in  | check_out  |  status
------+------------+------+------------+------------+-----------
 R101 | Maya       | R7   | 2026-11-12 | 2026-11-14 | Cancelled
 R102 | Maya       | R7   | 2026-11-12 | 2026-11-14 | Confirmed
(2 rows)
```

Result: ✓ R101 Maya R7 2026-11-12–2026-11-14 Cancelled; R102 Maya R7 2026-11-12–2026-11-14 Confirmed (2 rows).
