// Emacs style mode select   -*- C++ -*-
//-----------------------------------------------------------------------------
//
// Copyright (C) 1993-1996 by id Software, Inc.
//
// This source is available for distribution and/or modification
// only under the terms of the DOOM Source Code License as
// published by id Software. All rights reserved.
//
// DESCRIPTION:
//      Port of p_ceilng.c: ceiling animation to lower/raise, crush.
//
//-----------------------------------------------------------------------------

using DoomSharp.Core;
using DoomSharp.Data;
using DoomSharp.Platform;
using Serilog;
using Serilog.Events;

namespace DoomSharp.Game;

/// <summary>ceiling_e (p_spec.h:525-531).</summary>
public enum CeilingKind
{
    LowerAndCrush,
    CrushAndRaise,
    LowerToFloor,
    RaiseToHighest,
    FastCrushAndRaise,
    SilentCrushAndRaise,
}

/// <summary>
/// ceiling_t (p_spec.h:624-636) — the ceiling mover thinker.
/// </summary>
public sealed class CeilingThinker : Thinker
{
    public int SectorIndex;
    public CeilingKind Type;
    public int BottomHeight;
    public int TopHeight;
    public int Speed;
    public bool Crush;
    public bool Silent;
    public int Direction;       // 1 = up, 0 = waiting, -1 = down
    public int Tag;
    public int OldDirection;

    /// <summary>T_MoveCeiling (p_ceilng.c:52-164).</summary>
    public override void Think()
    {
        Ceilings.MoveCeilingThink(this);
    }
}

/// <summary>
/// Port of p_ceilng.c: T_MoveCeiling, EV_DoCeiling, P_AddActiveCeiling,
/// P_RemoveActiveCeiling, P_ActivateInStasisCeiling, EV_CeilingCrushStop.
/// </summary>
public static class Ceilings
{
    private static ILogger Log => Serilog.Log.ForContext(typeof(Ceilings));

    /// <summary>activeceilings[MAXCEILINGS] (p_ceilng.c:45).</summary>
    public static readonly CeilingThinker?[] ActiveCeilings = new CeilingThinker?[SectorSpecials.MaxCeilings];

    /// <summary>Resets the active ceiling registry (tests / level teardown).</summary>
    public static void ResetActiveCeilings()
    {
        Array.Clear(ActiveCeilings);
    }

    /// <summary>T_MoveCeiling (p_ceilng.c:52-164).</summary>
    public static void MoveCeilingThink(CeilingThinker ceiling)
    {
        MoveResult res;

        switch (ceiling.Direction)
        {
            case 0:
                // IN STASIS
                break;

            case 1:
                // UP
                res = SectorSpecials.MovePlane(
                    MapObject.Level!.Sectors[ceiling.SectorIndex],
                    ceiling.Speed,
                    ceiling.TopHeight,
                    false, 1, ceiling.Direction);

                if ((MapObject.LevelTime & 7) == 0)
                {
                    if (ceiling.Type != CeilingKind.SilentCrushAndRaise)
                    {
                        GameContext.StartSoundAt(GameLevel.SectorSoundOrigins[ceiling.SectorIndex], SfxId.StnMov);
                    }
                }

                if (res == MoveResult.PastDest)
                {
                    switch (ceiling.Type)
                    {
                        case CeilingKind.RaiseToHighest:
                            RemoveActiveCeiling(ceiling);
                            break;

                        case CeilingKind.SilentCrushAndRaise:
                        case CeilingKind.FastCrushAndRaise:
                        case CeilingKind.CrushAndRaise:
                            ceiling.Direction = -1;
                            break;
                    }
                }
                break;

            case -1:
                // DOWN
                res = SectorSpecials.MovePlane(
                    MapObject.Level!.Sectors[ceiling.SectorIndex],
                    ceiling.Speed,
                    ceiling.BottomHeight,
                    ceiling.Crush, 1, ceiling.Direction);

                if ((MapObject.LevelTime & 7) == 0)
                {
                    if (ceiling.Type != CeilingKind.SilentCrushAndRaise)
                    {
                        GameContext.StartSoundAt(GameLevel.SectorSoundOrigins[ceiling.SectorIndex], SfxId.StnMov);
                    }
                }

                if (res == MoveResult.PastDest)
                {
                    switch (ceiling.Type)
                    {
                        case CeilingKind.SilentCrushAndRaise:
                        case CeilingKind.CrushAndRaise:
                            ceiling.Speed = SectorSpecials.CeilSpeed;
                            break;
                    }

                    switch (ceiling.Type)
                    {
                        case CeilingKind.SilentCrushAndRaise:
                        case CeilingKind.CrushAndRaise:
                        case CeilingKind.FastCrushAndRaise:
                            ceiling.Direction = 1;
                            break;

                        case CeilingKind.LowerAndCrush:
                        case CeilingKind.LowerToFloor:
                            RemoveActiveCeiling(ceiling);
                            break;
                    }
                }
                else // ( res != pastdest )
                {
                    if (res == MoveResult.Crushed)
                    {
                        switch (ceiling.Type)
                        {
                            case CeilingKind.SilentCrushAndRaise:
                            case CeilingKind.CrushAndRaise:
                            case CeilingKind.LowerAndCrush:
                                ceiling.Speed = SectorSpecials.CeilSpeed / 8;
                                break;
                        }
                    }
                }
                break;
        }
    }

