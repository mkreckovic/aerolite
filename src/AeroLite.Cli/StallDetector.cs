using System.Diagnostics;

namespace AeroLite.Cli;

/// <summary>
/// Spins on one core and records the longest pause between two consecutive clock reads.
/// A pause that matches a firmware call means the call froze the CPU, not only the calling thread.
/// </summary>
internal sealed class StallDetector : IDisposable
{
    private readonly Thread _thread;
    private volatile bool _stop;
    private long _maxGapTicks;

    public StallDetector()
    {
        _thread = new Thread(Spin) { IsBackground = true, Priority = ThreadPriority.Highest };
        _thread.Start();
    }

    public TimeSpan TakeMaxGap() =>
        Stopwatch.GetElapsedTime(0, Interlocked.Exchange(ref _maxGapTicks, 0));

    public void Dispose()
    {
        _stop = true;
        _thread.Join();
    }

    private void Spin()
    {
        long previous = Stopwatch.GetTimestamp();
        while (!_stop)
        {
            long now = Stopwatch.GetTimestamp();
            long gap = now - previous;
            if (gap > Volatile.Read(ref _maxGapTicks))
                Volatile.Write(ref _maxGapTicks, gap);
            previous = now;
        }
    }
}
