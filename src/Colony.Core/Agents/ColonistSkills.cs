using Colony.Core.Orders;

namespace Colony.Core.Agents;

/// <summary>
/// Skills (<c>docs/design/skills.md</c>): experience in each skill of <see cref="SkillBook"/>, learned only by doing the
/// real thing. A day's practice of one skill teaches less and less past <see cref="Balance.SkillDailySoft"/>; each colonist
/// has two skills it is gifted at (learns half again as fast) and one it is slow at (half as fast), from its id. Founders
/// and arrivals roll what they know on their first tick (their learning, the work they like, their gifts; a people's
/// champions are fighters); the born start from nothing.
/// </summary>
public sealed partial class Colonist
{
    /// <summary>Experience per skill (null until rolled on its first tick).</summary>
    private float[]? _xp;
    /// <summary>Raw experience gained today per skill (what <see cref="Balance.SkillDailySoft"/> measures), and the day.</summary>
    private float[]? _xpToday;
    private int _skillDay = -1;

    public bool HasSkills => _xp is not null;
    public int SkillLevel(int skill) => _xp is null || (uint)skill >= (uint)_xp.Length ? 0 : SkillBook.LevelOf(_xp[skill]);
    public float SkillXp(int skill) => _xp is null || (uint)skill >= (uint)_xp.Length ? 0 : _xp[skill];
    /// <summary>Raw experience it gained in a skill today (the day's practice that wears thin).</summary>
    public float SkillToday(int skill) => _xpToday is null || (uint)skill >= (uint)_xpToday.Length ? 0 : _xpToday[skill];

    /// <summary>How fast it learns a skill: 1.5 gifted, 0.5 slow, else 1 (two gifts and one slowness, from its id).</summary>
    public float Aptitude(int skill)
    {
        var (a, b, slow) = Gifts();
        return skill == a || skill == b ? 1.5f : skill == slow ? 0.5f : 1f;
    }

    private (int A, int B, int Slow) Gifts()
    {
        int n = SkillBook.Count;
        int a = (int)(Procedural.Noise.Hash(Id, 1, 0x5C1, 77) * n) % n;
        int b = (a + 1 + (int)(Procedural.Noise.Hash(Id, 2, 0x5C1, 77) * (n - 1))) % n;
        int slow = a;
        for (int k = 3; slow == a || slow == b; k++) slow = (int)(Procedural.Noise.Hash(Id, k, 0x5C1, 77) * n) % n;
        return (a, b, slow);
    }

    /// <summary>
    /// What a founder or arrival knows on joining: a little of most things, more of the work it likes (its labour's
    /// skills), its gifts and, learned, its crafts; a people's champion is a fighter. Children born here start at nothing
    /// (<see cref="StartSkillsBlank"/>).
    /// </summary>
    private void RollSkills(ColonySim sim)
    {
        int n = SkillBook.Count;
        _xp = new float[n];
        _xpToday = new float[n];
        for (int s = 0; s < n; s++) _xp[s] = StartXp(sim, s);
    }

    /// <summary>What it knows of one skill on joining (see <see cref="RollSkills"/>; also a skill added since its save).</summary>
    private float StartXp(ColonySim sim, int s)
    {
        bool civ = (uint)Faction < (uint)sim.Factions.Count && sim.Factions[Faction].IsCiv;
        var (a, b, _) = Gifts();
        float h = Procedural.Noise.Hash(Id, s, 0x5C2, 91);
        int level = (int)(h * h * 4); // mostly 0-1, now and then 2-3
        string group = SkillBook.Def(s).Group;
        bool liked = PreferredWork switch
        {
            Labor.Designations => group == "labour",
            Labor.Industry => group is "crafts" or "learning",
            _ => group is "care" or "social",
        };
        if (liked) level += 1 + (int)(Procedural.Noise.Hash(Id, s, 0x5C3, 91) * 4);
        if (s == a || s == b) level += 2;
        if (group is "crafts" or "learning") level += Education;
        if (civ && s == SkillBook.Melee) level += 2 + Education;
        if (civ && s == SkillBook.Archery) level += 1 + Education;
        if (IsLevy && s == SkillBook.Melee) level += 2;
        if (Lore.Inn.Performs(this) && s == Lore.Inn.SkillOf(Lore.Inn.ArtOf(Id))) level += Lore.Inn.GiftOf(Id) / 15; // a born performer has played before
        return SkillBook.XpFor(Math.Min(level, 12)) + h * 20f;
    }

    /// <summary>A child born in the colony knows nothing yet.</summary>
    /// <summary>Tests and dev: sets a skill's experience outright.</summary>
    internal void SetSkillXp(int skill, float xp)
    {
        if (_xp is null) StartSkillsBlank();
        _xp![skill] = xp;
    }

