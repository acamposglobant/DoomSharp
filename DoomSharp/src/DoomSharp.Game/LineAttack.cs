using DoomSharp.Core;
using DoomSharp.Data;
using DoomSharp.Platform;
using Serilog;
using Serilog.Events;

namespace DoomSharp.Game;

/// <summary>
/// Port of the p_map.c combat and use paths: PTR_AimTraverse,
/// PTR_ShootTraverse, P_AimLineAttack, P_LineAttack, PTR_UseTraverse,
/// P_UseLines, PIT_RadiusAttack, P_RadiusAttack; the puff/blood spawners
/// (p_mobj.c:807-860); and A_BFGSpray (p_pspr.c:819-850).
/// </summary>
public static class LineAttack
{
    private static ILogger Log => Serilog.Log.ForContext(typeof(LineAttack));

    /// <summary>MELEERANGE (p_local.h:57).</summary>
    public const int MeleeRange = 64 * FixedPoint.FracUnit;

    /// <summary>MISSILERANGE (p_local.h:58).</summary>
    public const int MissileRange = 32 * 64 * FixedPoint.FracUnit;

    /// <summary>USERANGE (p_local.h:56).</summary>
    public const int UseRange = 64 * FixedPoint.FracUnit;

    /// <summary>MAXRADIUS (p_local.h:51).</summary>
    public const int MaxRadius = 32 * FixedPoint.FracUnit;

    // ---- p_map.c attack globals ----

    /// <summary>linetarget — who got hit (or NULL).</summary>
    public static Mobj? LineTarget;

    private static Mobj? _shootThing;

    /// <summary>shootz — height if not aiming up or down.</summary>
    private static int _shootZ;

    private static int _laDamage;

    /// <summary>attackrange — also read by P_SpawnPuff (p_mobj.c:823).</summary>
    public static int AttackRange { get; private set; }

    private static int _aimSlope;

    /// <summary>topslope / bottomslope — slopes to top and bottom of target (shared with p_sight.c).</summary>
    internal static int TopSlope;
    internal static int BottomSlope;

    // ------------------------------------------------------------------
    // P_SpawnPuff / P_SpawnBlood (p_mobj.c:807-860)
    // ------------------------------------------------------------------

    public static void SpawnPuff(int x, int y, int z)
    {
        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("SpawnPuff({X}, {Y}, {Z})", x, y, z);
        }

        z += (MapObject.PRandom() - MapObject.PRandom()) << 10;

        var th = MapObject.SpawnMobj(x, y, z, MobjType.Puff);
        th.MomZ = FixedPoint.FracUnit;
        th.Tics -= MapObject.PRandom() & 3;

        if (th.Tics < 1)
        {
            th.Tics = 1;
        }

