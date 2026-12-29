using Colony.Core.Industry;
using Colony.Core.Lore;

namespace Colony.Core.Tests;

/// <summary>The races' voices for news (data/voice.json, <see cref="Voice"/>).</summary>
public class VoiceTests
{
    [Fact]
    public void EveryLine_FillsAllItsPlaceholders_ForEveryRace()
    {
        foreach (var key in Voice.Keys)
        {
            var args = Voice.ArgsOf(key).Select(a => (a, "X")).ToArray();
            for (int race = -1; race < Catalog.Races.Count; race++)
                for (int salt = 0; salt < 40; salt++)
                {
                    string line = Voice.Line(key, race, 1000 + salt, salt, args);
                    Assert.DoesNotContain("{", line);
                    Assert.False(string.IsNullOrWhiteSpace(line), key);
                    Assert.True(char.IsUpper(line[0]) || !char.IsLetter(line[0]), $"{key}: \"{line}\" starts lower-case");
                }
        }
    }

    [Fact]
    public void ThePick_DependsOnlyOnTickSaltAndRace()
    {
        foreach (var key in Voice.Keys)
        {
            var args = Voice.ArgsOf(key).Select(a => (a, "X")).ToArray();
            Assert.Equal(Voice.Line(key, 0, 77, 5, args), Voice.Line(key, 0, 77, 5, args));
        }
        // Several ways of saying the news that comes every day.
        var seen = Enumerable.Range(0, 60).Select(t => Voice.Line("folk_arrive", 0, t, 3, ("folk", "5 homunculi"))).Distinct().Count();
        Assert.True(seen >= 3, $"{seen} ways of saying folk arrive");
    }

    [Fact]
    public void EachRace_HasItsOwnVoice()
    {
        var dwarves = Voice.LinesOf("starved_leave", 0);
        for (int race = 1; race < Catalog.Races.Count; race++)
            Assert.Empty(dwarves.Intersect(Voice.LinesOf("starved_leave", race)));
    }

    [Fact]
    public void TheLetterTitles_StillFindWhatTheyLookFor()
    {
        // The game titles a raid letter "Beasts on the scent" by the word (game/scripts/ui/Alerts.cs).
        for (int race = 0; race < Catalog.Races.Count; race++)
            Assert.All(Voice.LinesOf("beasts_scent", race), l => Assert.Contains("scent", l));
        // and no other raid is mistaken for it
        foreach (var key in new[] { "beasts_coming", "beasts_fall_on" })
            for (int race = 0; race < Catalog.Races.Count; race++)
                Assert.All(Voice.LinesOf(key, race), l => Assert.DoesNotContain("scent", l));
    }
}
