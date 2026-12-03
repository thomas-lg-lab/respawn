namespace Respawn.Games.Tests;

/// <summary>How a secret the instance is given is read: a variable first, a file otherwise, read again at
/// each call.</summary>
public sealed class SecretTextTests : IDisposable
{
    private readonly string _directory = Directory.CreateTempSubdirectory("respawn-secret-").FullName;

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact]
    public void The_variable_comes_first_trimmed()
    {
        var file = Write("from-the-file");

        Assert.Equal("from-the-variable", SecretText.Read("  from-the-variable\n", file));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("  \n")]
    public void Without_a_variable_the_file_is_read_trimmed(string? variable)
    {
        var file = Write("  from-the-file\n");

        Assert.Equal("from-the-file", SecretText.Read(variable, file));
    }

    [Fact]
    public void A_file_that_appears_or_changes_after_a_read_is_read_again()
    {
        var file = Path.Combine(_directory, "later");
        Assert.Null(SecretText.Read(null, file));

        File.WriteAllText(file, "first");
        Assert.Equal("first", SecretText.Read(null, file));

        File.WriteAllText(file, "second");
        Assert.Equal("second", SecretText.Read(null, file));
    }

    [Fact]
    public void Nothing_given_is_null()
    {
        Assert.Null(SecretText.Read(null, null));
        Assert.Null(SecretText.Read(null, " "));
        Assert.Null(SecretText.Read(null, Path.Combine(_directory, "missing")));
        Assert.Null(SecretText.Read(null, Write(" \n ")));
    }

    [Fact]
    public void A_file_too_large_or_that_is_no_file_is_nothing_given()
    {
        Assert.Equal(new string('a', SecretText.MaxFileBytes), SecretText.Read(null, Write(new string('a', SecretText.MaxFileBytes))));
        Assert.Null(SecretText.Read(null, Write(new string('a', SecretText.MaxFileBytes + 1))));
        Assert.Null(SecretText.Read(null, _directory));
        Assert.Null(SecretText.Read(null, "\0"));
    }

    private string Write(string text)
    {
        var file = Path.Combine(_directory, Guid.NewGuid().ToString("N"));
        File.WriteAllText(file, text);
        return file;
    }
}
