using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Xml.Linq;

internal sealed class SavedRecording
{
    public SavedRecording(Size screenSize, int delayMilliseconds, RecordedStep[] steps, Color[] referenceFrame = null)
    {
        ScreenSize = screenSize;
        DelayMilliseconds = delayMilliseconds;
        Steps = steps;
        ReferenceFrame = referenceFrame;
    }

    public Size ScreenSize { get; }
    public int DelayMilliseconds { get; }
    public RecordedStep[] Steps { get; }
    public Color[] ReferenceFrame { get; }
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

        var version = (string)root?.Attribute("version");
        if (root == null || root.Name != "recording" || (version != "1" && version != "2"))
            throw new InvalidDataException("Định dạng bản ghi không hợp lệ.");

        var screen = new Size(ReadNumber(root, "width"), ReadNumber(root, "height"));
        var delay = ReadNumber(root, "delay");
        var steps = root.Elements().Select(element => ReadStep(element, version)).ToArray();

        var bounds = new Rectangle(Point.Empty, screen);
        if (steps.SelectMany(step => step.Path).Any(point => !bounds.Contains(point)))
            throw new InvalidDataException("Bản ghi có tọa độ ngoài kích thước màn hình.");

        return new SavedRecording(screen, delay, steps, ReadReferenceFrame(root));
    }

    public void Save(Size screenSize, int delayMilliseconds, IReadOnlyCollection<RecordedStep> steps, Color[] referenceFrame = null)
    {
        if (steps.Count == 0) screenSize = Size.Empty;
        var root = new XElement("recording",
            new XAttribute("version", steps.Any(step => step.IsDrag) ? 2 : 1),
            new XAttribute("width", screenSize.Width),
            new XAttribute("height", screenSize.Height),
            new XAttribute("delay", delayMilliseconds),
            steps.Select(step => step.IsDrag
                ? new XElement("drag", new XAttribute("duration", step.DurationMilliseconds), step.Path.Select(WritePoint))
                : WritePoint(step.Start)));
        if (steps.Count > 0 && referenceFrame != null)
        {
            var bytes = referenceFrame.SelectMany(color => new[] { color.R, color.G, color.B }).ToArray();
            root.SetAttributeValue("frame", Convert.ToBase64String(bytes));
        }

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

    private static Color[] ReadReferenceFrame(XElement root)
    {
        var encoded = (string)root.Attribute("frame");
        if (encoded == null) return null;
        byte[] bytes;
        try { bytes = Convert.FromBase64String(encoded); }
        catch (FormatException error) { throw new InvalidDataException("Khung hình đã lưu không hợp lệ.", error); }

        var count = ScreenCoordinates.FrameSampleWidth * ScreenCoordinates.FrameSampleHeight;
        if (bytes.Length != count * 3) throw new InvalidDataException("Khung hình đã lưu không đúng kích thước.");
        var colors = new Color[count];
        for (var i = 0; i < count; i++)
            colors[i] = Color.FromArgb(bytes[3 * i], bytes[3 * i + 1], bytes[3 * i + 2]);
        return colors;
    }

    private static RecordedStep ReadStep(XElement element, string version)
    {
        if (element.Name == "point") return new RecordedStep(new[] { ReadPoint(element) });
        if (version == "2" && element.Name == "drag")
        {
            var path = element.Elements().Select(ReadPoint).ToArray();
            var duration = ReadNumber(element, "duration");
            if (path.Length > 1 && duration > 0)
                return new RecordedStep(path, duration);
        }
        throw new InvalidDataException("Bản ghi có bước thao tác không hợp lệ.");
    }

    private static Point ReadPoint(XElement element)
    {
        if (element.Name != "point")
            throw new InvalidDataException("Bản ghi có tọa độ không hợp lệ.");
        return new Point(ReadNumber(element, "x"), ReadNumber(element, "y"));
    }

    private static XElement WritePoint(Point point) =>
        new XElement("point", new XAttribute("x", point.X), new XAttribute("y", point.Y));

    private static int ReadNumber(XElement element, string name)
    {
        if (int.TryParse((string)element.Attribute(name), out var number) && number >= 0)
            return number;
        throw new InvalidDataException("Bản ghi có giá trị số không hợp lệ.");
    }
}
