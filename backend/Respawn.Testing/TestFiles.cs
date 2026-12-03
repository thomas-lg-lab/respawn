namespace Respawn.Testing;

/// <summary>Where the tests write files of their own (a secret, a stand-in for the front's build): one
/// directory per test process, removed when it ends, so that the temporary directory of a machine that
/// runs the tests again and again does not fill.</summary>
internal static class TestFiles
{
    private static readonly Lazy<string> Root = new(() =>
    {
        var root = System.IO.Directory.CreateTempSubdirectory("respawn-tests-").FullName;
        AppDomain.CurrentDomain.ProcessExit += (_, _) =>
        {
            try
            {
                System.IO.Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
                // A file still open: the next run's directory is another one.
            }
            catch (UnauthorizedAccessException)
            {
            }
        };
        return root;
    });

    /// <summary>A new, empty directory.</summary>
    public static string Directory(string prefix) =>
        System.IO.Directory.CreateDirectory(Path.Combine(Root.Value, $"{prefix}-{Guid.NewGuid():N}")).FullName;

    /// <summary>A path where no file is yet.</summary>
    public static string File(string prefix) => Path.Combine(Root.Value, $"{prefix}-{Guid.NewGuid():N}");
}
