using Microsoft.Extensions.Logging;
using Respawn.Games.Infrastructure.Images;
using Respawn.Testing;
using static Respawn.Games.Tests.Support.Fixtures;

namespace Respawn.Games.Tests;

/// <summary>The store of the kept images on its own, on a directory of its own for each test: what it
/// refuses to name, and how it says that it cannot write or read. No app, no database.</summary>
public sealed class FileImageStoreTests : IDisposable
{
    private const string Unwritable = "covers cannot be written to the data directory";

    private const string WritableAgain = "covers are written to the data directory again";

    private const string Unreadable = "a kept image cannot be read";

    private readonly string _data = Directory.CreateTempSubdirectory("respawn-data-").FullName;

    private readonly LogCollector _logs = new();

    private readonly LoggerFactory _loggers;

    private readonly FileImageStore _store;

    public FileImageStoreTests()
    {
        _loggers = new LoggerFactory([_logs]);
        _store = new FileImageStore(_data, _loggers.CreateLogger<FileImageStore>());
        _store.Prepare();
    }

    public void Dispose()
    {
        _loggers.Dispose();
        Directory.Delete(_data, recursive: true);
    }

    [Fact]
    public async Task The_folder_writes_go_through_is_no_kind_of_image()
    {
        // An image of a kind is written where its name says, and read back.
        var cover = new ImageName("cover", "steam", "620-0123456789abcdef", "image/jpeg");
        Assert.True(await _store.WriteAsync(cover, Jpeg, TestContext.Current.CancellationToken));
        Assert.Equal(Jpeg, await BytesAsync(cover));

        // The same name with the kind `tmp` would be a file among the writes under way: never written,
        // never read, never deleted, even when a file is there.
        var tmp = cover with { Kind = "tmp" };
        Assert.False(await _store.WriteAsync(tmp, Jpeg, TestContext.Current.CancellationToken));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(_data, "images", "tmp")));
        var there = Directory.CreateDirectory(Path.Combine(_data, "images", "tmp", "steam")).FullName;
        await File.WriteAllBytesAsync(Path.Combine(there, "620-0123456789abcdef.jpg"), Jpeg, TestContext.Current.CancellationToken);
        Assert.Null(await _store.OpenAsync(tmp, TestContext.Current.CancellationToken));
        _store.Delete(tmp);
        Assert.True(File.Exists(Path.Combine(there, "620-0123456789abcdef.jpg")));
    }

    [Fact]
    public async Task A_write_that_fails_is_said_once_and_said_over_when_one_succeeds()
    {
        var cover = new ImageName("cover", "steam", "620-0123456789abcdef", "image/jpeg");
        var other = cover with { Key = "400-0123456789abcdef" };

        // A file where the kind's folder goes: no image of that kind can be written.
        var blocking = Path.Combine(_data, "images", "cover");
        await File.WriteAllBytesAsync(blocking, [0], TestContext.Current.CancellationToken);

        // Said once, however many covers are asked for meanwhile, and nothing of the writes is left.
        Assert.False(await _store.WriteAsync(cover, Jpeg, TestContext.Current.CancellationToken));
        Assert.False(await _store.WriteAsync(other, Jpeg, TestContext.Current.CancellationToken));
        Assert.False(await _store.WriteAsync(cover, Jpeg, TestContext.Current.CancellationToken));
        Assert.Equal((1, 0), (_logs.Count(Unwritable), _logs.Count(WritableAgain)));
        Assert.Empty(Directory.EnumerateFileSystemEntries(Path.Combine(_data, "images", "tmp")));

        // Writable again: said once too, at the first write that succeeds.
        File.Delete(blocking);
        Assert.True(await _store.WriteAsync(cover, Jpeg, TestContext.Current.CancellationToken));
        Assert.True(await _store.WriteAsync(other, Jpeg, TestContext.Current.CancellationToken));
        Assert.Equal((1, 1), (_logs.Count(Unwritable), _logs.Count(WritableAgain)));
        Assert.Equal(Jpeg, await BytesAsync(other));

        // A trouble that comes back is said again.
        await File.WriteAllBytesAsync(Path.Combine(_data, "images", "hero"), [0], TestContext.Current.CancellationToken);
        Assert.False(await _store.WriteAsync(cover with { Kind = "hero" }, Jpeg, TestContext.Current.CancellationToken));
        Assert.Equal((2, 1), (_logs.Count(Unwritable), _logs.Count(WritableAgain)));
    }

    [Fact]
    public async Task A_kept_file_that_cannot_be_read_is_said_once_and_written_over()
    {
        var cover = new ImageName("cover", "steam", "620-0123456789abcdef", "image/jpeg");
        var other = cover with { Key = "400-0123456789abcdef" };
        Assert.True(await _store.WriteAsync(cover, Jpeg, TestContext.Current.CancellationToken));
        Assert.True(await _store.WriteAsync(other, Jpeg, TestContext.Current.CancellationToken));

        // Both files held by another, as files of another owner would be: neither can be read, which
        // is said once, however many images and requests meet it.
        using var held = Hold(cover);
        using var heldOther = Hold(other);
        Assert.Null(await _store.OpenAsync(cover, TestContext.Current.CancellationToken));
        Assert.Null(await _store.OpenAsync(other, TestContext.Current.CancellationToken));
        Assert.Null(await _store.OpenAsync(cover, TestContext.Current.CancellationToken));
        Assert.Equal(1, _logs.Count(Unreadable));

        // Fetched again, the image is written over the file it could not read, and read from then on.
        Assert.True(await _store.WriteAsync(cover, Jpeg, TestContext.Current.CancellationToken));
        Assert.Equal(Jpeg, await BytesAsync(cover));
        Assert.Equal(1, _logs.Count(Unreadable));
    }

    [Fact]
    public async Task A_kept_file_cut_short_is_written_again()
    {
        var cover = new ImageName("cover", "steam", "620-0123456789abcdef", "image/jpeg");
        Assert.True(await _store.WriteAsync(cover, Jpeg, TestContext.Current.CancellationToken));
        await File.WriteAllBytesAsync(Path.Combine(_data, "images", "cover", "steam", "620-0123456789abcdef.jpg"), Jpeg[..^1], TestContext.Current.CancellationToken);

        Assert.True(await _store.WriteAsync(cover, Jpeg, TestContext.Current.CancellationToken));

        Assert.Equal(Jpeg, await BytesAsync(cover));
    }

    [Fact]
    public async Task A_kept_file_that_cannot_be_read_and_is_removed_does_not_hide_the_next_one()
    {
        var cover = new ImageName("cover", "steam", "620-0123456789abcdef", "image/jpeg");
        var other = cover with { Key = "400-0123456789abcdef" };
        Assert.True(await _store.WriteAsync(cover, Jpeg, TestContext.Current.CancellationToken));
        Assert.True(await _store.WriteAsync(other, Jpeg, TestContext.Current.CancellationToken));

        // One unreadable file, said, then removed with its game and never fetched again.
        using (Hold(cover))
        {
            Assert.Null(await _store.OpenAsync(cover, TestContext.Current.CancellationToken));
            _store.Delete(cover);
        }

        // An unreadable file found later is said in its turn.
        using var held = Hold(other);
        Assert.Null(await _store.OpenAsync(other, TestContext.Current.CancellationToken));
        Assert.Equal(2, _logs.Count(Unreadable));
    }

    /// <summary>A kept file opened by another that shares it with nobody, until disposed.</summary>
    private FileStream Hold(ImageName image) =>
        new(Path.Combine(_data, "images", image.Kind, image.Source, $"{image.Key}.jpg"), FileMode.Open, FileAccess.Read, FileShare.None);

    private async Task<byte[]?> BytesAsync(ImageName image)
    {
        await using var stream = await _store.OpenAsync(image, default);
        if (stream is null)
        {
            return null;
        }

        using var copy = new MemoryStream();
        await stream.CopyToAsync(copy);
        return copy.ToArray();
    }
}
