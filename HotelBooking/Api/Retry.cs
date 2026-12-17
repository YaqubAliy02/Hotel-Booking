using System.Diagnostics;

namespace HotelBooking.Api;

// P11 Step 6: retrying without making the problem worse.
//
// Two rules, and a third that matters more than both.
//   backoff   wait longer after each failure - 100 ms, 200, 400 ... up to a 3200 ms ceiling
//   jitter    wait a RANDOM time between 0 and that ceiling, so clients that failed together do
//             not come back together and re-create the overload that caused the failure
//   deadline  stop when the next wait would pass the moment the caller stops waiting
//
// The deadline is measured on a clock, so it counts the attempts as well as the waits:
// an attempt that takes 5 s to fail uses 5 s of a 10 s deadline.
public static class Retry
{
    public const int BaseMs = 100;
    public const int CeilingMs = 3200;

    // Runs operation until it returns without throwing, or until the deadline. The last failure is
    // rethrown: a caller that has run out of budget is told why, not given a silent null.
    // wait picks the pause for a ceiling, sleep takes it and now reads the clock in milliseconds;
    // a test passes its own to count them.
    public static T WithBackoff<T>(Func<T> operation, int deadlineMs, Func<int, int>? wait = null, Action<int>? sleep = null, Func<long>? now = null)
    {
        var random = new Random();
        wait ??= ceiling => random.Next(ceiling + 1);   // full jitter: anywhere from 0 to the ceiling
        sleep ??= Thread.Sleep;
        var stopwatch = Stopwatch.StartNew();
        now ??= () => stopwatch.ElapsedMilliseconds;    // a monotonic clock: it never jumps back

        var start = now();
        var ceiling = BaseMs;
        while (true)
        {
            try
            {
                return operation();
            }
            catch (Exception)
            {
                var pause = wait(ceiling);
                // Ask BEFORE waiting: a wait that ends past the deadline is time spent on an
                // answer nobody will read. The clock has also run during the attempt itself.
                if (now() - start + pause > deadlineMs) throw;
                sleep(pause);
                // Doubled up to the ceiling rather than computed as a power of two, which would
                // overflow an int after enough attempts with short random waits.
                ceiling = Math.Min(ceiling * 2, CeilingMs);
            }
        }
    }
}