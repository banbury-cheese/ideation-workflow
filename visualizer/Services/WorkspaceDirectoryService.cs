using visualizer.Data;

namespace visualizer.Services;

public sealed class WorkspaceDirectoryService : IDisposable
{
    private readonly ILogger<WorkspaceDirectoryService> logger;
    private readonly object sync = new();
    private FileSystemWatcher? watcher;

    public WorkspaceDirectoryService(IConfiguration configuration, IWebHostEnvironment environment, ILogger<WorkspaceDirectoryService> logger)
    {
        this.logger = logger;
        DefaultWorkspaceRoot = ResolveDefaultWorkspaceRoot(configuration["Visualizer:WorkspaceRoot"], environment.ContentRootPath);
        CurrentWorkspaceRoot = DefaultWorkspaceRoot;
        LastStatusMessage = $"Watching '{CurrentWorkspaceRoot}' for markdown changes.";

        if (!TryStartWatcher(CurrentWorkspaceRoot, out var errorMessage))
        {
            LastStatusMessage = errorMessage;
        }
    }

    public event EventHandler? Changed;

    public string DefaultWorkspaceRoot { get; }

    public string CurrentWorkspaceRoot { get; private set; }

    public bool IsWatching { get; private set; }

    public DateTimeOffset? LastObservedChangeUtc { get; private set; }

    public string? LastStatusMessage { get; private set; }

    public bool TrySetWorkspaceRoot(string? workspaceRoot, out string? errorMessage)
    {
        var candidateRoot = ResolveWorkspaceRoot(workspaceRoot);

        if (!Directory.Exists(candidateRoot))
        {
            errorMessage = $"The workspace folder '{candidateRoot}' does not exist on this machine.";
            return false;
        }

        var missingDocument = OutputVisualizationCatalog.All
            .Select(source => source.StageContextPath.Replace('/', Path.DirectorySeparatorChar))
            .FirstOrDefault(relativePath => !File.Exists(Path.Combine(candidateRoot, relativePath)));

        if (missingDocument is not null)
        {
            errorMessage = $"The workspace folder '{candidateRoot}' is missing '{missingDocument}'.";
            return false;
        }

        lock (sync)
        {
            CurrentWorkspaceRoot = candidateRoot;
            if (!TryStartWatcher(CurrentWorkspaceRoot, out errorMessage))
            {
                return false;
            }

            LastStatusMessage = $"Watching '{CurrentWorkspaceRoot}' for markdown changes.";
        }

        NotifyChanged();
        return true;
    }

    public void ResetToDefaultWorkspaceRoot()
    {
        if (TrySetWorkspaceRoot(DefaultWorkspaceRoot, out var errorMessage))
        {
            return;
        }

        LastStatusMessage = errorMessage;
        NotifyChanged();
    }

    public void Refresh()
    {
        LastStatusMessage = $"Reload requested for '{CurrentWorkspaceRoot}'.";
        NotifyChanged();
    }

    public void Dispose()
    {
        StopWatcher();
    }

    private void HandleWatcherChanged(object sender, FileSystemEventArgs e)
    {
        LastObservedChangeUtc = DateTimeOffset.UtcNow;
        LastStatusMessage = $"Detected markdown change at '{e.FullPath}'.";
        NotifyChanged();
    }

    private void HandleWatcherRenamed(object sender, RenamedEventArgs e)
    {
        LastObservedChangeUtc = DateTimeOffset.UtcNow;
        LastStatusMessage = $"Detected markdown rename at '{e.FullPath}'.";
        NotifyChanged();
    }

    private void HandleWatcherError(object sender, ErrorEventArgs e)
    {
        logger.LogWarning(e.GetException(), "The workspace file watcher reported an error for {WorkspaceRoot}.", CurrentWorkspaceRoot);
        IsWatching = false;
        LastStatusMessage = $"File watching stopped: {e.GetException().Message}";
        NotifyChanged();
    }

    private bool TryStartWatcher(string workspaceRoot, out string? errorMessage)
    {
        StopWatcher();

        try
        {
            watcher = new FileSystemWatcher(workspaceRoot, "*.md")
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.CreationTime
            };
            watcher.Changed += HandleWatcherChanged;
            watcher.Created += HandleWatcherChanged;
            watcher.Deleted += HandleWatcherChanged;
            watcher.Renamed += HandleWatcherRenamed;
            watcher.Error += HandleWatcherError;
            watcher.EnableRaisingEvents = true;
            IsWatching = true;
            errorMessage = null;
            return true;
        }
        catch (Exception ex)
        {
            logger.LogError(ex, "Unable to start watching markdown files under {WorkspaceRoot}.", workspaceRoot);
            watcher = null;
            IsWatching = false;
            errorMessage = $"Unable to watch '{workspaceRoot}': {ex.Message}";
            return false;
        }
    }

    private void StopWatcher()
    {
        if (watcher is null)
        {
            return;
        }

        watcher.EnableRaisingEvents = false;
        watcher.Changed -= HandleWatcherChanged;
        watcher.Created -= HandleWatcherChanged;
        watcher.Deleted -= HandleWatcherChanged;
        watcher.Renamed -= HandleWatcherRenamed;
        watcher.Error -= HandleWatcherError;
        watcher.Dispose();
        watcher = null;
        IsWatching = false;
    }

    private string ResolveWorkspaceRoot(string? workspaceRoot)
    {
        var candidate = string.IsNullOrWhiteSpace(workspaceRoot) ? DefaultWorkspaceRoot : workspaceRoot.Trim();
        return Path.IsPathRooted(candidate)
            ? Path.GetFullPath(candidate)
            : Path.GetFullPath(Path.Combine(CurrentWorkspaceRoot, candidate));
    }

    private static string ResolveDefaultWorkspaceRoot(string? configuredWorkspaceRoot, string contentRootPath)
    {
        if (!string.IsNullOrWhiteSpace(configuredWorkspaceRoot))
        {
            return Path.GetFullPath(configuredWorkspaceRoot);
        }

        var parentDirectory = Directory.GetParent(contentRootPath)?.FullName;
        if (parentDirectory is not null && Directory.Exists(Path.Combine(parentDirectory, "stages")))
        {
            return parentDirectory;
        }

        return contentRootPath;
    }

    private void NotifyChanged()
    {
        Changed?.Invoke(this, EventArgs.Empty);
    }
}