        // don't make punches spark on the wall
        if (AttackRange == MeleeRange)
        {
            MapObject.SetMobjState(th, PlayerStates.Puff3);
        }
    }

    public static void SpawnBlood(int x, int y, int z, int damage)
    {
        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("SpawnBlood({X}, {Y}, {Z}, damage={Damage})", x, y, z, damage);
        }

        z += (MapObject.PRandom() - MapObject.PRandom()) << 10;
        var th = MapObject.SpawnMobj(x, y, z, MobjType.Blood);
        th.MomZ = FixedPoint.FracUnit * 2;
        th.Tics -= MapObject.PRandom() & 3;

        if (th.Tics < 1)
        {
            th.Tics = 1;
        }

        if (damage <= 12 && damage >= 9)
        {
            MapObject.SetMobjState(th, PlayerStates.Blood2);
        }
        else if (damage < 9)
        {
            MapObject.SetMobjState(th, PlayerStates.Blood3);
        }
    }

    // ------------------------------------------------------------------
    // PTR_AimTraverse (p_map.c:824-905)
    // ------------------------------------------------------------------

    /// <summary>Sets linetarget and aimslope when a target is aimed at.</summary>
    private static bool AimTraverse(MapObject.Intercept inHit)
    {
        var level = MapObject.Level!;

        if (inHit.IsALine)
        {
            var li = inHit.Line!;

            if ((li.Flags & LineDefFlags.TwoSided) == 0)
            {
                return false;       // stop
            }

            // Crosses a two sided line. A two sided line will restrict
            // the possible target ranges.
            MapObject.LineOpening(li);

            if (MapObject.OpenBottom >= MapObject.OpenTop)
            {
                return false;       // stop
            }

            int dist = FixedPoint.FixedMul(AttackRange, inHit.Frac);

            var front = level.Sectors[li.FrontSector];
            var back = level.Sectors[li.BackSector];

            if (front.FloorHeight != back.FloorHeight)
            {
                int slope = FixedPoint.FixedDiv(MapObject.OpenBottom - _shootZ, dist);
                if (slope > BottomSlope)
                {
                    BottomSlope = slope;
                }
            }

            if (front.CeilingHeight != back.CeilingHeight)
            {
                int slope = FixedPoint.FixedDiv(MapObject.OpenTop - _shootZ, dist);
                if (slope < TopSlope)
                {
                    TopSlope = slope;
                }
            }

            if (TopSlope <= BottomSlope)
            {
                return false;       // stop
            }

            return true;            // shot continues
        }

        // shoot a thing
        var th = inHit.Thing!;
        if (th == _shootThing)
        {
            return true;            // can't shoot self
        }

        if ((th.Flags & MobjFlags.Shootable) == 0)
        {
            return true;            // corpse or something
        }

        // check angles to see if the thing can be aimed at
        int thingDist = FixedPoint.FixedMul(AttackRange, inHit.Frac);
        int thingTopSlope = FixedPoint.FixedDiv(th.Z + th.Height - _shootZ, thingDist);

        if (thingTopSlope < BottomSlope)
        {
            return true;            // shot over the thing
        }

        int thingBottomSlope = FixedPoint.FixedDiv(th.Z - _shootZ, thingDist);

        if (thingBottomSlope > TopSlope)
        {
            return true;            // shot under the thing
        }

        // this thing can be hit!
        if (thingTopSlope > TopSlope)
        {
            thingTopSlope = TopSlope;
        }

        if (thingBottomSlope < BottomSlope)
        {
            thingBottomSlope = BottomSlope;
        }

        _aimSlope = (thingTopSlope + thingBottomSlope) / 2;
        LineTarget = th;

        return false;               // don't go any farther
    }

    // ------------------------------------------------------------------
    // PTR_ShootTraverse (p_map.c:911-1015)
    // ------------------------------------------------------------------

    private static bool ShootTraverse(MapObject.Intercept inHit)
    {
        var level = MapObject.Level!;
        var trace = MapObject.Trace;

        if (inHit.IsALine)
        {
            var li = inHit.Line!;

            if (li.Special != 0)
            {
                LevelSpecials.CallShootSpecialLine(_shootThing!, li);
            }

            bool hitLine = (li.Flags & LineDefFlags.TwoSided) == 0;

            if (!hitLine)
            {
                // crosses a two sided line
                MapObject.LineOpening(li);

                int dist = FixedPoint.FixedMul(AttackRange, inHit.Frac);

                var front = level.Sectors[li.FrontSector];
                var back = level.Sectors[li.BackSector];

                if (front.FloorHeight != back.FloorHeight)
                {
                    int slope = FixedPoint.FixedDiv(MapObject.OpenBottom - _shootZ, dist);
                    if (slope > _aimSlope)
                    {
                        hitLine = true;
                    }
                }

                if (!hitLine && front.CeilingHeight != back.CeilingHeight)
                {
                    int slope = FixedPoint.FixedDiv(MapObject.OpenTop - _shootZ, dist);
                    if (slope < _aimSlope)
                    {
                        hitLine = true;
                    }
                }

                if (!hitLine)
                {
                    // shot continues
                    return true;
                }
            }

            // hit line: position a bit closer
            int frac = inHit.Frac - FixedPoint.FixedDiv(4 * FixedPoint.FracUnit, AttackRange);
            int x = trace.X + FixedPoint.FixedMul(trace.Dx, frac);
            int y = trace.Y + FixedPoint.FixedMul(trace.Dy, frac);
            int z = _shootZ + FixedPoint.FixedMul(_aimSlope, FixedPoint.FixedMul(frac, AttackRange));

            var frontSector = level.Sectors[li.FrontSector];
            if (frontSector.CeilingFlat == MapObject.SkyFlatNum)
            {
                // don't shoot the sky!
                if (z > frontSector.CeilingHeight)
                {
                    return false;
                }

                // it's a sky hack wall
                if (li.BackSector != -1
                    && level.Sectors[li.BackSector].CeilingFlat == MapObject.SkyFlatNum)
                {
                    return false;
                }
            }

            // Spawn bullet puffs.
            SpawnPuff(x, y, z);

            // don't go any farther
            return false;
        }

        // shoot a thing
        var th = inHit.Thing!;
        if (th == _shootThing)
        {
            return true;        // can't shoot self
        }

        if ((th.Flags & MobjFlags.Shootable) == 0)
        {
            return true;        // corpse or something
        }

        // check angles to see if the thing can be aimed at
        int thingDist = FixedPoint.FixedMul(AttackRange, inHit.Frac);
        int thingTopSlope = FixedPoint.FixedDiv(th.Z + th.Height - _shootZ, thingDist);

        if (thingTopSlope < _aimSlope)
        {
            return true;        // shot over the thing
        }

        int thingBottomSlope = FixedPoint.FixedDiv(th.Z - _shootZ, thingDist);

        if (thingBottomSlope > _aimSlope)
        {
            return true;        // shot under the thing
        }

        // hit thing: position a bit closer
        int hitFrac = inHit.Frac - FixedPoint.FixedDiv(10 * FixedPoint.FracUnit, AttackRange);

        int hitX = trace.X + FixedPoint.FixedMul(trace.Dx, hitFrac);
        int hitY = trace.Y + FixedPoint.FixedMul(trace.Dy, hitFrac);
        int hitZ = _shootZ + FixedPoint.FixedMul(_aimSlope, FixedPoint.FixedMul(hitFrac, AttackRange));

        // Spawn bullet puffs or blod spots, depending on target type.
        if ((th.Flags & MobjFlags.NoBlood) != 0)
        {
            SpawnPuff(hitX, hitY, hitZ);
        }
        else
        {
            SpawnBlood(hitX, hitY, hitZ, _laDamage);
        }

        if (_laDamage != 0)
        {
            DamageAndPickups.DamageMobj(th, _shootThing, _shootThing, _laDamage);
        }

        // don't go any farther
        return false;
    }

    // ------------------------------------------------------------------
    // P_AimLineAttack (p_map.c:1021-1055)
    // ------------------------------------------------------------------

    public static int AimLineAttack(Mobj t1, uint angle, int distance)
    {
        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("AimLineAttack(type={Type}, angle={Angle}, distance={Distance})", t1.Type, angle, distance);
        }

        angle >>= AngleTables.AngleToFineShift;
        _shootThing = t1;

        int x2 = t1.X + (distance >> FixedPoint.FracBits) * AngleTables.FineCosine[angle];
        int y2 = t1.Y + (distance >> FixedPoint.FracBits) * AngleTables.FineSine[angle];
        _shootZ = t1.Z + (t1.Height >> 1) + 8 * FixedPoint.FracUnit;

        // can't shoot outside view angles
        TopSlope = 100 * FixedPoint.FracUnit / 160;
        BottomSlope = -100 * FixedPoint.FracUnit / 160;

        AttackRange = distance;
        LineTarget = null;

        MapObject.PathTraverse(t1.X, t1.Y, x2, y2, MapObject.PtAddLines | MapObject.PtAddThings, AimTraverse);

        if (LineTarget is not null)
        {
            return _aimSlope;
        }

        return 0;
    }

    // ------------------------------------------------------------------
    // P_LineAttack (p_map.c:1062-1088)
    // ------------------------------------------------------------------

    /// <summary>If damage == 0, it is just a test trace that will leave linetarget set.</summary>
    public static void Attack(Mobj t1, uint angle, int distance, int slope, int damage)
    {
        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("LineAttack(type={Type}, angle={Angle}, distance={Distance}, slope={Slope}, damage={Damage})",
                t1.Type, angle, distance, slope, damage);
        }

        angle >>= AngleTables.AngleToFineShift;
        _shootThing = t1;
        _laDamage = damage;
        int x2 = t1.X + (distance >> FixedPoint.FracBits) * AngleTables.FineCosine[angle];
        int y2 = t1.Y + (distance >> FixedPoint.FracBits) * AngleTables.FineSine[angle];
        _shootZ = t1.Z + (t1.Height >> 1) + 8 * FixedPoint.FracUnit;
        AttackRange = distance;
        _aimSlope = slope;

        MapObject.PathTraverse(t1.X, t1.Y, x2, y2, MapObject.PtAddLines | MapObject.PtAddThings, ShootTraverse);
    }

    // ------------------------------------------------------------------
    // USE LINES (p_map.c:1094-1150)
    // ------------------------------------------------------------------

    private static Mobj? _useThing;

    /// <summary>PTR_UseTraverse (p_map.c:1097-1125).</summary>
    private static bool UseTraverse(MapObject.Intercept inHit)
    {
        var line = inHit.Line!;

        if (line.Special == 0)
        {
            MapObject.LineOpening(line);
            if (MapObject.OpenRange <= 0)
            {
                GameContext.StartSoundAt(MapObject.SoundOriginOf(_useThing!), SfxId.Noway);

                // can't use through a wall
                return false;
            }

            // not a special line, but keep checking
            return true;
        }

        int side = 0;
        if (MapObject.PointOnLineSide(_useThing!.X, _useThing.Y, line) == 1)
        {
            side = 1;
        }

        LevelSpecials.CallUseSpecialLine(_useThing, line, side);

        // can't use for than one special line in a row
        return false;
    }

    /// <summary>P_UseLines (p_map.c:1132-1150): looks for special lines in front of the player to activate.</summary>
    public static void UseLines(Player player)
    {
        Log.Verbose("UseLines()");

        _useThing = player.Mo!;

        uint angle = player.Mo!.Angle >> AngleTables.AngleToFineShift;

        int x1 = player.Mo.X;
        int y1 = player.Mo.Y;
        int x2 = x1 + (UseRange >> FixedPoint.FracBits) * AngleTables.FineCosine[angle];
        int y2 = y1 + (UseRange >> FixedPoint.FracBits) * AngleTables.FineSine[angle];

        MapObject.PathTraverse(x1, y1, x2, y2, MapObject.PtAddLines, UseTraverse);
    }

    // ------------------------------------------------------------------
    // RADIUS ATTACK (p_map.c:1156-1230)
    // ------------------------------------------------------------------

    private static Mobj? _bombSpot;
    private static Mobj? _bombSource;
    private static int _bombDamage;

    /// <summary>PIT_RadiusAttack (p_map.c:1167-1200): "bombsource" is the creature that caused the explosion at "bombspot".</summary>
    private static bool RadiusAttackPit(Mobj thing)
    {
        if ((thing.Flags & MobjFlags.Shootable) == 0)
        {
            return true;
        }

        // Boss spider and cyborg take no damage from concussion.
        if (thing.Type == MobjType.Cyborg || thing.Type == MobjType.Spider)
        {
            return true;
        }

        int dx = Math.Abs(thing.X - _bombSpot!.X);
        int dy = Math.Abs(thing.Y - _bombSpot.Y);

        int dist = dx > dy ? dx : dy;
        dist = (dist - thing.Radius) >> FixedPoint.FracBits;

        if (dist < 0)
        {
            dist = 0;
        }

        if (dist >= _bombDamage)
        {
            return true;    // out of range
        }

        if (EnemyAI.CheckSight(thing, _bombSpot))
        {
            // must be in direct path
            DamageAndPickups.DamageMobj(thing, _bombSpot, _bombSource, _bombDamage - dist);
        }

        return true;
    }

    /// <summary>P_RadiusAttack (p_map.c:1207-1230): source is the creature that caused the explosion at spot.</summary>
    public static void RadiusAttack(Mobj spot, Mobj? source, int damage)
    {
        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("RadiusAttack(spot={Spot}, damage={Damage})", spot.Type, damage);
        }

        // The C computes dist = (damage+MAXRADIUS)<<FRACBITS with 32-bit
        // wraparound: MAXRADIUS<<FRACBITS is 2^37, so only damage<<FRACBITS
        // survives. Preserved exactly (unchecked shift).
        int dist = unchecked((damage + MaxRadius) << FixedPoint.FracBits);
        int yh = (spot.Y + dist - GameLevel.BlockMapOrgY) >> GameLevel.MapBlockShift;
        int yl = (spot.Y - dist - GameLevel.BlockMapOrgY) >> GameLevel.MapBlockShift;
        int xh = (spot.X + dist - GameLevel.BlockMapOrgX) >> GameLevel.MapBlockShift;
        int xl = (spot.X - dist - GameLevel.BlockMapOrgX) >> GameLevel.MapBlockShift;
        _bombSpot = spot;
        _bombSource = source;
        _bombDamage = damage;

        for (int y = yl; y <= yh; y++)
        {
            for (int x = xl; x <= xh; x++)
            {
                MapObject.BlockThingsIterator(x, y, RadiusAttackPit);
            }
        }
    }

    // ------------------------------------------------------------------
    // A_BFGSpray (p_pspr.c:819-850)
    // ------------------------------------------------------------------

    /// <summary>Spawn a BFG explosion on every monster in view.</summary>
    public static void BfgSpray(Mobj mo)
    {
        Log.Verbose("A_BFGSpray()");

        // offset angles from its attack angle
        for (int i = 0; i < 40; i++)
        {
            uint an = mo.Angle - AngleTables.Ang90 / 2 + AngleTables.Ang90 / 40 * (uint)i;

            // mo->target is the originator (player) of the missile
            AimLineAttack(mo.Target!, an, 16 * 64 * FixedPoint.FracUnit);

            if (LineTarget is null)
            {
                continue;
            }

            MapObject.SpawnMobj(
                LineTarget.X, LineTarget.Y,
                LineTarget.Z + (LineTarget.Height >> 2),
                MobjType.ExtraBfg);

            int damage = 0;
            for (int j = 0; j < 15; j++)
            {
                damage += (MapObject.PRandom() & 7) + 1;
            }

            DamageAndPickups.DamageMobj(LineTarget, mo.Target, mo.Target, damage);
        }
    }
}
