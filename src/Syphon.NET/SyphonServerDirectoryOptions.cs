namespace Syphon.NET;

/// <summary>What a <see cref="SyphonServerDirectory"/> works with.</summary>
public sealed record SyphonServerDirectoryOptions
{
    /// <summary>Gets or initializes where the directory logs servers coming and going.</summary>
    public ILoggerFactory LoggerFactory { get; init; } = NullLoggerFactory.Instance;

    /// <summary>Gets or initializes the clock that times how long servers have to answer.</summary>
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;
}
