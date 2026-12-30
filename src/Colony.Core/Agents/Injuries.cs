using Colony.Core.Industry;

namespace Colony.Core.Agents;

/// <summary>What a blow, a bite or a flame does to flesh (<c>docs/design/injuries.md</c>). Weapons name theirs in the tech
/// tree (<c>wound</c>), beasts by how they fight, relics by their power.</summary>
public enum DamageType : byte { Cut, Stab, Blunt, Bite, Burn, Frost }

/// <summary>The parts a wound lands on: limbs and the senses, no finer (no fingers, no organs).</summary>
public enum BodyPart : byte { Head, Torso, LeftArm, RightArm, LeftLeg, RightLeg, LeftEye, RightEye, LeftEar, RightEar }

/// <summary>
/// The body's tables: each part's health, where blows land, and what each damage type does (pain, bleeding, festering) and
/// is called. Numbers that pace the game are in <see cref="Balance"/> (Injuries); these are the anatomy.
/// </summary>
public static class Anatomy
{
    public const int PartCount = 10, DamageTypes = 6;

    /// <summary>The damage types' ids, as the data names them (index = <see cref="DamageType"/>).</summary>
    public static readonly string[] DamageIds = ["cut", "stab", "blunt", "bite", "burn", "frost"];

    private static readonly int[] Hp = [30, 50, 30, 30, 35, 35, 8, 8, 8, 8];
    private static readonly string[] Names = ["head", "body", "left arm", "right arm", "left leg", "right leg", "left eye", "right eye", "left ear", "right ear"];

    /// <summary>Pain a point of severity gives, by type (burns hurt most).</summary>
    private static readonly float[] PainPer = [1f, 1.1f, 0.9f, 1.1f, 1.5f, 0.8f];
    /// <summary>Blood (share of all) a point of severity bleeds a tick, by type (cuts most; burns and frost sear shut).</summary>
    private static readonly float[] BleedPer = [1.4e-5f, 1.2e-5f, 0.2e-5f, 1.2e-5f, 0f, 0f];
    /// <summary>The chance an untended wound festers, by type (bites carry filth; burns open the skin; bruises rarely).</summary>
    private static readonly float[] InfectPer = [0.12f, 0.2f, 0.03f, 0.35f, 0.25f, 0.1f];

    private static readonly string[][] Words =
    [
        ["scratch", "cut", "gash", "deep gash"],
        ["prick", "stab wound", "deep stab", "run through"],
        ["bruise", "welt", "crushing blow", "pulped"],
        ["nip", "bite", "savage bite", "mauling"],
        ["singe", "burn", "bad burn", "charring"],
        ["chill", "frostnip", "frostbite", "frozen flesh"],
    ];

    public static int BaseHp(BodyPart p) => Hp[(int)p];
    public static string Name(BodyPart p) => Names[(int)p];
    public static float Pain(DamageType t) => PainPer[(int)t];
    public static float Bleed(DamageType t) => BleedPer[(int)t];
    public static float Infect(DamageType t) => InfectPer[(int)t];

    /// <summary>Head and body: at none it falls (and may die of it); lost, never.</summary>
    public static bool Vital(BodyPart p) => p is BodyPart.Head or BodyPart.Torso;
    public static bool Sense(BodyPart p) => p >= BodyPart.LeftEye;
    public static bool Arm(BodyPart p) => p is BodyPart.LeftArm or BodyPart.RightArm;
    public static bool Leg(BodyPart p) => p is BodyPart.LeftLeg or BodyPart.RightLeg;

    /// <summary>The word for a wound of a type at a share of its part's health ("gash", "bad burn").</summary>
    public static string Word(DamageType t, float share) => Words[(int)t][share < 0.15f ? 0 : share < 0.35f ? 1 : share < 0.6f ? 2 : 3];

    /// <summary>What became of a part that is gone ("severed", "put out").</summary>
    public static string LostWord(BodyPart p, DamageType t) => p switch
    {
        BodyPart.LeftEye or BodyPart.RightEye => t is DamageType.Burn or DamageType.Frost ? "blinded" : "put out",
        BodyPart.LeftEar or BodyPart.RightEar => t == DamageType.Blunt ? "burst" : "torn off",
        _ => t switch
        {
            DamageType.Cut => "severed",
            DamageType.Bite => "torn off",
            DamageType.Burn => "burnt away",
            DamageType.Frost => "lost to frostbite",
            _ => "lost",
        },
    };

