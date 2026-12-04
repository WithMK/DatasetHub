using System.Text.RegularExpressions;

namespace DatasetHub.Simulator;

public sealed class SimulatorOptions
{
    public string OutputRoot { get; set; } = "../runtime/simulator-source";
    public string ProductType { get; set; } = "10B224";
    public string Recipe { get; set; } = "10B224_R01";
    public string LogType { get; set; } = "A";
    public double CycleSeconds { get; set; } = 90;
    public double TimingJitter { get; set; } = 0.08;
    public double NgProbability { get; set; } = 0.1;
    public int Cycles { get; set; } = 10;
    public int Seed { get; set; } = 224;
    public int CsiImages { get; set; } = 4;
    public int SideImages { get; set; } = 8;
    public int ImageWidth { get; set; } = 640;
    public int ImageHeight { get; set; } = 360;
    public int MaxWriteDelayMs { get; set; } = 200;
    public List<SimulatedMachine> Machines { get; set; } = [new()];

    public void Validate(string configDirectory)
    {
        if (string.IsNullOrWhiteSpace(OutputRoot)) throw new ArgumentException("outputRoot is required.");
        OutputRoot = Path.GetFullPath(OutputRoot, configDirectory);
        if (Path.TrimEndingDirectorySeparator(Path.GetPathRoot(OutputRoot)!) == Path.TrimEndingDirectorySeparator(OutputRoot))
            throw new ArgumentException("outputRoot must be a dedicated simulator folder.");
        for (var ancestor = new DirectoryInfo(OutputRoot); ancestor is not null; ancestor = ancestor.Parent)
            if (ancestor.Exists && (ancestor.Attributes & FileAttributes.ReparsePoint) != 0)
                throw new ArgumentException("outputRoot must not pass through a symbolic link or junction.");
        CheckId(ProductType);
        CheckId(Recipe);
        CheckId(LogType);
        if (!double.IsFinite(CycleSeconds) || CycleSeconds < 0.1 || CycleSeconds > 86400 ||
            !double.IsFinite(TimingJitter) || TimingJitter < 0 || TimingJitter > 0.5 ||
            !double.IsFinite(NgProbability) || NgProbability < 0 || NgProbability > 1 ||
            Cycles < 0 || CsiImages is < 0 or > 100 || SideImages is < 0 or > 100 || CsiImages + SideImages == 0 ||
            ImageWidth is < 64 or > 2048 || ImageHeight is < 64 or > 2048 || MaxWriteDelayMs is < 0 or > 10000)
            throw new ArgumentException("Invalid timing, image count, dimensions or probability.");
        if (Machines is null || Machines.Count is < 1 or > 30) throw new ArgumentException("Configure 1..30 machines.");
        var ids = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var machine in Machines)
        {
            if (machine is null) throw new ArgumentException("Machine cannot be null.");
            CheckId(machine.MachineId); CheckId(machine.ControlPcId); CheckId(machine.InspectionPcId);
            if (!ids.Add(machine.MachineId)) throw new ArgumentException("Duplicate machineId.");
            if (machine.ControlPcId.Equals(machine.InspectionPcId, StringComparison.OrdinalIgnoreCase))
                throw new ArgumentException("Control and inspection PcId must be different.");
        }
    }

    private static void CheckId(string value)
    {
        if (value is null || !Regex.IsMatch(value, "^[A-Za-z0-9_-]{1,64}$"))
            throw new ArgumentException("IDs require 1..64 ASCII letters, digits, _ or -.");
    }
}

public sealed class SimulatedMachine
{
    public string MachineId { get; set; } = "TRIM001";
    public string ControlPcId { get; set; } = "CTRL";
    public string InspectionPcId { get; set; } = "VISION";
}
