using DoomSharp.Core;
using DoomSharp.Data;
using DoomSharp.Platform;
using DoomSharp.Rendering;
using Serilog;
using Serilog.Events;

namespace DoomSharp.Game;

/// <summary>
/// Combat-side MapObject members: P_SpawnMissile / P_SpawnPlayerMissile /
/// P_CheckMissileSpawn (p_mobj.c:865-988), P_TeleportMove / PIT_StompThing
/// (p_map.c:84-200), the sound-origin helper, and the game-state aliases
/// the C reads as globals.
/// </summary>
public static partial class MapObject
{
    // ---- game-state aliases (doomstat.h globals) ----
    public static GameMode GameMode => GameContext.GameMode;
    public static bool Commercial => GameContext.GameMode == GameMode.Commercial;
    public static bool Shareware => GameContext.GameMode == GameMode.Shareware;
    public static bool FastParm => GameContext.FastParm;
    public static int GameEpisode => GameContext.GameEpisode;
    public static int GameMap => GameContext.GameMap;
    public static bool[] PlayerInGame => GameContext.PlayerInGame;
    public static Player?[] Players => GameContext.Players;

    /// <summary>
    /// SoundOrigin for a mobj — the C passes <c>mobj_t*</c> as the sound
    /// origin; the platform layer models origins as position/angle
    /// records (DOOM-040b deviation 2).
    /// </summary>
    public static SoundOrigin SoundOriginOf(Mobj mo)
    {
        return new SoundOrigin(mo.X, mo.Y, mo.Angle);
    }

    // ------------------------------------------------------------------
    // P_CheckMissileSpawn (p_mobj.c:865-884)
    // ------------------------------------------------------------------

    /// <summary>
    /// Moves the missile forward a bit and possibly explodes it right
    /// there.
    /// </summary>
    public static void CheckMissileSpawn(Mobj th)
    {
        th.Tics -= PRandom() & 3;
        if (th.Tics < 1)
        {
            th.Tics = 1;
        }

        // move a little forward so an angle can be computed if it
        // immediately explodes
        th.X += th.MomX >> 1;
        th.Y += th.MomY >> 1;
        th.Z += th.MomZ >> 1;

        if (!TryMove(th, th.X, th.Y))
        {
            ExplodeMissile(th);
        }
    }

    // ------------------------------------------------------------------
    // P_SpawnMissile (p_mobj.c:890-927)
    // ------------------------------------------------------------------

    public static Mobj SpawnMissile(Mobj source, Mobj dest, int type)
    {
        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("SpawnMissile(source={Source}, dest={Dest}, type={Type})", source.Type, dest.Type, type);
        }

        var th = SpawnMobj(source.X, source.Y, source.Z + 4 * 8 * FixedPoint.FracUnit, type);

        if (th.Info.SeeSound != 0)
        {
            GameContext.StartSoundAt(SoundOriginOf(th), th.Info.SeeSound);
        }

        th.Target = source;     // where it came from
        uint an = RendererMath.PointToAngle2(source.X, source.Y, dest.X, dest.Y);

        // fuzzy player
        if ((dest.Flags & MobjFlags.Shadow) != 0)
        {
            an += (uint)((PRandom() - PRandom()) << 20);
        }

        th.Angle = an;
        an >>= AngleTables.AngleToFineShift;
        th.MomX = FixedPoint.FixedMul(th.Info.Speed, AngleTables.FineCosine[an]);
        th.MomY = FixedPoint.FixedMul(th.Info.Speed, AngleTables.FineSine[an]);

        int dist = AproxDistance(dest.X - source.X, dest.Y - source.Y);
        dist /= th.Info.Speed;

        if (dist < 1)
        {
            dist = 1;
        }

        th.MomZ = (dest.Z - source.Z) / dist;
        CheckMissileSpawn(th);

