using Axiom.Runtime;

namespace Axiom.Ide.Services.Graphics;

/// <summary>Decodes a resolved resource file into straight-alpha BGRA pixels; null for an unsupported or unreadable image.</summary>
public interface IGraphicsImageDecoder
{
    RuntimeImageValue? Load(string resolvedPath);
}
