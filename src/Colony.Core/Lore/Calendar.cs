namespace Colony.Core.Lore;

/// <summary>A day of the calendar: its year (from 1), season (0 spring .. 3 winter) and day of the season (from 1).</summary>
public readonly record struct CalendarDate(int Year, int Season, int Day);

/// <summary>
/// The calendar (docs/design/culture.md, The calendar): four seasons of <see cref="Balance.SeasonDays"/> days make a
/// year, counted from the world's first day (the 1st of spring, year 1). Every race counts the same days but names the
/// seasons its own way (<see cref="Industry.RaceDef.Seasons"/>: the dwarves' Emerald, Ruby, Amber and Diamond, the
/// aliens' constellations, the kaijin's tides), so a date reads "7th of Ruby". A function of the tick alone: nothing to
/// save. Views pass the viewer's race; a name the sim stores uses the owning colony's.
/// </summary>
public static class Calendar
{
    /// <summary>The seasons by their plain names, spring first (a race without its own).</summary>
    public static readonly string[] PlainSeasons = ["Spring", "Summer", "Autumn", "Winter"];

    /// <summary>Days in a year.</summary>
    public const int YearDays = Balance.SeasonDays * 4;

    /// <summary>The day a tick falls on.</summary>
    public static CalendarDate Of(long tick)
    {
        long day = Math.Max(0, tick) / Balance.Day;
        return new CalendarDate((int)(day / YearDays) + 1, (int)(day / Balance.SeasonDays % 4), (int)(day % Balance.SeasonDays) + 1);
    }

    /// <summary>A race's name for a season (0 spring .. 3 winter); the plain name for an unknown race.</summary>
    public static string Season(int season, int race)
    {
        var races = Industry.Catalog.Races;
        var names = (uint)race < (uint)races.Count ? races[race].Seasons : PlainSeasons;
        return names[season & 3];
    }

    /// <summary>The season a tick falls in, in a race's words.</summary>
    public static string SeasonOf(long tick, int race) => Season(Of(tick).Season, race);

    /// <summary>The day of the season and the season: "7th of Ruby".</summary>
    public static string Date(long tick, int race)
    {
        var d = Of(tick);
        return $"{Ordinal(d.Day)} of {Season(d.Season, race)}";
    }

    /// <summary>The date with its year: "7th of Ruby, year 2".</summary>
    public static string Full(long tick, int race) => $"{Date(tick, race)}, year {Of(tick).Year}";

    /// <summary>A number as an ordinal: 1st, 2nd, 3rd, 4th, 11th, 12th, 13th, 21st.</summary>
    public static string Ordinal(int n)
    {
        int tens = n % 100;
        string suffix = tens is >= 11 and <= 13 ? "th" : (n % 10) switch { 1 => "st", 2 => "nd", 3 => "rd", _ => "th" };
        return $"{n}{suffix}";
    }
}
