using DoomSharp.Core;
using DoomSharp.Data;
using DoomSharp.Rendering;
using Serilog;
using Serilog.Events;

namespace DoomSharp.Game;

/// <summary>
/// Port of p_maputl.c intercept routines and p_map.c P_SlideMove.
/// </summary>
public static partial class MapObject
{
    // ---- intercept globals (p_maputl.c:545-550) ----
    public struct Intercept
    {
        public int Frac;        // fixed, along trace line
        public bool IsALine;
        public Line? Line;
        public Mobj? Thing;
    }

    /// <summary>MAXINTERCEPTS (p_local.h).</summary>
    private const int MaxIntercepts = 128;
    private static readonly Intercept[] _intercepts = new Intercept[MaxIntercepts];
    private static int _interceptP;

    /// <summary>divline_t (p_local.h:120-126).</summary>
    public struct DivLine
    {
        public int X, Y, Dx, Dy;
    }

    private static DivLine _trace;
    private static bool _earlyOut;

    /// <summary>
    /// trace (p_maputl.c:547) — the divline of the current P_PathTraverse,
    /// after the "don't side exactly on a line" adjustment. Read by the
    /// PTR_* traversers (PTR_ShootTraverse positions puffs with it).
    /// </summary>
    public static DivLine Trace => _trace;

    // slide globals (p_map.c:620-630)
    private static Mobj _slidemo = null!;
    private static int _bestSlideFrac;
    private static Line _bestSlideLine = null!;
    private static int _secondSlideFrac;
    private static Line? _secondSlideLine;
    private static int _tmXMove;
    private static int _tmYMove;

    /// <summary>P_AproxDistance (p_maputl.c:60-70).</summary>
    public static int AproxDistance(int dx, int dy)
    {
        if (dx < 0)
        {
            dx = -dx;
        }
        if (dy < 0)
        {
            dy = -dy;
        }
        return dx + dy - ((dx < dy ? dx : dy) >> 1);
    }

    /// <summary>
    /// P_InterceptVector (p_maputl.c:231-252) — exact >>8 pre-shifts.
    /// Returns the fractional intercept point along the first divline.
    /// </summary>
    public static int InterceptVector(ref DivLine v2, ref DivLine v1)
    {
        int den = FixedPoint.FixedMul(v1.Dy >> 8, v2.Dx)
                  - FixedPoint.FixedMul(v1.Dx >> 8, v2.Dy);

        if (den == 0)
        {
            return 0;
        }

        int num = FixedPoint.FixedMul((v1.X - v2.X) >> 8, v1.Dy)
                  + FixedPoint.FixedMul((v2.Y - v1.Y) >> 8, v1.Dx);

        return FixedPoint.FixedDiv(num, den);
    }
}

public static partial class MapObject
{
    public const int PtAddLines = 1;
    public const int PtAddThings = 2;
    public const int PtEarlyOut = 4;

    /// <summary>MAPBTOFRAC (p_local.h) — MAPBLOCKSHIFT-FRACBITS.</summary>
    private const int MapBToFrac = GameLevel.MapBlockShift - FixedPoint.FracBits;

