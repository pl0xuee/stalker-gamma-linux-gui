namespace Stalker.Gamma.Tests;

/// <summary>
/// A unique folder under the test output folder that's deleted when disposed. Not the system
/// temp folder: the Anomaly installer tests need 10 GB free there, which a RAM-backed /tmp
/// often doesn't have.
/// </summary>
public sealed class TempDir : IDisposable
{
    public string Path { get; } =
        System.IO.Path.Join(
            AppContext.BaseDirectory,
            "stalker-gamma-tests",
            Guid.NewGuid().ToString("N")
        );

    public TempDir() => Directory.CreateDirectory(Path);

    public string Join(params string[] segments) => System.IO.Path.Join([Path, .. segments]);

    /// <summary>
    /// Writes a file, creating its folders, and returns its path
    /// </summary>
    public string WriteFile(string relativePath, string contents = "")
    {
        var path = Join(relativePath);
        Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
        File.WriteAllText(path, contents);
        return path;
    }

    public void Dispose()
    {
        try
        {
            // git writes its objects read-only, which Windows won't delete
            foreach (
                var file in new DirectoryInfo(Path).EnumerateFiles("*", SearchOption.AllDirectories)
            )
            {
                file.IsReadOnly = false;
            }
            Directory.Delete(Path, true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }
}