    internal void StartSkillsBlank()
    {
        _xp = new float[SkillBook.Count];
        _xpToday = new float[SkillBook.Count];
    }

    /// <summary>
    /// Learns from doing: <paramref name="amount"/> experience, times its aptitude and learning (a learned champion learns
    /// faster), thinned by what it already practised today (no grinding a skill in a day). Practice capped at
    /// <paramref name="cap"/> (a sparring ring teaches only the basics) teaches nothing past it. A level worth telling of
    /// (10, 15, 20) is announced.
    /// </summary>
    internal void Learn(ColonySim sim, int skill, float amount, int cap = SkillBook.MaxLevel)
    {
        if (skill < 0 || amount <= 0 || IsMachine) return;
        if (_xp is null) RollSkills(sim);
        int day = (int)(sim.Tick / Balance.Day);
        if (day != _skillDay)
        {
            Array.Clear(_xpToday!);
            _skillDay = day;
        }
        int before = SkillBook.LevelOf(_xp![skill]);
        if (before >= cap) return;
        float gain = amount * Aptitude(skill) * (1f + 0.1f * Education) / (1f + _xpToday![skill] / Balance.SkillDailySoft);
        _xpToday[skill] += amount;
        _xp[skill] = Math.Min(_xp[skill] + gain, SkillBook.XpFor(Math.Min(cap, SkillBook.MaxLevel)));
        int after = SkillBook.LevelOf(_xp[skill]);
        if (after > before && after is 10 or 15 or 20 && !IsFolk && !IsCaptive && (uint)Faction < (uint)sim.Factions.Count)
        {
            string skillName = SkillBook.Def(skill).NameIn(sim.Factions[Faction].Race).ToLowerInvariant();
            string rank = after switch { 10 => "proficient", 15 => "a master", _ => "a legend" };
            sim.Announce($"{Name} is now {rank} at {skillName}.", this, EventKind.Good);
        }
    }

    /// <summary>Whether the plant it went to gather grows in a field (farming) rather than wild (foraging); set when it
    /// takes the job, a cache cleared by Settle.</summary>
    private bool _onFarm;

    /// <summary>The skill the work in hand trains and is sped by (-1: none: hauling, eating, sleeping...).</summary>
    private int TaskSkill() => Task switch
    {
        ColonistTask.Designation => _jobKind switch
        {
            DesignationKind.Chop => SkillBook.Woodcutting,
            DesignationKind.Sow => SkillBook.Farming,
            DesignationKind.Engrave => SkillBook.Artistry,
            DesignationKind.Gather => _onFarm ? SkillBook.Farming : SkillBook.Foraging,
            _ => SkillBook.Mining,
        },
        ColonistTask.Build => _build.Site is { Kind: Orders.StructureKind.Statue } ? SkillBook.Artistry // a statue is carved
            : _build.Site is { Kind: Orders.StructureKind.Console or Orders.StructureKind.Trap } ? SkillBook.Engineering // a mechanism of gears
            : SkillBook.Construction,
        ColonistTask.CraftWork => SkillBook.ForRecipe(_craft.Batch.Recipe).Skill,
        ColonistTask.Tend => SkillBook.Medicine,
        ColonistTask.Rite => SkillBook.Alchemy,
        ColonistTask.Move => SkillBook.Construction, // taking a piece down and setting it up again
        ColonistTask.Dowse => SkillBook.Dowsing,
        ColonistTask.Operate => SkillBook.Engineering, // working a console of gears
        ColonistTask.Interview => SkillBook.Interviewing,
        ColonistTask.Study => SkillBook.Scholarship,
        ColonistTask.Compose => _worksForm switch { Lore.WorkForm.Song => SkillBook.Poetry, Lore.WorkForm.Tome => SkillBook.Scholarship, _ => SkillBook.Artistry },
        _ => -1,
    };

    /// <summary>How its skill at the work in hand sets the pace (1 for work with no skill).</summary>
    private float SkillPace()
    {
        if (IsMachine || NoNeeds && IsPorter) return 1f;
        int s = TaskSkill();
        return s < 0 ? 1f : SkillBook.Speed(SkillLevel(s));
    }

    /// <summary>The experience for the work it just finished (designations; builds and crafts by their work ticks).</summary>
    private void LearnFromWork(ColonySim sim, float baseXp)
    {
        int s = TaskSkill();
        if (s < 0) return;
        int cap = Task == ColonistTask.CraftWork ? SkillBook.ForRecipe(_craft.Batch.Recipe).Cap : SkillBook.MaxLevel;
        Learn(sim, s, baseXp, cap);
    }

