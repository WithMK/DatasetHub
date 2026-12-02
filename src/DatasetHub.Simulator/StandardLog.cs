using System.Globalization;
using System.Text;

namespace DatasetHub.Simulator;

public static class StandardLog
{
    public const string Version = "SEM_LOG_Version=2.0";
    public const string Columns = "Datatime\tMachineID\tLogType\tLotID\tRecipe\tProductID\tStatus\tScope\tOperationName\tOperationStatus\tData";
    private static readonly Encoding Utf8 = new UTF8Encoding(false);

    public static string RelativePath(string machine, string pc, DateTimeOffset occurred) => Path.Combine(machine, pc, "Log",
        occurred.ToString("yyyyMMdd", CultureInfo.InvariantCulture), occurred.ToString("yyyyMMddHH", CultureInfo.InvariantCulture) + "_Trimming.log");

    // The simulation holds an exclusive output-root lock and has one writer per logical PC.
    public static async Task AppendAsync(string path, DateTimeOffset occurred, string machine, string logType, string lot,
        string recipe, string product, string scope, string operation, string operationStatus, string data, CancellationToken token = default)
    {
        var fields = new[] { occurred.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture), machine, logType, lot,
            recipe, product, "Run", scope, operation, operationStatus, string.IsNullOrEmpty(data) ? "-" : data };
        if (fields.Any(f => f.IndexOfAny(['\t', '\r', '\n']) >= 0)) throw new ArgumentException("Log fields cannot contain TAB or line breaks.");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (!File.Exists(path))
        {
            var partial = path + ".partial";
            try
            {
                await File.WriteAllTextAsync(partial, Version + "\r\n" + Columns + "\r\n", Utf8, token);
                File.Move(partial, path, false);
            }
            finally { if (File.Exists(partial)) File.Delete(partial); }
        }
        else
        {
            using var reader = new StreamReader(path);
            if (await reader.ReadLineAsync(token) != Version || await reader.ReadLineAsync(token) != Columns)
                throw new IOException("Existing log is not SEM_LOG 2.0 with the expected columns. Use a new simulator outputRoot: " + path);
        }
        // Complete an event write even if cancellation arrives after its header was checked.
        token.ThrowIfCancellationRequested();
        await File.AppendAllTextAsync(path, string.Join('\t', fields) + "\r\n", Utf8);
    }
}
