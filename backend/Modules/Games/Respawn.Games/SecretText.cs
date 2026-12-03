namespace Respawn.Games;

/// <summary>How a secret the instance is given is read: from a variable, or from a file that may appear,
/// and change, after the app has started. Read again at each call, nothing is cached; what the secret
/// must look like is the caller's to check.</summary>
public static class SecretText
{
    /// <summary>The most a secret's file may weigh: keys, ids and secrets are some tens of characters.</summary>
    public const int MaxFileBytes = 4096;

    /// <summary>The secret, trimmed: the variable's when it holds one, the file's otherwise. Null when
    /// nothing was given: no variable, and no file, or one that is empty, too large or cannot be read.</summary>
    /// <param name="value">What the variable says.</param>
    /// <param name="file">Where the file is.</param>
    public static string? Read(string? value, string? file)
    {
        if (!string.IsNullOrWhiteSpace(value))
        {
            return value.Trim();
        }

        if (string.IsNullOrWhiteSpace(file))
        {
            return null;
        }

        try
        {
            var info = new FileInfo(file);
            if (!info.Exists || info.Length > MaxFileBytes)
            {
                return null;
            }

            var text = File.ReadAllText(info.FullName).Trim();
            return text.Length == 0 ? null : text;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException
            or NotSupportedException or System.Security.SecurityException)
        {
            return null;
        }
    }
}
