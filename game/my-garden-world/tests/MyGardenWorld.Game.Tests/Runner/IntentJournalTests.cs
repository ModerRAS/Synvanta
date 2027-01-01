using MyGardenWorld.Host;
using Xunit;

namespace MyGardenWorld.Game.Tests.Runner;

public sealed class IntentJournalTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "mgw-intent-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        if (Directory.Exists(_directory)) Directory.Delete(_directory, recursive: true);
    }

    [Fact]
    public void AppendUpdateAndUnknownCountRoundTrip()
    {
        var journal = new IntentJournal(_directory);
        journal.Append(new WriteIntent("i-1", "p1", "gs.shop.buy", IntentState.Prepared, "fp1"));
        journal.Append(new WriteIntent("i-2", "p1", "gs.shop.buy", IntentState.Unknown, "fp2"));
        journal.Append(new WriteIntent("i-3", "p2", "gs.shop.buy", IntentState.Unknown, "fp3"));
        Assert.Equal(1, journal.CountUnknown("p1"));
        Assert.Equal(1, journal.CountUnknown("p2"));
        journal.UpdateState("i-2", IntentState.Confirmed);
        Assert.Equal(0, journal.CountUnknown("p1"));
        var reloaded = new IntentJournal(_directory);
        Assert.Equal(3, reloaded.Load().Count);
        Assert.Equal(IntentState.Confirmed, reloaded.Load()[1].State);
    }

    [Fact]
    public void MalformedJournalThrows()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "intents.json"), "{ not json");
        Assert.Throws<InvalidDataException>(() => new IntentJournal(_directory).Load());
    }

    [Fact]
    public void MissingJournalReadsEmpty()
    {
        Assert.Empty(new IntentJournal(_directory).Load());
    }

    [Fact]
    public void LoadRejectsNumericState()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "intents.json"), "[{\"id\":\"i-1\",\"profileId\":\"p1\",\"iface\":\"gs.shop.buy\",\"state\":\"1\"}]");
        Assert.Throws<InvalidDataException>(() => new IntentJournal(_directory).Load());
    }

    [Fact]
    public void LoadRejectsDuplicateIds()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "intents.json"), "[{\"id\":\"i-1\",\"profileId\":\"p1\",\"iface\":\"gs.shop.buy\",\"state\":\"Prepared\"},{\"id\":\"i-1\",\"profileId\":\"p1\",\"iface\":\"gs.shop.buy\",\"state\":\"Sent\"}]");
        Assert.Throws<InvalidDataException>(() => new IntentJournal(_directory).Load());
    }

    [Fact]
    public void LoadRejectsEmptyFieldsAndUnknownKeys()
    {
        Directory.CreateDirectory(_directory);
        File.WriteAllText(Path.Combine(_directory, "intents.json"), "[{\"id\":\"\",\"profileId\":\"p1\",\"iface\":\"gs.shop.buy\",\"state\":\"Prepared\"}]");
        Assert.Throws<InvalidDataException>(() => new IntentJournal(_directory).Load());
        File.WriteAllText(Path.Combine(_directory, "intents.json"), "[{\"id\":\"i-1\",\"profileId\":\"p1\",\"iface\":\"gs.shop.buy\",\"state\":\"Prepared\",\"extra\":1}]");
        Assert.Throws<InvalidDataException>(() => new IntentJournal(_directory).Load());
    }

    [Fact]
    public void AppendRejectsDuplicateIdAndEmptyFields()
    {
        var journal = new IntentJournal(_directory);
        journal.Append(new WriteIntent("i-1", "p1", "gs.shop.buy", IntentState.Prepared, null));
        Assert.Throws<InvalidDataException>(() => journal.Append(new WriteIntent("i-1", "p1", "gs.shop.buy", IntentState.Sent, null)));
        Assert.Throws<ArgumentException>(() => journal.Append(new WriteIntent("", "p1", "gs.shop.buy", IntentState.Sent, null)));
    }
}
