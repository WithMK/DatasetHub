using System.Globalization;

namespace DatasetHub.Simulator;

// The output-root process lock protects the persisted counter; the gate orders machine workers.
internal sealed class ProductSequence(string root)
{
    private readonly SemaphoreSlim gate = new(1, 1);
    public async Task<string> NextAsync(CancellationToken token)
    {
        await gate.WaitAsync(token);
        var path = Path.Combine(root, ".product-sequence");
        var partial = path + ".partial";
        try
        {
            var previous = File.Exists(path) ? long.Parse(await File.ReadAllTextAsync(path, token), CultureInfo.InvariantCulture) : 0;
            if (previous < 0) throw new InvalidDataException("Invalid product sequence.");
            var next = checked(previous + 1);
            await File.WriteAllTextAsync(partial, next.ToString(CultureInfo.InvariantCulture), token);
            token.ThrowIfCancellationRequested();
            File.Move(partial, path, true);
            return "P" + next.ToString("D6", CultureInfo.InvariantCulture);
        }
        finally { if (File.Exists(partial)) File.Delete(partial); gate.Release(); }
    }
}
