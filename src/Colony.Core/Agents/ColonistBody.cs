using Colony.Core.Combat;
using Colony.Core.Industry;

namespace Colony.Core.Agents;

/// <summary>
/// The body (<c>docs/design/injuries.md</c>): every blow is a wound on a part (<see cref="Injuries"/>), and its health is
/// what its wounds leave it: the worst of its pain against its fortitude, its blood, its head and body, its breath. It
/// falls when that reaches nothing, from a blow (which may kill it outright, more often to the head or body), from
/// bleeding (fainting) or from shock. Wounds bleed until they clot or are tended, heal, and may fester; untended it can
/// bleed to death or die of the rot. Doctors (<see cref="Work.Medicine"/>) tend the fallen and the sleeping; anyone binds
/// its own bleeding. Machines keep a plain pool of health.
/// </summary>
public sealed partial class Colonist
{
    /// <summary>Its wounds (a champion only: folk and machines keep a plain pool of health and no body, see <see cref="PlainBody"/>).</summary>
    private Injuries? _inj;
    /// <summary>Its injuries: a plain body reads as whole (<see cref="Injuries.Whole"/>, never written).</summary>
    private Injuries _injuries => PlainBody ? Injuries.Whole : _inj ??= new();
    /// <summary>Folk (homunculi, pips, kani: clay, crabs and stranger things) and machines have no limbs to lose: a plain pool
    /// of health, hurt by blows, healing whole by itself (<see cref="Balance.FolkHealTicks"/>).</summary>
    public bool PlainBody => IsMachine || IsFolk;
    private int _health = MaxHealth;
    /// <summary>Its constitution, rolled on its first tick (or taken from its parents at birth).</summary>
    public Constitution Constitution { get; internal set; } = Constitution.Average;
    private bool _conRolled;
    private RaceBody? _raceBody; // (a cache of its race's body, for the health setter that has no sim)
    private static readonly RaceBody NoRace = new();
    /// <summary>Who last hurt it and whose it was (for a death that comes later: bleeding out).</summary>
    private int _hurtBy = -1, _hurtByFaction = -1;
    /// <summary>Whether it lay waiting for a doctor at the last look (a doctor's search is woken when this turns on).</summary>
    private bool _wantsDoctor;
    /// <summary>The doctor on its way to it (-1: none; a claim, cleared by Settle).</summary>
    internal int TendClaim = -1;
    /// <summary>Whom it is tending (by id; itself when binding its own bleeding).</summary>
    private int _patient = -1;
    /// <summary>Health set above the cap (the dev's hand, tests): a ward that takes blows before the body does.</summary>
    private int _ward;

    /// <summary>Its wounds, blood, lost parts and scars, and what its body can do.</summary>
    public Injuries Injuries => _injuries;

    /// <summary>Its health: <see cref="HealthCap"/> × its body's condition (machines: a plain pool). Setting it (an old band
    /// member back from off the map, the dev's hand) sets its condition: whole at the cap, else whole but for one tended
    /// bruise deep enough.</summary>
    public int Health
    {
        get => _health + _ward;
        internal set
        {
            if (PlainBody) { _ward = IsFolk ? Math.Max(0, value - HealthCap) : 0; _health = Math.Clamp(value, 0, HealthCap); return; }
            var ctx = Ctx();
            _ward = Math.Max(0, value - HealthCap);
            if (value >= HealthCap) _injuries.HealAll();
            else _injuries.SetCondition(value / (float)HealthCap, ctx, 0);
            Refresh(ctx);
        }
    }

    private float Frailty => IsLevy ? Balance.LevyHealth / (float)MaxHealth : 1f;
    private BodyContext Ctx(ColonySim sim)
    {
        _raceBody = BodyOf(sim);
        return new BodyContext(Constitution, _raceBody, Frailty);
    }
    private BodyContext Ctx() => new(Constitution, _raceBody ?? NoRace, Frailty);

    /// <summary>Its body context (the UI shows part health against it).</summary>
    public BodyContext BodyContextOf(ColonySim sim) => Ctx(sim);

    private void Refresh(in BodyContext ctx)
    {
        if (PlainBody) return; // (a plain pool: its health is its own)
        _injuries.Refresh(ctx);
        float c = _injuries.Condition;
        _health = c <= 0f ? 0 : Math.Max(1, (int)MathF.Round(HealthCap * c));
    }

