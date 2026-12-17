using HotelBooking.Notifications;
using HotelBooking.Reservations;
using HotelBooking.Rooms;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace HotelBooking.Api;

public delegate IResult UnitOfWork(Func<BookingService, IIdempotencyStore, IResult> work);
public static class HotelApi
{
    private static readonly string[] Fields = ["guestName", "guestEmail", "room", "checkIn", "checkOut"];
    private const string BodyDetail = "The body must be JSON with guestName, guestEmail, room, checkIn and checkOut.";
    private const string DateDetail = "checkIn and checkOut must be dates such as 2026-11-12.";

    // Problem details (RFC 9457): every error has the same three keys.
    private static IResult Problem(int status, string title, string detail) =>
        Results.Json(new { title, status, detail }, contentType: "application/problem+json", statusCode: status);

    // A date written exactly like 2026-11-12, otherwise null.
    private static DateOnly? ParseDate(string? text) =>
        DateOnly.TryParseExact(text, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) ? day : null;

    // P11: md5 of the booking fields joined with '|', so a retry of the same request has the same hash.
    private static string RequestHash(params string[] fields) =>
        Convert.ToHexStringLower(MD5.HashData(Encoding.UTF8.GetBytes(string.Join('|', fields))));

    // Turns a booking answer into an HTTP status code and a JSON body (L04).
    private static IResult ToHttp(BookingResult result) => result.Outcome switch
    {
        "Accepted" => Results.Json(new { id = result.ReservationId, status = "Confirmed", notificationFailed = result.NotificationFailed }, statusCode: 201),
        "Unavailable" => Problem(409, "Unavailable", "The room is booked for at least one night of this stay."),
        _ => Problem(400, "InvalidDates", "checkOut must be after checkIn."),
    };

    public static void Map(WebApplication app, IReadOnlyList<Room> rooms, UnitOfWork unitOfWork, Stats stats, AvailabilityCache cache, ICountingNotificationSender? notifications = null)
    {
        app.MapGet("/openapi.yaml", () => Results.Text(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "openapi.yaml")), "application/yaml"));
        app.MapGet("/stats", () => Results.Json(notifications is null ? stats.Answer() : stats.Answer(notifications.Counts())));
        app.MapGet("/rooms/availability", (string? checkIn, string? checkOut, string? limit, string? after) =>
        {
            if (ParseDate(checkIn) is not { } start || ParseDate(checkOut) is not { } end) return Problem(400, "InvalidDates", DateDetail);
            var stay = new DateRange(start, end);
            if (!stay.IsValid()) return Problem(400, "InvalidDates", "checkOut must be after checkIn.");
            limit ??= "20";
            if (!Regex.IsMatch(limit, @"^[0-9]{1,3}\z") || int.Parse(limit) is < 1 or > 100)
                return Problem(400, "InvalidRequest", "limit must be a whole number from 1 to 100.");

            stats.AddSearch();
            // Cache-aside (L04): Redis first; only on a miss ask PostgreSQL, then keep a copy.
            var key = cache.Key(checkIn!, checkOut!);
            if (cache.Get(key) is { } cached)
            {
                stats.AddCacheHit();
                var numbers = cached.Split(',');
                return Page(rooms.Where(room => numbers.Contains(room.Number)));
            }
            stats.AddCacheMiss();
            return unitOfWork((service, _) =>
            {
                var free = service.FindFreeRooms(stay);
                cache.Set(key, string.Join(",", free.Select(room => room.Number).Order(StringComparer.Ordinal)));
                return Page(free);
            });

            IResult Page(IEnumerable<Room> free)
            {
                // Cursor pagination (L04): the rooms after the last one the client has seen, in text order.
                var rest = free.Where(room => string.CompareOrdinal(room.Number, after ?? "") > 0)
                    .OrderBy(room => room.Number, StringComparer.Ordinal).ToList();
                var page = rest.Take(int.Parse(limit)).ToList();
                return Results.Json(new
                {
                    checkIn,
                    checkOut,
                    rooms = page.Select(room => new { number = room.Number, type = room.Type }),
                    next = rest.Count > page.Count ? page[^1].Number : null,
                });
            }
        });

        app.MapPost("/reservations", async (HttpRequest request) =>
        {
            if (!request.HasJsonContentType()) return Problem(400, "InvalidRequest", BodyDetail);
            JsonElement body;
            try
            {
                body = (await JsonDocument.ParseAsync(request.Body)).RootElement;
            }
            catch (JsonException)
            {
                return Problem(400, "InvalidRequest", BodyDetail);
            }
            string? Text(string field) => body.ValueKind == JsonValueKind.Object && body.TryGetProperty(field, out var value)
                && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;
            if (Fields.Any(field => Text(field) is null)) return Problem(400, "InvalidRequest", BodyDetail);
            if (ParseDate(Text("checkIn")) is not { } start || ParseDate(Text("checkOut")) is not { } end) return Problem(400, "InvalidDates", DateDetail);
            if (rooms.FirstOrDefault(room => room.Number == Text("room")) is not { } room) return Problem(400, "UnknownRoom", $"There is no room {Text("room")}.");

            var guest = new Guest(Text("guestName")!, Text("guestEmail")!);
            // P11: no Idempotency-Key header means exactly the P10 behaviour. Only a request that
            // carries one takes the new path.
            var key = request.Headers["Idempotency-Key"].FirstOrDefault();
            var hash = RequestHash(Text("guestName")!, Text("guestEmail")!, Text("room")!, Text("checkIn")!, Text("checkOut")!);

            var answer = unitOfWork((service, keys) =>
            {
                if (key is null) return ToHttp(service.Reserve(guest, room, new DateRange(start, end)));

                // 1. Claim the key. The database decides who was first.
                var claim = keys.Claim(key, hash);
                if (!claim.Claimed)
                {
                    // 2. Seen before. Is it the same request, or the same key on a different one?
                    if (claim.StoredHash != hash)
                        return Problem(422, "IdempotencyKeyReused", "This key was used for a different request.");
                    return Results.Json(new { id = claim.StoredReservationId, status = "Confirmed", notificationFailed = false }, statusCode: 201);
                }

                // 2. A new key: do the booking exactly as P10 does.
                var booking = service.Reserve(guest, room, new DateRange(start, end));
                if (booking.Outcome == "Accepted" && booking.ReservationId is { } id)
                    keys.Complete(key, id);          // 3. the key now answers for this reservation
                else
                    keys.Release(key);               // refused: let a later attempt try again
                return ToHttp(booking);
            });
            if (answer is IStatusCodeHttpResult { StatusCode: 201 }) cache.Invalidate(); // after the unit of work: the booking is saved in PostgreSQL

            return answer;

        });

        app.MapDelete("/reservations/{id}", (string id) =>
        {
            var answer = unitOfWork((service, _) => service.Cancel(id)
                 ? Results.NoContent()
                 : Problem(404, "NotFound", $"There is no confirmed reservation {id}."));
            if (answer is IStatusCodeHttpResult { StatusCode: 204 }) cache.Invalidate();

            return answer;
        });
    }
}