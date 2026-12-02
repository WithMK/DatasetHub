namespace DatasetHub;

public sealed class CollectorOptions
{
    public ReliabilityOptions Reliability { get; set; } = new();
    public string ArchiveRoot { get; set; } = "";
    public string DestinationRoot { get; set; } = "";
    public string DatabasePath { get; set; } = "";
    [System.Text.Json.Serialization.JsonIgnore]
    public string DataRoot => Path.GetFileName(Path.TrimEndingDirectorySeparator(ArchiveRoot)).Equals("Data", StringComparison.OrdinalIgnoreCase)
        ? ArchiveRoot : Path.Combine(ArchiveRoot, "Data");
    public string CompletionSuffix { get; set; } = "";
    public int ImageStableSeconds { get; set; } = 30;
    public List<Equipment> Equipments { get; set; } = [];

    public void Validate(string baseDirectory)
    {
        if (Reliability == null) throw new ArgumentException("reliability cannot be null.");
        Reliability.Validate();
        if (!string.IsNullOrWhiteSpace(DestinationRoot))
        {
            if (!string.IsNullOrWhiteSpace(ArchiveRoot) &&
                !Path.GetFullPath(ArchiveRoot, baseDirectory).Equals(Path.GetFullPath(DestinationRoot, baseDirectory), StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Set only one copy destination: destinationRoot or archiveRoot.");
            ArchiveRoot = DestinationRoot;
        }
        if (string.IsNullOrWhiteSpace(ArchiveRoot) || string.IsNullOrWhiteSpace(DatabasePath))
            throw new ArgumentException("destinationRoot (or archiveRoot) and databasePath are required.");
        if (CompletionSuffix is not ("" or ".done")) throw new ArgumentException("CompletionSuffix must be empty or .done.");
        if (ImageStableSeconds is < 0 or > 3600) throw new ArgumentException("imageStableSeconds must be 0..3600.");
        ArchiveRoot = Path.GetFullPath(ArchiveRoot, baseDirectory);
        DatabasePath = Path.GetFullPath(DatabasePath, baseDirectory);
        var machines = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var machine in Equipments)
        {
            CheckId(machine.MachineId);
            if (!machines.Add(machine.MachineId)) throw new ArgumentException("machineId 중복: " + machine.MachineId);
            var pcs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var pc in machine.Pcs)
            {
                CheckId(pc.PcId);
                if (!pcs.Add(pc.PcId)) throw new ArgumentException("Duplicate PcId.");
                if (string.IsNullOrWhiteSpace(pc.SourceRoot) && string.IsNullOrWhiteSpace(pc.ImageSourceRoot))
                    throw new ArgumentException("sourceRoot or imageSourceRoot is required.");
                if (!string.IsNullOrWhiteSpace(pc.SourceRoot)) pc.SourceRoot = Path.GetFullPath(pc.SourceRoot, baseDirectory);
                if (!string.IsNullOrWhiteSpace(pc.ImageSourceRoot)) pc.ImageSourceRoot = Path.GetFullPath(pc.ImageSourceRoot, baseDirectory);
                foreach (var root in new[] { pc.SourceRoot, pc.ImageSourceRoot }.Where(x => !string.IsNullOrWhiteSpace(x)))
                    if (Contains(root, ArchiveRoot) || Contains(ArchiveRoot, root) || Contains(root, DatabasePath))
                        throw new ArgumentException("Source and output paths must not overlap.");
            }
        }
    }
    private static bool Contains(string root, string path) => path.Equals(root, StringComparison.OrdinalIgnoreCase)
        || path.StartsWith(Path.TrimEndingDirectorySeparator(root) + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    private static void CheckId(string value)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(value, @"^[A-Za-z0-9_-]{1,64}$"))
            throw new ArgumentException("IDs must contain 1–64 ASCII letters, digits, underscores or hyphens.");
    }
}
public sealed class Equipment
{
    public string MachineId { get; set; } = "";
    public bool Enabled { get; set; }
    public List<SourcePc> Pcs { get; set; } = [];
}
public sealed class SourcePc
{
    public string PcId { get; set; } = "";
    public string SourceRoot { get; set; } = "";
    public string ImageSourceRoot { get; set; } = "";
}
public sealed class CollectionResult
{
    public List<SourceScanStatus> Sources { get; set; } = [];
    public int SourcesChecked { get; set; }
    public int DateFoldersFound { get; set; }
    public int FilesFound { get; set; }
    public int Collected { get; set; }
    public long LogTransferredBytes { get; set; }
    public long ImageTransferredBytes { get; set; }
    public long AppendedBytes { get; set; }
    public int Skipped { get; set; }
    public int Deferred { get; set; }
    public int Failed { get; set; }
    public int ImagesFound { get; set; }
    public int ImagesCopied { get; set; }
    public int ImagesSkipped { get; set; }
    public int ImageFailed { get; set; }
    public int ImagesDeferred { get; set; }
    public int MetadataFound { get; set; }
    public int MetadataCopied { get; set; }
    public int MetadataSkipped { get; set; }
    public int MetadataDeferred { get; set; }
    public int MetadataFailed { get; set; }
    public long MetadataTransferredBytes { get; set; }
}
