using System;
using System.Collections.Generic;
using System.Drawing;

internal sealed class RecordedStep
{
    public RecordedStep(Point[] path, int durationMilliseconds = 0)
    {
        Path = path;
        DurationMilliseconds = durationMilliseconds;
    }

    public Point[] Path { get; }
    public int DurationMilliseconds { get; }
    public bool IsDrag => Path.Length > 1;
    public Point Start => Path[0];
    public Point End => Path[Path.Length - 1];
}

internal sealed class MouseStroke
{
    private readonly List<Point> path = new List<Point>();
    private readonly Size dragSize;
    private int startedAt;
    private int lastSampleAt;

    public MouseStroke(Size dragSize) => this.dragSize = dragSize;
    public bool IsDown => path.Count > 0;

    public void Begin(Point position, int time)
    {
        if (IsDown) return;
        startedAt = time;
        lastSampleAt = time;
        path.Add(position);
    }

    public void Move(Point position, int time)
    {
        if (!IsDown || unchecked(time - lastSampleAt) < 12) return;
        var previous = path[path.Count - 1];
        if (Math.Abs(position.X - previous.X) >= 3 || Math.Abs(position.Y - previous.Y) >= 3)
        {
            path.Add(position);
            lastSampleAt = time;
        }
    }

    public RecordedStep End(Point position, int time)
    {
        var elapsed = unchecked(time - startedAt);
        if (!IsDown || elapsed < 0) return null;

        if (path[path.Count - 1] != position) path.Add(position);
        var start = path[0];
        var dragged = path.Exists(point => Math.Abs(point.X - start.X) > dragSize.Width ||
            Math.Abs(point.Y - start.Y) > dragSize.Height);
        var step = dragged
            ? new RecordedStep(path.ToArray(), Math.Max(1, elapsed))
            : new RecordedStep(new[] { start });
        path.Clear();
        return step;
    }
}