    /// <summary>Its constitution and skills, rolled on its first tick (its id and genes seed them).</summary>
    private void EnsureRolled(ColonySim sim)
    {
        if (!_conRolled)
        {
            Constitution = Constitution.Roll(unchecked((int)Genes ^ (int)(Genes >> 32) ^ Id * 7919));
            _conRolled = true;
            Refresh(Ctx(sim));
        }
        if (_xp is null && !IsMachine) RollSkills(sim);
    }

    /// <summary>A child's constitution from its parents, and no skills yet.</summary>
    internal void BornOf(Colonist mother, Colonist father, int seed)
    {
        Constitution = Constitution.Inherit(mother.Constitution, father.Constitution, seed);
        _conRolled = true;
        StartSkillsBlank();
    }

    /// <summary>How far its body lets it work: its hands, sight and wits (0.1..1).</summary>
    public float BodyWork => PlainBody ? 1f : Math.Clamp((0.2f + 0.8f * _injuries.Manipulation) * (0.4f + 0.6f * _injuries.Sight) * (0.6f + 0.4f * _injuries.Consciousness), 0.1f, 1f);
    /// <summary>Its step time against a whole body's (legs, pain, wits).</summary>
    public float BodyStep => PlainBody ? 1f : 1f / Math.Max(0.15f, _injuries.Moving);
    /// <summary>Whether it has the arms to hold a two-handed weapon or a shield beside its weapon.</summary>
    public bool BothArms => PlainBody || !_injuries.IsLost(BodyPart.LeftArm) && !_injuries.IsLost(BodyPart.RightArm);
    /// <summary>How hurt one of the folk is, in a word (null: unhurt, or not folk): hurt, badly hurt, struck down.</summary>
    public string? FolkHurt => !IsFolk || Health >= HealthCap ? null : Downed ? "struck down" : Health * 2 >= HealthCap ? "hurt" : "badly hurt";

    // ---- Blows --------------------------------------------------------------------------------------------------------

    /// <summary>A blow landed on it (<paramref name="by"/>: what struck it, for the notice; <paramref name="byFaction"/>: whose
    /// it was, for the war's tally of the fallen; <paramref name="type"/>: the wound it leaves). It lands on a part
    /// (<see cref="Anatomy.RollPart"/>), harmed by its race's toughness to that kind of hurt.</summary>
    /// <param name="doom">What the striker's relic does to its death chance if it falls: percent more (doom), or -1: none (mercy).</param>
    internal void TakeHit(ColonySim sim, int damage, string? by = null, int attacker = -1, int byFaction = -1, int doom = 0, DamageType type = DamageType.Blunt,
        BodyPart? at = null, bool evenDowned = false)
    {
        if (Dead || Downed && !evenDowned) return;
        LastHurt = sim.Tick;
        int before = Health;
        if (PlainBody)
        {
            // A plain pool (folk, machines): the blow comes off it whole, folk by their race's toughness to that kind of hurt.
            if (IsFolk)
            {
                EnsureRolled(sim);
                damage = (int)MathF.Round(damage * BodyOf(sim).Harm[(int)type]);
                int soak = Math.Min(_ward, Math.Max(0, damage));
                _ward -= soak;
                damage -= soak;
            }
            if (damage <= 0) return;
            _health -= damage;
            _hurtBy = attacker;
            _hurtByFaction = byFaction;
            sim.Epithets.Hurt(sim, this, Math.Min(damage, before));
            if (_health > 0 || Downed) { _health = Math.Max(0, _health); return; }
            _health = 0;
            if (IsFolk && Undying(sim)) { _health = 1; return; }
            Fall(sim, by, attacker, byFaction, doom, vital: IsMachine, null);
            return;
        }
        EnsureRolled(sim);
        var ctx = Ctx(sim);
        if (damage <= 0) return;
        if (_ward > 0)
        {
            int soak = Math.Min(_ward, damage);
            _ward -= soak;
            damage -= soak;
            if (damage <= 0) return;
        }
        float harm = damage * ctx.Race.Harm[(int)type];
        var part = at is { } aimed && !_injuries.IsLost(aimed) ? aimed : Anatomy.RollPart(Gear.Roll(sim.Tick, attacker, Id, 191), Gear.Roll(sim.Tick, attacker, Id, 192), _injuries.Lost);
        var hit = _injuries.Hit(part, type, harm, sim.Tick, ctx);
        Refresh(ctx);
        _hurtBy = attacker;
        _hurtByFaction = byFaction;
        sim.Epithets.Hurt(sim, this, (int)MathF.Round(Math.Min(harm, before))); // (the force it took, as its body felt it)
        if (hit.PartGone && !IsCaptive)
            sim.Announce(Lore.Voice.Say(sim, "part_lost", Faction, Id, ("name", Name), ("part", Anatomy.Name(part)), ("how", Anatomy.LostWord(part, type)), ("by", by ?? "a blow")), this, EventKind.Bad);
        if (hit.PartGone && Anatomy.Arm(part)) DropUnwieldable(sim);
        if (Downed) // (struck where it lies: rock, a fall; no one beats the fallen) its head or body crushed may finish it
        {
            if (hit.VitalOut && doom >= 0 && !Sheltered(sim) && Gear.Roll(sim.Tick, Id, attacker, 73) < Balance.DeathChanceBody * Balance.VitalDeathMul * 100f / Math.Max(1, (int)Constitution.Resilience))
                Die(sim, "died_wounds", byFaction, null, credited: false);
            return;
        }
        if (Health > 0) return;
        if (Undying(sim)) { Health = 1; return; } // its relic will not let it fall
        Fall(sim, by, attacker, byFaction, doom, hit.VitalOut, hit.Wound);
    }