    /// <summary>
    /// Where a blow lands (two hashed rolls): the body most often, the limbs, sometimes the head, and of head blows one in
    /// five strikes an eye or an ear. A part already gone passes the blow on (a limb's to the body, a sense's to the head).
    /// </summary>
    public static BodyPart RollPart(float r1, float r2, ushort lost)
    {
        // head 9, body 40, each arm 14, each leg 14 (of 105)
        float x = r1 * 105f;
        BodyPart p = x < 9 ? BodyPart.Head : x < 49 ? BodyPart.Torso : x < 63 ? BodyPart.LeftArm : x < 77 ? BodyPart.RightArm : x < 91 ? BodyPart.LeftLeg : BodyPart.RightLeg;
        if (p == BodyPart.Head && r2 < 0.2f)
            p = (r2 / 0.2f) switch { < 0.25f => BodyPart.LeftEye, < 0.5f => BodyPart.RightEye, < 0.75f => BodyPart.LeftEar, _ => BodyPart.RightEar };
        if ((lost & (1 << (int)p)) != 0) p = Sense(p) ? BodyPart.Head : BodyPart.Torso;
        return p;
    }

    /// <summary>Where rock falling from above strikes: the head and shoulders most (head 30, body 40, each arm 15).</summary>
    public static BodyPart RollFromAbove(float r, ushort lost)
    {
        float x = r * 100f;
        var p = x < 30 ? BodyPart.Head : x < 70 ? BodyPart.Torso : x < 85 ? BodyPart.LeftArm : BodyPart.RightArm;
        return (lost & (1 << (int)p)) != 0 ? BodyPart.Torso : p;
    }

    /// <summary>What a fall lands on: a leg (the force that is left carries on into the body). Legless, the body.</summary>
    public static BodyPart RollLanding(float r, ushort lost)
    {
        var p = r < 0.5f ? BodyPart.LeftLeg : BodyPart.RightLeg;
        if ((lost & (1 << (int)p)) != 0) p = p == BodyPart.LeftLeg ? BodyPart.RightLeg : BodyPart.LeftLeg;
        return (lost & (1 << (int)p)) != 0 ? BodyPart.Torso : p;
    }
}

/// <summary>One wound: where, what, how bad, and how it is going (bleeding, tended, festering).</summary>
public sealed class Wound
{
    public BodyPart Part;
    public DamageType Type;
    /// <summary>Health it took from its part, healing toward 0.</summary>
    public float Severity;
    /// <summary>The worst it was (a bad one leaves a scar).</summary>
    public float Peak;
    /// <summary>Blood (share of all) it loses a tick now; clots away unless <see cref="Mortal"/>.</summary>
    public float Bleed;
    /// <summary>0 untended, else the quality it was tended with (0..1).</summary>
    public float Tended;
    public long TendedAt = long.MinValue / 2;
    /// <summary>0 not yet known; -1 clean (or beaten); 1..1000 festering toward the part's loss (or death, for head and body).</summary>
    public short Infection;
    /// <summary>The body's fight against the infection, 0..1000: at 1000 it is beaten.</summary>
    public short Immunity;
    public long At;
    /// <summary>An artery struck: it bleeds and won't clot until tended well.</summary>
    public bool Mortal;
    /// <summary>Not a wound: a lost part growing back (a race that regrows).</summary>
    public bool Regrow;

    public bool Infected => Infection > 0;
}

/// <summary>
/// What a colonist's body has been through and how it stands now: its wounds, blood, lost and shattered parts, scars and
/// breath, and (worked out by <see cref="Refresh"/>) its pain, what it can do (moving, hands, sight, hearing,
/// consciousness) and its overall <see cref="Condition"/>, which is its health. See <c>docs/design/injuries.md</c>.
/// </summary>
public sealed class Injuries
{
    public const int MaxWounds = 32, MaxScars = 12;
    /// <summary>A body with nothing wrong, read for those with no body of their own (folk, machines: <see cref="Colonist.PlainBody"/>). Never written.</summary>
    public static readonly Injuries Whole = new();

