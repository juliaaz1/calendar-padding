using CalendarPadding.Planning;
using CalendarPadding.Reconcile;
using NodaTime;

namespace CalendarPadding.Tests;

public sealed class ReconcilerTests
{
    private static readonly Instant Base = Instant.FromUtc(2026, 12, 8, 12, 0);
    private static readonly Interval Scope = new(Base, Base.Plus(Duration.FromDays(30)));

    private static Instant At(int minutes) => Base.Plus(Duration.FromMinutes(minutes));

    private static BlockTag Tag(string id, BlockSide side = BlockSide.Before) => new("work", id, side);

    private static PlannedBlock Planned(string id, int start, int end, string subject = "Travel", BlockSide side = BlockSide.Before) =>
        new(Tag(id, side), At(start), At(end), subject);

    private static ExistingBlock Existing(
        string eventId, string id, int start, int end, string subject = "Travel", BlockSide side = BlockSide.Before,
        ShowAs showAs = ShowAs.Busy) =>
        new(eventId, Tag(id, side), At(start), At(end), subject, showAs);

    [Fact]
    public void Diff_NewBlock_Creates()
    {
        var plan = Reconciler.Diff([Planned("a", 0, 30)], [], Scope);

        Assert.Single(plan.Create);
        Assert.Empty(plan.Update);
        Assert.Empty(plan.Delete);
    }

    [Fact]
    public void Diff_MovedSource_UpdatesInPlace()
    {
        var plan = Reconciler.Diff([Planned("a", 60, 90)], [Existing("e1", "a", 0, 30)], Scope);

        Assert.Empty(plan.Create);
        Assert.Empty(plan.Delete);
        var update = Assert.Single(plan.Update);
        Assert.Equal("e1", update.EventId);
        Assert.Equal(At(60), update.Block.Start);
        Assert.Equal(At(90), update.Block.End);
    }

    [Fact]
    public void Diff_SubjectChanged_Updates()
    {
        var plan = Reconciler.Diff([Planned("a", 0, 30, "Prep")], [Existing("e1", "a", 0, 30, "Travel")], Scope);

        Assert.Empty(plan.Create);
        Assert.Empty(plan.Delete);
        Assert.Equal("Prep", Assert.Single(plan.Update).Block.Subject);
    }

    [Fact]
    public void Diff_Unchanged_DoesNothing()
    {
        var plan = Reconciler.Diff([Planned("a", 0, 30)], [Existing("e1", "a", 0, 30)], Scope);

        Assert.Empty(plan.Create);
        Assert.Empty(plan.Update);
        Assert.Empty(plan.Delete);
    }

    [Fact]
    public void Diff_SourceGone_Deletes()
    {
        var plan = Reconciler.Diff([], [Existing("e1", "a", 0, 30)], Scope);

        Assert.Empty(plan.Create);
        Assert.Empty(plan.Update);
        Assert.Equal(["e1"], plan.Delete);
    }

    [Fact]
    public void Diff_DuplicateTags_KeepsOneDeletesRest()
    {
        var existing = new[]
        {
            Existing("e3", "a", 0, 30),
            Existing("e1", "a", 0, 30),
            Existing("e2", "a", 0, 30)
        };

        var plan = Reconciler.Diff([Planned("a", 0, 30)], existing, Scope);

        Assert.Empty(plan.Create);
        Assert.Empty(plan.Update);
        Assert.Equal(["e2", "e3"], plan.Delete);
    }

    [Theory]
    [InlineData(ShowAs.Free)]
    [InlineData(ShowAs.Tentative)]
    [InlineData(ShowAs.OutOfOffice)]
    public void Diff_BlockNoLongerBusy_Updates(ShowAs showAs)
    {
        var plan = Reconciler.Diff([Planned("a", 0, 30)], [Existing("e1", "a", 0, 30, showAs: showAs)], Scope);

        Assert.Empty(plan.Create);
        Assert.Empty(plan.Delete);
        Assert.Equal("e1", Assert.Single(plan.Update).EventId);
    }

    [Fact]
    public void Diff_BlockShowAsUnknown_Unchanged()
    {
        var plan = Reconciler.Diff([Planned("a", 0, 30)], [Existing("e1", "a", 0, 30, showAs: ShowAs.Unknown)], Scope);

        Assert.Empty(plan.Create);
        Assert.Empty(plan.Update);
        Assert.Empty(plan.Delete);
    }

    [Fact]
    public void Diff_DuplicateTagsWithChange_UpdatesLowestId()
    {
        var existing = new[] { Existing("e2", "a", 0, 30), Existing("e1", "a", 0, 30) };

        var plan = Reconciler.Diff([Planned("a", 10, 40)], existing, Scope);

        Assert.Equal("e1", Assert.Single(plan.Update).EventId);
        Assert.Equal(["e2"], plan.Delete);
    }

    [Fact]
    public void Diff_BlocksOutsideScope_Untouched()
    {
        var past = Existing("old", "gone", -120, -60);
        var pastPlanned = Planned("pastPlanned", -120, -60);
        var future = Existing("far", "far", 60 * 24 * 40, 60 * 24 * 40 + 30);

        var plan = Reconciler.Diff([pastPlanned], [past, future], Scope);

        Assert.Empty(plan.Create);
        Assert.Empty(plan.Update);
        Assert.Empty(plan.Delete);
    }