    /// <summary>
    /// Struck down by a blow: it lies where it fell. It may die of it outright (<see cref="Balance.DeathChanceBody"/>, three
    /// times as likely when its head or body gave out, less for the resilient; a levy at <see cref="Balance.LevyDeathChance"/>;
    /// the striker's relic and the god of death have their say), and a cut, stab or bite that fells it may have struck an
    /// artery (<see cref="Balance.MortalChance"/>): it bleeds to death unless someone tends it in time.
    /// </summary>
    private void Fall(ColonySim sim, string? by, int attacker, int byFaction, int doom, bool vital, Wound? wound)
    {
        GoDown(sim);
        sim.Announce(by is not null ? Lore.Voice.Say(sim, "downed_by", Faction, Id, ("name", Name), ("by", by)) : Lore.Voice.Say(sim, "downed", Faction, Id, ("name", Name)), this, EventKind.Downed);
        float spare = IsFolk || IsMachine ? 1 : sim.Faith.DeathChance(Faction); // the god of death's favour (hidden)
        float chance = IsLevy ? Balance.LevyDeathChance : Balance.DeathChanceBody * (vital ? Balance.VitalDeathMul : 1f) * 100f / Math.Max(1, (int)Constitution.Resilience);
        bool dies = doom >= 0 && !Sheltered(sim) && Gear.Roll(sim.Tick, Id, attacker, 71) < (chance + doom / 100f) * spare;
        var striker = byFaction != Nature.Wildlife.WildFaction && attacker >= 0 ? ById(sim, attacker) : null;
        sim.Epithets.Fell(sim, this, striker, dies);
        if (dies)
        {
            Die(sim, "died_wounds", byFaction, striker, credited: true);
            return;
        }
        if (wound is { Mortal: false } w && Anatomy.Bleed(w.Type) > 0 && w.Type != DamageType.Blunt && doom >= 0 && !Sheltered(sim) && Gear.Roll(sim.Tick, Id, attacker, 72) < Balance.MortalChance)
        {
            w.Mortal = true; // an artery: it won't clot
            w.Bleed = Math.Max(w.Bleed, w.Severity * Anatomy.Bleed(w.Type)) * Balance.MortalBleed;
            Refresh(Ctx(sim));
        }
    }


    /// <summary>Caught under a cave-in: the rock that fell <paramref name="drop"/> levels strikes from above (the head and
    /// shoulders most), harder the further it fell (<see cref="Balance.CaveInDamage"/>). Even the fallen are struck.</summary>
    internal void Crushed(ColonySim sim, int drop)
    {
        int damage = Balance.CaveInDamage + Balance.CaveInPerLevel * Math.Min(drop, Balance.CaveInMaxLevels);
        var at = PlainBody ? (BodyPart?)null : Anatomy.RollFromAbove(Gear.Roll(sim.Tick, Id, drop, 193), _injuries.Lost);
        TakeHit(sim, damage, "a cave-in", type: DamageType.Blunt, at: at, evenDowned: true);
    }

