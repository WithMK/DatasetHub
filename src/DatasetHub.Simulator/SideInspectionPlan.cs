namespace DatasetHub.Simulator;

public sealed record InspectionPoint(int SideNo, int PointNo, int InspectionPass, bool IsNg);

public static class SideInspectionPlan
{
    public static IReadOnlyList<InspectionPoint> Create(Func<int, int, bool> isNg)
    {
        var points = new List<InspectionPoint>();
        for (var side = 1; side <= 4; side++)
        {
            var first = new InspectionPoint(side, 1, 1, isNg(side, 1));
            var last = new InspectionPoint(side, 5, 1, isNg(side, 5));
            points.Add(first);
            points.Add(last);
            if (!first.IsNg && !last.IsNg) continue;
            // Once triggered, capture all three; their individual results do not stop the sequence.
            foreach (var point in new[] { 2, 3, 4 })
                points.Add(new(side, point, 2, isNg(side, point)));
        }
        return points;
    }
}
