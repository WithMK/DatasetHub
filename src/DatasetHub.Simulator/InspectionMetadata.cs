namespace DatasetHub.Simulator;

public sealed record InspectionMetadata(
    int SchemaVersion, bool Simulated, string MachineId, string PcId, string ControlPcId,
    string LotId, string Recipe, string ProductType, string ProductId, string ImageId,
    string InspectionType, int? SideNo, int PointNo, int InspectionPass, DateTimeOffset CapturedAt, string Result, string DefectType,
    string ImageFileName, int Width, int Height, long Bytes, string Sha256);