    /// <summary>It fell <paramref name="levels"/> levels onto hard ground: one is a step down, more lands on a leg (the
    /// rest of the force carries into the body) by <see cref="Balance.FallDamagePerLevel"/> a level past the first.</summary>
    internal void Landed(ColonySim sim, int levels)
    {
        if (levels <= Balance.FallSafeLevels) return;
        int damage = Balance.FallDamagePerLevel * (levels - Balance.FallSafeLevels);
        var at = PlainBody ? (BodyPart?)null : Anatomy.RollLanding(Gear.Roll(sim.Tick, Id, levels, 194), _injuries.Lost);
        TakeHit(sim, damage, levels >= 6 ? "a long fall" : "a fall", type: DamageType.Blunt, at: at, evenDowned: true);
    }
    /// <summary>It goes down where it stands (a blow, shock, fainting, drowning): drops what it was doing.</summary>
    private void GoDown(ColonySim sim)
    {
        if (Downed) return;
        Downed = true;
        sim.DownedVersion++;
        _foe = -1;
        Abandon(sim);
        StopMoving();
    }

    /// <summary>
    /// Dies (queued, buried after the colonists' tick). <paramref name="credited"/>: the fall that killed it already told the
    /// epithets so; a death that comes later (bleeding out, the rot) is put down to whoever last hurt it.
    /// </summary>
    private void Die(ColonySim sim, string key, int byFaction, Colonist? striker, bool credited)
    {
        sim.QueueDeath(this, Lore.Voice.Say(sim, key, Faction, Id, ("name", Name)));
        if (!credited) sim.Epithets.Slain(sim, this, striker);
        if (byFaction < 0 && key != "died_wounds") return; // no one's doing (an old wound gone bad, a fall)
        if (!IsFolk && !IsMachine && !IsCaptive) sim.Ways.Drift(sim, Faction, Lore.Way.Burn); // a death in battle leans its colony toward the pyre
        sim.Civs.Wars.Fallen(sim, Faction, byFaction, IsLevy);
    }

    /// <summary>One arm gone: a two-handed weapon and a shield beside a weapon can't be held (dropped where it stands).</summary>
    private void DropUnwieldable(ColonySim sim)
    {
        if (BothArms) return;
        if (Weapon is { } w && w.Def.TwoHanded) { sim.Items.Drop(Position, w, 1); Weapon = null; }
        if (Shield is { } s && Weapon is not null) { sim.Items.Drop(Position, s, 1); Shield = null; }
    }

    /// <summary>Heals this much health's worth of its wounds, worst first (relics: mending, thirst).</summary>
    internal void HealBy(int amount)
    {
        if (amount <= 0) return;
        if (PlainBody) { _health = Math.Min(HealthCap, _health + amount); return; }
        _injuries.Heal(amount);
        Refresh(Ctx());
    }

    /// <summary>Whole again but for what is lost (a relic's second dawn).</summary>
    internal void HealFully()
    {
        if (PlainBody) { _health = HealthCap; return; }
        _injuries.HealAll();
        Refresh(Ctx());
    }


    /// <summary>One of the folk no longer (a levy taken captive): it takes up a body of parts, whole but for one tended bruise
    /// as deep as its pool was down (<paramref name="share"/>: the health it had of its folk cap).</summary>
    internal void TakeUpBody(ColonySim sim, float share)
    {
        if (PlainBody) return;
        _ward = 0;
        var ctx = Ctx(sim);
        _injuries.SetCondition(share, ctx, sim.Tick);
        Refresh(ctx);
    }
    /// <summary>Out of breath under water: it loses breath, faints, and at the end drowns.</summary>
    private void Suffocate(ColonySim sim, float amount)
    {
        if (PlainBody) { _health = Math.Max(0, _health - (int)MathF.Ceiling(amount * HealthCap)); return; }
        _injuries.Hypoxia = Math.Min(1f, _injuries.Hypoxia + amount);
        Refresh(Ctx(sim));
    }

    // ---- The body's tick ----------------------------------------------------------------------------------------------

