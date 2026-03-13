using System.Text.RegularExpressions;
using visualizer.Data;

namespace visualizer.Services;

public sealed class WorkflowDocumentService : IDisposable
{
    private readonly WorkspaceDirectoryService workspaceDirectory;
    private readonly object sync = new();
    private IReadOnlyList<WorkflowVisualization>? cache;
    private WorkflowGraphSnapshot? graphCache;

    public WorkflowDocumentService(WorkspaceDirectoryService workspaceDirectory)
    {
        this.workspaceDirectory = workspaceDirectory;
        workspaceDirectory.Changed += HandleWorkspaceChanged;
    }

    public async Task<IReadOnlyList<WorkflowVisualization>> GetAllAsync()
    {
        lock (sync)
        {
            if (cache is not null)
            {
                return cache;
            }
        }

        var workspaceRoot = workspaceDirectory.CurrentWorkspaceRoot;
        var documents = await Task.WhenAll(OutputVisualizationCatalog.All.Select(source => LoadAsync(workspaceRoot, source)));

        lock (sync)
        {
            cache = documents;
            return cache;
        }
    }

    public async Task<WorkflowVisualization?> FindAsync(string? slug)
    {
        if (string.IsNullOrWhiteSpace(slug))
        {
            return null;
        }

        var all = await GetAllAsync();
        return all.FirstOrDefault(item => string.Equals(item.Slug, slug, StringComparison.OrdinalIgnoreCase));
    }

    public async Task<WorkflowGraphSnapshot> GetGraphAsync()
    {
        lock (sync)
        {
            if (graphCache is not null)
            {
                return graphCache;
            }
        }

        var workspaceRoot = workspaceDirectory.CurrentWorkspaceRoot;
        var documents = await GetAllAsync();
        var stages = OutputVisualizationCatalog.All
            .Zip(documents, (source, visualization) => CreateStageStatus(workspaceRoot, source, visualization))
            .ToArray();

        var firstIncompleteIndex = Array.FindIndex(stages, stage => !stage.HasOutput);
        var isWorkflowComplete = firstIncompleteIndex < 0 && stages.Length > 0;
        var currentStageIndex = isWorkflowComplete
            ? stages.Length - 1
            : firstIncompleteIndex >= 0 ? firstIncompleteIndex : 0;

        var snapshot = new WorkflowGraphSnapshot(
            stages.Select((stage, index) => stage with { IsCurrentStep = index == currentStageIndex }).ToArray(),
            stages.Count(stage => stage.HasOutput),
            isWorkflowComplete);

        lock (sync)
        {
            graphCache = snapshot;
            return graphCache;
        }
    }

    public void Dispose()
    {
        workspaceDirectory.Changed -= HandleWorkspaceChanged;
    }

    private void HandleWorkspaceChanged(object? sender, EventArgs e)
    {
        lock (sync)
        {
            cache = null;
            graphCache = null;
        }
    }

    private static WorkflowStageStatus CreateStageStatus(string workspaceRoot, OutputVisualizationSource source, WorkflowVisualization visualization)
    {
        var relativeOutputDirectory = source.OutputDirectory.Replace('/', Path.DirectorySeparatorChar);
        var absoluteOutputDirectory = Path.Combine(workspaceRoot, relativeOutputDirectory);
        var outputFiles = Directory.Exists(absoluteOutputDirectory)
            ? Directory.EnumerateFiles(absoluteOutputDirectory, "*.md", SearchOption.TopDirectoryOnly)
                .Select(path => new WorkflowStageOutputFile(
                    Path.GetFileName(path),
                    Path.GetRelativePath(workspaceRoot, path).Replace(Path.DirectorySeparatorChar, '/'),
                    File.GetLastWriteTimeUtc(path)))
                .OrderByDescending(file => file.LastModifiedUtc)
                .ToArray()
            : [];

        return new WorkflowStageStatus(
            source.StageNumber,
            visualization,
            source.OutputDirectory,
            outputFiles,
            outputFiles.Length > 0,
            false);
    }

    private static async Task<WorkflowVisualization> LoadAsync(string workspaceRoot, OutputVisualizationSource source)
    {
        var relativePath = source.StageContextPath.Replace('/', Path.DirectorySeparatorChar);
        var fullPath = Path.Combine(workspaceRoot, relativePath);

        if (!File.Exists(fullPath))
        {
            throw new FileNotFoundException($"The workflow document '{source.StageContextPath}' was not found under '{workspaceRoot}'.", fullPath);
        }

        var markdown = await File.ReadAllTextAsync(fullPath);
        return Parse(source.StageContextPath, markdown);
    }