    public readonly List<Wound> Wounds = new();
    /// <summary>Share of its blood left (1 whole; at <see cref="Balance.FaintBlood"/> it faints, at 0 it dies).</summary>
    public float Blood = 1f;
    /// <summary>Parts gone (bit per <see cref="BodyPart"/>), and parts healed crooked (half their use, for good).</summary>
    public ushort Lost, Shattered;
    public readonly List<(BodyPart Part, DamageType Type)> Scars = new();
    /// <summary>Breath lost under water, 0..1 (at 1 it is out).</summary>
    public float Hypoxia;

    // Worked out by Refresh.
    public float Pain { get; private set; }
    public float PainShare { get; private set; }
    public float Moving { get; private set; } = 1f;
    public float Manipulation { get; private set; } = 1f;
    public float Sight { get; private set; } = 1f;
    public float Hearing { get; private set; } = 1f;
    public float Consciousness { get; private set; } = 1f;
    /// <summary>Blood lost a tick by all its wounds.</summary>
    public float Bleeding { get; private set; }
    /// <summary>0..1: the worst of its pain, its blood, its head, its body and its breath. 0: it is down.</summary>
    public float Condition { get; private set; } = 1f;

    /// <summary>Anything for the body's tick to do.</summary>
    public bool Active => Wounds.Count > 0 || Blood < 1f || Hypoxia > 0f;
    public bool IsLost(BodyPart p) => (Lost & (1 << (int)p)) != 0;
    public bool IsShattered(BodyPart p) => (Shattered & (1 << (int)p)) != 0;

    public float HpLeft(BodyPart p, in BodyContext ctx)
    {
        if (IsLost(p)) return 0;
        float left = ctx.PartHp(p);
        foreach (var w in Wounds) if (w.Part == p && !w.Regrow) left -= w.Severity;
        return Math.Max(0, left);
    }

    /// <summary>How much of a part's use it has: none lost, less the worse it is hurt, half for good once shattered.</summary>
    public float Use(BodyPart p, in BodyContext ctx)
    {
        if (IsLost(p)) return 0;
        float use = Math.Clamp(1f - 0.8f * (1f - HpLeft(p, ctx) / ctx.PartHp(p)), 0f, 1f);
        return IsShattered(p) ? use * 0.5f : use;
    }

    public readonly record struct HitResult(Wound Wound, bool PartGone, bool VitalOut);

    /// <summary>
    /// A wound to a part (<paramref name="damage"/> after armour and its race's harm): it takes what the part has left, bleeds
    /// by its type (an artery struck bleeds <see cref="Balance.MortalBleed"/> times as much and won't clot), and a limb or
    /// a sense brought to nothing is gone (severed, burnt away, put out; a blunt or stabbing blow shatters a limb instead,
    /// which heals at half its use) while the head or body at nothing fells it.
    /// </summary>
    public HitResult Hit(BodyPart part, DamageType type, float damage, long tick, in BodyContext ctx, bool mortal = false)
    {
        float left = HpLeft(part, ctx);
        float sev = Math.Min(damage, left);
        if (Anatomy.Vital(part) && sev >= left) sev = left; // (the head and body bottom out: no health below none)
        Wound w;
        var same = Wounds.Count >= MaxWounds ? Wounds.Where(o => o.Part == part && !o.Regrow).OrderByDescending(o => o.Severity).FirstOrDefault() ?? Wounds[0] : null;
        if (same != null)
        {
            w = same;
            w.Severity += sev;
            w.Peak = Math.Max(w.Peak, w.Severity);
            w.Bleed += sev * Anatomy.Bleed(type) * (mortal ? Balance.MortalBleed : 1f);
            w.Tended = 0;
        }
        else
        {
            w = new Wound { Part = part, Type = type, Severity = sev, Peak = sev, Bleed = sev * Anatomy.Bleed(type) * (mortal ? Balance.MortalBleed : 1f), At = tick, Mortal = mortal && Anatomy.Bleed(type) > 0 };
            Wounds.Add(w);
        }
        bool gone = false, vital = false;
        if (sev > 0 && HpLeft(part, ctx) <= 0)
        {
            if (Anatomy.Vital(part)) vital = true;
            else if (Anatomy.Sense(part) || type is DamageType.Cut or DamageType.Bite or DamageType.Burn or DamageType.Frost)
            {
                Lost |= (ushort)(1 << (int)part);
                Shattered &= (ushort)~(1 << (int)part);
                w.Infection = w.Infection > 0 ? (short)-1 : w.Infection; // (a festering part gone takes the rot with it)
                gone = true;
            }
            else if (!ctx.Race.Regrows) // a crushed limb heals crooked (a body that regrows knits it true)
                Shattered |= (ushort)(1 << (int)part);
        }
        // More than the part had: the rest of the force carries through into the body, so a falling boulder that takes
        // an arm fells its owner too.
        float excess = damage - sev;
        if (excess > 0.5f && !Anatomy.Vital(part))
        {
            var through = Hit(Anatomy.Sense(part) ? BodyPart.Head : BodyPart.Torso, type, excess, tick, ctx);
            vital |= through.VitalOut;
        }
        return new HitResult(w, gone, vital);
    }

