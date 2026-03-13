namespace visualizer.Data;

public sealed record OutputVisualizationSource(
    int StageNumber,
    string StageContextPath,
    string OutputDirectory);

public static class OutputVisualizationCatalog
{
    public static IReadOnlyList<OutputVisualizationSource> All { get; } =
    [
        new(1, "stages/01-intake/CONTEXT.md", "stages/01-intake/output"),
        new(2, "stages/02-pattern-analysis/CONTEXT.md", "stages/02-pattern-analysis/output"),
        new(3, "stages/03-critical-evaluation/CONTEXT.md", "stages/03-critical-evaluation/output"),
        new(4, "stages/04-prioritization/CONTEXT.md", "stages/04-prioritization/output"),
        new(5, "stages/05-strategy/CONTEXT.md", "stages/05-strategy/output")
    ];
}