    /// <summary>
    /// PIT_AddLineIntercepts (p_maputl.c:560-620). A line is crossed if
    /// its endpoints are on opposite sides of the trace. Returns false
    /// (stop) only when earlyout is set and a solid line is hit.
    /// </summary>
    private static bool AddLineIntercepts(Line ld)
    {
        int s1, s2;

        // avoid precision problems with two routines
        if (_trace.Dx > FixedPoint.FracUnit * 16
            || _trace.Dy > FixedPoint.FracUnit * 16
            || _trace.Dx < -FixedPoint.FracUnit * 16
            || _trace.Dy < -FixedPoint.FracUnit * 16)
        {
            s1 = PointOnDivlineSide(Level!.Vertexes[ld.V1].X, Level.Vertexes[ld.V1].Y, ref _trace);
            s2 = PointOnDivlineSide(Level.Vertexes[ld.V2].X, Level.Vertexes[ld.V2].Y, ref _trace);
        }
        else
        {
            s1 = PointOnLineSide(_trace.X, _trace.Y, ld);
            s2 = PointOnLineSide(_trace.X + _trace.Dx, _trace.Y + _trace.Dy, ld);
        }

        if (s1 == s2)
        {
            return true;    // line isn't crossed
        }

        // hit the line
        var dl = MakeDivline(ld);
        int frac = InterceptVector(ref _trace, ref dl);

        if (frac < 0)
        {
            return true;    // behind source
        }

        // try to early out the check
        if (_earlyOut
            && frac < FixedPoint.FracUnit
            && ld.BackSector == -1)
        {
            return false;   // stop checking
        }

        // The C writes past intercepts[MAXINTERCEPTS] on overflow
        // (undefined behavior); managed code drops the excess (documented).
        if (_interceptP < MaxIntercepts)
        {
            _intercepts[_interceptP].Frac = frac;
            _intercepts[_interceptP].IsALine = true;
            _intercepts[_interceptP].Line = ld;
            _intercepts[_interceptP].Thing = null;
            _interceptP++;
        }

        return true;        // continue
    }

    /// <summary>
    /// PIT_AddThingIntercepts (p_maputl.c:626-683): checks a corner to
    /// corner cross-section of the thing's bounding box for a hit.
    /// </summary>
    private static bool AddThingIntercepts(Mobj thing)
    {
        bool tracePositive = (_trace.Dx ^ _trace.Dy) > 0;

        int x1, y1, x2, y2;

        // check a corner to corner crossection for hit
        if (tracePositive)
        {
            x1 = thing.X - thing.Radius;
            y1 = thing.Y + thing.Radius;

            x2 = thing.X + thing.Radius;
            y2 = thing.Y - thing.Radius;
        }
        else
        {
            x1 = thing.X - thing.Radius;
            y1 = thing.Y - thing.Radius;

            x2 = thing.X + thing.Radius;
            y2 = thing.Y + thing.Radius;
        }

        int s1 = PointOnDivlineSide(x1, y1, ref _trace);
        int s2 = PointOnDivlineSide(x2, y2, ref _trace);

        if (s1 == s2)
        {
            return true;    // line isn't crossed
        }

        var dl = new DivLine
        {
            X = x1,
            Y = y1,
            Dx = x2 - x1,
            Dy = y2 - y1,
        };

        int frac = InterceptVector(ref _trace, ref dl);

        if (frac < 0)
        {
            return true;    // behind source
        }

        if (_interceptP < MaxIntercepts)
        {
            _intercepts[_interceptP].Frac = frac;
            _intercepts[_interceptP].IsALine = false;
            _intercepts[_interceptP].Line = null;
            _intercepts[_interceptP].Thing = thing;
            _interceptP++;
        }

        return true;        // keep going
    }

    /// <summary>P_MakeDivline (p_maputl.c:200-210).</summary>
    private static DivLine MakeDivline(Line li)
    {
        DivLine dl;
        dl.X = Level!.Vertexes[li.V1].X;
        dl.Y = Level.Vertexes[li.V1].Y;
        dl.Dx = li.Dx;
        dl.Dy = li.Dy;
        return dl;
    }

    /// <summary>P_PointOnDivlineSide (p_maputl.c:160-200). Returns 0 or 1.</summary>
    public static int PointOnDivlineSide(int x, int y, ref DivLine line)
    {
        if (line.Dx == 0)
        {
            if (x <= line.X)
            {
                return line.Dy > 0 ? 1 : 0;
            }

            return line.Dy < 0 ? 1 : 0;
        }

        if (line.Dy == 0)
        {
            if (y <= line.Y)
            {
                return line.Dx < 0 ? 1 : 0;
            }

            return line.Dx > 0 ? 1 : 0;
        }

        int dx = x - line.X;
        int dy = y - line.Y;

        // try to quickly decide by looking at sign bits
        if (((line.Dy ^ line.Dx ^ dx ^ dy) & unchecked((int)0x80000000)) != 0)
        {
            if (((line.Dy ^ dx) & unchecked((int)0x80000000)) != 0)
            {
                return 1;       // (left is negative)
            }

            return 0;
        }

        int left = FixedPoint.FixedMul(line.Dy >> 8, dx >> 8);
        int right = FixedPoint.FixedMul(dy >> 8, line.Dx >> 8);

        if (right < left)
        {
            return 0;           // front side
        }

        return 1;               // back side
    }
}

