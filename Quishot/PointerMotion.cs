namespace Quishot;

// Each measured movement contributes its own short ease-in/out. Superimposing
// them follows the user's curves without restarting a tween at every sample.
// Weights are nonnegative, so a straight move cannot overshoot its target.
internal sealed class PointerMotion
{
    private const double Duration = .17;
    private readonly Queue<(double Start, int X, int Y)> moves = new();
    private readonly Queue<(double Due, int Button)> clicks = new();
    private PointI? previous;
    private double last;
    private double frameTime;

    public void Reset()
    {
        previous = null;
        moves.Clear();
        clicks.Clear();
        frameTime = 0;
    }

    public void Sample(PointI pixel, double seconds, int button)
    {
        double dt = seconds - last;
        if (dt < 0 || dt > .3) Reset();
        if (previous is PointI from && from != pixel)
            moves.Enqueue((seconds - Math.Min(.016, dt / 2), pixel.X - from.X, pixel.Y - from.Y));
        previous = pixel;
        last = seconds;

        // Delay the click tint with the pointer, including very short taps.
        // Never pull the cursor to a different position on press or release.
        if (button != 0) clicks.Enqueue((seconds + Duration / 2, button));
    }

    // Evaluate once per encoded frame. This avoids quantizing output to the
    // last dispatcher timer tick, which can be several milliseconds early.
    public PointI? Render(double seconds, out int button)
    {
        button = 0;
        if (previous is not PointI pixel) return null;
        while (clicks.TryPeek(out var tap) && tap.Due <= seconds) button = clicks.Dequeue().Button;
        while (moves.TryPeek(out var move) && move.Start + Duration <= seconds) moves.Dequeue();
        double x = pixel.X, y = pixel.Y;
        foreach (var (start, dx, dy) in moves)
        {
            double t = Math.Max(0, (seconds - start) / Duration);
            double remaining = 1 - t * t * (3 - 2 * t);
            x -= remaining * dx;
            y -= remaining * dy;
        }
        return new PointI((int)Math.Round(x), (int)Math.Round(y));
    }

    public PointI? Frame(double now, double interval, out int button)
    {
        // Correct small scheduling variations gradually, but resync after a stall.
        var next = frameTime + interval;
        frameTime = frameTime == 0 || Math.Abs(now - next) > interval * 2
            ? now : next + .22 * (now - next);
        return Render(frameTime, out button);
    }
}
