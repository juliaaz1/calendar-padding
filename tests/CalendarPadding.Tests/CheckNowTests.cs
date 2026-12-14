using CalendarPadding.Running;

namespace CalendarPadding.Tests;

public sealed class CheckNowTests
{
    [Fact]
    public void Request_WhenIdle_CompletesRequested()
    {
        var checkNow = new CheckNow();

        Assert.True(checkNow.Request());
        Assert.True(checkNow.Requested.IsCompleted);
    }

    [Fact]
    public void Request_WhileChecking_IsIgnoredAndDoesNotWakeTheNextWait()
    {
        var checkNow = new CheckNow();
        checkNow.BeginCheck();

        Assert.False(checkNow.Request());
        checkNow.EndCheck();

        Assert.False(checkNow.Requested.IsCompleted);
    }

    [Fact]
    public void BeginCheck_AfterARequest_StartsAFreshRequest()
    {
        var checkNow = new CheckNow();
        checkNow.Request();

        checkNow.BeginCheck();

        Assert.False(checkNow.Requested.IsCompleted);
    }

    [Fact]
    public void EndCheck_RaisesCheckEnded()
    {
        var checkNow = new CheckNow();
        var raised = 0;
        var checkingInside = true;
        checkNow.CheckEnded += () =>
        {
            raised++;
            checkingInside = checkNow.IsChecking;
        };
        checkNow.BeginCheck();

        checkNow.EndCheck();

        Assert.Equal(1, raised);
        Assert.False(checkingInside);
    }
}
