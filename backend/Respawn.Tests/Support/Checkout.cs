namespace Respawn.Tests.Support;

/// <summary>The checkout the tests run in.</summary>
internal static class Checkout
{
    /// <summary>The folder that holds the solution, and the README beside it.</summary>
    public static string Root()
    {
        for (var folder = new DirectoryInfo(AppContext.BaseDirectory); folder is not null; folder = folder.Parent)
        {
            if (File.Exists(Path.Combine(folder.FullName, "Respawn.slnx")))
            {
                return folder.FullName;
            }
        }

        throw new InvalidOperationException("the tests do not run inside a checkout: Respawn.slnx was not found");
    }
}