        return th;
    }

    // ------------------------------------------------------------------
    // P_SpawnPlayerMissile (p_mobj.c:935-987)
    // ------------------------------------------------------------------

    /// <summary>Tries to aim at a nearby monster.</summary>
    public static Mobj SpawnPlayerMissile(Mobj source, int type)
    {
        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("SpawnPlayerMissile(type={Type})", type);
        }

        // see which target is to be aimed at
        uint an = source.Angle;
        int slope = LineAttack.AimLineAttack(source, an, 16 * 64 * FixedPoint.FracUnit);

        if (LineAttack.LineTarget is null)
        {
            an += 1u << 26;
            slope = LineAttack.AimLineAttack(source, an, 16 * 64 * FixedPoint.FracUnit);

            if (LineAttack.LineTarget is null)
            {
                an -= 2u << 26;
                slope = LineAttack.AimLineAttack(source, an, 16 * 64 * FixedPoint.FracUnit);
            }

            if (LineAttack.LineTarget is null)
            {
                an = source.Angle;
                slope = 0;
            }
        }

        int x = source.X;
        int y = source.Y;
        int z = source.Z + 4 * 8 * FixedPoint.FracUnit;

        var th = SpawnMobj(x, y, z, type);

        if (th.Info.SeeSound != 0)
        {
            GameContext.StartSoundAt(SoundOriginOf(th), th.Info.SeeSound);
        }

        th.Target = source;
        th.Angle = an;
        th.MomX = FixedPoint.FixedMul(th.Info.Speed, AngleTables.FineCosine[an >> AngleTables.AngleToFineShift]);
        th.MomY = FixedPoint.FixedMul(th.Info.Speed, AngleTables.FineSine[an >> AngleTables.AngleToFineShift]);
        th.MomZ = FixedPoint.FixedMul(th.Info.Speed, slope);

        CheckMissileSpawn(th);
        return th;
    }

    // ------------------------------------------------------------------
    // TELEPORT MOVE (p_map.c:84-200)
    // ------------------------------------------------------------------

    /// <summary>PIT_StompThing (p_map.c:88-116).</summary>
    private static bool StompThing(Mobj thing)
    {
        if ((thing.Flags & MobjFlags.Shootable) == 0)
        {
            return true;
        }

        int blockDist = thing.Radius + _tmThing!.Radius;

        if (Math.Abs(thing.X - _tmX) >= blockDist
            || Math.Abs(thing.Y - _tmY) >= blockDist)
        {
            // didn't hit it
            return true;
        }

        // don't clip against self
        if (thing == _tmThing)
        {
            return true;
        }

        // monsters don't stomp things except on boss level
        if (_tmThing.Player is null && GameMap != 30)
        {
            return false;
        }

        DamageAndPickups.DamageMobj(thing, _tmThing, _tmThing, 10000);

        return true;
    }

    /// <summary>P_TeleportMove (p_map.c:122-192).</summary>
    public static bool TeleportMove(Mobj thing, int x, int y)
    {
        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("TeleportMove(type={Type}, x={X}, y={Y})", thing.Type, x, y);
        }

        // kill anything occupying the position
        _tmThing = thing;
        _tmFlags = thing.Flags;

        _tmX = x;
        _tmY = y;

        _tmBBox[BBox.Top] = y + thing.Radius;
        _tmBBox[BBox.Bottom] = y - thing.Radius;
        _tmBBox[BBox.Right] = x + thing.Radius;
        _tmBBox[BBox.Left] = x - thing.Radius;

        var newSubSec = RendererMath.PointInSubsector(x, y, Level!);
        CeilingLine = null;

        // The base floor/ceiling is from the subsector that contains the
        // point. Any contacted lines the step closer together will adjust them.
        int ssIndex = Array.IndexOf(Level!.Subsectors, newSubSec);
        int secIndex = SubsectorSector(ssIndex);
        _tmFloorZ = _tmDropOffZ = Level.Sectors[secIndex].FloorHeight;
        _tmCeilingZ = Level.Sectors[secIndex].CeilingHeight;

        ValidCount++;
        _numSpechit = 0;

        // stomp on any things contacted
        int xl = (_tmBBox[BBox.Left] - GameLevel.BlockMapOrgX - MaxRadius) >> GameLevel.MapBlockShift;
        int xh = (_tmBBox[BBox.Right] - GameLevel.BlockMapOrgX + MaxRadius) >> GameLevel.MapBlockShift;
        int yl = (_tmBBox[BBox.Bottom] - GameLevel.BlockMapOrgY - MaxRadius) >> GameLevel.MapBlockShift;
        int yh = (_tmBBox[BBox.Top] - GameLevel.BlockMapOrgY + MaxRadius) >> GameLevel.MapBlockShift;

        for (int bx = xl; bx <= xh; bx++)
        {
            for (int by = yl; by <= yh; by++)
            {
                if (!BlockThingsIterator(bx, by, StompThing))
                {
                    return false;
                }
            }
        }

        // the move is ok, so link the thing into its new position
        UnsetThingPosition(thing);

        thing.FloorZ = _tmFloorZ;
        thing.CeilingZ = _tmCeilingZ;
        thing.X = x;
        thing.Y = y;

        SetThingPosition(thing);

        return true;
    }
}
