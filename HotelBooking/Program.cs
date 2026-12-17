// HotelBooking/Program.cs
// P08 · Hotel booking: the P07 API with a Redis cache for the free-room search.
// dotnet run --project HotelBooking            -> the API on http://localhost:5080 (first: docker compose up -d)
// dotnet run --project HotelBooking -- --demo  -> the P06 demo, with the data in lists
// dotnet run --project HotelBooking -- --race  -> two guests book the same room at the same moment
using HotelBooking.Api;
using HotelBooking.Notifications.Internal;
using HotelBooking.Reservations;
using HotelBooking.Reservations.Internal;
using HotelBooking.Rooms;
using HotelBooking.Rooms.Internal;
using Microsoft.EntityFrameworkCore;
using StackExchange.Redis;
using System.Globalization;

var r7 = new Room("R7", "Standard");
var r8 = new Room("R8", "Deluxe");
var maya = new Guest("Maya", "maya@example.com");
var omar = new Guest("Omar", "omar@example.com");
var nora = new Guest("Nora", "nora@example.com");

// The wiring: the only app code that names the Internal classes of the modules.
var catalog = new InMemoryRoomCatalog([r7, r8]);

if (args.Contains("--race")) RunRace();
else if (args.Contains("--demo")) RunDemo();
else RunApi();

void RunApi()
{
    var builder = WebApplication.CreateBuilder(args);
    var connection = $"Host=localhost;Port={Environment.GetEnvironmentVariable("HOTEL_DB_PORT") ?? "5432"};Database=hotel;Username=hotel;Password=hotel";
    builder.Services.AddDbContextFactory<RoomsDb>(options => options.UseNpgsql(connection));
    builder.Services.AddDbContextFactory<ReservationsDb>(options => options.UseNpgsql(connection));
    var app = builder.Build();

    var rooms = new PostgresRoomCatalog(app.Services.GetRequiredService<IDbContextFactory<RoomsDb>>()).All();
    var databases = app.Services.GetRequiredService<IDbContextFactory<ReservationsDb>>();
    // P10 Step 1: as slow as a real mail server when HOTEL_EMAIL_SECONDS is set (e.g. 1).
    var emailSeconds = double.Parse(Environment.GetEnvironmentVariable("HOTEL_EMAIL_SECONDS") ?? "0", CultureInfo.InvariantCulture);
    var email = new EmailNotificationSender(emailSeconds);
    // P10 Step 2: the booking hands the email to a queue; a background worker sends it.
    var notifications = new QueuedNotificationSender(
        email,
        int.Parse(Environment.GetEnvironmentVariable("HOTEL_QUEUE_CAPACITY") ?? "10"),
        int.Parse(Environment.GetEnvironmentVariable("HOTEL_WORKERS") ?? "1"));

    var stats = new Stats();
    // Connect stops here if Redis is not running.
    var redis = ConnectionMultiplexer.Connect($"localhost:{Environment.GetEnvironmentVariable("HOTEL_REDIS_PORT") ?? "6379"}");
    var cache = new AvailabilityCache(new RedisKeyValueStore(redis.GetDatabase()));
    // Step 1 widens the gap between the check and the save, so the race happens on every run.
    var slowStepMs = int.Parse(Environment.GetEnvironmentVariable("HOTEL_SLOW_STEP") ?? "0") * 1000;

    // One request: a fresh store over its own DbContext, counted for GET /stats; save what changed
    // at the end. P11 wraps it in one transaction, shared by the reservations and the idempotency
    // keys, and commits only when the request succeeded - so a refused booking leaves no key
    // behind, and a crash midway leaves neither the key nor the booking.
    IResult UnitOfWork(Func<BookingService, IIdempotencyStore, IResult> work)
    {
        using var db = databases.CreateDbContext();
        using var transaction = db.Database.BeginTransaction();
        var store = new PostgresReservationStore(db, rooms);
        var keys = new PostgresIdempotencyStore(db);
        var result = work(new BookingService(rooms, new CountingReservationStore(store, stats), notifications, slowStepMs), keys);
        store.SaveChanges();
        if (result is IStatusCodeHttpResult { StatusCode: >= 200 and < 300 }) transaction.Commit();
        else transaction.Rollback();
        return result;
    }

    HotelApi.Map(app, rooms, UnitOfWork, stats, cache, notifications);

    // P10 Step 6: drain the queue before the worker stops, so a polite shutdown owes nobody an email.
    // HOTEL_DRAIN=0 stops without draining, to see what is left behind.
    var drain = Environment.GetEnvironmentVariable("HOTEL_DRAIN") != "0";
    app.Lifetime.ApplicationStopping.Register(() =>
    {
        Console.WriteLine($"Stopping with {notifications.Counts()}");
        Console.WriteLine(drain ? "Draining the notification queue..." : "(no drain)");
        notifications.Close(drain);
        Console.WriteLine($"Notification worker stopped. {notifications.Counts()}");
    });

    // Step 4 starts a second instance with HOTEL_PORT=5081, against the same database.
    app.Run($"http://localhost:{Environment.GetEnvironmentVariable("HOTEL_PORT") ?? "5080"}");
}