    /// <summary>
    /// Every ten ticks while anything ails it: wounds bleed, clot, heal (asleep and lying down faster, its relics and bed
    /// helping), fester or mend; it faints at nothing and dies bled white or of a festering head or body wound; a part
    /// rots off or grows back. False: it died.
    /// </summary>
    private bool TickBody(ColonySim sim)
    {
        if (IsMachine)
        {
            long tm = sim.Tick;
            if (_health < HealthCap && tm % (Downed ? 30 : 60) == Id % (Downed ? 30 : 60)) _health++;
            return true;
        }
        if (!_conRolled || _xp is null) EnsureRolled(sim);
        if (IsFolk)
        {
            // Folk heal whole by themselves, a point at a time (struck down, half as fast: they lie a while); no wounds, no doctors.
            int every = Downed ? Balance.FolkHealTicks * 2 : Balance.FolkHealTicks;
            if (_health < HealthCap && sim.Tick % every == Id % every) _health++;
            return true;
        }
        long t = sim.Tick;
        if ((t + Id) % 10 != 0) return true;
        bool asleep = Task == ColonistTask.Sleep && State == ColonistState.Working;
        bool wants = (Downed || Bound || asleep) && _injuries.NeedsTending(t) || InHospital && _injuries.NeedsHospitalCare(t, _admitted);
        if (wants && !_wantsDoctor) sim.DownedVersion++; // doctors look again
        _wantsDoctor = wants;
        if (!_injuries.Active) return true;
        var ctx = Ctx(sim);
        float rest = asleep ? (_bed >= 0 ? HospitalRest(sim) : Balance.HealAsleep) * (1 + 0.25f * (HomePowers(sim)?[Relics.Trait.Restful] ?? 0)) : Downed ? Balance.HealDowned : 1f;
        var ev = _injuries.Tick(10, ctx, rest, t, Id, breathing: !HeadUnder || BodyOf(sim).Gills, out var part);
        Refresh(ctx);
        if ((ev & Injuries.TickEvents.BledOut) != 0)
        {
            Die(sim, "bled_out", _hurtByFaction, _hurtByFaction != Nature.Wildlife.WildFaction && _hurtBy >= 0 ? ById(sim, _hurtBy) : null, credited: false);
            return false;
        }
        if ((ev & Injuries.TickEvents.Septic) != 0)
        {
            Die(sim, "festered", -1, null, credited: true);
            return false;
        }
        if ((ev & Injuries.TickEvents.Rotted) != 0)
        {
            if (!IsCaptive) sim.Announce(Lore.Voice.Say(sim, "part_rotted", Faction, Id, ("name", Name), ("part", Anatomy.Name(part))), this, EventKind.Bad);
            if (Anatomy.Arm(part)) DropUnwieldable(sim);
        }
        if ((ev & Injuries.TickEvents.Regrown) != 0 && !IsCaptive)
            sim.Announce(Lore.Voice.Say(sim, "regrown", Faction, Id, ("name", Name), ("part", Anatomy.Name(part))), this, EventKind.Good);
        if (!Downed && _health <= 0)
        {
            GoDown(sim); // shock or fainting from blood lost: no blow, no death roll
            sim.Announce(Lore.Voice.Say(sim, "downed", Faction, Id, ("name", Name)), this, EventKind.Downed);
        }
        return true;
    }

    // ---- Tending ------------------------------------------------------------------------------------------------------

    /// <summary>Lying still for a doctor: struck down, asleep or bound.</summary>
    private bool LiesStill => Downed || Bound || Task == ColonistTask.Sleep && State == ColonistState.Working;

