using System.IO;
using System.Xml;
using System.Xml.Linq;

namespace MaestriniDev.Services.MusicTutor;

internal static class MusicXmlDraft
{
    internal static void Validate(string text)
    {
        using var input = new StringReader(text);
        using var reader = XmlReader.Create(input, new XmlReaderSettings
        {
            DtdProcessing = DtdProcessing.Prohibit,
            XmlResolver = null,
            MaxCharactersInDocument = 16 * 1024 * 1024
        });
        var document = XDocument.Load(reader);
        if (document.Declaration?.Encoding is { } encoding && !encoding.Equals("utf-8", StringComparison.OrdinalIgnoreCase))
            throw new FormatException("Use UTF-8 na declaração do MusicXML.");
        var root = document.Root;
        if (root?.Name != "score-partwise" || root.Element("part-list") is null
            || !root.Elements("part").Any(part => part.Element("measure") is not null))
            throw new FormatException("O MusicXML precisa de uma partitura score-partwise com partes e compassos.");
    }
}
