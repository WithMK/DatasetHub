using System.Collections.Concurrent;
using System.IO;
using DatasetHub.Core;
namespace DatasetHub.Infrastructure;
public sealed class ConnectionStatusStore : IConnectionStatusStore
{
    private readonly ConcurrentDictionary<string, PcConnectionSnapshot> results = new(StringComparer.OrdinalIgnoreCase);
    private static string Key(string configurationPath, string machine, string pc, string log, string image)
    {
        var path = Path.GetFullPath(configurationPath);
        string Normalize(string value)
        {
            if (string.IsNullOrWhiteSpace(value)) return "";
            try { return Path.GetFullPath(value, Path.GetDirectoryName(path)!); }
            catch (ArgumentException) { return "invalid:" + value; }
            catch (NotSupportedException) { return "invalid:" + value; }
        }
        return string.Join('\0', path, machine, pc, Normalize(log), Normalize(image));
    }
    public void Update(string configurationPath, string machineId, string pcId, string sourceRoot, string imageSourceRoot, ConnectionCheckState state, string message)
    {
        var key = Key(configurationPath, machineId, pcId, sourceRoot, imageSourceRoot);
        var now = DateTime.UtcNow;
        results.AddOrUpdate(key, _ => new(state, message, now, state == ConnectionCheckState.Connected ? now : null, state == ConnectionCheckState.Failed ? now : null),
            (_, old) => new(state, message, now, state == ConnectionCheckState.Connected ? now : old.LastSuccessUtc, state == ConnectionCheckState.Failed ? now : old.LastFailureUtc));
    }
    public PcConnectionSnapshot? Get(string configurationPath, string machineId, string pcId, string sourceRoot, string imageSourceRoot)
        => results.TryGetValue(Key(configurationPath, machineId, pcId, sourceRoot, imageSourceRoot), out var result) ? result : null;
}