    /// <summary>How much a fight teaches, by how dangerous the foe is against it (0.05..2): beating on the weak teaches
    /// little, a foe who doesn't fight back less still.</summary>
    private float Danger(Colonist foe, int skill)
    {
        float theirs = Math.Max(foe.SkillLevel(SkillBook.Melee), foe.SkillLevel(SkillBook.Archery)) + 4f;
        float d = theirs / (SkillLevel(skill) + 4f) * (foe.Drafted ? 1f : 0.3f);
        return Math.Clamp(d, 0.05f, 2f);
    }

    private static float Danger(Nature.Animal beast) =>
        Math.Clamp(beast.Kind.Attack.Damage * beast.Kind.MaxHealth / 400f, 0.05f, 2f);

    /// <summary>A beast's blow at it: turned aside by its fighting skill (a beast strikes as a fighter of no skill, at
    /// <see cref="Balance.HitBase"/>), and either way a lesson, by how dangerous the beast is. True: turned aside.</summary>
    internal bool Wards(ColonySim sim, Nature.Animal beast, int seed)
    {
        int level = SkillLevel(SkillBook.Melee);
        Learn(sim, SkillBook.Melee, Balance.XpBlowTaken * Danger(beast));
        float lands = Math.Clamp(Balance.HitBase - Balance.HitPerLevel * level, 0.5f, 0.98f);
        return Combat.Gear.Roll(sim.Tick, seed, Id, 3) >= lands;
    }

    /// <summary>The fighting skill a weapon uses: archery for a ranged one, else fighting.</summary>
    private static int FightSkill(Combat.Attack a) => a.Ranged ? SkillBook.Archery : SkillBook.Melee;

    /// <summary>Whether its blow lands: <see cref="Balance.HitBase"/> + a step per level it has over the one struck, less
    /// for poor sight (0.5..0.98).</summary>
    private bool Lands(ColonySim sim, int myLevel, int theirLevel, float sight, int targetKey, int salt)
    {
        float p = Math.Clamp(Balance.HitBase + Balance.HitPerLevel * (myLevel - theirLevel), 0.5f, 0.98f) * (0.5f + 0.5f * sight);
        return Combat.Gear.Roll(sim.Tick, Id, targetKey, salt) < p;
    }

    /// <summary>A leader's word: the best leadership among its colony's drafted within <see cref="Balance.LeadReach"/>
    /// (itself included) makes its blows harder, 1% a level. Returns the leader (null: none near).</summary>
    private Colonist? LeaderNear(ColonySim sim)
    {
        if (!Drafted || IsCaptive || sim.Factions[Faction].IsCiv) return null;
        Colonist? best = null;
        int bestLevel = 0;
        foreach (var c in sim.Colonists)
        {
            if (c.Faction != Faction || !c.Drafted || c.Downed || c.Dead || c.IsFolk || c.IsMachine) continue;
            if (Math.Max(Math.Abs(c.Position.X - Position.X), Math.Abs(c.Position.Y - Position.Y)) > Balance.LeadReach) continue;
            int l = c.SkillLevel(SkillBook.Leadership);
            if (l > bestLevel || l == bestLevel && best != null && c.Id < best.Id) (best, bestLevel) = (c, l);
        }
        return best;
    }

    // ---- Snapshot -----------------------------------------------------------------------------------------------------

    private void SnapSaveSkills(BinaryWriter w)
    {
        w.Write(_xp is not null);
        if (_xp is null) return;
        w.Write((byte)_xp.Length);
        foreach (var x in _xp) w.Write(x);
        foreach (var x in _xpToday!) w.Write(x);
        w.Write(_skillDay);
    }

    private void SnapLoadSkills(BinaryReader r)
    {
        if (!r.ReadBoolean()) return;
        int saved = r.ReadByte(), n = SkillBook.Count;
        _skillsSaved = saved;
        _xp = new float[n];
        _xpToday = new float[n];
        for (int i = 0; i < saved; i++) { float x = r.ReadSingle(); if (i < n) _xp[i] = x; }
        for (int i = 0; i < saved; i++) { float x = r.ReadSingle(); if (i < n) _xpToday[i] = x; }
        _skillDay = r.ReadInt32();
    }

    /// <summary>How many skills its save knew (skills added since start where a newcomer would: <see cref="FillNewSkills"/>).</summary>
    private int _skillsSaved = int.MaxValue;

    /// <summary>After loading: skills the book gained since the save are given their starting levels.</summary>
    internal void FillNewSkills(ColonySim sim)
    {
        if (_xp is null || _skillsSaved >= _xp.Length) return;
        for (int s = _skillsSaved; s < _xp.Length; s++) _xp[s] = StartXp(sim, s);
        _skillsSaved = int.MaxValue;
    }

    internal long SkillHash()
    {
        if (_xp is null) return 0;
        long h = _skillDay;
        foreach (var x in _xp) h = h * 31 + BitConverter.SingleToInt32Bits(x);
        return h;
    }
}