public static partial class MapObject
{
    /// <summary>
    /// P_TraverseIntercepts (p_maputl.c:690-740): calls the traverser on
    /// the intercepts in frac order; returns true if it returned true
    /// for all of them.
    /// </summary>
    private static bool TraverseIntercepts(Func<Intercept, bool> trav, int maxFrac)
    {
        int count = _interceptP;
        int inIndex = -1;

        while (count-- > 0)
        {
            int dist = int.MaxValue;
            for (int scan = 0; scan < _interceptP; scan++)
            {
                if (_intercepts[scan].Frac < dist)
                {
                    dist = _intercepts[scan].Frac;
                    inIndex = scan;
                }
            }

            if (dist > maxFrac)
            {
                return true;    // checked everything in range
            }

            if (!trav(_intercepts[inIndex]))
            {
                return false;   // don't bother going farther
            }

            _intercepts[inIndex].Frac = int.MaxValue;
        }

        return true;            // everything was traversed
    }

    /// <summary>
    /// P_PathTraverse (p_maputl.c:750-880): traces a line from x1,y1 to
    /// x2,y2 calling the traverser for each intercept (lines and/or
    /// things). Returns true if the traverser returned true for all.
    /// </summary>
    public static bool PathTraverse(int x1, int y1, int x2, int y2, int flags, Func<Intercept, bool> trav)
    {
        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("PathTraverse(({X1},{Y1})->({X2},{Y2}), flags={Flags})", x1, y1, x2, y2, flags);
        }

        int partial;
        int xIntercept, yIntercept;
        int mapX, mapY;
        int mapXStep, mapYStep;
        int xStep, yStep;

        _earlyOut = (flags & PtEarlyOut) != 0;

        ValidCount++;
        _interceptP = 0;

        if (((x1 - GameLevel.BlockMapOrgX) & (GameLevel.MapBlockSize - 1)) == 0)
        {
            x1 += FixedPoint.FracUnit;  // don't side exactly on a line
        }
        if (((y1 - GameLevel.BlockMapOrgY) & (GameLevel.MapBlockSize - 1)) == 0)
        {
            y1 += FixedPoint.FracUnit;  // don't side exactly on a line
        }

        _trace.X = x1;
        _trace.Y = y1;
        _trace.Dx = x2 - x1;
        _trace.Dy = y2 - y1;

        x1 -= GameLevel.BlockMapOrgX;
        y1 -= GameLevel.BlockMapOrgY;
        int xt1 = x1 >> GameLevel.MapBlockShift;
        int yt1 = y1 >> GameLevel.MapBlockShift;

        x2 -= GameLevel.BlockMapOrgX;
        y2 -= GameLevel.BlockMapOrgY;
        int xt2 = x2 >> GameLevel.MapBlockShift;
        int yt2 = y2 >> GameLevel.MapBlockShift;

        if (xt2 > xt1)
        {
            mapXStep = 1;
            partial = FixedPoint.FracUnit - ((x1 >> MapBToFrac) & (FixedPoint.FracUnit - 1));
            yStep = FixedPoint.FixedDiv(y2 - y1, Math.Abs(x2 - x1));
        }
        else if (xt2 < xt1)
        {
            mapXStep = -1;
            partial = (x1 >> MapBToFrac) & (FixedPoint.FracUnit - 1);
            yStep = FixedPoint.FixedDiv(y2 - y1, Math.Abs(x2 - x1));
        }
        else
        {
            mapXStep = 0;
            partial = FixedPoint.FracUnit;
            yStep = 256 * FixedPoint.FracUnit;
        }

        yIntercept = (y1 >> MapBToFrac) + FixedPoint.FixedMul(partial, yStep);

