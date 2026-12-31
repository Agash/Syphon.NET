using Syphon.NET.Protocol;

namespace Syphon.NET;

/// <summary>
/// The servers directories know of. The ones still running when the process ends are retired then, as the framework's
/// are when its library is unloaded.
/// </summary>
internal static class LiveServers
{
    private static readonly Lock _gate = new();
    private static readonly HashSet<string> _ids = [with(StringComparer.Ordinal)];
    private static bool _followsExit;

    public static void Add(string id)
    {
        lock (_gate)
        {
            if (!_followsExit)
            {
                AppDomain.CurrentDomain.ProcessExit += static (_, _) => RetireAll();
                _followsExit = true;
            }

            _ = _ids.Add(id);
        }
    }

    public static void Remove(string id)
    {
        lock (_gate)
        {
            _ = _ids.Remove(id);
        }
    }

    private static void RetireAll()
    {
        string[] ids;
        lock (_gate)
        {
            ids = [.. _ids];
            _ids.Clear();
        }

        foreach (string id in ids)
        {
            using NSMutableDictionary description = new()
            {
                [SyphonProtocol.IdKey] = new NSString(id),
            };
            NotificationHub.Post(SyphonProtocol.Retire, id, description);
        }
    }
}
