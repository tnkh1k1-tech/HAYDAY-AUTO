using System;
using System.Drawing;

internal enum MouseInputSource
{
    Hook = 1,
    Raw = 2,
    Poll = 4
}

internal sealed class MouseButtonState
{
    private const int DuplicateMilliseconds = 45;
    private const int DuplicatePixels = 12;
    private MouseInputSource sources;
    private Point previousPoint;
    private int previousTime;

    public bool TryAccept(Point position, int time, MouseInputSource source)
    {
        // A single press can arrive through all three Windows paths.
        var elapsed = unchecked(time - previousTime);
        if (sources != 0 && (sources & source) == 0 && Math.Abs((long)elapsed) <= DuplicateMilliseconds &&
            Math.Abs(position.X - previousPoint.X) <= DuplicatePixels &&
            Math.Abs(position.Y - previousPoint.Y) <= DuplicatePixels)
        {
            sources |= source;
            return false;
        }

        previousPoint = position;
        previousTime = time;
        sources = source;
        return true;
    }
}