    /// <summary>Works out pain, what the body can do and its condition (after anything that changes it).</summary>
    public void Refresh(in BodyContext ctx)
    {
        float pain = 0, bleed = 0;
        foreach (var w in Wounds)
        {
            bleed += w.Bleed;
            if (w.Regrow) continue;
            pain += w.Severity * Anatomy.Pain(w.Type) * (w.Tended > 0 ? 0.75f : 1f);
            if (w.Infected) pain += w.Infection / 1000f * 25f;
        }
        Pain = pain;
        Bleeding = bleed;
        PainShare = pain / ctx.Threshold;
        float painMul = 1f - 0.4f * Math.Min(1f, PainShare);
        float head = HpLeft(BodyPart.Head, ctx) / ctx.PartHp(BodyPart.Head), torso = HpLeft(BodyPart.Torso, ctx) / ctx.PartHp(BodyPart.Torso);
        Consciousness = Math.Clamp(1f - 0.5f * (1f - head) - Hypoxia - Math.Max(0f, 0.8f - Blood), 0.1f, 1f);
        float legs = (Use(BodyPart.LeftLeg, ctx) + Use(BodyPart.RightLeg, ctx)) / 2f;
        Moving = Math.Max(0.15f, legs) * painMul * (0.5f + 0.5f * Consciousness); // legless, it still crawls
        Manipulation = (Use(BodyPart.LeftArm, ctx) + Use(BodyPart.RightArm, ctx)) / 2f * painMul;
        float el = Use(BodyPart.LeftEye, ctx), er = Use(BodyPart.RightEye, ctx);
        Sight = 0.75f * Math.Max(el, er) + 0.25f * Math.Min(el, er);
        float al = Use(BodyPart.LeftEar, ctx), ar = Use(BodyPart.RightEar, ctx);
        Hearing = 0.75f * Math.Max(al, ar) + 0.25f * Math.Min(al, ar);
        float blood = (Blood - Balance.FaintBlood) / (1f - Balance.FaintBlood);
        Condition = Math.Clamp(Math.Min(Math.Min(1f - PainShare, blood), Math.Min(Math.Min(head, torso), 1f - Hypoxia)), 0f, 1f);
    }

    [Flags]
    public enum TickEvents : byte { None = 0, BledOut = 1, Septic = 2, Rotted = 4, Regrown = 8, Healed = 16 }

