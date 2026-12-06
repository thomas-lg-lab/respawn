namespace Respawn.SharedKernel;

/// <summary>
/// The addresses the server answers itself, whatever follows them: the API, the health and readiness
/// checks and the page of the API's description. Never a screen of the front, so the front's document is
/// never served there, and a navigation never comes back there (it would end on JSON).
/// </summary>
public static class ServerPaths
{
    private static readonly string[] Roots = ["api", "healthz", "readyz", "docs"];

    /// <summary>Whether a path, without its query, is one of them, in any case: "/api", "/API/v1/me",
    /// "/docs/". "/docs-of-the-front" is not.</summary>
    public static bool Covers(ReadOnlySpan<char> path)
    {
        var rest = path.TrimStart('/');
        var end = rest.IndexOf('/');
        var first = end < 0 ? rest : rest[..end];
        foreach (var root in Roots)
        {
            if (first.Equals(root, StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }
}