    /// <summary>
    /// A doctor's round: the nearest of its colony's people (captives too) lying still with wounds to tend, the bleeding
    /// first, within <see cref="Balance.TendReach"/>; it walks over and tends them where they lie. A hospital's assigned doctor
    /// also does its rounds there, however far: its patients first (<see cref="Injuries.NeedsHospitalCare"/>).
    /// </summary>
    private bool TryTend(ColonySim sim, int component)
    {
        long t = sim.Tick;
        Colonist? best = null;
        float bestScore = float.MinValue;
        var ward = sim.Hospitals.AnyIn(Faction) ? sim.Hospitals.DoctorAt(Id) : null;
        foreach (var c in sim.Colonists)
        {
            if (c == this || c.Faction != Faction || c.PlainBody || c.Dead || c.TendClaim >= 0 && c.TendClaim != Id) continue;
            if (_pathFailed.Contains(c.Position)) continue;
            bool mine = ward is not null && c.InHospital && sim.Hospitals.Bed(c._bed)?.Room == ward.Room && c._injuries.NeedsHospitalCare(t, c._admitted);
            if (!mine && (!c.LiesStill || !c._injuries.NeedsTending(t))) continue;
            int d = Math.Abs(c.Position.X - Position.X) + Math.Abs(c.Position.Y - Position.Y) + 2 * Math.Abs(c.Position.Z - Position.Z);
            if (!mine && d > Balance.TendReach || sim.Civs.Wars.Perilous(sim, Faction, c.Position)) continue;
            float score = c._injuries.Bleeding * 1e6f + (c.Downed ? 100f : 0f) + (mine ? 50f : 0f) - d;
            if (score > bestScore || score == bestScore && c.Id < best!.Id) (best, bestScore) = (c, score);
        }
        if (best is null) return false;
        if (sim.PathBudgetExhausted)
        {
            _deferred = true;
            return false;
        }
        var goals = ReachableAround(sim, best.Position, component);
        var path = goals.Count > 0 ? Route(sim, goals, best.Position) : null;
        if (path is null)
        {
            _pathFailed.Add(best.Position);
            return false;
        }
        _patient = best.Id;
        best.TendClaim = Id;
        Begin(ColonistTask.Tend, best.Position, path);
        return true;
    }

    /// <summary>Binds its own bleeding where it stands (anyone can; a doctor does it better).</summary>
    private bool TrySelfTend()
    {
        if (PlainBody || !_injuries.BleedingUntended || Downed || Bound) return false;
        if (Task != ColonistTask.None || State != ColonistState.Idle) return false;
        _patient = Id;
        Task = ColonistTask.Tend;
        JobTarget = Position;
        _path.Clear();
        NextStep = null;
        StartWorking(Balance.TendTicks);
        return true;
    }

    /// <summary>Ticks to tend a patient: a base, more for more untended harm (sped by medicine skill in <see cref="StartWorking"/>).</summary>
    private static int TendTicksFor(Colonist patient)
    {
        float sev = 0;
        bool ward = patient.InHospital;
        foreach (var w in patient._injuries.Wounds) if (!w.Regrow && (w.Tended <= 0 || ward && w.Tended < Balance.HospitalCareTo)) sev += w.Severity;
        return Balance.TendTicks + Math.Min(400, (int)(sev * Balance.TendPerSeverity));
    }

    private void ArriveTend(ColonySim sim)
    {
        var p = _patient >= 0 ? ById(sim, _patient) : null;
        if (p is null || !InReach(Position, p.Position) || !(p.InHospital ? p._injuries.NeedsHospitalCare(sim.Tick, p._admitted) : p._injuries.NeedsTending(sim.Tick))) { Abandon(sim); return; }
        StartWorking(TendTicksFor(p));
    }

    /// <summary>
    /// Tending done: the patient's wounds are tended with a quality from its medicine skill, hands and eyes (and a roll);
    /// binding its own bleeding is worse. It learns medicine from what it tended (each wound once; festering ones again
    /// when they need it), half as much from its own. In a hospital bed the patient is treated (<see cref="Injuries.Treat"/>)
    /// better (<see cref="Balance.HospitalTend"/>), more by its own doctors, and a dose of the hospital's medicine adds to it.
    /// </summary>
    private void FinishTend(ColonySim sim)
    {
        var p = _patient >= 0 ? ById(sim, _patient) : null;
        bool self = p == this;
        if (p is not null && (self || InReach(Position, p.Position)))
        {
            int level = SkillLevel(SkillBook.Medicine);
            float q = (0.3f + 0.035f * level + 0.15f * (Gear.Roll(sim.Tick, Id, p.Id, 301) - 0.5f)) * (0.5f + 0.5f * _injuries.Manipulation) * (0.6f + 0.4f * _injuries.Sight);
            if (self) q *= Balance.SelfTend;
            var bed = self ? null : p.LyingIn(sim);
            if (bed is not null)
            {
                q *= Balance.HospitalTend;
                if (sim.Hospitals.DoctorAt(Id)?.Room == bed.Room) q += Balance.HospitalStaff;
                if (sim.Rooms.ById(bed.Room) is { } ward && sim.Hospitals.TakeMedicine(sim, ward)) q += Balance.MedicineQuality;
            }
            float tended = bed is not null ? p._injuries.Treat(q, sim.Tick, p._admitted) : p._injuries.Tend(q, sim.Tick, onlyBleeding: self);
            p.Refresh(p.Ctx(sim));
            if (tended > 0) Learn(sim, SkillBook.Medicine, (Balance.XpTend + Balance.XpTendSeverity * tended) * (self ? 0.5f : 1f));
        }
        ReleasePatient(sim);
        Finish();
    }

