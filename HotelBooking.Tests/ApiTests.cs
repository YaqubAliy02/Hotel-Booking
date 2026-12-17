// HotelBooking.Tests/ApiTests.cs
// The four API tests: HTTP in, HTTP out, with the reservations in a list.
// Run them with the other tests from the hotel-booking folder:  dotnet test HotelBooking.Tests
using HotelBooking.Api;
using HotelBooking.Exceptions;
using HotelBooking.Notifications.Internal;
using HotelBooking.Reservations;
using HotelBooking.Reservations.Internal;
using HotelBooking.Rooms;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using System.Net;
using System.Net.Http.Json;

namespace HotelBooking.Tests;

public class ApiTests
{
    private static readonly Room[] Rooms = [new("R7", "Standard"), new("R8", "Deluxe")];
    private const string Search = "/rooms/availability?checkIn=2026-11-12&checkOut=2026-11-14";
    private static readonly object Maya = new { guestName = "Maya", guestEmail = "maya@example.com", room = "R7", checkIn = "2026-11-12", checkOut = "2026-11-14" };
    private static readonly object Omar = new { guestName = "Omar", guestEmail = "omar@example.com", room = "R7", checkIn = "2026-11-13", checkOut = "2026-11-15" };

    private const string BothFree = """{"checkIn":"2026-11-12","checkOut":"2026-11-14","rooms":[{"number":"R7","type":"Standard"},{"number":"R8","type":"Deluxe"}],"next":null}""";
    private const string OnlyR8 = """{"checkIn":"2026-11-12","checkOut":"2026-11-14","rooms":[{"number":"R8","type":"Deluxe"}],"next":null}""";

    // Redis's three commands on a dictionary. The tests run in a second, so the 30 s TTL never ends.
    private class InMemoryKeyValueStore : IKeyValueStore
    {
        private readonly Dictionary<string, string> _values = [];
        public string? Get(string key) => _values.GetValueOrDefault(key);
        public void Set(string key, string value, TimeSpan ttl) => _values[key] = value;
        public void Increment(string key) => _values[key] = (int.Parse(_values.GetValueOrDefault(key, "0")) + 1).ToString();
    }

    private static async Task<HttpClient> NewClient() => (await NewClientWithStore()).Client;

    private static async Task<(HttpClient Client, InMemoryReservationStore Store)> NewClientWithStore(int slowStepMs = 0)
    {
        var stats = new Stats();
        var store = new InMemoryReservationStore();
        var service = new BookingService(Rooms, new CountingReservationStore(store, stats), new EmailNotificationSender(), slowStepMs);
        var builder = WebApplication.CreateBuilder();
        builder.WebHost.UseTestServer();
        var app = builder.Build();
        var keys = new InMemoryIdempotencyStore(); // one store for the whole test, as one table serves a whole run
        HotelApi.Map(app, Rooms, work => work(service, keys), stats, new AvailabilityCache(new InMemoryKeyValueStore())); // a list in memory has nothing to save at the end of a request
        await app.StartAsync();

        return (app.GetTestClient(), store);
    }

    private static async Task<string?> Title(HttpResponseMessage response) =>
        (await response.Content.ReadFromJsonAsync<Dictionary<string, object>>())?["title"].ToString();

