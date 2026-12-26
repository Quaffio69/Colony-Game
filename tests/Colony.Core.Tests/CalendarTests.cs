using Colony.Core.Industry;
using Colony.Core.Lore;

namespace Colony.Core.Tests;

/// <summary>The calendar (<see cref="Calendar"/>, docs/design/culture.md): four seasons a year, named per race.</summary>
public class CalendarTests
{
    private static long DayTick(int day) => (long)(day - 1) * Balance.Day; // day counted from 1

    [Fact]
    public void Days_fall_into_seasons_and_years()
    {
        Assert.Equal(new CalendarDate(1, 0, 1), Calendar.Of(0));
        Assert.Equal(new CalendarDate(1, 0, 1), Calendar.Of(Balance.Day - 1));
        Assert.Equal(new CalendarDate(1, 0, Balance.SeasonDays), Calendar.Of(DayTick(Balance.SeasonDays)));
        Assert.Equal(new CalendarDate(1, 1, 1), Calendar.Of(DayTick(Balance.SeasonDays + 1)));
        Assert.Equal(new CalendarDate(1, 3, Balance.SeasonDays), Calendar.Of(DayTick(Calendar.YearDays)));
        Assert.Equal(new CalendarDate(2, 0, 1), Calendar.Of(DayTick(Calendar.YearDays + 1)));
    }

    [Fact]
    public void Each_race_names_four_distinct_seasons_its_own_way()
    {
        var seen = new HashSet<string>();
        for (int r = 0; r < Catalog.Races.Count; r++)
        {
            var names = Catalog.Races[r].Seasons;
            Assert.Equal(4, names.Length);
            Assert.Equal(4, names.Distinct().Count());
            Assert.All(names, n => Assert.True(seen.Add(n), $"{n} is named by two races"));
        }
        int dwarves = Catalog.Races.First(r => r.Id == "dwarves").Index;
        Assert.Equal("Ruby", Calendar.Season(1, dwarves));
        Assert.Equal("Spring", Calendar.Season(0, -1)); // no race: the plain names
    }

    [Fact]
    public void Dates_read_as_the_day_of_the_season()
    {
        int dwarves = Catalog.Races.First(r => r.Id == "dwarves").Index;
        Assert.Equal("1st of Emerald", Calendar.Date(0, dwarves));
        Assert.Equal($"{Calendar.Ordinal(Balance.SeasonDays)} of Ruby, year 2",
            Calendar.Full(DayTick(Calendar.YearDays + 2 * Balance.SeasonDays), dwarves));
        Assert.Equal(["1st", "2nd", "3rd", "4th", "11th", "12th", "13th", "21st", "22nd", "101st", "111th"],
            new[] { 1, 2, 3, 4, 11, 12, 13, 21, 22, 101, 111 }.Select(Calendar.Ordinal));
    }
}
