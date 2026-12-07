// tools/burst.cs
// Sends a burst of bookings as fast as it can, then reads GET /stats.
// 
// Every booking is for a different room and night - R7 and R8, one night each, 1 to 15 December - so
// all 30 are legal under P09's exclusion constraint and nothing is refused by the booking rule.
// Whatever is refused here was refused by the notification queue, which is the thing being measured.
// 
// Start the app with HOTEL_EMAIL_SECONDS=1 first, so the confirmation sender is as slow as a real
// mail server.
//
//   dotnet run tools/burst.cs
//
// A file-based app (dotnet run <file>.cs) is compiled ready for ahead-of-time publishing, and that
// turns off the reflection the typed JSON helpers below need - PostAsJsonAsync would throw
// "Reflection-based serialization has been disabled for this application". This tool is run, never
// published, so the AOT settings do nothing for it and are turned off.
#:property PublishAot=false
using System.Net.Http.Json;
using System.Diagnostics;

const string Base = "http://localhost:5080";
const int Burst = 30;

using var client = new HttpClient();
Console.WriteLine($"Sending {Burst} bookings, one after another...");
Console.WriteLine();

var accepted = 0;
var rejected = 0;
double slowest = 0;
var total = Stopwatch.StartNew();
for (var index = 0; index < Burst; index++)
{
    var night = 1 + index / 2;
    var room = index % 2 == 0 ? "R7" : "R8";
    var body = new
    {
        guestName = $"Guest{night}{room}",
        guestEmail = $"guest{night}{room}@example.com",
        room,
        checkIn = $"2026-12-{night:00}",
        checkOut = $"2026-12-{night + 1:00}",
    };
    var one = Stopwatch.StartNew();
    var response = await client.PostAsJsonAsync($"{Base}/reservations", body);
    one.Stop();
    slowest = Math.Max(slowest, one.Elapsed.TotalMilliseconds);
    if ((int)response.StatusCode == 201) accepted++; else rejected++;
}
total.Stop();

Console.WriteLine($"Accepted: {accepted}");
Console.WriteLine($"Rejected: {rejected}");
Console.WriteLine($"Slowest booking: {slowest:0} ms");
Console.WriteLine($"Total: {total.Elapsed.TotalSeconds:0.0} s");
Console.WriteLine();
Console.WriteLine("GET /stats");
Console.WriteLine(await client.GetStringAsync($"{Base}/stats"));