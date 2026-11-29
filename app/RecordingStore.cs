using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Xml.Linq;

internal sealed class SavedRecording
{
    public SavedRecording(Size screenSize, int delayMilliseconds, Point[] points)
    {
        ScreenSize = screenSize;
        DelayMilliseconds = delayMilliseconds;
        Points = points;
    }

    public Size ScreenSize { get; }
    public int DelayMilliseconds { get; }
    public Point[] Points { get; }
}

internal sealed class RecordingStore
{
    private readonly string path;

    public RecordingStore(string path)
    {
        this.path = path;
    }

    public SavedRecording Load()
    {
        XElement root;
        try
        {
            using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
                root = XDocument.Load(stream).Root;
        }
        catch (FileNotFoundException) { return null; }
        catch (DirectoryNotFoundException) { return null; }

        if (root == null || root.Name != "recording" || (string)root.Attribute("version") != "1")
            throw new InvalidDataException("Định dạng bản ghi không hợp lệ.");

        var screen = new Size(ReadNumber(root, "width"), ReadNumber(root, "height"));
        var delay = ReadNumber(root, "delay");
        var points = root.Elements("point")
            .Select(point => new Point(ReadNumber(point, "x"), ReadNumber(point, "y")))
            .ToArray();

        var bounds = new Rectangle(Point.Empty, screen);
        if (points.Any(point => !bounds.Contains(point)))
            throw new InvalidDataException("Bản ghi có tọa độ ngoài kích thước màn hình.");

        return new SavedRecording(screen, delay, points);
    }

    public void Save(Size screenSize, int delayMilliseconds, IReadOnlyCollection<Point> points)
    {
        if (points.Count == 0) screenSize = Size.Empty;
        var root = new XElement("recording",
            new XAttribute("version", 1),
            new XAttribute("width", screenSize.Width),
            new XAttribute("height", screenSize.Height),
            new XAttribute("delay", delayMilliseconds),
            points.Select(point => new XElement("point", new XAttribute("x", point.X), new XAttribute("y", point.Y))));

        var directory = Path.GetDirectoryName(path);
        Directory.CreateDirectory(directory);
        var temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write))
            {
                root.Save(stream);
                stream.Flush(flushToDisk: true);
            }

            // Replace only after the entire new recording has been written.
            try { File.Move(temporary, path); }
            catch (IOException) when (File.Exists(path)) { File.Replace(temporary, path, null); }
        }
        finally
        {
            if (File.Exists(temporary)) File.Delete(temporary);
        }
    }

    private static int ReadNumber(XElement element, string name)
    {
        if (int.TryParse((string)element.Attribute(name), out var number) && number >= 0)
            return number;
        throw new InvalidDataException("Bản ghi có giá trị số không hợp lệ.");
    }
}
