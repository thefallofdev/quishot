namespace Quishot;

// Smooth the recorded overlay only. The time-based response stays consistent
// when the dispatcher ticks unevenly, with a strict bound on trailing distance.
internal sealed class PointerMotion
{
    private Point? position;
    private double last, snapUntil;

    public void Reset() => position = null;

    public PointI Follow(PointI pixel, double seconds, bool pressed)
    {
        if (pressed) snapUntil = seconds + .08;
        var target = new Point(pixel.X, pixel.Y);
        double elapsed = seconds - last;
        last = seconds;
        if (position is Point previous && seconds > snapUntil && elapsed is > 0 and < .15)
        {
            var lag = (previous - target) * Math.Exp(-elapsed / .045);
            if (lag.Length > 32) lag *= 32 / lag.Length;
            target += lag;
        }
        position = target;
        return new PointI((int)Math.Round(target.X), (int)Math.Round(target.Y));
    }
}
