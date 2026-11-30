using DoomSharp.Core;
using DoomSharp.Data;
using DoomSharp.Platform;
using DoomSharp.Rendering;
using Serilog;
using Serilog.Events;

namespace DoomSharp.Game;

/// <summary>
/// Port of p_enemy.c (enemy thinking, AI, and the monster action
/// functions) and p_sight.c (P_CheckSight: REJECT lookup plus BSP
/// line-of-sight traversal).
/// </summary>
public static class EnemyAI
{
    private static ILogger Log => Serilog.Log.ForContext(typeof(EnemyAI));

    /// <summary>BASETHRESHOLD (p_local.h:61).</summary>
    public const int BaseThreshold = 100;

    // ------------------------------------------------------------------
    // p_sight.c: P_CheckSight
    // ------------------------------------------------------------------

    private static int _sightZStart;        // eye z of looker
    private static MapObject.DivLine _strace;   // from t1 to t2
    private static int _t2x;
    private static int _t2y;

    /// <summary>sightcounts[2] (p_sight.c:47): [0] REJECT rejections, [1] BSP traversals.</summary>
    public static readonly int[] SightCounts = new int[2];

    /// <summary>
    /// P_DivlineSide (p_sight.c:55-100): returns side 0 (front), 1 (back),
    /// or 2 (on). The <c>dy == 0</c> branch compares <c>x</c> with
    /// <c>node->y</c> in the original — preserved verbatim (behavior
    /// before redesign).
    /// </summary>
    public static int DivlineSide(int x, int y, in MapObject.DivLine node)
    {
        if (node.Dx == 0)
        {
            if (x == node.X)
            {
                return 2;
            }

            if (x <= node.X)
            {
                return node.Dy > 0 ? 1 : 0;
            }

            return node.Dy < 0 ? 1 : 0;
        }

        if (node.Dy == 0)
        {
            if (x == node.Y)        // sic: the C compares x with node->y
            {
                return 2;
            }

            if (y <= node.Y)
            {
                return node.Dx < 0 ? 1 : 0;
            }

            return node.Dx > 0 ? 1 : 0;
        }

        int dx = x - node.X;
        int dy = y - node.Y;

        int left = (node.Dy >> FixedPoint.FracBits) * (dx >> FixedPoint.FracBits);
        int right = (dy >> FixedPoint.FracBits) * (node.Dx >> FixedPoint.FracBits);

        if (right < left)
        {
            return 0;   // front side
        }

        if (left == right)
        {
            return 2;
        }

        return 1;       // back side
    }

    /// <summary>P_InterceptVector2 (p_sight.c:109-127): fractional intercept along the first divline.</summary>
    public static int InterceptVector2(in MapObject.DivLine v2, in MapObject.DivLine v1)
    {
        int den = FixedPoint.FixedMul(v1.Dy >> 8, v2.Dx) - FixedPoint.FixedMul(v1.Dx >> 8, v2.Dy);

        if (den == 0)
        {
            return 0;
        }

        int num = FixedPoint.FixedMul((v1.X - v2.X) >> 8, v1.Dy)
                  + FixedPoint.FixedMul((v2.Y - v1.Y) >> 8, v1.Dx);
        return FixedPoint.FixedDiv(num, den);
    }

    /// <summary>P_CrossSubsector (p_sight.c:134-245): true if strace crosses the given subsector successfully.</summary>
    private static bool CrossSubsector(int num)
    {
        var level = MapObject.Level!;

        if (num >= level.Subsectors.Length)
        {
            throw new DoomFatalException($"P_CrossSubsector: ss {num} with numss = {level.Subsectors.Length}");
        }

        var sub = level.Subsectors[num];

        // check lines
        int count = sub.NumSegs;
        int segIndex = sub.FirstSeg;

        for (; count != 0; segIndex++, count--)
        {
            var seg = level.Segs[segIndex];
            var line = level.Lines[seg.LineDef];

            // allready checked other side?
            if (line.ValidCount == MapObject.ValidCount)
            {
                continue;
            }

            line.ValidCount = MapObject.ValidCount;

            var v1 = level.Vertexes[line.V1];
            var v2 = level.Vertexes[line.V2];
            int s1 = DivlineSide(v1.X, v1.Y, _strace);
            int s2 = DivlineSide(v2.X, v2.Y, _strace);

            // line isn't crossed?
            if (s1 == s2)
            {
                continue;
            }

            var divl = new MapObject.DivLine
            {
                X = v1.X,
                Y = v1.Y,
                Dx = v2.X - v1.X,
                Dy = v2.Y - v1.Y,
            };
            s1 = DivlineSide(_strace.X, _strace.Y, divl);
            s2 = DivlineSide(_t2x, _t2y, divl);

            // line isn't crossed?
            if (s1 == s2)
            {
                continue;
            }

            // stop because it is not two sided anyway
            if ((line.Flags & LineDefFlags.TwoSided) == 0)
            {
                return false;
            }

            // crosses a two sided line
            var front = level.Sectors[seg.FrontSector];
            var back = level.Sectors[seg.BackSector];

            // no wall to block sight with?
            if (front.FloorHeight == back.FloorHeight
                && front.CeilingHeight == back.CeilingHeight)
            {
                continue;
            }

            // possible occluder because of ceiling height differences
            int openTop = front.CeilingHeight < back.CeilingHeight
                ? front.CeilingHeight
                : back.CeilingHeight;

            // because of floor height differences
            int openBottom = front.FloorHeight > back.FloorHeight
                ? front.FloorHeight
                : back.FloorHeight;

            // quick test for totally closed doors
            if (openBottom >= openTop)
            {
                return false;   // stop
            }

            int frac = InterceptVector2(_strace, divl);

            if (front.FloorHeight != back.FloorHeight)
            {
                int slope = FixedPoint.FixedDiv(openBottom - _sightZStart, frac);
                if (slope > LineAttack.BottomSlope)
                {
                    LineAttack.BottomSlope = slope;
                }
            }

            if (front.CeilingHeight != back.CeilingHeight)
            {
                int slope = FixedPoint.FixedDiv(openTop - _sightZStart, frac);
                if (slope < LineAttack.TopSlope)
                {
                    LineAttack.TopSlope = slope;
                }
            }

            if (LineAttack.TopSlope <= LineAttack.BottomSlope)
            {
                return false;   // stop
            }
        }

        // passed the subsector ok
        return true;
    }

    /// <summary>P_CrossBSPNode (p_sight.c:253-290): true if strace crosses the given node successfully.</summary>
    private static bool CrossBSPNode(int bspNum)
    {
        if ((bspNum & NodeFlags.SubSector) != 0)
        {
            if (bspNum == -1)
            {
                return CrossSubsector(0);
            }

            return CrossSubsector(bspNum & ~NodeFlags.SubSector);
        }

        var bsp = MapObject.Level!.Nodes[bspNum];
        var partition = new MapObject.DivLine { X = bsp.X, Y = bsp.Y, Dx = bsp.Dx, Dy = bsp.Dy };

        // decide which side the start point is on
        int side = DivlineSide(_strace.X, _strace.Y, partition);
        if (side == 2)
        {
            side = 0;   // an "on" should cross both sides
        }

        // cross the starting side
        if (!CrossBSPNode(bsp.Children[side]))
        {
            return false;
        }

        // the partition plane is crossed here
        if (side == DivlineSide(_t2x, _t2y, partition))
        {
            // the line doesn't touch the other side
            return true;
        }

        // cross the ending side
        return CrossBSPNode(bsp.Children[side ^ 1]);
    }

    /// <summary>
    /// P_CheckSight (p_sight.c:298-345): returns true if a straight line
    /// between t1 and t2 is unobstructed. Uses REJECT first, then the BSP.
    /// </summary>
    public static bool CheckSight(Mobj t1, Mobj t2)
    {
        var level = MapObject.Level!;

        // First check for trivial rejection.

        // Determine subsector entries in REJECT table.
        int s1 = t1.SectorIndex;
        int s2 = t2.SectorIndex;
        int pnum = s1 * level.Sectors.Length + s2;
        int byteNum = pnum >> 3;
        int bitNum = 1 << (pnum & 7);

        // Check in REJECT table. (A short REJECT lump reads as "no
        // rejection"; the C would read past the lump.)
        if (byteNum < level.Reject.Length && (level.Reject[byteNum] & bitNum) != 0)
        {
            SightCounts[0]++;

            if (Log.IsEnabled(LogEventLevel.Verbose))
            {
                Log.Verbose("CheckSight({S1} -> {S2}) rejected by REJECT", s1, s2);
            }

            // can't possibly be connected
            return false;
        }

        // An unobstructed LOS is possible. Now look from eyes of t1 to any part of t2.
        SightCounts[1]++;

        MapObject.ValidCount++;

        _sightZStart = t1.Z + t1.Height - (t1.Height >> 2);
        LineAttack.TopSlope = (t2.Z + t2.Height) - _sightZStart;
        LineAttack.BottomSlope = t2.Z - _sightZStart;

        _strace.X = t1.X;
        _strace.Y = t1.Y;
        _t2x = t2.X;
        _t2y = t2.Y;
        _strace.Dx = t2.X - t1.X;
        _strace.Dy = t2.Y - t1.Y;

        // the head node is the last node output
        bool result = CrossBSPNode(level.Nodes.Length - 1);

        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("CheckSight({S1} -> {S2}) = {Result}", s1, s2, result);
        }

