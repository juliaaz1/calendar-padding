using CalendarPadding.Window;

namespace CalendarPadding.Tests;

public sealed class WindowIconTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pad-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_dir))
        {
            Directory.Delete(_dir, recursive: true);
        }
    }

    [Fact]
    public void Write_EmbeddedIcon_WritesItToTheTempFolder()
    {
        var error = new StringWriter();

        var path = WindowIcon.Write(typeof(WindowIcon).Assembly, _dir, error);

        Assert.NotNull(path);
        Assert.StartsWith(_dir, path);
        Assert.Equal(_dir, Path.GetDirectoryName(path));
        Assert.True(new FileInfo(path).Length > 1000);
        Assert.Equal(string.Empty, error.ToString());
    }

    [Fact]
    public void Create_MakesAFolderPerCallAndDisposeDeletesIt()
    {
        var error = new StringWriter();

        var first = WindowIcon.Create(typeof(WindowIcon).Assembly, error);
        var second = WindowIcon.Create(typeof(WindowIcon).Assembly, error);

        Assert.NotNull(first);
        Assert.NotNull(second);
        Assert.NotEqual(first.Folder, second.Folder);
        Assert.StartsWith(Path.Combine(Path.GetTempPath(), "calendar-padding-"), first.Folder);
        Assert.True(File.Exists(first.Path));
        Assert.Equal(first.Folder, Path.GetDirectoryName(first.Path));
        first.Dispose();
        second.Dispose();
        Assert.False(Directory.Exists(first.Folder));
        Assert.False(Directory.Exists(second.Folder));
        Assert.Equal(string.Empty, error.ToString());
    }

    [Fact]
    public void Dispose_FolderCannotBeDeleted_WritesWhyAndDoesNotThrow()
    {
        var error = new StringWriter();
        var file = WindowIcon.Create(typeof(WindowIcon).Assembly, error)!;
        Directory.Delete(file.Folder, recursive: true);

        file.Dispose();

        Assert.Contains("could not be deleted", error.ToString());
    }

    [Fact]
    public void Write_CalledTwice_ReplacesTheFile()
    {
        var first = WindowIcon.Write(typeof(WindowIcon).Assembly, _dir, new StringWriter());
        var second = WindowIcon.Write(typeof(WindowIcon).Assembly, _dir, new StringWriter());

        Assert.NotNull(second);
        Assert.Equal(first, second);
    }

    [Fact]
    public void Write_FolderCannotBeCreated_ReturnsNullAndSaysWhy()
    {
        Directory.CreateDirectory(_dir);
        var blocker = Path.Combine(_dir, "file");
        File.WriteAllText(blocker, "x");
        var error = new StringWriter();

        var path = WindowIcon.Write(typeof(WindowIcon).Assembly, blocker, error);

        Assert.Null(path);
        Assert.Contains("could not be written", error.ToString());
    }
}
