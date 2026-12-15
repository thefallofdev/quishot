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
    private int edgeFrames;
    private double last;
    private double frameTime;

    public void Reset()
    {
        previous = null;
        edgeFrames = 0;
        moves.Clear();
        clicks.Clear();
        frameTime = 0;
    }

    public void Sample(PointI pixel, double seconds, int button)
    {
        double dt = seconds - last;
        if (edgeFrames > 0 || dt < 0 || dt > .3) Reset();
        if (previous is PointI from && from != pixel)
            moves.Enqueue((seconds - Math.Min(.016, dt / 2), pixel.X - from.X, pixel.Y - from.Y));
        previous = pixel;
        last = seconds;

        // Delay the click tint with the pointer, including very short taps.
        // Never pull the cursor to a different position on press or release.
        if (button != 0) clicks.Enqueue((seconds + Duration / 2, button));
    }

    // The physical pointer can leave while its recorded tip is still well
    // inside. Finish the path at the first edge it crossed. Ignore further
    // movement and clicks outside, including over the recording controls.
    public void Leave(PointI outside, RectI bounds, double seconds)
    {
        if (edgeFrames > 0 || previous is not PointI from) return;
        if (!bounds.Contains(from) || seconds - last > .3)
        {
            Reset();
            return;
        }
        int dx = outside.X - from.X, dy = outside.Y - from.Y;
        double t = 1;
        if (dx != 0) t = Math.Min(t, ((dx > 0 ? bounds.Right - 1 : bounds.Left) - from.X) / (double)dx);
        if (dy != 0) t = Math.Min(t, ((dy > 0 ? bounds.Bottom - 1 : bounds.Top) - from.Y) / (double)dy);
        Sample(new PointI(from.X + (int)Math.Round(dx * t), from.Y + (int)Math.Round(dy * t)), seconds, 0);
        // Conversion to 30 fps can repeat one input frame and skip the next.
        // Give the encoder two chances to include the exact exit position.
        edgeFrames = 2;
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
        if (moves.Count == 0 && edgeFrames > 0 && --edgeFrames == 0) Reset();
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
