using System.IO;
using System.Xml;
using System.Xml.Linq;
using System.Xml.Serialization;

namespace Shared.Tools;

/// <summary>
/// Reads XML files through a reader that refuses DTDs and external entities, so a config or
/// data file edited by hand (or dropped in by someone else) cannot make the server fetch
/// resources or expand entities.
/// </summary>
internal static class SafeXml
{
    private static XmlReaderSettings Settings() =>
        new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };

    /// <summary>
    /// Loads the XML file at <paramref name="path"/> through a DTD-refusing reader. A file whose
    /// declaration names another encoding than the one it was saved in (a serializer writes
    /// <c lang="xml">encoding="utf-16"</c> into a string that is then saved as UTF-8) is read again as text.
    /// </summary>
    public static XDocument Load(string path)
    {
        try
        {
            using (FileStream stream = File.OpenRead(path))
            using (XmlReader reader = XmlReader.Create(stream, Settings()))
                return XDocument.Load(reader, LoadOptions.None);
        }
        catch (XmlException)
        {
            using (StringReader input = new StringReader(File.ReadAllText(path)))
            using (XmlReader reader = XmlReader.Create(input, Settings()))
                return XDocument.Load(reader, LoadOptions.None);
        }
    }

    /// <summary>
    /// Loads XML held in memory, such as an uploaded file, the same way <see cref="Load(string)"/>
    /// loads a file: its own encoding declaration first, else as text (a byte order mark, or UTF-8).
    /// </summary>
    public static XDocument Load(byte[] content)
    {
        try
        {
            using (MemoryStream stream = new MemoryStream(content, false))
            using (XmlReader reader = XmlReader.Create(stream, Settings()))
                return XDocument.Load(reader, LoadOptions.None);
        }
        catch (XmlException)
        {
            string text;
            using (StreamReader decoder = new StreamReader(new MemoryStream(content, false), System.Text.Encoding.UTF8, true))
                text = decoder.ReadToEnd();
            using (StringReader input = new StringReader(text))
            using (XmlReader reader = XmlReader.Create(input, Settings()))
                return XDocument.Load(reader, LoadOptions.None);
        }
    }

    /// <summary>
    /// Deserializes the XML file at <paramref name="path"/> through a DTD-refusing reader, with the
    /// same second try as <see cref="Load(string)"/> for a declaration that names the wrong encoding.
    /// </summary>
    public static object DeserializeFile(XmlSerializer serializer, string path)
    {
        try
        {
            using (FileStream stream = File.OpenRead(path))
                return Deserialize(serializer, stream);
        }
        catch (System.InvalidOperationException e) when (e.InnerException is XmlException)
        {
            using (StringReader text = new StringReader(File.ReadAllText(path)))
                return Deserialize(serializer, text);
        }
    }

    /// <summary>Deserializes <paramref name="stream"/> through a DTD-refusing reader.</summary>
    public static object Deserialize(XmlSerializer serializer, Stream stream)
    {
        using (XmlReader reader = XmlReader.Create(stream, Settings()))
            return serializer.Deserialize(reader);
    }

    /// <summary>Deserializes <paramref name="input"/> through a DTD-refusing reader.</summary>
    public static object Deserialize(XmlSerializer serializer, TextReader input)
    {
        using (XmlReader reader = XmlReader.Create(input, Settings()))
            return serializer.Deserialize(reader);
    }
}