        if (yt2 > yt1)
        {
            mapYStep = 1;
            partial = FixedPoint.FracUnit - ((y1 >> MapBToFrac) & (FixedPoint.FracUnit - 1));
            xStep = FixedPoint.FixedDiv(x2 - x1, Math.Abs(y2 - y1));
        }
        else if (yt2 < yt1)
        {
            mapYStep = -1;
            partial = (y1 >> MapBToFrac) & (FixedPoint.FracUnit - 1);
            xStep = FixedPoint.FixedDiv(x2 - x1, Math.Abs(y2 - y1));
        }
        else
        {
            mapYStep = 0;
            partial = FixedPoint.FracUnit;
            xStep = 256 * FixedPoint.FracUnit;
        }
        xIntercept = (x1 >> MapBToFrac) + FixedPoint.FixedMul(partial, xStep);

        // Step through map blocks. Count is present to prevent a round
        // off error from skipping the break.
        mapX = xt1;
        mapY = yt1;

        for (int count = 0; count < 64; count++)
        {
            if ((flags & PtAddLines) != 0)
            {
                if (!BlockLinesIterator(mapX, mapY, AddLineIntercepts))
                {
                    return false;   // early out
                }
            }

            if ((flags & PtAddThings) != 0)
            {
                if (!BlockThingsIterator(mapX, mapY, AddThingIntercepts))
                {
                    return false;   // early out
                }
            }

            if (mapX == xt2 && mapY == yt2)
            {
                break;
            }

            if ((yIntercept >> FixedPoint.FracBits) == mapY)
            {
                yIntercept += yStep;
                mapX += mapXStep;
            }
            else if ((xIntercept >> FixedPoint.FracBits) == mapX)
            {
                xIntercept += xStep;
                mapY += mapYStep;
            }
        }

        // go through the sorted list
        return TraverseIntercepts(trav, FixedPoint.FracUnit);
    }
}

public static partial class MapObject
{
    /// <summary>PTR_SlideTraverse (p_map.c:636-680).</summary>
    private static bool SlideTraverse(Intercept intercept)
    {
        if (!intercept.IsALine)
        {
            throw new DoomFatalException("PTR_SlideTraverse: not a line?");
        }

        var li = intercept.Line!;

        if ((li.Flags & LineDefFlags.TwoSided) == 0)
        {
            if (PointOnLineSide(_slidemo.X, _slidemo.Y, li) != 0)
            {
                // don't hit the back side
                return true;
            }
            return SlideBlocking(intercept);
        }

        // set openrange, opentop, openbottom
        LineOpening(li);

        if (OpenRange < _slidemo.Height)
        {
            return SlideBlocking(intercept);    // doesn't fit
        }

        if (OpenTop - _slidemo.Z < _slidemo.Height)
        {
            return SlideBlocking(intercept);    // mobj is too high
        }

        if (OpenBottom - _slidemo.Z > MaxStepHeight)
        {
            return SlideBlocking(intercept);    // too big a step up
        }

        // this line doesn't block movement
        return true;
    }

    /// <summary>The "isblocking:" label of PTR_SlideTraverse (p_map.c:666-679).</summary>
    private static bool SlideBlocking(Intercept intercept)
    {
        if (intercept.Frac < _bestSlideFrac)
        {
            _secondSlideFrac = _bestSlideFrac;
            _secondSlideLine = _bestSlideLine;
            _bestSlideFrac = intercept.Frac;
            _bestSlideLine = intercept.Line!;
        }
        return false;   // stop
    }