        return result;
    }

    // ------------------------------------------------------------------
    // p_enemy.c: sound propagation
    // ------------------------------------------------------------------

    private static Mobj? _soundTarget;

    /// <summary>
    /// P_RecursiveSound (p_enemy.c:105-149): recursively traverse
    /// adjacent sectors, sound blocking lines cut off traversal.
    /// </summary>
    private static void RecursiveSound(int sectorIndex, int soundBlocks)
    {
        var level = MapObject.Level!;

        // wake up all monsters in this sector
        if (GameLevel.SectorValidCount[sectorIndex] == MapObject.ValidCount
            && GameLevel.SectorSoundTraversed[sectorIndex] <= soundBlocks + 1)
        {
            return;     // already flooded
        }

        GameLevel.SectorValidCount[sectorIndex] = MapObject.ValidCount;
        GameLevel.SectorSoundTraversed[sectorIndex] = soundBlocks + 1;
        GameLevel.SectorSoundTargets[sectorIndex] = _soundTarget;

        var lines = GameLevel.SectorLines[sectorIndex];
        for (int i = 0; i < lines.Length; i++)
        {
            var check = level.Lines[lines[i]];
            if ((check.Flags & LineDefFlags.TwoSided) == 0)
            {
                continue;
            }

            MapObject.LineOpening(check);

            if (MapObject.OpenRange <= 0)
            {
                continue;   // closed door
            }

            int other = level.Sides[check.Sidenum[0]].Sector == sectorIndex
                ? level.Sides[check.Sidenum[1]].Sector
                : level.Sides[check.Sidenum[0]].Sector;

            if ((check.Flags & LineDefFlags.SoundBlock) != 0)
            {
                if (soundBlocks == 0)
                {
                    RecursiveSound(other, 1);
                }
            }
            else
            {
                RecursiveSound(other, soundBlocks);
            }
        }
    }

    /// <summary>
    /// P_NoiseAlert (p_enemy.c:158-166): if a monster yells at a player,
    /// it will alert other monsters to the player.
    /// </summary>
    public static void NoiseAlert(Mobj target, Mobj emitter)
    {
        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("NoiseAlert(target={Target}, sector={Sector})", target.Type, emitter.SectorIndex);
        }

        _soundTarget = target;
        MapObject.ValidCount++;
        RecursiveSound(emitter.SectorIndex, 0);
    }

    // ------------------------------------------------------------------
    // Range checks
    // ------------------------------------------------------------------

    /// <summary>P_CheckMeleeRange (p_enemy.c:174-192).</summary>
    public static bool CheckMeleeRange(Mobj actor)
    {
        if (actor.Target is null)
        {
            return false;
        }

        var pl = actor.Target;
        int dist = MapObject.AproxDistance(pl.X - actor.X, pl.Y - actor.Y);

        if (dist >= LineAttack.MeleeRange - 20 * FixedPoint.FracUnit + pl.Info.Radius)
        {
            return false;
        }

        if (!CheckSight(actor, actor.Target))
        {
            return false;
        }

        return true;
    }

    /// <summary>P_CheckMissileRange (p_enemy.c:197-256).</summary>
    public static bool CheckMissileRange(Mobj actor)
    {
        // The C dereferences actor->target unconditionally (callers
        // guarantee a target); a missing target reads as "out of range".
        if (actor.Target is null)
        {
            return false;
        }

        if (!CheckSight(actor, actor.Target))
        {
            return false;
        }

        if ((actor.Flags & MobjFlags.JustHit) != 0)
        {
            // the target just hit the enemy, so fight back!
            actor.Flags &= ~MobjFlags.JustHit;
            return true;
        }

        if (actor.ReactionTime != 0)
        {
            return false;   // do not attack yet
        }

        // OPTIMIZE: get this from a global checksight
        int dist = MapObject.AproxDistance(actor.X - actor.Target.X, actor.Y - actor.Target.Y)
                   - 64 * FixedPoint.FracUnit;

        if (actor.Info.MeleeState == 0)
        {
            dist -= 128 * FixedPoint.FracUnit;  // no melee attack, so fire more
        }

        dist >>= 16;

        if (actor.Type == MobjType.Vile)
        {
            if (dist > 14 * 64)
            {
                return false;   // too far away
            }
        }

        if (actor.Type == MobjType.Undead)
        {
            if (dist < 196)
            {
                return false;   // close for fist attack
            }
            dist >>= 1;
        }

        if (actor.Type == MobjType.Cyborg
            || actor.Type == MobjType.Spider
            || actor.Type == MobjType.Skull)
        {
            dist >>= 1;
        }

        if (dist > 200)
        {
            dist = 200;
        }

        if (actor.Type == MobjType.Cyborg && dist > 160)
        {
            dist = 160;
        }

        if (MapObject.PRandom() < dist)
        {
            return false;
        }

        return true;
    }

    // ------------------------------------------------------------------
    // Movement
    // ------------------------------------------------------------------

    /// <summary>xspeed / yspeed (p_enemy.c:264-265).</summary>
    private static readonly int[] XSpeed = [FixedPoint.FracUnit, 47000, 0, -47000, -FixedPoint.FracUnit, -47000, 0, 47000];
    private static readonly int[] YSpeed = [0, 47000, FixedPoint.FracUnit, 47000, 0, -47000, -FixedPoint.FracUnit, -47000];

    /// <summary>opposite[] (p_enemy.c:70-74).</summary>
    private static readonly DirType[] Opposite =
    [
        DirType.West, DirType.SouthWest, DirType.South, DirType.SouthEast,
        DirType.East, DirType.NorthEast, DirType.North, DirType.NorthWest, DirType.NoDir,
    ];

    /// <summary>diags[] (p_enemy.c:76-79).</summary>
    private static readonly DirType[] Diags =
    [
        DirType.NorthWest, DirType.NorthEast, DirType.SouthWest, DirType.SouthEast,
    ];

    /// <summary>
    /// P_Move (p_enemy.c:272-335): move in the current direction,
    /// returns false if the move is blocked.
    /// </summary>
    public static bool Move(Mobj actor)
    {
        if (actor.MoveDir == DirType.NoDir)
        {
            return false;
        }

        if ((uint)actor.MoveDir >= 8)
        {
            throw new DoomFatalException("Weird actor->movedir!");
        }

        int tryX = actor.X + actor.Info.Speed * XSpeed[(int)actor.MoveDir];
        int tryY = actor.Y + actor.Info.Speed * YSpeed[(int)actor.MoveDir];

        bool tryOk = MapObject.TryMove(actor, tryX, tryY);

        if (!tryOk)
        {
            // open any specials
            if ((actor.Flags & MobjFlags.Float) != 0 && MapObject.FloatOk)
            {
                // must adjust height
                if (actor.Z < MapObject.TmFloorZValue)
                {
                    actor.Z += MapObject.FloatSpeed;
                }
                else
                {
                    actor.Z -= MapObject.FloatSpeed;
                }

                actor.Flags |= MobjFlags.InFloat;
                return true;
            }

            if (MapObject.NumSpechitValue == 0)
            {
                return false;
            }

            actor.MoveDir = DirType.NoDir;
            bool good = false;
            while (MapObject.NumSpechitValue-- > 0)
            {
                var ld = MapObject.SpechitList[MapObject.NumSpechitValue];
                // if the special is not a door that can be opened, return false
                if (ld is not null && LevelSpecials.CallUseSpecialLine(actor, ld, 0))
                {
                    good = true;
                }
            }
            return good;
        }
        else
        {
            actor.Flags &= ~MobjFlags.InFloat;
        }

        if ((actor.Flags & MobjFlags.Float) == 0)
        {
            actor.Z = actor.FloorZ;
        }

        return true;
    }

    /// <summary>
    /// P_TryWalk (p_enemy.c:349-358): attempts to move actor on in its
    /// current direction. If blocked by either a wall or an actor
    /// returns false; if move is either clear or blocked only by a door,
    /// returns true.
    /// </summary>
    public static bool TryWalk(Mobj actor)
    {
        if (!Move(actor))
        {
            return false;
        }

        actor.MoveCount = MapObject.PRandom() & 15;
        return true;
    }

    /// <summary>P_NewChaseDir (p_enemy.c:363-489).</summary>
    public static void NewChaseDir(Mobj actor)
    {
        if (actor.Target is null)
        {
            throw new DoomFatalException("P_NewChaseDir: called with no target");
        }

        var oldDir = actor.MoveDir;
        var turnaround = Opposite[(int)oldDir];

        int deltaX = actor.Target.X - actor.X;
        int deltaY = actor.Target.Y - actor.Y;

        DirType d1;
        DirType d2;

        if (deltaX > 10 * FixedPoint.FracUnit)
        {
            d1 = DirType.East;
        }
        else if (deltaX < -10 * FixedPoint.FracUnit)
        {
            d1 = DirType.West;
        }
        else
        {
            d1 = DirType.NoDir;
        }

        if (deltaY < -10 * FixedPoint.FracUnit)
        {
            d2 = DirType.South;
        }
        else if (deltaY > 10 * FixedPoint.FracUnit)
        {
            d2 = DirType.North;
        }
        else
        {
            d2 = DirType.NoDir;
        }

        // try direct route
        if (d1 != DirType.NoDir && d2 != DirType.NoDir)
        {
            actor.MoveDir = Diags[((deltaY < 0 ? 1 : 0) << 1) + (deltaX > 0 ? 1 : 0)];
            if (actor.MoveDir != turnaround && TryWalk(actor))
            {
                return;
            }
        }

        // try other directions
        if (MapObject.PRandom() > 200 || Math.Abs(deltaY) > Math.Abs(deltaX))
        {
            (d1, d2) = (d2, d1);
        }

        if (d1 == turnaround)
        {
            d1 = DirType.NoDir;
        }
        if (d2 == turnaround)
        {
            d2 = DirType.NoDir;
        }

        if (d1 != DirType.NoDir)
        {
            actor.MoveDir = d1;
            if (TryWalk(actor))
            {
                // either moved forward or attacked
                return;
            }
        }

        if (d2 != DirType.NoDir)
        {
            actor.MoveDir = d2;

            if (TryWalk(actor))
            {
                return;
            }
        }

        // there is no direct path to the player, so pick another direction.
        if (oldDir != DirType.NoDir)
        {
            actor.MoveDir = oldDir;

            if (TryWalk(actor))
            {
                return;
            }
        }

        // randomly determine direction of search
        if ((MapObject.PRandom() & 1) != 0)
        {
            for (int tdir = (int)DirType.East; tdir <= (int)DirType.SouthEast; tdir++)
            {
                if ((DirType)tdir != turnaround)
                {
                    actor.MoveDir = (DirType)tdir;

                    if (TryWalk(actor))
                    {
                        return;
                    }
                }
            }
        }
        else
        {
            for (int tdir = (int)DirType.SouthEast; tdir != (int)DirType.East - 1; tdir--)
            {
                if ((DirType)tdir != turnaround)
                {
                    actor.MoveDir = (DirType)tdir;

                    if (TryWalk(actor))
                    {
                        return;
                    }
                }
            }
        }

        if (turnaround != DirType.NoDir)
        {
            actor.MoveDir = turnaround;
            if (TryWalk(actor))
            {
                return;
            }
        }

        actor.MoveDir = DirType.NoDir;  // can not move
    }

    /// <summary>
    /// P_LookForPlayers (p_enemy.c:498-557): if allaround is false, only
    /// look 180 degrees in front. Returns true if a player is targeted.
    /// </summary>
    public static bool LookForPlayers(Mobj actor, bool allAround)
    {
        int c = 0;
        int stop = (actor.LastLook - 1) & 3;

        for (; ; actor.LastLook = (actor.LastLook + 1) & 3)
        {
            if (!MapObject.PlayerInGame[actor.LastLook])
            {
                continue;
            }

            if (c++ == 2 || actor.LastLook == stop)
            {
                // done looking
                return false;
            }

            var player = MapObject.Players[actor.LastLook];

            // (a registered-but-unspawned player cannot be seen; the C
            //  would dereference a null mo)
            if (player is null || player.Mo is null)
            {
                continue;
            }

            if (player.Health <= 0)
            {
                continue;       // dead
            }

            if (!CheckSight(actor, player.Mo))
            {
                continue;       // out of sight
            }

            if (!allAround)
            {
                uint an = RendererMath.PointToAngle2(actor.X, actor.Y, player.Mo.X, player.Mo.Y)
                          - actor.Angle;

                if (an > AngleTables.Ang90 && an < AngleTables.Ang270)
                {
                    int dist = MapObject.AproxDistance(player.Mo.X - actor.X, player.Mo.Y - actor.Y);
                    // if real close, react anyway
                    if (dist > LineAttack.MeleeRange)
                    {
                        continue;   // behind back
                    }
                }
            }

            actor.Target = player.Mo;
            return true;
        }
    }

    // ------------------------------------------------------------------
    // A_KeenDie (p_enemy.c:566-593): DOOM II special, map 32. Uses
    // special tag 666.
    // ------------------------------------------------------------------

    public static void KeenDie(Mobj mo)
    {
        Log.Verbose("A_KeenDie()");

        Fall(mo);

        // scan the remaining thinkers to see if all Keens are dead
        for (var th = MapObject.ThinkerCap.Next!; th != MapObject.ThinkerCap; th = th.Next!)
        {
            if (th is not Mobj mo2)
            {
                continue;
            }

            if (mo2 != mo && mo2.Type == mo.Type && mo2.Health > 0)
            {
                // other Keen not dead
                return;
            }
        }

        LevelSpecials.CallDoDoor(666, DoorKind.Open);
    }

    // ------------------------------------------------------------------
    // ACTION ROUTINES
    // ------------------------------------------------------------------

    /// <summary>A_Look (p_enemy.c:604-664): stay in state until a player is sighted.</summary>
    public static void Look(Mobj actor)
    {
        actor.Threshold = 0;    // any shot will wake up
        var targ = GameLevel.SectorSoundTargets[actor.SectorIndex];

        bool seeYou = false;

        if (targ is not null && (targ.Flags & MobjFlags.Shootable) != 0)
        {
            actor.Target = targ;

            if ((actor.Flags & MobjFlags.Ambush) != 0)
            {
                if (CheckSight(actor, actor.Target))
                {
                    seeYou = true;
                }
            }
            else
            {
                seeYou = true;
            }
        }

        if (!seeYou && !LookForPlayers(actor, allAround: false))
        {
            return;
        }

        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("A_Look: {Type} sees target {Target}", actor.Type, actor.Target?.Type);
        }

        // go into chase state
        if (actor.Info.SeeSound != 0)
        {
            int sound;

            switch (actor.Info.SeeSound)
            {
                case SfxId.Posit1:
                case SfxId.Posit2:
                case SfxId.Posit3:
                    sound = SfxId.Posit1 + MapObject.PRandom() % 3;
                    break;

                case SfxId.Bgsit1:
                case SfxId.Bgsit2:
                    sound = SfxId.Bgsit1 + MapObject.PRandom() % 2;
                    break;

                default:
                    sound = actor.Info.SeeSound;
                    break;
            }

            if (actor.Type == MobjType.Spider || actor.Type == MobjType.Cyborg)
            {
                // full volume
                GameContext.StartSoundAt(null, sound);
            }
            else
            {
                GameContext.StartSoundAt(MapObject.SoundOriginOf(actor), sound);
            }
        }

        MapObject.SetMobjState(actor, actor.Info.SeeState);
    }

    /// <summary>
    /// A_Chase (p_enemy.c:672-776): actor has a melee attack, so it
    /// tries to close as fast as possible.
    /// </summary>
    public static void Chase(Mobj actor)
    {
        if (actor.ReactionTime != 0)
        {
            actor.ReactionTime--;
        }

        // modify target threshold
        if (actor.Threshold != 0)
        {
            if (actor.Target is null || actor.Target.Health <= 0)
            {
                actor.Threshold = 0;
            }
            else
            {
                actor.Threshold--;
            }
        }

        // turn towards movement direction if not there yet
        if ((int)actor.MoveDir < 8)
        {
            actor.Angle &= 7u << 29;
            int delta = (int)(actor.Angle - ((uint)actor.MoveDir << 29));

            if (delta > 0)
            {
                actor.Angle -= AngleTables.Ang90 / 2;
            }
            else if (delta < 0)
            {
                actor.Angle += AngleTables.Ang90 / 2;
            }
        }

        if (actor.Target is null || (actor.Target.Flags & MobjFlags.Shootable) == 0)
        {
            // look for a new target
            if (LookForPlayers(actor, allAround: true))
            {
                return;     // got a new target
            }

            MapObject.SetMobjState(actor, actor.Info.SpawnState);
            return;
        }

        // do not attack twice in a row
        if ((actor.Flags & MobjFlags.JustAttacked) != 0)
        {
            actor.Flags &= ~MobjFlags.JustAttacked;
            if (MapObject.GameSkill != SkillKind.Nightmare && !MapObject.FastParm)
            {
                NewChaseDir(actor);
            }
            return;
        }

        // check for melee attack
        if (actor.Info.MeleeState != 0 && CheckMeleeRange(actor))
        {
            if (Log.IsEnabled(LogEventLevel.Verbose))
            {
                Log.Verbose("A_Chase: {Type} melee attack", actor.Type);
            }

            if (actor.Info.AttackSound != 0)
            {
                GameContext.StartSoundAt(MapObject.SoundOriginOf(actor), actor.Info.AttackSound);
            }

            MapObject.SetMobjState(actor, actor.Info.MeleeState);
            return;
        }

        // check for missile attack
        bool noMissile = true;
        if (actor.Info.MissileState != 0)
        {
            if (MapObject.GameSkill < SkillKind.Nightmare && !MapObject.FastParm && actor.MoveCount != 0)
            {
                // goto nomissile
            }
            else if (!CheckMissileRange(actor))
            {
                // goto nomissile
            }
            else
            {
                noMissile = false;
            }

            if (!noMissile)
            {
                if (Log.IsEnabled(LogEventLevel.Verbose))
                {
                    Log.Verbose("A_Chase: {Type} missile attack", actor.Type);
                }

                MapObject.SetMobjState(actor, actor.Info.MissileState);
                actor.Flags |= MobjFlags.JustAttacked;
                return;
            }
        }

        // nomissile:
        // possibly choose another target
        if (MapObject.NetGame
            && actor.Threshold == 0
            && !CheckSight(actor, actor.Target))
        {
            if (LookForPlayers(actor, allAround: true))
            {
                return;     // got a new target
            }
        }

        // chase towards player
        if (--actor.MoveCount < 0 || !Move(actor))
        {
            NewChaseDir(actor);
        }

        // make active sound
        if (actor.Info.ActiveSound != 0 && MapObject.PRandom() < 3)
        {
            GameContext.StartSoundAt(MapObject.SoundOriginOf(actor), actor.Info.ActiveSound);
        }
    }

    /// <summary>A_FaceTarget (p_enemy.c:782-796).</summary>
    public static void FaceTarget(Mobj actor)
    {
        if (actor.Target is null)
        {
            return;
        }

        actor.Flags &= ~MobjFlags.Ambush;

        actor.Angle = RendererMath.PointToAngle2(actor.X, actor.Y, actor.Target.X, actor.Target.Y);

        if ((actor.Target.Flags & MobjFlags.Shadow) != 0)
        {
            actor.Angle += (uint)((MapObject.PRandom() - MapObject.PRandom()) << 21);
        }
    }

    // ------------------------------------------------------------------
    // Monster attacks (p_enemy.c:802-996)
    // ------------------------------------------------------------------

    /// <summary>A_PosAttack (p_enemy.c:802-819).</summary>
    public static void PosAttack(Mobj actor)
    {
        if (actor.Target is null)
        {
            return;
        }

        Log.Verbose("A_PosAttack()");

        FaceTarget(actor);
        uint angle = actor.Angle;
        int slope = LineAttack.AimLineAttack(actor, angle, LineAttack.MissileRange);

        GameContext.StartSoundAt(MapObject.SoundOriginOf(actor), SfxId.Pistol);
        angle += (uint)((MapObject.PRandom() - MapObject.PRandom()) << 20);
        int damage = ((MapObject.PRandom() % 5) + 1) * 3;
        LineAttack.Attack(actor, angle, LineAttack.MissileRange, slope, damage);
    }

    /// <summary>A_SPosAttack (p_enemy.c:821-843).</summary>
    public static void SPosAttack(Mobj actor)
    {
        if (actor.Target is null)
        {
            return;
        }

        Log.Verbose("A_SPosAttack()");

        GameContext.StartSoundAt(MapObject.SoundOriginOf(actor), SfxId.Shotgn);
        FaceTarget(actor);
        uint bangle = actor.Angle;
        int slope = LineAttack.AimLineAttack(actor, bangle, LineAttack.MissileRange);

        for (int i = 0; i < 3; i++)
        {
            uint angle = bangle + (uint)((MapObject.PRandom() - MapObject.PRandom()) << 20);
            int damage = ((MapObject.PRandom() % 5) + 1) * 3;
            LineAttack.Attack(actor, angle, LineAttack.MissileRange, slope, damage);
        }
    }

    /// <summary>A_CPosAttack (p_enemy.c:845-863).</summary>
    public static void CPosAttack(Mobj actor)
    {
        if (actor.Target is null)
        {
            return;
        }

        Log.Verbose("A_CPosAttack()");

        GameContext.StartSoundAt(MapObject.SoundOriginOf(actor), SfxId.Shotgn);
        FaceTarget(actor);
        uint bangle = actor.Angle;
        int slope = LineAttack.AimLineAttack(actor, bangle, LineAttack.MissileRange);

        uint angle = bangle + (uint)((MapObject.PRandom() - MapObject.PRandom()) << 20);
        int damage = ((MapObject.PRandom() % 5) + 1) * 3;
        LineAttack.Attack(actor, angle, LineAttack.MissileRange, slope, damage);
    }

    /// <summary>A_CPosRefire (p_enemy.c:865-879): keep firing unless target got out of sight.</summary>
    public static void CPosRefire(Mobj actor)
    {
        FaceTarget(actor);

        if (MapObject.PRandom() < 40)
        {
            return;
        }

        if (actor.Target is null
            || actor.Target.Health <= 0
            || !CheckSight(actor, actor.Target))
        {
            MapObject.SetMobjState(actor, actor.Info.SeeState);
        }
    }

    /// <summary>A_SpidRefire (p_enemy.c:882-896).</summary>
    public static void SpidRefire(Mobj actor)
    {
        FaceTarget(actor);

        if (MapObject.PRandom() < 10)
        {
            return;
        }

        if (actor.Target is null
            || actor.Target.Health <= 0
            || !CheckSight(actor, actor.Target))
        {
            MapObject.SetMobjState(actor, actor.Info.SeeState);
        }
    }

    /// <summary>A_BspiAttack (p_enemy.c:898-907).</summary>
    public static void BspiAttack(Mobj actor)
    {
        if (actor.Target is null)
        {
            return;
        }

        Log.Verbose("A_BspiAttack()");

        FaceTarget(actor);

        // launch a missile
        MapObject.SpawnMissile(actor, actor.Target, MobjType.ArachPlaz);
    }

    /// <summary>A_TroopAttack (p_enemy.c:913-932).</summary>
    public static void TroopAttack(Mobj actor)
    {
        if (actor.Target is null)
        {
            return;
        }

        Log.Verbose("A_TroopAttack()");

        FaceTarget(actor);
        if (CheckMeleeRange(actor))
        {
            GameContext.StartSoundAt(MapObject.SoundOriginOf(actor), SfxId.Claw);
            int damage = (MapObject.PRandom() % 8 + 1) * 3;
            DamageAndPickups.DamageMobj(actor.Target, actor, actor, damage);
            return;
        }

        // launch a missile
        MapObject.SpawnMissile(actor, actor.Target, MobjType.TroopShot);
    }

    /// <summary>A_SargAttack (p_enemy.c:935-948).</summary>
    public static void SargAttack(Mobj actor)
    {
        if (actor.Target is null)
        {
            return;
        }

        Log.Verbose("A_SargAttack()");

        FaceTarget(actor);
        if (CheckMeleeRange(actor))
        {
            int damage = ((MapObject.PRandom() % 10) + 1) * 4;
            DamageAndPickups.DamageMobj(actor.Target, actor, actor, damage);
        }
    }

    /// <summary>A_HeadAttack (p_enemy.c:950-967).</summary>
    public static void HeadAttack(Mobj actor)
    {
        if (actor.Target is null)
        {
            return;
        }

        Log.Verbose("A_HeadAttack()");

        FaceTarget(actor);
        if (CheckMeleeRange(actor))
        {
            int damage = (MapObject.PRandom() % 6 + 1) * 10;
            DamageAndPickups.DamageMobj(actor.Target, actor, actor, damage);
            return;
        }

        // launch a missile
        MapObject.SpawnMissile(actor, actor.Target, MobjType.HeadShot);
    }

    /// <summary>A_CyberAttack (p_enemy.c:969-976).</summary>
    public static void CyberAttack(Mobj actor)
    {
        if (actor.Target is null)
        {
            return;
        }

        Log.Verbose("A_CyberAttack()");

        FaceTarget(actor);
        MapObject.SpawnMissile(actor, actor.Target, MobjType.Rocket);
    }

    /// <summary>A_BruisAttack (p_enemy.c:979-996).</summary>
    public static void BruisAttack(Mobj actor)
    {
        if (actor.Target is null)
        {
            return;
        }

        Log.Verbose("A_BruisAttack()");

        if (CheckMeleeRange(actor))
        {
            GameContext.StartSoundAt(MapObject.SoundOriginOf(actor), SfxId.Claw);
            int damage = (MapObject.PRandom() % 8 + 1) * 10;
            DamageAndPickups.DamageMobj(actor.Target, actor, actor, damage);
            return;
        }

        // launch a missile
        MapObject.SpawnMissile(actor, actor.Target, MobjType.BruiserShot);
    }

    // ------------------------------------------------------------------
    // Revenant (p_enemy.c:1002-1116)
    // ------------------------------------------------------------------

    /// <summary>A_SkelMissile (p_enemy.c:1002-1017).</summary>
    public static void SkelMissile(Mobj actor)
    {
        if (actor.Target is null)
        {
            return;
        }

        Log.Verbose("A_SkelMissile()");

        FaceTarget(actor);
        actor.Z += 16 * FixedPoint.FracUnit;    // so missile spawns higher
        var mo = MapObject.SpawnMissile(actor, actor.Target, MobjType.Tracer);
        actor.Z -= 16 * FixedPoint.FracUnit;    // back to normal

        mo.X += mo.MomX;
        mo.Y += mo.MomY;
        mo.Tracer = actor.Target;
    }

    /// <summary>TRACEANGLE (p_enemy.c:1019).</summary>
    public const uint TraceAngle = 0xc000000;

    /// <summary>A_Tracer (p_enemy.c:1021-1090).</summary>
    public static void Tracer(Mobj actor)
    {
        if ((GameContext.GameTic & 3) != 0)
        {
            return;
        }

        // spawn a puff of smoke behind the rocket
        LineAttack.SpawnPuff(actor.X, actor.Y, actor.Z);

        var th = MapObject.SpawnMobj(actor.X - actor.MomX, actor.Y - actor.MomY, actor.Z, MobjType.Smoke);

        th.MomZ = FixedPoint.FracUnit;
        th.Tics -= MapObject.PRandom() & 3;
        if (th.Tics < 1)
        {
            th.Tics = 1;
        }

        // adjust direction
        var dest = actor.Tracer;

        if (dest is null || dest.Health <= 0)
        {
            return;
        }

        // change angle
        uint exact = RendererMath.PointToAngle2(actor.X, actor.Y, dest.X, dest.Y);

        if (exact != actor.Angle)
        {
            if (exact - actor.Angle > 0x80000000)
            {
                actor.Angle -= TraceAngle;
                if (exact - actor.Angle < 0x80000000)
                {
                    actor.Angle = exact;
                }
            }
            else
            {
                actor.Angle += TraceAngle;
                if (exact - actor.Angle > 0x80000000)
                {
                    actor.Angle = exact;
                }
            }
        }

        exact = actor.Angle >> AngleTables.AngleToFineShift;
        actor.MomX = FixedPoint.FixedMul(actor.Info.Speed, AngleTables.FineCosine[exact]);
        actor.MomY = FixedPoint.FixedMul(actor.Info.Speed, AngleTables.FineSine[exact]);

        // change slope
        int dist = MapObject.AproxDistance(dest.X - actor.X, dest.Y - actor.Y);

        dist /= actor.Info.Speed;

        if (dist < 1)
        {
            dist = 1;
        }
        int slope = (dest.Z + 40 * FixedPoint.FracUnit - actor.Z) / dist;

        if (slope < actor.MomZ)
        {
            actor.MomZ -= FixedPoint.FracUnit / 8;
        }
        else
        {
            actor.MomZ += FixedPoint.FracUnit / 8;
        }
    }

    /// <summary>A_SkelWhoosh (p_enemy.c:1093-1099).</summary>
    public static void SkelWhoosh(Mobj actor)
    {
        if (actor.Target is null)
        {
            return;
        }
        FaceTarget(actor);
        GameContext.StartSoundAt(MapObject.SoundOriginOf(actor), SfxId.SkeSwg);
    }

    /// <summary>A_SkelFist (p_enemy.c:1101-1116).</summary>
    public static void SkelFist(Mobj actor)
    {
        if (actor.Target is null)
        {
            return;
        }

        FaceTarget(actor);

        if (CheckMeleeRange(actor))
        {
            int damage = ((MapObject.PRandom() % 10) + 1) * 6;
            GameContext.StartSoundAt(MapObject.SoundOriginOf(actor), SfxId.SkePch);
            DamageAndPickups.DamageMobj(actor.Target, actor, actor, damage);
        }
    }

    // ------------------------------------------------------------------
    // Arch-Vile (p_enemy.c:1124-1338)
    // ------------------------------------------------------------------

    private static Mobj? _corpseHit;
    private static Mobj? _vileObj;
    private static int _vileTryX;
    private static int _vileTryY;

    /// <summary>PIT_VileCheck (p_enemy.c:1129-1159): detect a corpse that could be raised.</summary>
    private static bool VileCheck(Mobj thing)
    {
        if ((thing.Flags & MobjFlags.Corpse) == 0)
        {
            return true;    // not a monster
        }

        if (thing.Tics != -1)
        {
            return true;    // not lying still yet
        }

        if (thing.Info.RaiseState == PlayerStates.Null)
        {
            return true;    // monster doesn't have a raise state
        }

        int maxDist = thing.Info.Radius + InfoTables.MobjInfo[MobjType.Vile].Radius;

        if (Math.Abs(thing.X - _vileTryX) > maxDist
            || Math.Abs(thing.Y - _vileTryY) > maxDist)
        {
            return true;    // not actually touching
        }

        _corpseHit = thing;
        _corpseHit.MomX = _corpseHit.MomY = 0;
        _corpseHit.Height <<= 2;
        bool check = MapObject.CheckPosition(_corpseHit, _corpseHit.X, _corpseHit.Y);
        _corpseHit.Height >>= 2;

        if (!check)
        {
            return true;    // doesn't fit here
        }

        return false;       // got one, so stop checking
    }

    /// <summary>A_VileChase (p_enemy.c:1167-1227): check for ressurecting a body.</summary>
    public static void VileChase(Mobj actor)
    {
        if (actor.MoveDir != DirType.NoDir)
        {
            // check for corpses to raise
            _vileTryX = actor.X + actor.Info.Speed * XSpeed[(int)actor.MoveDir];
            _vileTryY = actor.Y + actor.Info.Speed * YSpeed[(int)actor.MoveDir];

            int xl = (_vileTryX - GameLevel.BlockMapOrgX - LineAttack.MaxRadius * 2) >> GameLevel.MapBlockShift;
            int xh = (_vileTryX - GameLevel.BlockMapOrgX + LineAttack.MaxRadius * 2) >> GameLevel.MapBlockShift;
            int yl = (_vileTryY - GameLevel.BlockMapOrgY - LineAttack.MaxRadius * 2) >> GameLevel.MapBlockShift;
            int yh = (_vileTryY - GameLevel.BlockMapOrgY + LineAttack.MaxRadius * 2) >> GameLevel.MapBlockShift;

            _vileObj = actor;
            for (int bx = xl; bx <= xh; bx++)
            {
                for (int by = yl; by <= yh; by++)
                {
                    // Call PIT_VileCheck to check whether object is a
                    // corpse that can be raised.
                    if (!MapObject.BlockThingsIterator(bx, by, VileCheck))
                    {
                        // got one!
                        var corpse = _corpseHit!;

                        if (Log.IsEnabled(LogEventLevel.Verbose))
                        {
                            Log.Verbose("A_VileChase: raising corpse {Type}", corpse.Type);
                        }

                        var temp = actor.Target;
                        actor.Target = corpse;
                        FaceTarget(actor);
                        actor.Target = temp;

                        MapObject.SetMobjState(actor, PlayerStates.VileHeal1);
                        GameContext.StartSoundAt(MapObject.SoundOriginOf(corpse), SfxId.Slop);
                        var info = corpse.Info;

                        MapObject.SetMobjState(corpse, info.RaiseState);
                        corpse.Height <<= 2;
                        corpse.Flags = info.Flags;
                        corpse.Health = info.SpawnHealth;
                        corpse.Target = null;

                        return;
                    }
                }
            }
        }

        // Return to normal attack.
        Chase(actor);
    }

    /// <summary>A_VileStart (p_enemy.c:1233-1236).</summary>
    public static void VileStart(Mobj actor)
    {
        GameContext.StartSoundAt(MapObject.SoundOriginOf(actor), SfxId.VilAtk);
    }

    /// <summary>A_StartFire (p_enemy.c:1245-1249).</summary>
    public static void StartFire(Mobj actor)
    {
        GameContext.StartSoundAt(MapObject.SoundOriginOf(actor), SfxId.Flamst);
        Fire(actor);
    }

    /// <summary>A_FireCrackle (p_enemy.c:1251-1255).</summary>
    public static void FireCrackle(Mobj actor)
    {
        GameContext.StartSoundAt(MapObject.SoundOriginOf(actor), SfxId.Flame);
        Fire(actor);
    }

    /// <summary>A_Fire (p_enemy.c:1257-1277): keep fire in front of player unless out of sight.</summary>
    public static void Fire(Mobj actor)
    {
        var dest = actor.Tracer;
        if (dest is null)
        {
            return;
        }

        // don't move it if the vile lost sight
        // (the C dereferences actor->target; a fire without a vile reads
        //  as "lost sight")
        if (actor.Target is null || !CheckSight(actor.Target, dest))
        {
            return;
        }

        uint an = dest.Angle >> AngleTables.AngleToFineShift;

        MapObject.UnsetThingPosition(actor);
        actor.X = dest.X + FixedPoint.FixedMul(24 * FixedPoint.FracUnit, AngleTables.FineCosine[an]);
        actor.Y = dest.Y + FixedPoint.FixedMul(24 * FixedPoint.FracUnit, AngleTables.FineSine[an]);
        actor.Z = dest.Z;
        MapObject.SetThingPosition(actor);
    }

    /// <summary>
    /// A_VileTarget (p_enemy.c:1285-1302): spawn the hellfire. The
    /// original passes <c>actor->target->x</c> for both x and y of the
    /// fire spawn point (a known id Software bug); preserved verbatim,
    /// since A_Fire immediately repositions the fire anyway.
    /// </summary>
    public static void VileTarget(Mobj actor)
    {
        if (actor.Target is null)
        {
            return;
        }

        Log.Verbose("A_VileTarget()");

        FaceTarget(actor);

        var fog = MapObject.SpawnMobj(actor.Target.X, actor.Target.X, actor.Target.Z, MobjType.Fire);

        actor.Tracer = fog;
        fog.Target = actor;
        fog.Tracer = actor.Target;
        Fire(fog);
    }

    /// <summary>A_VileAttack (p_enemy.c:1310-1338).</summary>
    public static void VileAttack(Mobj actor)
    {
        if (actor.Target is null)
        {
            return;
        }

        Log.Verbose("A_VileAttack()");

        FaceTarget(actor);

        if (!CheckSight(actor, actor.Target))
        {
            return;
        }

        GameContext.StartSoundAt(MapObject.SoundOriginOf(actor), SfxId.Barexp);
        DamageAndPickups.DamageMobj(actor.Target, actor, actor, 20);
        actor.Target.MomZ = 1000 * FixedPoint.FracUnit / actor.Target.Info.Mass;

        uint an = actor.Angle >> AngleTables.AngleToFineShift;

        var fire = actor.Tracer;

        if (fire is null)
        {
            return;
        }

        // move the fire between the vile and the player
        fire.X = actor.Target.X - FixedPoint.FixedMul(24 * FixedPoint.FracUnit, AngleTables.FineCosine[an]);
        fire.Y = actor.Target.Y - FixedPoint.FixedMul(24 * FixedPoint.FracUnit, AngleTables.FineSine[an]);
        LineAttack.RadiusAttack(fire, actor, 70);
    }

    // ------------------------------------------------------------------
    // Mancubus (p_enemy.c:1349-1410)
    // ------------------------------------------------------------------

    /// <summary>FATSPREAD (p_enemy.c:1349).</summary>
    public const uint FatSpread = AngleTables.Ang90 / 8;

    /// <summary>A_FatRaise (p_enemy.c:1351-1355).</summary>
    public static void FatRaise(Mobj actor)
    {
        FaceTarget(actor);
        GameContext.StartSoundAt(MapObject.SoundOriginOf(actor), SfxId.ManAtk);
    }

    /// <summary>A_FatAttack1 (p_enemy.c:1358-1373).</summary>
    public static void FatAttack1(Mobj actor)
    {
        Log.Verbose("A_FatAttack1()");

        FaceTarget(actor);
        // Change direction to ...
        actor.Angle += FatSpread;
        MapObject.SpawnMissile(actor, actor.Target!, MobjType.FatShot);

        var mo = MapObject.SpawnMissile(actor, actor.Target!, MobjType.FatShot);
        mo.Angle += FatSpread;
        uint an = mo.Angle >> AngleTables.AngleToFineShift;
        mo.MomX = FixedPoint.FixedMul(mo.Info.Speed, AngleTables.FineCosine[an]);
        mo.MomY = FixedPoint.FixedMul(mo.Info.Speed, AngleTables.FineSine[an]);
    }

    /// <summary>A_FatAttack2 (p_enemy.c:1375-1390).</summary>
    public static void FatAttack2(Mobj actor)
    {
        Log.Verbose("A_FatAttack2()");

        FaceTarget(actor);
        // Now here choose opposite deviation.
        actor.Angle -= FatSpread;
        MapObject.SpawnMissile(actor, actor.Target!, MobjType.FatShot);

        var mo = MapObject.SpawnMissile(actor, actor.Target!, MobjType.FatShot);
        mo.Angle -= FatSpread * 2;
        uint an = mo.Angle >> AngleTables.AngleToFineShift;
        mo.MomX = FixedPoint.FixedMul(mo.Info.Speed, AngleTables.FineCosine[an]);
        mo.MomY = FixedPoint.FixedMul(mo.Info.Speed, AngleTables.FineSine[an]);
    }

    /// <summary>A_FatAttack3 (p_enemy.c:1392-1410).</summary>
    public static void FatAttack3(Mobj actor)
    {
        Log.Verbose("A_FatAttack3()");

        FaceTarget(actor);

        var mo = MapObject.SpawnMissile(actor, actor.Target!, MobjType.FatShot);
        mo.Angle -= FatSpread / 2;
        uint an = mo.Angle >> AngleTables.AngleToFineShift;
        mo.MomX = FixedPoint.FixedMul(mo.Info.Speed, AngleTables.FineCosine[an]);
        mo.MomY = FixedPoint.FixedMul(mo.Info.Speed, AngleTables.FineSine[an]);

        mo = MapObject.SpawnMissile(actor, actor.Target!, MobjType.FatShot);
        mo.Angle += FatSpread / 2;
        an = mo.Angle >> AngleTables.AngleToFineShift;
        mo.MomX = FixedPoint.FixedMul(mo.Info.Speed, AngleTables.FineCosine[an]);
        mo.MomY = FixedPoint.FixedMul(mo.Info.Speed, AngleTables.FineSine[an]);
    }

    // ------------------------------------------------------------------
    // Lost Soul / Pain Elemental (p_enemy.c:1417-1528)
    // ------------------------------------------------------------------

    /// <summary>SKULLSPEED (p_enemy.c:1417).</summary>
    public const int SkullSpeed = 20 * FixedPoint.FracUnit;

    /// <summary>A_SkullAttack (p_enemy.c:1419-1442): fly at the player like a missile.</summary>
    public static void SkullAttack(Mobj actor)
    {
        if (actor.Target is null)
        {
            return;
        }

        Log.Verbose("A_SkullAttack()");

        var dest = actor.Target;
        actor.Flags |= MobjFlags.SkullFly;

        GameContext.StartSoundAt(MapObject.SoundOriginOf(actor), actor.Info.AttackSound);
        FaceTarget(actor);
        uint an = actor.Angle >> AngleTables.AngleToFineShift;
        actor.MomX = FixedPoint.FixedMul(SkullSpeed, AngleTables.FineCosine[an]);
        actor.MomY = FixedPoint.FixedMul(SkullSpeed, AngleTables.FineSine[an]);
        int dist = MapObject.AproxDistance(dest.X - actor.X, dest.Y - actor.Y);
        dist /= SkullSpeed;

        if (dist < 1)
        {
            dist = 1;
        }
        actor.MomZ = (dest.Z + (dest.Height >> 1) - actor.Z) / dist;
    }

    /// <summary>A_PainShootSkull (p_enemy.c:1450-1505): spawn a lost soul and launch it at the target.</summary>
    private static void PainShootSkull(Mobj actor, uint angle)
    {
        // count total number of skull currently on the level
        int count = 0;

        for (var th = MapObject.ThinkerCap.Next!; th != MapObject.ThinkerCap; th = th.Next!)
        {
            if (th is Mobj { Type: MobjType.Skull })
            {
                count++;
            }
        }

        // if there are allready 20 skulls on the level, don't spit another one
        if (count > 20)
        {
            return;
        }

        // okay, there's playe for another one
        uint an = angle >> AngleTables.AngleToFineShift;

        int prestep = 4 * FixedPoint.FracUnit
                      + 3 * (actor.Info.Radius + InfoTables.MobjInfo[MobjType.Skull].Radius) / 2;

        int x = actor.X + FixedPoint.FixedMul(prestep, AngleTables.FineCosine[an]);
        int y = actor.Y + FixedPoint.FixedMul(prestep, AngleTables.FineSine[an]);
        int z = actor.Z + 8 * FixedPoint.FracUnit;

        var newMobj = MapObject.SpawnMobj(x, y, z, MobjType.Skull);

        // Check for movements.
        if (!MapObject.TryMove(newMobj, newMobj.X, newMobj.Y))
        {
            // kill it immediately
            DamageAndPickups.DamageMobj(newMobj, actor, actor, 10000);
            return;
        }

        newMobj.Target = actor.Target;
        SkullAttack(newMobj);
    }

    /// <summary>A_PainAttack (p_enemy.c:1512-1519).</summary>
    public static void PainAttack(Mobj actor)
    {
        if (actor.Target is null)
        {
            return;
        }

        Log.Verbose("A_PainAttack()");

        FaceTarget(actor);
        PainShootSkull(actor, actor.Angle);
    }

    /// <summary>A_PainDie (p_enemy.c:1522-1528).</summary>
    public static void PainDie(Mobj actor)
    {
        Log.Verbose("A_PainDie()");

        Fall(actor);
        PainShootSkull(actor, actor.Angle + AngleTables.Ang90);
        PainShootSkull(actor, actor.Angle + AngleTables.Ang180);
        PainShootSkull(actor, actor.Angle + AngleTables.Ang270);
    }

    // ------------------------------------------------------------------
    // Death / pain / explosion (p_enemy.c:1535-1601)
    // ------------------------------------------------------------------

    /// <summary>A_Scream (p_enemy.c:1535-1569).</summary>
    public static void Scream(Mobj actor)
    {
        int sound;

        switch (actor.Info.DeathSound)
        {
            case 0:
                return;

            case SfxId.Podth1:
            case SfxId.Podth2:
            case SfxId.Podth3:
                sound = SfxId.Podth1 + MapObject.PRandom() % 3;
                break;

            case SfxId.Bgdth1:
            case SfxId.Bgdth2:
                sound = SfxId.Bgdth1 + MapObject.PRandom() % 2;
                break;

            default:
                sound = actor.Info.DeathSound;
                break;
        }

        // Check for bosses.
        if (actor.Type == MobjType.Spider || actor.Type == MobjType.Cyborg)
        {
            // full volume
            GameContext.StartSoundAt(null, sound);
        }
        else
        {
            GameContext.StartSoundAt(MapObject.SoundOriginOf(actor), sound);
        }
    }

    /// <summary>A_XScream (p_enemy.c:1572-1575).</summary>
    public static void XScream(Mobj actor)
    {
        GameContext.StartSoundAt(MapObject.SoundOriginOf(actor), SfxId.Slop);
    }

    /// <summary>A_Pain (p_enemy.c:1577-1581).</summary>
    public static void Pain(Mobj actor)
    {
        if (actor.Info.PainSound != 0)
        {
            GameContext.StartSoundAt(MapObject.SoundOriginOf(actor), actor.Info.PainSound);
        }
    }

    /// <summary>A_Fall (p_enemy.c:1585-1592): actor is on ground, it can be walked over.</summary>
    public static void Fall(Mobj actor)
    {
        actor.Flags &= ~MobjFlags.Solid;

        // So change this if corpse objects are meant to be obstacles.
    }

    /// <summary>A_Explode (p_enemy.c:1598-1601).</summary>
    public static void Explode(Mobj thingy)
    {
        Log.Verbose("A_Explode()");
        LineAttack.RadiusAttack(thingy, thingy.Target, 128);
    }

    // ------------------------------------------------------------------
    // A_BossDeath (p_enemy.c:1609-1756): possibly trigger special
    // effects if on first boss level.
    // ------------------------------------------------------------------

    public static void BossDeath(Mobj mo)
    {
        Log.Verbose("A_BossDeath(type={Type})", mo.Type);

        if (MapObject.Commercial)
        {
            if (MapObject.GameMap != 7)
            {
                return;
            }

            if (mo.Type != MobjType.Fatso && mo.Type != MobjType.Baby)
            {
                return;
            }
        }
        else
        {
            switch (MapObject.GameEpisode)
            {
                case 1:
                    if (MapObject.GameMap != 8)
                    {
                        return;
                    }

                    if (mo.Type != MobjType.Bruiser)
                    {
                        return;
                    }
                    break;

                case 2:
                    if (MapObject.GameMap != 8)
                    {
                        return;
                    }

                    if (mo.Type != MobjType.Cyborg)
                    {
                        return;
                    }
                    break;

                case 3:
                    if (MapObject.GameMap != 8)
                    {
                        return;
                    }

                    if (mo.Type != MobjType.Spider)
                    {
                        return;
                    }
                    break;

                case 4:
                    switch (MapObject.GameMap)
                    {
                        case 6:
                            if (mo.Type != MobjType.Cyborg)
                            {
                                return;
                            }
                            break;

                        case 8:
                            if (mo.Type != MobjType.Spider)
                            {
                                return;
                            }
                            break;

                        default:
                            return;
                    }
                    break;

                default:
                    if (MapObject.GameMap != 8)
                    {
                        return;
                    }
                    break;
            }
        }

        // make sure there is a player alive for victory
        int i;
        for (i = 0; i < GameContext.MaxPlayers; i++)
        {
            if (MapObject.PlayerInGame[i] && MapObject.Players[i] is { Health: > 0 })
            {
                break;
            }
        }

        if (i == GameContext.MaxPlayers)
        {
            return;     // no one left alive, so do not end game
        }

        // scan the remaining thinkers to see if all bosses are dead
        for (var th = MapObject.ThinkerCap.Next!; th != MapObject.ThinkerCap; th = th.Next!)
        {
            if (th is not Mobj mo2)
            {
                continue;
            }

            if (mo2 != mo && mo2.Type == mo.Type && mo2.Health > 0)
            {
                // other boss not dead
                return;
            }
        }

        // victory!
        if (MapObject.Commercial)
        {
            if (MapObject.GameMap == 7)
            {
                if (mo.Type == MobjType.Fatso)
                {
                    LevelSpecials.CallDoFloor(666, FloorKind.LowerFloorToLowest);
                    return;
                }

                if (mo.Type == MobjType.Baby)
                {
                    LevelSpecials.CallDoFloor(667, FloorKind.RaiseToTexture);
                    return;
                }
            }
        }
        else
        {
            switch (MapObject.GameEpisode)
            {
                case 1:
                    LevelSpecials.CallDoFloor(666, FloorKind.LowerFloorToLowest);
                    return;

                case 4:
                    switch (MapObject.GameMap)
                    {
                        case 6:
                            LevelSpecials.CallDoDoor(666, DoorKind.BlazeOpen);
                            return;

                        case 8:
                            LevelSpecials.CallDoFloor(666, FloorKind.LowerFloorToLowest);
                            return;
                    }
                    break;
            }
        }

        LevelSpecials.CallExitLevel();
    }

    /// <summary>A_Hoof (p_enemy.c:1759-1763).</summary>
    public static void Hoof(Mobj mo)
    {
        GameContext.StartSoundAt(MapObject.SoundOriginOf(mo), SfxId.Hoof);
        Chase(mo);
    }

    /// <summary>A_Metal (p_enemy.c:1765-1769).</summary>
    public static void Metal(Mobj mo)
    {
        GameContext.StartSoundAt(MapObject.SoundOriginOf(mo), SfxId.Metal);
        Chase(mo);
    }

    /// <summary>A_BabyMetal (p_enemy.c:1771-1775).</summary>
    public static void BabyMetal(Mobj mo)
    {
        GameContext.StartSoundAt(MapObject.SoundOriginOf(mo), SfxId.BspWlk);
        Chase(mo);
    }

    // ------------------------------------------------------------------
    // Boss brain (p_enemy.c:1809-1990)
    // ------------------------------------------------------------------

    /// <summary>braintargets[32] / numbraintargets / braintargeton (p_enemy.c:1809-1811).</summary>
    public const int MaxBrainTargets = 32;
    public static readonly Mobj?[] BrainTargets = new Mobj?[MaxBrainTargets];
    public static int NumBrainTargets;
    public static int BrainTargetOn;

    /// <summary>The <c>static int easy</c> toggle of A_BrainSpit (p_enemy.c:1906).</summary>
    public static int BrainSpitEasy;

    /// <summary>A_BrainAwake (p_enemy.c:1813-1840): find all the target spots.</summary>
    public static void BrainAwake(Mobj mo)
    {
        Log.Verbose("A_BrainAwake()");

        NumBrainTargets = 0;
        BrainTargetOn = 0;

        for (var thinker = MapObject.ThinkerCap.Next!; thinker != MapObject.ThinkerCap; thinker = thinker.Next!)
        {
            if (thinker is not Mobj m)
            {
                continue;   // not a mobj
            }

            if (m.Type == MobjType.BossTarget)
            {
                // the C array has 32 slots and overruns silently; fatal here (ADR-002)
                if (NumBrainTargets >= MaxBrainTargets)
                {
                    throw new DoomFatalException("A_BrainAwake: more than 32 boss targets");
                }

                BrainTargets[NumBrainTargets] = m;
                NumBrainTargets++;
            }
        }

        GameContext.StartSoundAt(null, SfxId.BosSit);
    }

    /// <summary>A_BrainPain (p_enemy.c:1843-1846).</summary>
    public static void BrainPain(Mobj mo)
    {
        GameContext.StartSoundAt(null, SfxId.Bospn);
    }

    /// <summary>A_BrainScream (p_enemy.c:1849-1871).</summary>
    public static void BrainScream(Mobj mo)
    {
        Log.Verbose("A_BrainScream()");

        for (int x = mo.X - 196 * FixedPoint.FracUnit; x < mo.X + 320 * FixedPoint.FracUnit; x += FixedPoint.FracUnit * 8)
        {
            int y = mo.Y - 320 * FixedPoint.FracUnit;
            int z = 128 + MapObject.PRandom() * 2 * FixedPoint.FracUnit;     // sic: 128 is not shifted in the C
            var th = MapObject.SpawnMobj(x, y, z, MobjType.Rocket);
            th.MomZ = MapObject.PRandom() * 512;

            MapObject.SetMobjState(th, PlayerStates.BrainExplode1);

            th.Tics -= MapObject.PRandom() & 7;
            if (th.Tics < 1)
            {
                th.Tics = 1;
            }
        }

        GameContext.StartSoundAt(null, SfxId.BosDth);
    }

    /// <summary>A_BrainExplode (p_enemy.c:1875-1893).</summary>
    public static void BrainExplode(Mobj mo)
    {
        int x = mo.X + (MapObject.PRandom() - MapObject.PRandom()) * 2048;
        int y = mo.Y;
        int z = 128 + MapObject.PRandom() * 2 * FixedPoint.FracUnit;         // sic: 128 is not shifted in the C
        var th = MapObject.SpawnMobj(x, y, z, MobjType.Rocket);
        th.MomZ = MapObject.PRandom() * 512;

        MapObject.SetMobjState(th, PlayerStates.BrainExplode1);

        th.Tics -= MapObject.PRandom() & 7;
        if (th.Tics < 1)
        {
            th.Tics = 1;
        }
    }

    /// <summary>A_BrainDie (p_enemy.c:1896-1899).</summary>
    public static void BrainDie(Mobj mo)
    {
        Log.Verbose("A_BrainDie()");
        LevelSpecials.CallExitLevel();
    }

    /// <summary>A_BrainSpit (p_enemy.c:1901-1923).</summary>
    public static void BrainSpit(Mobj mo)
    {
        BrainSpitEasy ^= 1;
        if (MapObject.GameSkill <= SkillKind.Easy && BrainSpitEasy == 0)
        {
            return;
        }

        Log.Verbose("A_BrainSpit()");

        // shoot a cube at current target
        // (the C divides by numbraintargets without a check: a brain
        //  with no MT_BOSSTARGET spots is a SIGFPE there and fatal here)
        if (NumBrainTargets == 0)
        {
            throw new DoomFatalException("A_BrainSpit: no boss targets (A_BrainAwake found none)");
        }

        var targ = BrainTargets[BrainTargetOn]!;
        BrainTargetOn = (BrainTargetOn + 1) % NumBrainTargets;

        // spawn brain missile
        var newMobj = MapObject.SpawnMissile(mo, targ, MobjType.SpawnShot);
        newMobj.Target = targ;

        // (division by a zero momy / zero-tic state is a SIGFPE in the C)
        if (newMobj.MomY == 0 || newMobj.State.Tics == 0)
        {
            throw new DoomFatalException("A_BrainSpit: degenerate spawn shot (momy or state tics is zero)");
        }

        newMobj.ReactionTime = ((targ.Y - mo.Y) / newMobj.MomY) / newMobj.State.Tics;

        GameContext.StartSoundAt(null, SfxId.BosPit);
    }

    /// <summary>A_SpawnSound (p_enemy.c:1930-1934): travelling cube sound.</summary>
    public static void SpawnSound(Mobj mo)
    {
        GameContext.StartSoundAt(MapObject.SoundOriginOf(mo), SfxId.BosCub);
        SpawnFly(mo);
    }

    /// <summary>A_SpawnFly (p_enemy.c:1936-1990).</summary>
    public static void SpawnFly(Mobj mo)
    {
        if (--mo.ReactionTime != 0)
        {
            return;     // still flying
        }

        Log.Verbose("A_SpawnFly: cube landed");

        // (the C dereferences mo->target; a cube without a target cannot land)
        var targ = mo.Target
            ?? throw new DoomFatalException("A_SpawnFly: spawn cube has no target");

        // First spawn teleport fog.
        var fog = MapObject.SpawnMobj(targ.X, targ.Y, targ.Z, MobjType.SpawnFire);
        GameContext.StartSoundAt(MapObject.SoundOriginOf(fog), SfxId.Telept);

        // Randomly select monster to spawn.
        int r = MapObject.PRandom();

        // Probability distribution (kind of :), decreasing likelihood.
        int type;
        if (r < 50)
        {
            type = MobjType.Troop;
        }
        else if (r < 90)
        {
            type = MobjType.Sergeant;
        }
        else if (r < 120)
        {
            type = MobjType.Shadows;
        }
        else if (r < 130)
        {
            type = MobjType.Pain;
        }
        else if (r < 160)
        {
            type = MobjType.Head;
        }
        else if (r < 162)
        {
            type = MobjType.Vile;
        }
        else if (r < 172)
        {
            type = MobjType.Undead;
        }
        else if (r < 192)
        {
            type = MobjType.Baby;
        }
        else if (r < 222)
        {
            type = MobjType.Fatso;
        }
        else if (r < 246)
        {
            type = MobjType.Knight;
        }
        else
        {
            type = MobjType.Bruiser;
        }

        var newMobj = MapObject.SpawnMobj(targ.X, targ.Y, targ.Z, type);
        if (LookForPlayers(newMobj, allAround: true))
        {
            MapObject.SetMobjState(newMobj, newMobj.Info.SeeState);
        }

        // telefrag anything in this spot
        MapObject.TeleportMove(newMobj, newMobj.X, newMobj.Y);

        // remove self (i.e., cube).
        MapObject.RemoveMobj(mo);
    }

    /// <summary>A_PlayerScream (p_enemy.c:1994-2008).</summary>
    public static void PlayerScream(Mobj mo)
    {
        // Default death sound.
        int sound = SfxId.PlDeth;

        if (MapObject.Commercial && mo.Health < -50)
        {
            // IF THE PLAYER DIES LESS THAN -50% WITHOUT GIBBING
            sound = SfxId.PdieHi;
        }

        GameContext.StartSoundAt(MapObject.SoundOriginOf(mo), sound);
    }
}
