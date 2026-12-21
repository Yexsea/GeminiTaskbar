using GeminiTaskbar.Services;
using Xunit;

namespace GeminiTaskbar.Tests;

public sealed class PromptHistoryServiceTests
{
    [Fact]
    public void PromptHistory_NavigatesUpAndDownWhilePreservingDraft()
    {
        var history = new PromptHistoryService(maxEntries: 5);
        history.Add("İlk soru");
        history.Add("İkinci soru");
        history.Add("İkinci soru"); // consecutive duplicate ignored

        Assert.Equal(2, history.Count);

        Assert.True(history.TryNavigatePrevious("yarım taslak", out string p1));
        Assert.Equal("İkinci soru", p1);

        Assert.True(history.TryNavigatePrevious(p1, out string p2));
        Assert.Equal("İlk soru", p2);

        // At oldest item -> cannot go further back
        Assert.False(history.TryNavigatePrevious(p2, out _));

        // Navigate forward back to newest, then back to saved draft
        Assert.True(history.TryNavigateNext(p2, out string n1));
        Assert.Equal("İkinci soru", n1);

        Assert.True(history.TryNavigateNext(n1, out string draft));
        Assert.Equal("yarım taslak", draft);

        // Past draft -> nothing further
        Assert.False(history.TryNavigateNext(draft, out _));
    }

    [Fact]
    public void PromptHistory_EvictsOldestEntriesBeyondCapacity()
    {
        var history = new PromptHistoryService(maxEntries: 2);
        history.Add("A");
        history.Add("B");
        history.Add("C");

        Assert.Equal(2, history.Count);
        Assert.True(history.TryNavigatePrevious("", out string first));
        Assert.Equal("C", first);
        Assert.True(history.TryNavigatePrevious(first, out string second));
        Assert.Equal("B", second);
        Assert.False(history.TryNavigatePrevious(second, out _));
    }
}