void RunDemo()
{
    var store = new InMemoryReservationStore();
    var email = new EmailNotificationSender();
    var service = new BookingService(catalog.All(), store, email);

    Console.WriteLine($"Free rooms 12-14 Nov: {Names(service.FindFreeRooms(Nov(12, 14)))}");
    Console.WriteLine($"Maya books R7 12-14 Nov: {service.Reserve(maya, r7, Nov(12, 14))}");
    Console.WriteLine($"Omar books R7 13-15 Nov: {service.Reserve(omar, r7, Nov(13, 15))}");
    Console.WriteLine($"Nora books R7 14-16 Nov: {service.Reserve(nora, r7, Nov(14, 16))}");
    Console.WriteLine($"Omar books R8 15-15 Nov: {service.Reserve(omar, r8, Nov(15, 15))}");
    Console.WriteLine($"Free rooms 12-14 Nov: {Names(service.FindFreeRooms(Nov(12, 14)))}");
    Console.WriteLine($"Maya cancels R101: {service.Cancel("R101")}");
    Console.WriteLine($"Free rooms 12-14 Nov: {Names(service.FindFreeRooms(Nov(12, 14)))}");
    Console.WriteLine($"Confirmation emails sent: {email.Sent}");
}

void RunRace()
{
    var store = new InMemoryReservationStore();
    // Each request now spends half a second between checking and saving.
    var service = new BookingService(catalog.All(), store, new EmailNotificationSender(), slowStepMs: 500);
    var stay = Nov(12, 14);
    BookingResult? mayaResult = null, omarResult = null;

    Console.WriteLine("Maya and Omar both book R7 for 12-14 Nov at the same moment...");
    var mayaRequest = new Thread(() => mayaResult = service.Reserve(maya, r7, stay));
    var omarRequest = new Thread(() => omarResult = service.Reserve(omar, r7, stay));
    mayaRequest.Start();
    Thread.Sleep(100); // Omar clicks a moment after Maya
    omarRequest.Start();
    mayaRequest.Join();
    omarRequest.Join();

    Console.WriteLine($"Maya: {mayaResult}");
    Console.WriteLine($"Omar: {omarResult}");
    var confirmed = store.CountConfirmed(r7, stay);
    Console.WriteLine($"Confirmed reservations for R7 on 12-14 Nov: {confirmed}");
    Console.WriteLine(confirmed > 1
        ? "Double booking! Both requests checked before either one saved."
        : "Only one guest has R7.");
}

DateRange Nov(int checkIn, int checkOut) =>
    new(new DateOnly(2026, 11, checkIn), new DateOnly(2026, 11, checkOut));

string Names(IEnumerable<Room> rooms) => string.Join(", ", rooms.Select(room => room.Number));