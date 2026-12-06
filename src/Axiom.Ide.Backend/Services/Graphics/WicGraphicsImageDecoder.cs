using System.IO;
using System.Runtime.InteropServices;
using Axiom.Runtime;

namespace Axiom.Ide.Services.Graphics;

/// <summary>Decodes the first WIC frame into straight-alpha BGRA32, without WPF.</summary>
internal sealed class WicGraphicsImageDecoder : IGraphicsImageDecoder
{
    internal static WicGraphicsImageDecoder Instance { get; } = new();
    private static readonly Guid FactoryClass = new("cacaf262-9370-4615-a13b-9f5539da4c0a");
    private static readonly Guid FactoryInterface = new("ec5ec8a9-c395-4314-9c77-54d7a935ff70");
    private static readonly Guid Bgra32 = new("6fddc324-4e03-4bfe-b185-3d77768dc90f");
    private const int ChangedApartment = unchecked((int)0x80010106);

    public RuntimeImageValue? Load(string resolvedPath)
    {
        try
        {
            if (!File.Exists(resolvedPath)) return null;
            using var stream = File.OpenRead(resolvedPath);
            if (stream.Length > GraphicsResourceLimits.MaximumResourceFileBytes) return null;
            // VM callers can be STA or MTA. Only balance an initialization that succeeded.
            int apartment = CoInitializeEx(IntPtr.Zero, 0); // COINIT_MULTITHREADED
            if (apartment < 0 && apartment != ChangedApartment) Marshal.ThrowExceptionForHR(apartment);
            try { return Decode(stream); }
            finally { if (apartment >= 0) CoUninitialize(); }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or NotSupportedException or InvalidOperationException or OverflowException or ArgumentException or OutOfMemoryException or COMException)
        {
            return null;
        }
    }

    private static RuntimeImageValue? Decode(FileStream stream)
    {
        IntPtr factory = IntPtr.Zero, decoder = IntPtr.Zero, frame = IntPtr.Zero, converter = IntPtr.Zero;
        try
        {
            Check(CoCreateInstance(in FactoryClass, IntPtr.Zero, 1, in FactoryInterface, out factory)); // CLSCTX_INPROC_SERVER
            // File handle stays alive until every decoder-owned interface is released.
            Check(Method<CreateDecoderFromFileHandle>(factory, 5)(factory, stream.SafeFileHandle.DangerousGetHandle(), IntPtr.Zero, 0, out decoder));
            Check(Method<GetFrameCount>(decoder, 12)(decoder, out uint count));
            if (count == 0) return null;
            Check(Method<GetFrame>(decoder, 13)(decoder, 0, out frame));
            Check(Method<GetSize>(frame, 3)(frame, out uint width, out uint height));
            if (!GraphicsResourceLimits.IsSupported(width, height)) return null;
            Check(Method<GetPixelFormat>(frame, 4)(frame, out Guid format));
            IntPtr source = frame;
            if (format != Bgra32)
            {
                Check(Method<CreateFormatConverter>(factory, 10)(factory, out converter));
                // WICBitmapDitherTypeNone, no palette, zero alpha threshold, custom palette translation.
                Check(Method<InitializeConverter>(converter, 8)(converter, frame, in Bgra32, 0, IntPtr.Zero, 0, 0));
                source = converter;
            }
            int stride = checked((int)width * sizeof(uint));
            var pixels = new uint[checked((int)width * (int)height)];
            var pinned = GCHandle.Alloc(pixels, GCHandleType.Pinned);
            try
            {
                Check(Method<CopyPixels>(source, 7)(source, IntPtr.Zero, (uint)stride, checked((uint)(stride * (int)height)), pinned.AddrOfPinnedObject()));
            }
            finally { pinned.Free(); }
            return new RuntimeImageValue((int)width, (int)height, pixels);
        }
        finally
        {
            Release(converter); Release(frame); Release(decoder); Release(factory);
            GC.KeepAlive(stream);
        }
    }

    private static void Check(int hr) { if (hr < 0) Marshal.ThrowExceptionForHR(hr); }
    private static void Release(IntPtr value) { if (value != IntPtr.Zero) Marshal.Release(value); }

    // The slot indices include IUnknown (0..2) and follow wincodec.h.
    // IWICBitmapFrameDecode and IWICFormatConverter both inherit IWICBitmapSource.
    private static T Method<T>(IntPtr instance, int slot) where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(Marshal.ReadIntPtr(Marshal.ReadIntPtr(instance), slot * IntPtr.Size));

    [DllImport("ole32.dll")] private static extern int CoInitializeEx(IntPtr reserved, uint flags);
    [DllImport("ole32.dll")] private static extern void CoUninitialize();
    [DllImport("ole32.dll")] private static extern int CoCreateInstance(in Guid clsid, IntPtr outer, uint context, in Guid iid, out IntPtr instance);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int CreateDecoderFromFileHandle(IntPtr self, IntPtr file, IntPtr vendor, uint metadataOptions, out IntPtr decoder);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int CreateFormatConverter(IntPtr self, out IntPtr converter);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetFrameCount(IntPtr self, out uint count);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetFrame(IntPtr self, uint index, out IntPtr frame);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetSize(IntPtr self, out uint width, out uint height);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int GetPixelFormat(IntPtr self, out Guid format);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int InitializeConverter(IntPtr self, IntPtr source, in Guid format, uint dither, IntPtr palette, double alphaThreshold, uint paletteTranslation);
    [UnmanagedFunctionPointer(CallingConvention.StdCall)] private delegate int CopyPixels(IntPtr self, IntPtr rect, uint stride, uint bufferSize, IntPtr buffer);
}
