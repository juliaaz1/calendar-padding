using CalendarPadding.Planning;

namespace CalendarPadding.Tests;

public sealed class BlockTagTests
{
    [Fact]
    public void TryParse_RoundTripsIdContainingPipe()
    {
        var tag = new BlockTag("work", "uid|2026", BlockSide.Mirror);

        Assert.Equal("v1|mirror|work|uid|2026", tag.Format());
        Assert.Equal(tag, BlockTag.TryParse(tag.Format()));
    }

    [Fact]
    public void For_StoresHashOfSourceId()
    {
        var tag = BlockTag.For("home", "uid-1@host.example.com", BlockSide.Mirror);

        Assert.Equal("v1|mirror|home|372dda409bff037e37d74f1b8b49f3d9", tag.Format());
        Assert.DoesNotContain("example.com", tag.Format());
        Assert.Equal(tag, BlockTag.TryParse(tag.Format()));
    }

    [Fact]
    public void For_SameIdSameHash_DifferentIdDifferentHash()
    {
        Assert.Equal(BlockTag.For("work", "a", BlockSide.Before), BlockTag.For("work", "a", BlockSide.Before));
        Assert.NotEqual(BlockTag.HashSourceId("a"), BlockTag.HashSourceId("b"));
        Assert.Equal(32, BlockTag.HashSourceId("a").Length);
    }

    [Fact]
    public void TryParse_RoundTripsDayFullTag()
    {
        var tag = BlockTag.For("work", "2026-12-08|0", BlockSide.DayFull);

        Assert.StartsWith("v1|dayfull|work|", tag.Format());
        Assert.Equal(tag, BlockTag.TryParse(tag.Format()));
    }

    [Fact]
    public void TryParse_RoundTripsKeepFreeTag()
    {
        var tag = BlockTag.For("work", "2026-12-08|0", BlockSide.KeepFree);

        Assert.StartsWith("v1|keepfree|work|", tag.Format());
        Assert.Equal(tag, BlockTag.TryParse(tag.Format()));
    }

    [Fact]
    public void TryParse_UnknownVersion_ReturnsNull()
    {
        Assert.Null(BlockTag.TryParse("v2|before|work|x"));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("v1|sideways|work|x")]
    [InlineData("v1|before|work")]
    [InlineData("v1|before||x")]
    [InlineData("v1|before|work|")]
    public void TryParse_Malformed_ReturnsNull(string? value)
    {
        Assert.Null(BlockTag.TryParse(value));
    }
}