    /// <summary>P_HitSlideLine (p_map.c:584-630).</summary>
    private static void HitSlideLine(Line ld)
    {
        if (ld.SlopeType == SlopeType.Horizontal)
        {
            _tmYMove = 0;
            return;
        }

        if (ld.SlopeType == SlopeType.Vertical)
        {
            _tmXMove = 0;
            return;
        }

        int side = PointOnLineSide(_slidemo.X, _slidemo.Y, ld);

        uint lineAngle = RendererMath.PointToAngle2(0, 0, ld.Dx, ld.Dy);

        if (side == 1)
        {
            lineAngle += AngleTables.Ang180;
        }

        uint moveAngle = RendererMath.PointToAngle2(0, 0, _tmXMove, _tmYMove);
        uint deltaAngle = moveAngle - lineAngle;

        if (deltaAngle > AngleTables.Ang180)
        {
            deltaAngle += AngleTables.Ang180;
        }

        lineAngle >>= AngleTables.AngleToFineShift;
        deltaAngle >>= AngleTables.AngleToFineShift;

        int moveLen = AproxDistance(_tmXMove, _tmYMove);
        int newLen = FixedPoint.FixedMul(moveLen, AngleTables.FineCosine[deltaAngle]);

        _tmXMove = FixedPoint.FixedMul(newLen, AngleTables.FineCosine[lineAngle]);
        _tmYMove = FixedPoint.FixedMul(newLen, AngleTables.FineSine[lineAngle]);
    }
}

public static partial class MapObject
{
    /// <summary>P_SlideMove (p_map.c:687-790) — the exact hitcount==3 stairstep fallback.</summary>
    public static void SlideMove(Mobj mo)
    {
        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("SlideMove(type={Type}, mom=({MomX},{MomY}))", mo.Type, mo.MomX, mo.MomY);
        }

        int hitCount = 0;

        _slidemo = mo;

        while (true)
        {
            // retry:
            if (++hitCount == 3)
            {
                break;      // don't loop forever -> stairstep
            }

            // trace along the three leading corners
            int leadX = mo.MomX > 0 ? mo.X + mo.Radius : mo.X - mo.Radius;
            int trailX = mo.MomX > 0 ? mo.X - mo.Radius : mo.X + mo.Radius;
            int leadY = mo.MomY > 0 ? mo.Y + mo.Radius : mo.Y - mo.Radius;
            int trailY = mo.MomY > 0 ? mo.Y - mo.Radius : mo.Y + mo.Radius;

            _bestSlideFrac = FixedPoint.FracUnit + 1;

            PathTraverse(leadX, leadY, leadX + mo.MomX, leadY + mo.MomY, PtAddLines, SlideTraverse);
            PathTraverse(trailX, leadY, trailX + mo.MomX, leadY + mo.MomY, PtAddLines, SlideTraverse);
            PathTraverse(leadX, trailY, leadX + mo.MomX, trailY + mo.MomY, PtAddLines, SlideTraverse);

            // move up to the wall
            if (_bestSlideFrac == FixedPoint.FracUnit + 1)
            {
                break;      // the move must have hit the middle, so stairstep
            }

            // fudge a bit to make sure it doesn't hit
            _bestSlideFrac -= 0x800;
            if (_bestSlideFrac > 0)
            {
                int fudgeX = FixedPoint.FixedMul(mo.MomX, _bestSlideFrac);
                int fudgeY = FixedPoint.FixedMul(mo.MomY, _bestSlideFrac);

                if (!TryMove(mo, mo.X + fudgeX, mo.Y + fudgeY))
                {
                    break;  // -> stairstep
                }
            }

            // Now continue along the wall. First calculate remainder.
            _bestSlideFrac = FixedPoint.FracUnit - (_bestSlideFrac + 0x800);

            if (_bestSlideFrac > FixedPoint.FracUnit)
            {
                _bestSlideFrac = FixedPoint.FracUnit;
            }

            if (_bestSlideFrac <= 0)
            {
                return;
            }

            _tmXMove = FixedPoint.FixedMul(mo.MomX, _bestSlideFrac);
            _tmYMove = FixedPoint.FixedMul(mo.MomY, _bestSlideFrac);

            HitSlideLine(_bestSlideLine);

            mo.MomX = _tmXMove;
            mo.MomY = _tmYMove;

            if (!TryMove(mo, mo.X + _tmXMove, mo.Y + _tmYMove))
            {
                continue;   // retry
            }

            return;
        }

        // stairstep: the move must have hit the middle, so stairstep
        if (!TryMove(mo, mo.X, mo.Y + mo.MomY))
        {
            TryMove(mo, mo.X + mo.MomX, mo.Y);
        }
    }
}