    /// <summary>
    /// <paramref name="dt"/> ticks of the body: wounds bleed and clot, heal (faster tended, asleep or lying down, slower
    /// festering), fester or not (one roll each, <see cref="Balance.InfectAfter"/> ticks in) and race their infection
    /// against the body's immunity; blood comes back; breath comes back; lost parts of a body that regrows grow back. What
    /// happened is returned (the part lost to rot, or grown back, in <paramref name="part"/>). Breath comes back only
    /// while it is <paramref name="breathing"/>.
    /// </summary>
    public TickEvents Tick(int dt, in BodyContext ctx, float rest, long tick, int seed, bool breathing, out BodyPart part)
    {
        var ev = TickEvents.None;
        part = default;
        float lost = 0;
        for (int i = Wounds.Count - 1; i >= 0; i--)
        {
            var w = Wounds[i];
            if (w.Bleed > 0)
            {
                lost += w.Bleed * dt;
                if (!w.Mortal) w.Bleed *= Math.Max(0f, 1f - dt * (w.Tended > 0 ? 2f : 1f) * ctx.Healing * ctx.Race.Healing / Balance.ClotTicks);
                if (w.Bleed < 1e-7f) w.Bleed = 0;
            }
            float heal = w.Regrow ? Balance.RegrowRate : Balance.HealRate * (w.Tended > 0 ? 1f + w.Tended : 0.5f) * (w.Infected ? 0.3f : 1f) * rest;
            w.Severity -= heal * dt * ctx.Healing * ctx.Race.Healing;
            if (w.Infection == 0 && !w.Regrow && tick - w.At >= Balance.InfectAfter && !IsLost(w.Part))
            {
                float chance = Anatomy.Infect(w.Type) * (1f - 0.8f * w.Tended) / (ctx.Immunity * ctx.Race.Immunity);
                w.Infection = Procedural.Noise.Hash(seed, unchecked((int)w.At), (int)w.Part * 7 + (int)w.Type, 0x1F3C) < chance ? (short)1 : (short)-1;
            }
            if (w.Infected)
            {
                bool tendedLately = w.Tended > 0 && tick - w.TendedAt < Balance.RetendTicks;
                w.Infection = (short)Math.Min(1000, w.Infection + Balance.InfectRate * dt * (tendedLately ? 1f - 0.5f * w.Tended : 1f));
                w.Immunity = (short)Math.Min(1000, w.Immunity + Balance.ImmuneRate * dt * ctx.Immunity * ctx.Race.Immunity * (rest > 1f ? 1.25f : 1f));
                if (w.Immunity >= 1000) w.Infection = -1;
                else if (w.Infection >= 1000)
                {
                    part = w.Part;
                    if (Anatomy.Vital(w.Part)) return ev | TickEvents.Septic;
                    Lost |= (ushort)(1 << (int)w.Part);
                    Shattered &= (ushort)~(1 << (int)w.Part);
                    w.Infection = -1;
                    ev |= TickEvents.Rotted;
                }
            }
            if (w.Severity > 0 || w.Infected || w.Bleed > 0) continue;
            if (w.Regrow)
            {
                Lost &= (ushort)~(1 << (int)w.Part);
                part = w.Part;
                ev |= TickEvents.Regrown;
            }
            else if (w.Peak >= Balance.ScarShare * ctx.PartHp(w.Part) && !IsLost(w.Part))
            {
                if (Scars.Count >= MaxScars) Scars.RemoveAt(0);
                Scars.Add((w.Part, w.Type));
            }
            Wounds.RemoveAt(i);
            ev |= TickEvents.Healed;
        }
        Blood -= lost / ctx.Race.Blood;
        if (Blood <= 0)
        {
            Blood = 0;
            return ev | TickEvents.BledOut;
        }
        if (lost < Balance.BloodRegen * dt) Blood = Math.Min(1f, Blood + Balance.BloodRegen * dt * ctx.Healing * ctx.Race.Healing); // (blood comes back once the bleeding is slight)
        if (Hypoxia > 0 && breathing) Hypoxia = Math.Max(0, Hypoxia - 0.01f * dt);
        if (ctx.Race.Regrows && Lost != 0)
            for (int p = 0; p < Anatomy.PartCount; p++)
            {
                var bp = (BodyPart)p;
                if (!IsLost(bp) || Wounds.Exists(o => o.Part == bp)) continue;
                Wounds.Add(new Wound { Part = bp, Type = DamageType.Blunt, Severity = ctx.PartHp(bp), Peak = 0, At = tick, Infection = -1, Regrow = true });
            }
        return ev;
    }