    private void ReleasePatient(ColonySim sim)
    {
        if (_patient >= 0 && _patient != Id && ById(sim, _patient) is { } p && p.TendClaim == Id) p.TendClaim = -1;
        _patient = -1;
    }

    private string DescribeTend() =>
        _patient == Id ? "binding its wounds" : State == ColonistState.Working ? "tending the wounded" : "going to tend the wounded";

    // ---- Snapshot -----------------------------------------------------------------------------------------------------

    private void SettleBody(ColonySim sim)
    {
        TendClaim = -1;
        _patient = -1;
        _bed = -1;
        _wantsDoctor = LiesStill && _injuries.NeedsTending(sim.Tick);
    }

    private void SnapSaveBody(BinaryWriter w)
    {
        w.Write(_conRolled);
        w.Write(Constitution.Resilience); w.Write(Constitution.Healing); w.Write(Constitution.Fortitude); w.Write(Constitution.Immunity);
        w.Write(_hurtBy); w.Write(_hurtByFaction); w.Write(_wantsDoctor); w.Write(_ward);
        if (!PlainBody) _injuries.SnapSave(w); // (folk and machines: no body to save, snapshot 73)
    }

    private void SnapLoadBody(BinaryReader r)
    {
        _conRolled = r.ReadBoolean();
        Constitution = new Constitution(r.ReadByte(), r.ReadByte(), r.ReadByte(), r.ReadByte());
        _hurtBy = r.ReadInt32(); _hurtByFaction = r.ReadInt32(); _wantsDoctor = r.ReadBoolean(); _ward = r.ReadInt32();
        if (!PlainBody) _injuries.SnapLoad(r);
        else if (Net.SnapIO.Before(73)) new Injuries().SnapLoad(r); // (older saves kept a body for folk too: read past it, its health is its pool)
    }


    /// <summary>For the heroes demo (docs/dev-commands.md): a few wounds of every kind to show on its Health tab: a bound
    /// cut arm, a bleeding stab, a festering bite, an ear lost, old scars.</summary>
    internal void StageWounds(ColonySim sim)
    {
        if (PlainBody) return;
        EnsureRolled(sim);
        var ctx = Ctx(sim);
        long t = sim.Tick;
        var arm = _injuries.Hit(BodyPart.LeftArm, DamageType.Cut, 12, t, ctx).Wound;
        (arm.Tended, arm.TendedAt, arm.Bleed, arm.Infection) = (0.7f, t, 0, -1);
        _injuries.Hit(BodyPart.Torso, DamageType.Stab, 8, t, ctx);
        var leg = _injuries.Hit(BodyPart.RightLeg, DamageType.Bite, 14, t, ctx).Wound;
        (leg.Bleed, leg.Infection, leg.Immunity) = (0, 420, 310);
        _injuries.Hit(BodyPart.LeftEar, DamageType.Cut, 13, t, ctx);
        _injuries.Scars.Add((BodyPart.Head, DamageType.Cut));
        _injuries.Scars.Add((BodyPart.RightArm, DamageType.Burn));
        _injuries.Blood = 0.86f;
        Refresh(ctx);
    }
    /// <summary>Health read from a save before injuries (a plain number), to be turned into a bruise once its race is known.</summary>
    private bool _legacyHealth;

    /// <summary>After loading (its race known): its derived numbers (pain, what it can do, health) worked out again; an older
    /// save's plain health becomes one tended bruise as deep.</summary>
    internal void RefreshLoaded(ColonySim sim)
    {
        if (PlainBody) return;
        var ctx = Ctx(sim);
        if (_legacyHealth && _health < HealthCap) _injuries.SetCondition(_health / (float)HealthCap, ctx, sim.Tick);
        _legacyHealth = false;
        Refresh(ctx);
    }

    private const float SelfTendBleeding = 3e-5f;

    internal long BodyHash() => PlainBody ? _health + _ward * 3L : _injuries.Hash() * 31 + _ward * 3 + Constitution.Resilience * 7 + Constitution.Healing * 11 + Constitution.Fortitude * 13 + Constitution.Immunity * 17;
}
