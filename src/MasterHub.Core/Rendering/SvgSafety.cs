using System.Runtime.CompilerServices;
using Svg;

namespace MasterHub.Core.Rendering;

/// <summary>
/// An SVG is a picture from somewhere else (a package, an icon pack, a plugin): drawing it must not call a server or read a file.
/// The library does both unless told otherwise, so it is told once, before anything in this assembly can draw.
/// Pictures embedded in the file (<c>data:</c>) and references inside it (<c>#id</c>) keep working.
/// </summary>
internal static class SvgSafety
{
#pragma warning disable CA2255   // meant: every loader in this assembly is covered, also ones written later
    [ModuleInitializer]
#pragma warning restore CA2255
    internal static void RefuseExternalResources()
    {
        SvgDocument.ResolveExternalImages = ExternalType.None;
        SvgDocument.ResolveExternalElements = ExternalType.None;
        SvgDocument.ResolveExternalXmlEntites = ExternalType.None;   // the library spells it so
    }
}
