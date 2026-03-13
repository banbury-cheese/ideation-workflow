namespace visualizer.Data;

public sealed record MarkdownTable(
    IReadOnlyList<string> Headers,
    IReadOnlyList<IReadOnlyList<string>> Rows)
{
    public static MarkdownTable Empty { get; } = new([], []);

    public bool HasRows => Headers.Count > 0 && Rows.Count > 0;
}

public sealed record WorkflowVisualization(
    string Slug,
    string StageTitle,
    string StageSummary,
    string ArtifactTitle,
    string FilePattern,
    string Format,
    string SourcePath,
    MarkdownTable Inputs,
    IReadOnlyList<string> ProcessSteps,
    MarkdownTable Checkpoint,
    MarkdownTable Audit,
    MarkdownTable Outputs,
    string RawMarkdown);

public sealed record WorkflowStageOutputFile(
    string Name,
    string RelativePath,
    DateTimeOffset LastModifiedUtc);

public sealed record WorkflowStageStatus(
    int StageNumber,
    WorkflowVisualization Visualization,
    string OutputDirectory,
    IReadOnlyList<WorkflowStageOutputFile> OutputFiles,
    bool HasOutput,
    bool IsCurrentStep)
{
    public WorkflowStageOutputFile? LatestOutputFile => OutputFiles.FirstOrDefault();
}

public sealed record WorkflowGraphSnapshot(
    IReadOnlyList<WorkflowStageStatus> Stages,
    int CompletedStageCount,
    bool IsWorkflowComplete)
{
    public WorkflowStageStatus? CurrentStep => Stages.FirstOrDefault(stage => stage.IsCurrentStep);

    public WorkflowStageStatus? LatestCompletedStep => Stages.LastOrDefault(stage => stage.HasOutput);
}
