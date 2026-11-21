using System.Xml.Linq;

namespace Jornada.Repo.Tests;

/// <summary>Minimal helpers to read MSBuild XML files (props, csproj, slnx, nuget.config) without evaluating them.</summary>
internal static class MsBuildXml
{
    public static XDocument Load(string path) => XDocument.Load(path);

    /// <summary>Text of the first element with the given local name anywhere in the document, or <c>null</c>.</summary>
    public static string? FirstValue(XDocument document, string elementName) =>
        document.Descendants().FirstOrDefault(e => e.Name.LocalName == elementName)?.Value.Trim();

    /// <summary>All elements with the given local name.</summary>
    public static IEnumerable<XElement> Elements(XDocument document, string elementName) =>
        document.Descendants().Where(e => e.Name.LocalName == elementName);
}