    /// <summary>Whether a doctor has something to do: a wound untended, or a festering one not tended lately.</summary>
    public bool NeedsTending(long tick)
    {
        foreach (var w in Wounds)
        {
            if (w.Regrow) continue;
            if (w.Tended <= 0 && (w.Severity >= 1f || w.Bleed > 0)) return true;
            if (w.Infected && tick - w.TendedAt >= Balance.RetendTicks) return true;
        }
        return false;
    }

    /// <summary>Bleeding from a wound nobody has bound.</summary>
    public bool BleedingUntended => Wounds.Exists(w => w.Bleed > 0 && w.Tended <= 0);

    /// <summary>
    /// Tends its wounds with a quality (0..1): bleeding cut by it (an artery stops at half or better), festering slowed, and
    /// healing quickened. <paramref name="onlyBleeding"/>: binding its own bleeding, the rest left for a doctor. Returns the
    /// severity tended (what the doctor learns from: a wound already tended teaches nothing until it festers).
    /// </summary>
    public float Tend(float quality, long tick, bool onlyBleeding = false)
    {
        quality = Math.Clamp(quality, 0.05f, 1f);
        float tended = 0;
        foreach (var w in Wounds)
        {
            if (w.Regrow || onlyBleeding && w.Bleed <= 0) continue;
            bool fresh = w.Tended <= 0 && (w.Severity >= 1f || w.Bleed > 0);
            bool festering = w.Infected && tick - w.TendedAt >= Balance.RetendTicks;
            if (!fresh && !festering) continue;
            tended += fresh ? w.Severity : w.Infection / 100f;
            w.Tended = Math.Max(w.Tended, quality);
            w.TendedAt = tick;
            w.Bleed *= 1f - quality;
            if (w.Mortal && quality >= 0.5f) w.Mortal = false;
        }
        return tended;
    }

    /// <summary>Whether a hospital's doctor has something to do for it lying in a hospital bed: a field tending to better (a wound
    /// tended under <see cref="Balance.HospitalCareTo"/> and not looked at for <see cref="Balance.HospitalRound"/> ticks), or
    /// anything a field doctor would tend.</summary>
    public bool NeedsHospitalCare(long tick, long admitted)
    {
        if (NeedsTending(tick)) return true;
        foreach (var w in Wounds)
            if (!w.Regrow && w.Severity >= 1f && w.Tended < Balance.HospitalCareTo && (w.TendedAt < admitted || tick - w.TendedAt >= Balance.HospitalRound)) return true;
        return false;
    }

    /// <summary>
    /// Treats its wounds in a hospital bed with a quality (0..1): like <see cref="Tend"/>, and also every wound tended worse than
    /// that and not looked at for <see cref="Balance.HospitalRound"/> ticks is tended again at it. Returns the severity treated
    /// (what the doctor learns from).
    /// </summary>
    public float Treat(float quality, long tick, long admitted)
    {
        quality = Math.Clamp(quality, 0.05f, 1f);
        float treated = Tend(quality, tick);
        foreach (var w in Wounds)
        {
            if (w.Regrow || w.Severity < 1f || w.Tended >= quality || w.TendedAt == tick || w.TendedAt >= admitted && tick - w.TendedAt < Balance.HospitalRound) continue;
            treated += w.Severity * (quality - Math.Max(0, w.Tended));
            w.Tended = quality;
            w.TendedAt = tick;
            w.Bleed *= 1f - quality;
            if (w.Mortal && quality >= 0.5f) w.Mortal = false;
        }
        return treated;
    }

    /// <summary>Hurt enough to go to a hospital bed: a wound worth the name, a festering one, or blood lost.</summary>
    public bool WantsHospital
    {
        get
        {
            if (Blood < Balance.HospitalBlood) return true;
            foreach (var w in Wounds) if (!w.Regrow && (w.Severity >= Balance.HospitalSeverity || w.Infected)) return true;
            return false;
        }
    }

    /// <summary>Well enough to leave a hospital bed: no wound of note, nothing festering, blood mostly back.</summary>
    public bool Mended
    {
        get
        {
            if (Blood < Balance.HospitalBlood + 0.1f) return false;
            foreach (var w in Wounds) if (!w.Regrow && (w.Severity >= 1f || w.Infected)) return false;
            return true;
        }
    }

