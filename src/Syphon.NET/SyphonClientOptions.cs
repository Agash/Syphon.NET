namespace Syphon.NET;

/// <summary>How a <see cref="SyphonClient"/> receives.</summary>
public sealed record SyphonClientOptions
{
    /// <summary>
    /// Gets or initializes the Metal device <see cref="SyphonFrame.CopyAsync"/> copies on; the system's default device when null.
    /// </summary>
    public IMTLDevice? Device { get; init; }

    /// <summary>Gets or initializes where the client logs its connection and failures.</summary>
    public ILoggerFactory LoggerFactory { get; init; } = NullLoggerFactory.Instance;

    /// <summary>Gets or initializes the clock frames are stamped with (<see cref="SyphonFrame.ObservedAt"/>).</summary>
    public TimeProvider TimeProvider { get; init; } = TimeProvider.System;
}
