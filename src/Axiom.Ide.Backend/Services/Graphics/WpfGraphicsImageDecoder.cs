using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Axiom.Runtime;

namespace Axiom.Ide.Services.Graphics;

internal sealed class WpfGraphicsImageDecoder : IGraphicsImageDecoder
{
    internal static WpfGraphicsImageDecoder Instance { get; } = new();

    public RuntimeImageValue? Load(string resolvedPath)
    {
        try
        {
            if (!File.Exists(resolvedPath))
            {
                return null;
            }

            using var stream = File.OpenRead(resolvedPath);
            if (stream.Length > GraphicsResourceLimits.MaximumResourceFileBytes) return null;
            var decoder = BitmapDecoder.Create(
                stream,
                BitmapCreateOptions.PreservePixelFormat,
                BitmapCacheOption.OnDemand);
            if (decoder.Frames.Count == 0)
            {
                return null;
            }

            BitmapSource source = decoder.Frames[0];
            var width = source.PixelWidth;
            var height = source.PixelHeight;
            if (!GraphicsResourceLimits.IsSupported(width, height))
            {
                return null;
            }

            if (source.Format != PixelFormats.Bgra32)
            {
                source = new FormatConvertedBitmap(source, PixelFormats.Bgra32, null, 0d);
            }

            var pixels = new uint[checked(width * height)];
            source.CopyPixels(pixels, width * sizeof(uint), offset: 0);
            return new RuntimeImageValue(width, height, pixels);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException or OverflowException or ArgumentException or OutOfMemoryException)
        {
            return null;
        }
    }

}