    [Fact]
    public void Diff_BlockTouchingScopeEdge_IsOutOfScope()
    {
        var plan = Reconciler.Diff([], [Existing("e1", "a", -30, 0)], Scope);

        Assert.Empty(plan.Delete);
    }

    [Fact]
    public void Diff_BlockOverlappingScopeStart_IsInScope()
    {
        var plan = Reconciler.Diff([], [Existing("e1", "a", -30, 1)], Scope);

        Assert.Equal(["e1"], plan.Delete);
    }

    [Fact]
    public void Diff_SameSourceDifferentSide_AreSeparateTags()
    {
        var plan = Reconciler.Diff(
            [Planned("a", 0, 30, side: BlockSide.Before), Planned("a", 60, 90, side: BlockSide.After)],
            [Existing("e1", "a", 0, 30, side: BlockSide.Before)],
            Scope);

        var created = Assert.Single(plan.Create);
        Assert.Equal(BlockSide.After, created.Tag.Side);
        Assert.Empty(plan.Update);
        Assert.Empty(plan.Delete);
    }

    [Fact]
    public void Diff_OnlyDeletesIdsItWasGiven()
    {
        var existing = new[]
        {
            Existing("e1", "a", 0, 30),
            Existing("e2", "a", 0, 30),
            Existing("e3", "b", 0, 30),
            Existing("e4", "c", 0, 30)
        };

        var plan = Reconciler.Diff([Planned("a", 5, 35), Planned("d", 0, 30)], existing, Scope);

        var given = existing.Select(e => e.EventId).ToHashSet();
        Assert.All(plan.Delete, id => Assert.Contains(id, given));
        Assert.All(plan.Update, u => Assert.Contains(u.EventId, given));
        Assert.Equal(["e2", "e3", "e4"], plan.Delete);
    }

    [Fact]
    public void Diff_Results_AreOrdered()
    {
        var plan = Reconciler.Diff(
            [Planned("z", 0, 30), Planned("b", 60, 90), Planned("a", 0, 30)],
            [],
            Scope);

        Assert.Equal(["a", "z", "b"], plan.Create.Select(b => b.Tag.SourceIdHash));
    }

    private static readonly Instant StartOfToday = Base.Minus(Duration.FromHours(12));

    [Fact]
    public void Diff_EarlierTodayBlockWithItsSourceGone_IsDeleted()
    {
        var plan = Reconciler.Diff([], [Existing("e1", "a", -60, -30)], Scope, StartOfToday, _ => true);

        Assert.Equal(["e1"], plan.Delete);
    }

    [Theory]
    [InlineData(-60, -30, false, BlockSide.Before)]
    [InlineData(-60 * 13, -60 * 12 - 30, true, BlockSide.Before)]
    [InlineData(-60, -30, true, BlockSide.DayFull)]
    [InlineData(-60, -30, true, BlockSide.KeepFree)]
    public void Diff_OtherPastBlocks_AreKept(int start, int end, bool gone, BlockSide side)
    {
        var plan = Reconciler.Diff([], [Existing("e1", "a", start, end, side: side)], Scope, StartOfToday, _ => gone);

        Assert.Empty(plan.Delete);
    }

    [Fact]
    public void Diff_EarlierTodayBlockWhoseTagIsToBeCreated_IsLeftToMove()
    {
        var plan = Reconciler.Diff([Planned("a", 60, 90)], [Existing("e1", "a", -60, -30)], Scope, StartOfToday, _ => true);

        Assert.Empty(plan.Delete);
        Assert.Single(plan.Create);
    }

    [Fact]
    public void MoveInstead_MovesTheNewestAndDeletesTheOtherCopies()
    {
        var plan = Reconciler.Diff([Planned("a", 60, 90), Planned("b", 120, 150)], [], Scope);
        var candidates = new[] { Existing("old", "a", -60 * 48, -60 * 48 + 30), Existing("new", "a", -60, -30), Existing("x", "c", -60, -30) };

        var moved = Reconciler.MoveInstead(plan, candidates, new HashSet<BlockTag>());

        Assert.Equal(["b"], moved.Create.Select(c => c.Tag.SourceIdHash));
        var update = Assert.Single(moved.Update);
        Assert.Equal("new", update.EventId);
        Assert.Equal(At(60), update.Block.Start);
        Assert.Equal(["old"], moved.Delete);
    }

    [Fact]
    public void MoveInstead_TagAlsoPlannedOutsideScope_IsCreated()
    {
        var plan = Reconciler.Diff([Planned("a", 60, 90)], [], Scope);

        var moved = Reconciler.MoveInstead(plan, [Existing("old", "a", -60, -30)], new HashSet<BlockTag> { Tag("a") });

        Assert.Single(moved.Create);
        Assert.Empty(moved.Update);
        Assert.Empty(moved.Delete);
    }

    [Fact]
    public void MoveInstead_DayFullAndKeepFree_AreCreated()
    {
        var plan = Reconciler.Diff([Planned("a", 60, 90, side: BlockSide.DayFull), Planned("k", 60, 90, side: BlockSide.KeepFree)], [], Scope);

        var moved = Reconciler.MoveInstead(
            plan,
            [Existing("d", "a", -60, -30, side: BlockSide.DayFull), Existing("k1", "k", -60, -30, side: BlockSide.KeepFree)],
            new HashSet<BlockTag>());

        Assert.Equal(2, moved.Create.Count);
        Assert.Empty(moved.Update);
    }
}