    /// <summary>
    /// EV_DoCeiling (p_ceilng.c:171-245): move a ceiling up/down and all around!
    /// </summary>
    public static int DoCeiling(Line line, CeilingKind type)
    {
        int secnum = -1;
        int rtn = 0;

        // Reactivate in-stasis ceilings...for certain types.
        if (type == CeilingKind.FastCrushAndRaise
            || type == CeilingKind.SilentCrushAndRaise
            || type == CeilingKind.CrushAndRaise)
        {
            ActivateInStasisCeiling(line);
        }

        while ((secnum = SectorSpecials.FindSectorFromLineTag(line, secnum)) >= 0)
        {
            var sec = MapObject.Level!.Sectors[secnum];
            if (GameLevel.SectorSpecialData[secnum] is not null)
            {
                continue;
            }

            // new door thinker
            rtn = 1;
            var ceiling = new CeilingThinker();
            Thinker.AddThinker(MapObject.ThinkerCap, ceiling);
            GameLevel.SectorSpecialData[secnum] = ceiling;
            ceiling.SectorIndex = secnum;
            ceiling.Crush = false;

            switch (type)
            {
                case CeilingKind.FastCrushAndRaise:
                    ceiling.Crush = true;
                    ceiling.TopHeight = sec.CeilingHeight;
                    ceiling.BottomHeight = sec.FloorHeight + 8 * FixedPoint.FracUnit;
                    ceiling.Direction = -1;
                    ceiling.Speed = SectorSpecials.CeilSpeed * 2;
                    break;

                case CeilingKind.SilentCrushAndRaise:
                case CeilingKind.CrushAndRaise:
                    ceiling.Crush = true;
                    ceiling.TopHeight = sec.CeilingHeight;
                    goto case CeilingKind.LowerAndCrush;

                case CeilingKind.LowerAndCrush:
                case CeilingKind.LowerToFloor:
                    ceiling.BottomHeight = sec.FloorHeight;
                    if (type != CeilingKind.LowerToFloor)
                    {
                        ceiling.BottomHeight += 8 * FixedPoint.FracUnit;
                    }
                    ceiling.Direction = -1;
                    ceiling.Speed = SectorSpecials.CeilSpeed;
                    break;

                case CeilingKind.RaiseToHighest:
                    ceiling.TopHeight = SectorSpecials.FindHighestCeilingSurrounding(sec);
                    ceiling.Direction = 1;
                    ceiling.Speed = SectorSpecials.CeilSpeed;
                    break;
            }

            ceiling.Tag = MapObject.Level.Sectors[secnum].Tag;
            ceiling.Type = type;
            AddActiveCeiling(ceiling);
        }

        return rtn;
    }

    /// <summary>P_AddActiveCeiling (p_ceilng.c:251-263): add an active ceiling.</summary>
    public static void AddActiveCeiling(CeilingThinker ceiling)
    {
        for (int i = 0; i < SectorSpecials.MaxCeilings; i++)
        {
            if (ActiveCeilings[i] is null)
            {
                ActiveCeilings[i] = ceiling;
                return;
            }
        }
    }

    /// <summary>P_RemoveActiveCeiling (p_ceilng.c:270-284): remove a ceiling's thinker.</summary>
    public static void RemoveActiveCeiling(CeilingThinker ceiling)
    {
        for (int i = 0; i < SectorSpecials.MaxCeilings; i++)
        {
            if (ActiveCeilings[i] == ceiling)
            {
                GameLevel.SectorSpecialData[ceiling.SectorIndex] = null;
                Thinker.RemoveThinker(ceiling);
                ActiveCeilings[i] = null;
                break;
            }
        }
    }

    /// <summary>P_ActivateInStasisCeiling (p_ceilng.c:291-306): restart a ceiling that's in-stasis.</summary>
    public static void ActivateInStasisCeiling(Line line)
    {
        for (int i = 0; i < SectorSpecials.MaxCeilings; i++)
        {
            if (ActiveCeilings[i] is { } ceiling
                && ceiling.Tag == line.Tag
                && ceiling.Direction == 0)
            {
                ceiling.Direction = ceiling.OldDirection;
            }
        }
    }

    /// <summary>EV_CeilingCrushStop (p_ceilng.c:314-335): stop a ceiling from crushing!</summary>
    public static int CeilingCrushStop(Line line)
    {
        int rtn = 0;
        for (int i = 0; i < SectorSpecials.MaxCeilings; i++)
        {
            if (ActiveCeilings[i] is { } ceiling
                && ceiling.Tag == line.Tag
                && ceiling.Direction != 0)
            {
                ceiling.OldDirection = ceiling.Direction;
                ceiling.Direction = 0;      // in-stasis
                rtn = 1;
            }
        }

        return rtn;
    }
}
