using Synvanta.Automation.Contracts;

namespace MyGardenWorld.Game.SignIn;

/// <summary>Pure business-day source for sign-in rules. Implementations must not read the operating-system local timezone.</summary>
public interface ISignBusinessCalendar
{
    DateOnly? BusinessDayOf(UtcInstant instant);

    DateOnly? BusinessDayOfUnixMilliseconds(long unixMilliseconds);
}

/// <summary>
/// Fixed UTC offset calendar used only with an explicitly configured offset. The offset is not a verified
/// statement about the game server; production must pass the offset/time authority confirmed by real evidence.
/// </summary>
public sealed class FixedOffsetSignBusinessCalendar : ISignBusinessCalendar
{
    private readonly TimeSpan _offset;

    public FixedOffsetSignBusinessCalendar(TimeSpan offset)
    {
        if (offset < TimeSpan.FromHours(-14) || offset > TimeSpan.FromHours(14))
        {
            throw new ArgumentOutOfRangeException(nameof(offset), "UTC offset must be between -14 and +14 hours.");
        }

        _offset = offset;
    }

    public DateOnly? BusinessDayOf(UtcInstant instant) =>
        DateOnly.FromDateTime(instant.Value.ToOffset(_offset).DateTime);

    public DateOnly? BusinessDayOfUnixMilliseconds(long unixMilliseconds)
    {
        try
        {
            return BusinessDayOf(new UtcInstant(DateTimeOffset.FromUnixTimeMilliseconds(unixMilliseconds)));
        }
        catch (ArgumentOutOfRangeException)
        {
            return null;
        }
    }
}
