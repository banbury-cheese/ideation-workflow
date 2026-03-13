namespace visualizer.Services;

public sealed record WorkspaceMarkdownDocument(
    string RelativePath,
    string Content,
    DateTimeOffset LastModifiedUtc);

public sealed class WorkspaceMarkdownService
{
    private static readonly TimeSpan[] FileAccessRetryDelays =
    [
        TimeSpan.FromMilliseconds(75),
        TimeSpan.FromMilliseconds(150),
        TimeSpan.FromMilliseconds(300)
    ];

    private readonly WorkspaceDirectoryService workspaceDirectory;

    public WorkspaceMarkdownService(WorkspaceDirectoryService workspaceDirectory)
    {
        this.workspaceDirectory = workspaceDirectory;
    }

    public async Task<WorkspaceMarkdownDocument?> TryReadAsync(string relativePath)
    {
        if (!TryResolvePath(relativePath, out var fullPath, out var normalizedRelativePath))
        {
            return null;
        }

        if (!File.Exists(fullPath))
        {
            return null;
        }

        var content = await ExecuteWithRetryAsync(async () =>
        {
            await using var stream = new FileStream(
                fullPath,
                FileMode.Open,
                FileAccess.Read,
                FileShare.ReadWrite | FileShare.Delete,
                bufferSize: 4096,
                options: FileOptions.Asynchronous | FileOptions.SequentialScan);

            using var reader = new StreamReader(stream);
            return await reader.ReadToEndAsync();
        });

        return new WorkspaceMarkdownDocument(
            normalizedRelativePath,
            content,
            File.GetLastWriteTimeUtc(fullPath));
    }

    public async Task SaveAsync(string relativePath, string content)
    {
        if (!TryResolvePath(relativePath, out var fullPath, out _))
        {
            throw new InvalidOperationException($"'{relativePath}' does not resolve to a file inside the current workspace root.");
        }

        var directoryPath = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrWhiteSpace(directoryPath))
        {
            Directory.CreateDirectory(directoryPath);
        }

        await ExecuteWithRetryAsync(async () =>
        {
            await using var stream = new FileStream(
                fullPath,
                FileMode.Create,
                FileAccess.Write,
                FileShare.Read,
                bufferSize: 4096,
                options: FileOptions.Asynchronous);

            await using var writer = new StreamWriter(stream);
            await writer.WriteAsync(content);
            await writer.FlushAsync();
            return true;
        });
    }

    private static async Task<T> ExecuteWithRetryAsync<T>(Func<Task<T>> operation)
    {
        for (var attempt = 0; ; attempt++)
        {
            try
            {
                return await operation();
            }
            catch (IOException ex) when (attempt < FileAccessRetryDelays.Length && IsSharingViolation(ex))
            {
                await Task.Delay(FileAccessRetryDelays[attempt]);
            }
        }
    }

    private static bool IsSharingViolation(IOException exception)
    {
        const int sharingViolation = 32;
        const int lockViolation = 33;

        return (exception.HResult & 0xFFFF) is sharingViolation or lockViolation;
    }

    private bool TryResolvePath(string relativePath, out string fullPath, out string normalizedRelativePath)
    {
        fullPath = string.Empty;
        normalizedRelativePath = string.Empty;

        if (string.IsNullOrWhiteSpace(relativePath))
        {
            return false;
        }

        var workspaceRoot = Path.GetFullPath(workspaceDirectory.CurrentWorkspaceRoot);
        var candidatePath = Path.GetFullPath(Path.Combine(workspaceRoot, relativePath.Replace('/', Path.DirectorySeparatorChar)));
        var workspaceRootPrefix = workspaceRoot.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;

        if (!candidatePath.StartsWith(workspaceRootPrefix, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(candidatePath, workspaceRoot, StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        fullPath = candidatePath;
        normalizedRelativePath = Path.GetRelativePath(workspaceRoot, candidatePath).Replace(Path.DirectorySeparatorChar, '/');
        return true;
    }
}