    /// <summary>Heals this much severity, the worst wounds first (relics of mending, a thirsting blade).</summary>
    public void Heal(float amount)
    {
        while (amount > 0)
        {
            Wound? worst = null;
            foreach (var w in Wounds) if (!w.Regrow && w.Severity > 0 && (worst == null || w.Severity > worst.Severity)) worst = w;
            if (worst == null) break;
            float take = Math.Min(amount, worst.Severity);
            worst.Severity -= take;
            if (worst.Severity <= 0) worst.Bleed = 0;
            amount -= take;
        }
        if (Wounds.TrueForAll(w => w.Severity <= 0)) Blood = Math.Max(Blood, Balance.FaintBlood + 0.2f);
    }

    /// <summary>Made whole (a mending rite): every wound gone, every lost or crushed part back, blood and breath full. Scars stay.</summary>
    public void RestoreWhole()
    {
        Wounds.Clear();
        Lost = Shattered = 0;
        Blood = 1f;
        Hypoxia = 0;
    }

    /// <summary>Whole again (a relic's second dawn, the dev's hand): every wound and its bleeding gone, blood and breath back.
    /// Lost and shattered parts and scars stay.</summary>
    public void HealAll()
    {
        Wounds.RemoveAll(w => !w.Regrow);
        Blood = 1f;
        Hypoxia = 0;
    }

    /// <summary>
    /// Sets its condition to a share without its wound history (one back from off the map, where its band kept only how
    /// hurt it was): whole, then a tended bruise to its body deep enough to bring it there.
    /// </summary>
    public void SetCondition(float share, in BodyContext ctx, long tick)
    {
        HealAll();
        if (share >= 1f) return;
        float torso = ctx.PartHp(BodyPart.Torso), byPain = ctx.Threshold / Anatomy.Pain(DamageType.Blunt);
        float sev = (1f - Math.Clamp(share, 0.01f, 1f)) * Math.Min(torso, byPain);
        Wounds.Add(new Wound { Part = BodyPart.Torso, Type = DamageType.Blunt, Severity = sev, Peak = sev, Tended = 0.5f, TendedAt = tick, Infection = -1, At = tick });
    }

    // ---- Snapshot -----------------------------------------------------------------------------------------------------

    internal void SnapSave(BinaryWriter w)
    {
        w.Write(Blood); w.Write(Hypoxia); w.Write(Lost); w.Write(Shattered);
        w.Write((byte)Scars.Count);
        foreach (var (p, t) in Scars) { w.Write((byte)p); w.Write((byte)t); }
        w.Write((byte)Wounds.Count);
        foreach (var o in Wounds)
        {
            w.Write((byte)o.Part); w.Write((byte)o.Type); w.Write(o.Severity); w.Write(o.Peak); w.Write(o.Bleed); w.Write(o.Tended); w.Write(o.TendedAt);
            w.Write(o.Infection); w.Write(o.Immunity); w.Write(o.At); w.Write((byte)((o.Mortal ? 1 : 0) | (o.Regrow ? 2 : 0)));
        }
    }

    internal void SnapLoad(BinaryReader r)
    {
        Blood = r.ReadSingle(); Hypoxia = r.ReadSingle(); Lost = r.ReadUInt16(); Shattered = r.ReadUInt16();
        Scars.Clear();
        for (int n = r.ReadByte(); n > 0; n--) Scars.Add(((BodyPart)r.ReadByte(), (DamageType)r.ReadByte()));
        Wounds.Clear();
        for (int n = r.ReadByte(); n > 0; n--)
        {
            var o = new Wound
            {
                Part = (BodyPart)r.ReadByte(), Type = (DamageType)r.ReadByte(), Severity = r.ReadSingle(), Peak = r.ReadSingle(), Bleed = r.ReadSingle(),
                Tended = r.ReadSingle(), TendedAt = r.ReadInt64(), Infection = r.ReadInt16(), Immunity = r.ReadInt16(), At = r.ReadInt64(),
            };
            byte f = r.ReadByte();
            o.Mortal = (f & 1) != 0;
            o.Regrow = (f & 2) != 0;
            Wounds.Add(o);
        }
    }