    [Fact]
    public async Task Search_answers_200_with_the_free_rooms()
    {
        var response = await (await NewClient()).GetAsync(Search);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("""{"checkIn":"2026-11-12","checkOut":"2026-11-14","rooms":[{"number":"R7","type":"Standard"},{"number":"R8","type":"Deluxe"}],"next":null}""",
            await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Booking_answers_201_then_409_for_a_shared_night()
    {
        var client = await NewClient();
        var first = await client.PostAsJsonAsync("/reservations", Maya);
        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal("""{"id":"R101","status":"Confirmed","notificationFailed":false}""", await first.Content.ReadAsStringAsync());
        var second = await client.PostAsJsonAsync("/reservations", Omar);
        Assert.Equal(HttpStatusCode.Conflict, second.StatusCode);
        Assert.Equal("Unavailable", await Title(second));
    }

    [Fact]
    public async Task Wrong_dates_answer_400_with_problem_details()
    {
        var response = await (await NewClient()).PostAsJsonAsync("/reservations",
            new { guestName = "Maya", guestEmail = "maya@example.com", room = "R7", checkIn = "2026-11-12", checkOut = "2026-11-12" });
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("""{"title":"InvalidDates","status":400,"detail":"checkOut must be after checkIn."}""", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task Cancel_answers_204_then_404()
    {
        var client = await NewClient();
        await client.PostAsJsonAsync("/reservations", Maya);
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/reservations/R101")).StatusCode);
        var second = await client.DeleteAsync("/reservations/R101");
        Assert.Equal(HttpStatusCode.NotFound, second.StatusCode);
        Assert.Equal("NotFound", await Title(second));
    }

    [Fact]
    public async Task The_second_search_is_answered_by_the_cache()
    {
        var client = await NewClient();
        var first = await client.GetStringAsync(Search);
        Assert.Equal(first, await client.GetStringAsync(Search));
        Assert.Equal("""{"searches":2,"databaseQueries":2,"cacheHits":1,"cacheMisses":1}""", await client.GetStringAsync("/stats"));
    }

    [Fact]
    public async Task A_booking_and_a_cancel_make_the_next_search_fresh()
    {
        var client = await NewClient();
        Assert.Equal(BothFree, await client.GetStringAsync(Search));
        Assert.Equal(HttpStatusCode.Created, (await client.PostAsJsonAsync("/reservations", Maya)).StatusCode);
        Assert.Equal(OnlyR8, await client.GetStringAsync(Search));
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/reservations/R101")).StatusCode);
        Assert.Equal(BothFree, await client.GetStringAsync(Search));
    }

    [Fact]
    public async Task Two_bookings_at_the_same_moment_give_the_room_one_reservation()
    {
        // Step 1's race, as a test. Both requests pass the pre-check; only one may be saved.
        var (client, store) = await NewClientWithStore(slowStepMs: 300);
        var sameStay = new { guestName = "Omar", guestEmail = "omar@example.com", room = "R7", checkIn = "2026-11-12", checkOut = "2026-11-14" };

        // Started together, awaited together: Omar's check runs while Maya is still in the gap.
        var maya = client.PostAsJsonAsync("/reservations", Maya);
        var omar = client.PostAsJsonAsync("/reservations", sameStay);
        var answers = await Task.WhenAll(maya, omar);

        Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], answers.Select(answer => answer.StatusCode).OrderBy(code => code));
        Assert.Equal(1, store.CountConfirmed(Rooms[0], new DateRange(new DateOnly(2026, 11, 12), new DateOnly(2026, 11, 14))));
    }

    [Fact]
    public void The_store_refuses_an_overlapping_save_even_without_the_pre_check()
    {
        // Nothing calls HasOverlap here: Save itself must refuse.
        var store = new InMemoryReservationStore();
        var stay = new DateRange(new DateOnly(2026, 11, 12), new DateOnly(2026, 11, 14));
        store.Save(new Reservation("R101", new Guest("Maya", "maya@example.com"), Rooms[0], stay));

        var overlapping = new Reservation("R102", new Guest("Omar", "omar@example.com"), Rooms[0],
            new DateRange(new DateOnly(2026, 11, 13), new DateOnly(2026, 11, 15)));
        Assert.Throws<OverlapRejectedException>(() => store.Save(overlapping));
        Assert.Equal(1, store.CountConfirmed(Rooms[0], stay));
    }

    private static HttpRequestMessage Booking(string key, object body)
    {
        return new(HttpMethod.Post, "/reservations")
        {
            Content = JsonContent.Create(body),
            Headers = { { "Idempotency-Key", key } },
        };
    }

    [Fact]
    public async Task The_same_key_twice_makes_one_booking_and_returns_the_same_id()
    {
        var (client, store) = await NewClientWithStore();

        var first = await client.SendAsync(Booking("k-7f3a", Maya));
        var retry = await client.SendAsync(Booking("k-7f3a", Maya));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        Assert.Equal(await first.Content.ReadAsStringAsync(), await retry.Content.ReadAsStringAsync());
        Assert.Equal(1, store.Count);
    }

    [Fact]
    public async Task The_same_key_for_a_different_request_answers_422()
    {
        var (client, store) = await NewClientWithStore();
        var mayaInR8 = new { guestName = "Maya", guestEmail = "maya@example.com", room = "R8", checkIn = "2026-11-12", checkOut = "2026-11-14" };

        var first = await client.SendAsync(Booking("k-7f3a", Maya));
        var reused = await client.SendAsync(Booking("k-7f3a", mayaInR8));

        Assert.Equal(HttpStatusCode.Created, first.StatusCode);
        Assert.Equal((HttpStatusCode)422, reused.StatusCode);
        Assert.Equal("IdempotencyKeyReused", await Title(reused));
        Assert.Equal(1, store.Count); // nothing was booked for R8
    }

    [Fact]
    public void The_retry_helper_stops_at_its_deadline()
    {
        var attempts = 0;
        var slept = 0;
        var clock = 0L;

        // Always fails, so only the deadline can end this. The waits are fixed at the ceiling and
        // the sleeping is counted rather than done, so the test is fast and its result is exact.
        // The clock is fake too: sleeping moves it on, and the attempts here take no time.
        var failure = Assert.Throws<InvalidOperationException>(() => Retry.WithBackoff<string>(
            () => { attempts++; throw new InvalidOperationException("the server never answered"); },
            deadlineMs: 1000, wait: ceiling => ceiling, sleep: ms => { slept += ms; clock += ms; }, now: () => clock));

        Assert.Equal("the server never answered", failure.Message);
        Assert.Equal(4, attempts);  // waits of 100, 200, 400 fit in 1000 ms; the 800 after the fourth does not
        Assert.Equal(700, slept);   // 100 + 200 + 400, and then it stopped

        // Now each attempt takes 300 ms to fail: the deadline must count the attempts too.
        attempts = 0;
        slept = 0;
        clock = 0;
        Assert.Throws<InvalidOperationException>(() => Retry.WithBackoff<string>(
            () => { attempts++; clock += 300; throw new InvalidOperationException("the server never answered"); },
            deadlineMs: 1000, wait: ceiling => ceiling, sleep: ms => { slept += ms; clock += ms; }, now: () => clock));

        Assert.Equal(3, attempts);  // ends at 300, 700, 1200; at 1200 the 400 ms wait would pass 1000 ms
        Assert.Equal(300, slept);   // 100 + 200, and then it stopped
    }

    [Fact]
    public async Task A_refused_booking_leaves_no_key_behind()
    {
        var (client, store) = await NewClientWithStore();

        // Maya has R7; Omar's overlapping booking is refused, so his key must not stay behind.
        Assert.Equal(HttpStatusCode.Created, (await client.SendAsync(Booking("k-maya", Maya))).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.SendAsync(Booking("k-omar", Omar))).StatusCode);

        // The room becomes free, and Omar retries with the SAME key: it must book, not answer from a stale key.
        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync("/reservations/R101")).StatusCode);
        var retry = await client.SendAsync(Booking("k-omar", Omar));

        Assert.Equal(HttpStatusCode.Created, retry.StatusCode);
        Assert.Equal("""{"id":"R102","status":"Confirmed","notificationFailed":false}""", await retry.Content.ReadAsStringAsync());
        Assert.Equal(2, store.Count);
    }
}