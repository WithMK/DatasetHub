using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

record Pc(string Id, string Root);
record Machine(string Id, bool Enabled, string Deployment, string AlarmType, string AlarmStatus, string ExecutionRule, Pc[] Pcs, bool Synthetic = false);
record Config(string Storage, string FirstDay, Machine[] Machines, int RecheckDays = 2, int TimeoutSeconds = 120, int RateMib = 3, int ReserveMib = 512)
{
    [JsonIgnore]
    public string Fingerprint => Convert.ToHexString(SHA256.HashData(JsonSerializer.SerializeToUtf8Bytes(this, Rules.Json)));
    [JsonIgnore]
    public string Exports => Path.Combine(Storage, "exports");
    public void Validate()
    {
        Rules.Check(Path.IsPathFullyQualified(Storage) && !Storage.StartsWith(@"\\") && !Storage.StartsWith("//") &&
            RecheckDays is >= 1 and <= 31 && TimeoutSeconds is >= 5 and <= 1800 && RateMib is >= 1 and <= 100 &&
            ReserveMib >= 1 && Machines.Length > 0 && Machines.All(m => m != null) &&
            Machines.Select(x => x.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() == Machines.Length, "CONFIG");
        Rules.Day(FirstDay);
        var roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var m in Machines)
        {
            Rules.Id(m.Id);
            Rules.Check(m.Pcs.Length > 0 && m.Pcs.All(p => p != null) &&
                m.Pcs.Select(x => x.Id).Distinct(StringComparer.OrdinalIgnoreCase).Count() == m.Pcs.Length &&
                m.ExecutionRule is "none" or "exec-id-v1" && !string.IsNullOrWhiteSpace(m.AlarmType) &&
                !string.IsNullOrWhiteSpace(m.AlarmStatus) && !string.IsNullOrWhiteSpace(m.Deployment), "CONFIG");
            foreach (var p in m.Pcs)
            {
                Rules.Id(p.Id);
                Rules.Check(Path.IsPathFullyQualified(p.Root), "CONFIG");
                string Prefix(string path) => Path.TrimEndingDirectorySeparator(Path.GetFullPath(path)) + Path.DirectorySeparatorChar;
                var source = Prefix(p.Root);
                var dest = Prefix(Storage);
                Rules.Check(!source.StartsWith(dest, StringComparison.OrdinalIgnoreCase) &&
                    !dest.StartsWith(source, StringComparison.OrdinalIgnoreCase) && roots.Add(source), "OVERLAP");
            }
        }
    }
}
record Closed(int Revision, int Files);
record Entry(string FileId, string Pc, int Revision, string Sha256, int Lines);
record Receipt(Entry File, string Relative, long Bytes, int Errors);
record Snapshot(int Schema, string Machine, int Revision, string TimeZone, string Start, string End, string CollectedAt,
    string CompleteThrough, string[] Missing, string[] RequiredPcs, bool Complete, string Deployment, string AlarmType,
    string AlarmStatus, string ExecutionRule, Entry[] Files, string[] References, bool Synthetic, string? Previous);
class Failure(string code) : Exception(code);
static class Rules
{
    public static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        AllowDuplicateProperties = false,
        RespectNullableAnnotations = true,
        RespectRequiredConstructorParameters = true,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    public static void Check(bool ok, string code) { if (!ok) throw new Failure(code); }
    public static void Id(string name) => Check(Regex.IsMatch(name, @"\A[A-Za-z0-9_-]{1,80}\z"), "CONFIG");
    public static DateOnly Day(string s) => DateOnly.ParseExact(s, "yyyyMMdd", CultureInfo.InvariantCulture);
    public static DateTime Now => DateTime.UtcNow.AddHours(9);
    public const string Format = "yyyy-MM-dd HH:mm:ss.fff";
    public static string Stamp(DateTime t) => t.ToString(Format, CultureInfo.InvariantCulture);
    public static void Safe(string path) => Check(!File.GetAttributes(path).HasFlag(FileAttributes.ReparsePoint), "LINK");
    public static T Read<T>(string path, int limit = 262144) where T : class
    {
        Safe(path);
        using var file = File.OpenRead(path);
        Check(file.Length <= limit, "LIMIT");
        return JsonSerializer.Deserialize<T>(file, Json) ?? throw new Failure("INVALID_JSON");
    }
    public static void Save(string path, object value)
    {
        var temp = path + ".tmp";
        using (var stream = new FileStream(temp, FileMode.Create, FileAccess.Write, FileShare.None))
        {
            JsonSerializer.Serialize(stream, value, Json);
            stream.Flush(true);
        }
        File.Move(temp, path, true);
    }
    public static string Digest(string path)
    {
        Safe(path);
        using var input = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(input));
    }
    public static string Error(Exception e) => e switch
    {
        Failure f => f.Message,
        UnauthorizedAccessException => "ACCESS",
        FileNotFoundException or DirectoryNotFoundException => "MISSING",
        JsonException => "INVALID_JSON",
        IOException => "IO",
        _ => "INVALID_INPUT"
    };
}