    internal long Hash()
    {
        long h = BitConverter.SingleToInt32Bits(Blood) * 31L + Lost * 7 + Shattered * 13 + Scars.Count;
        foreach (var o in Wounds)
            h = h * 1000003 + (int)o.Part * 17 + (int)o.Type * 5 + BitConverter.SingleToInt32Bits(o.Severity) + o.Infection * 3 + o.Immunity;
        return h;
    }
}

/// <summary>
/// What one body is made of, against which its injuries are measured: its constitution (resilience: each part's health;
/// healing; fortitude: pain it bears; immunity), its race's body, and frailty (a levy, one of the folk, is built lighter
/// than a champion).
/// </summary>
public readonly record struct BodyContext(Constitution Con, RaceBody Race, float Frailty)
{
    public float Resilience => Con.Resilience / 100f;
    public float Healing => Con.Healing / 100f;
    public float Fortitude => Con.Fortitude / 100f;
    public float Immunity => Con.Immunity / 100f;
    public float PartHp(BodyPart p) => Anatomy.BaseHp(p) * Resilience * Frailty;
    public float Threshold => Balance.PainThreshold * Fortitude * Race.Pain * Frailty;
}

/// <summary>
/// A person's constitution: four numbers rolled when it joins (or taken from its parents at birth), in percent of the
/// average. Most come out near 100 (a bell curve); about one in thirty is an outlier far above or below.
/// </summary>
public readonly record struct Constitution(byte Resilience, byte Healing, byte Fortitude, byte Immunity)
{
    public static readonly Constitution Average = new(100, 100, 100, 100);
    public const int Min = 45, Max = 160;

    public static readonly string[] Names = ["Resilience", "Healing", "Fortitude", "Immunity"];

    public byte this[int i] => i switch { 0 => Resilience, 1 => Healing, 2 => Fortitude, _ => Immunity };

    /// <summary>One stat: the sum of four hashed rolls (a bell around 100, most within ±12), or now and then an outlier
    /// 30-55 off.</summary>
    public static byte Roll(int seed, int stat)
    {
        float H(int k) => Procedural.Noise.Hash(seed, stat * 17 + k, 0xC0, 0x57A7);
        float z = (H(0) + H(1) + H(2) + H(3) - 2f) / 0.577f; // ~N(0, 1)
        float v = 100f + 10f * Math.Clamp(z, -2.5f, 2.5f);
        if (H(4) < 0.033f) v = 100f + (H(5) < 0.5f ? -1f : 1f) * (30f + 25f * H(6)); // a rare outlier
        return (byte)Math.Clamp((int)MathF.Round(v), Min, Max);
    }

    public static Constitution Roll(int seed) => new(Roll(seed, 0), Roll(seed, 1), Roll(seed, 2), Roll(seed, 3));

    /// <summary>A child's: each stat between its parents', give or take a little (and its own rare outlier).</summary>
    public static Constitution Inherit(Constitution a, Constitution b, int seed)
    {
        byte Mix(int i)
        {
            float own = Roll(seed, i);
            float mid = (a[i] + b[i]) / 2f;
            return (byte)Math.Clamp((int)MathF.Round(mid + (own - 100f) * 0.6f), Min, Max);
        }
        return new(Mix(0), Mix(1), Mix(2), Mix(3));
    }

    /// <summary>The word for one stat (index 0..3) at its value; "" for the plain middle.</summary>
    public static string Word(int stat, int v)
    {
        int band = v < 75 ? 0 : v < 90 ? 1 : v <= 110 ? 2 : v <= 125 ? 3 : 4;
        return Words[Math.Clamp(stat, 0, 3)][band];
    }

    private static readonly string[][] Words =
    [
        ["fragile", "delicate", "", "sturdy", "iron-boned"],
        ["slow to mend", "slow-healing", "", "quick to mend", "heals like a hound"],
        ["wilts at pain", "tender", "", "stoic", "unflinching"],
        ["sickly", "prone to fever", "", "hale", "never sickens"],
    ];

    /// <summary>"sturdy, stoic": the words for its notable stats (none: "").</summary>
    public string Describe()
    {
        var c = this;
        return string.Join(", ", Enumerable.Range(0, 4).Select(i => Word(i, c[i])).Where(s => s.Length > 0));
    }
}
