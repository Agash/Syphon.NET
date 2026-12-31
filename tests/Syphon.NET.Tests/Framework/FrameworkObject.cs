using System.Reflection;
using ObjCRuntime;

namespace Syphon.NET.Tests.Framework;

/// <summary>An object of the Syphon framework, built from its sources with the tests.</summary>
internal readonly struct FrameworkObject
{
    // SAFETY: see ObjectiveC; the framework's headers give each method its signature.
    private static readonly nint _library = Load();

    private readonly nint _handle;

    private FrameworkObject(nint handle, string what) =>
        _handle =
            handle != 0
                ? handle
                : throw new InvalidOperationException($"The framework gave no {what}.");

    public static FrameworkObject Class(string name) =>
        new(_library == 0 ? 0 : ObjCRuntime.Class.GetHandle(name), name);

    /// <summary>Makes an object with an initializer that takes two objects.</summary>
    public FrameworkObject New(string initializer, nint first, nint second)
    {
        unsafe
        {
            return new(
                ObjectiveC.Send(Allocate(), Selector.GetHandle(initializer), first, second),
                initializer
            );
        }
    }

    /// <summary>Makes an object with an initializer that takes three objects.</summary>
    public FrameworkObject New(string initializer, nint first, nint second, nint third)
    {
        unsafe
        {
            return new(
                ObjectiveC.Send(Allocate(), Selector.GetHandle(initializer), first, second, third),
                initializer
            );
        }
    }

    public FrameworkObject Get(string selector) => new(Call(selector), selector);

    /// <summary>Calls a method that takes nothing.</summary>
    public nint Call(string selector)
    {
        unsafe
        {
            return ObjectiveC.Send(_handle, Selector.GetHandle(selector));
        }
    }

    /// <summary>The surface a server renders its next frame into.</summary>
    public IOSurface.IOSurface NewSurface(int width, int height)
    {
        unsafe
        {
            return Surface(
                ObjectiveC.Send(
                    _handle,
                    Selector.GetHandle("newSurfaceForWidth:height:options:"),
                    width,
                    height,
                    0
                )
            ) ?? throw new InvalidOperationException("The framework gave no surface.");
        }
    }

    /// <summary>The surface with a client's current frame, or null when its server is gone.</summary>
    public IOSurface.IOSurface? NewSurface() => Surface(Call("newSurface"));

    public T As<T>()
        where T : NSObject =>
        Runtime.GetNSObject<T>(_handle)
        ?? throw new InvalidOperationException($"The object is no {typeof(T)}.");

    private static IOSurface.IOSurface? Surface(nint handle) =>
        Runtime.GetINativeObject<IOSurface.IOSurface>(handle, owns: true);

    private static nint Load()
    {
        // ! The project writes the value.
        string path = typeof(FrameworkObject)
            .Assembly.GetCustomAttributes<AssemblyMetadataAttribute>()
            .Single(static data => data.Key is "SyphonFrameworkLibrary")
            .Value!;
        nint library = Dlfcn.dlopen(path, 0);
        return library != 0
            ? library
            : throw new InvalidOperationException($"{path} could not be loaded: {Dlfcn.dlerror()}");
    }

    private nint Allocate() => Call("alloc");
}