    private static WorkflowVisualization Parse(string sourcePath, string markdown)
    {
        var normalized = markdown.Replace("\r\n", "\n");
        var lines = normalized.Split('\n');
        var stageTitle = lines.FirstOrDefault(line => line.StartsWith("# "))?.Substring(2).Trim() ?? sourcePath;
        var stageSummary = ExtractSummary(lines);
        var sections = ExtractSections(lines);

        var inputs = ParseTable(sections.GetValueOrDefault("Inputs"));
        var processSteps = ParseProcessSteps(sections.GetValueOrDefault("Process"));
        var checkpoint = ParseTable(sections.GetValueOrDefault("Checkpoint"));
        var audit = ParseTable(sections.GetValueOrDefault("Audit"));
        var outputs = ParseTable(sections.GetValueOrDefault("Outputs"));

        var artifactTitle = outputs.Rows.FirstOrDefault()?[0] ?? stageTitle;
        var filePattern = outputs.Rows.FirstOrDefault()?.ElementAtOrDefault(1) ?? string.Empty;
        var format = outputs.Rows.FirstOrDefault()?.ElementAtOrDefault(2) ?? string.Empty;
        var slug = ExtractSlug(filePattern) ?? Slugify(artifactTitle);

        return new WorkflowVisualization(
            slug,
            stageTitle,
            stageSummary,
            artifactTitle,
            filePattern,
            format,
            sourcePath,
            inputs,
            processSteps,
            checkpoint,
            audit,
            outputs,
            normalized);
    }

    private static string ExtractSummary(string[] lines)
    {
        var summaryLines = new List<string>();

        for (var index = 1; index < lines.Length; index++)
        {
            var line = lines[index].Trim();

            if (line.StartsWith("## "))
            {
                break;
            }

            if (string.IsNullOrWhiteSpace(line))
            {
                if (summaryLines.Count > 0)
                {
                    break;
                }

                continue;
            }

            summaryLines.Add(CleanInlineMarkdown(line));
        }

        return string.Join(' ', summaryLines);
    }

    private static Dictionary<string, string> ExtractSections(string[] lines)
    {
        var sections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        string? currentSection = null;
        var buffer = new List<string>();

        foreach (var rawLine in lines)
        {
            if (rawLine.StartsWith("## "))
            {
                CommitSection();
                currentSection = rawLine[3..].Trim();
                continue;
            }

            if (currentSection is not null)
            {
                buffer.Add(rawLine);
            }
        }

        CommitSection();
        return sections;

        void CommitSection()
        {
            if (currentSection is null)
            {
                return;
            }

            sections[currentSection] = string.Join('\n', buffer).Trim();
            buffer.Clear();
        }
    }

    private static IReadOnlyList<string> ParseProcessSteps(string? section)
    {
        if (string.IsNullOrWhiteSpace(section))
        {
            return [];
        }

        var results = new List<string>();

        foreach (var rawLine in section.Split('\n'))
        {
            var line = rawLine.Trim();
            if (string.IsNullOrWhiteSpace(line))
            {
                continue;
            }

            var orderedMatch = Regex.Match(line, "^\\d+\\.\\s+(.*)$");
            if (orderedMatch.Success)
            {
                results.Add(CleanInlineMarkdown(orderedMatch.Groups[1].Value));
                continue;
            }

            var bulletMatch = Regex.Match(line, "^-\\s+(.*)$");
            if (bulletMatch.Success && results.Count > 0)
            {
                results[^1] = $"{results[^1]} — {CleanInlineMarkdown(bulletMatch.Groups[1].Value)}";
            }
        }

        return results;
    }

    private static MarkdownTable ParseTable(string? section)
    {
        if (string.IsNullOrWhiteSpace(section))
        {
            return MarkdownTable.Empty;
        }

        var tableLines = section
            .Split('\n')
            .Select(line => line.Trim())
            .Where(line => line.StartsWith('|'))
            .ToList();

        if (tableLines.Count < 2)
        {
            return MarkdownTable.Empty;
        }

        var headers = ParseTableRow(tableLines[0]);
        var rows = new List<IReadOnlyList<string>>();

        foreach (var line in tableLines.Skip(1))
        {
            if (IsDividerRow(line))
            {
                continue;
            }

            rows.Add(ParseTableRow(line));
        }

        return new MarkdownTable(headers, rows);
    }

    private static IReadOnlyList<string> ParseTableRow(string line) =>
        line.Trim('|')
            .Split('|')
            .Select(cell => CleanInlineMarkdown(cell.Trim()))
            .ToArray();

    private static bool IsDividerRow(string line)
    {
        var content = line.Replace("|", string.Empty).Replace(":", string.Empty).Replace("-", string.Empty).Trim();
        return content.Length == 0;
    }

    private static string? ExtractSlug(string filePattern)
    {
        if (string.IsNullOrWhiteSpace(filePattern))
        {
            return null;
        }

        var match = Regex.Match(filePattern, @"\[batch-slug\]-(?<slug>.+)\.md$", RegexOptions.IgnoreCase);
        if (match.Success)
        {
            return match.Groups["slug"].Value;
        }

        return null;
    }

    private static string Slugify(string value) =>
        Regex.Replace(CleanInlineMarkdown(value).ToLowerInvariant(), @"[^a-z0-9]+", "-").Trim('-');

    private static string CleanInlineMarkdown(string value) =>
        value
            .Replace("`", string.Empty)
            .Replace("**", string.Empty)
            .Replace("*", string.Empty)
            .Trim();
}
