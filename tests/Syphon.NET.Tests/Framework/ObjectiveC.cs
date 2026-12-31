using System.Runtime.InteropServices;

namespace Syphon.NET.Tests.Framework;

/// <summary>Calls into the Syphon framework, which the SDK has no binding for.</summary>
internal static partial class ObjectiveC
{
    // SAFETY: every overload is called with the selector of a method that has its signature, on an object of a class
    // that has the method.
    private const string Library = "/usr/lib/libobjc.dylib";

    /// <safety>The receiver has a method of this selector that takes nothing and returns an object or a number.</safety>
    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    public static unsafe partial nint Send(nint receiver, nint selector);

    /// <safety>The receiver has a method of this selector that takes two objects and returns one.</safety>
    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    public static unsafe partial nint Send(nint receiver, nint selector, nint first, nint second);

    /// <safety>The receiver has a method of this selector that takes three objects or sizes and returns an object.</safety>
    [LibraryImport(Library, EntryPoint = "objc_msgSend")]
    public static unsafe partial nint Send(
        nint receiver,
        nint selector,
        nint first,
        nint second,
        nint third
    );
}
