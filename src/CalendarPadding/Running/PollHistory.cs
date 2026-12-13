using CalendarPadding.Planning;

namespace CalendarPadding.Running;

// What earlier polls left for later ones. The service keeps one for its whole life and gives it to each runner it builds.
public sealed class PollHistory
{
    // The tags of the blocks the last poll created.
    public IReadOnlySet<BlockTag> CreatedLastPoll { get; set; } = new HashSet<BlockTag>();

    // The tags of the blocks the last poll created again after the poll before it created them.
    public IReadOnlySet<BlockTag> RecreatedLastPoll { get; set; } = new HashSet<BlockTag>();

    // The number of blocks the last poll left on the work calendar.
    public int BlocksSeenLastPoll { get; set; }

    // The tags of the blocks that are not created again because they went missing after being created twice.
    public HashSet<BlockTag> NotCreatedAgain { get; } = [];

    // The writes Graph rejected that were logged, by action and block.
    public HashSet<string> RejectedWrites { get; } = new(StringComparer.Ordinal);

    // The number of fresh incomplete reads in a row of each calendar.
    public Dictionary<string, int> IncompleteReadsInARow { get; } = new(StringComparer.Ordinal);
}
