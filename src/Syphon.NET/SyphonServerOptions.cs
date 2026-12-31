namespace Syphon.NET;

/// <summary>How a <see cref="SyphonServer"/> presents itself.</summary>
public sealed record SyphonServerOptions
{
    /// <summary>
    /// Gets or initializes a value indicating whether the server stays out of directories. Clients then reach it only through a description the application
    /// hands them (<see cref="SyphonServerDescription.ToPropertyList"/>).
    /// </summary>
    public bool IsPrivate { get; init; }

    /// <summary>Gets or initializes where the server logs its lifecycle and failures.</summary>
    public ILoggerFactory LoggerFactory { get; init; } = NullLoggerFactory.Instance;
}
