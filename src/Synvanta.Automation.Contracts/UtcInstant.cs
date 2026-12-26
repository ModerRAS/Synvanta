using System.Globalization;

namespace Synvanta.Automation.Contracts;

/// <summary>An instant normalized to UTC and microsecond precision.</summary>
public readonly record struct UtcInstant
{
    private const long TicksPerMicrosecond = 10;

    public UtcInstant(DateTimeOffset value)
    {
        var utcTicks = value.UtcDateTime.Ticks;
        utcTicks -= utcTicks % TicksPerMicrosecond;
        Value = new DateTimeOffset(utcTicks, TimeSpan.Zero);
    }

    public DateTimeOffset Value { get; }

    public static UtcInstant FromUtc(DateTime value)
    {
        if (value.Kind != DateTimeKind.Utc)
        {
            throw new ArgumentException("The value must have DateTimeKind.Utc.", nameof(value));
        }

        return new UtcInstant(new DateTimeOffset(value));
    }

    public override string ToString() => Value.ToString("O", CultureInfo.InvariantCulture);
}
