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
//      Port of p_plats.c: plats (i.e. elevator platforms) code,
//      raising/lowering.
//
//-----------------------------------------------------------------------------

using DoomSharp.Core;
using DoomSharp.Data;
using DoomSharp.Platform;
using Serilog;
using Serilog.Events;

namespace DoomSharp.Game;

/// <summary>plat_e (p_spec.h:262-271).</summary>
public enum PlatKind
{
    PerpetualRaise,
    DownWaitUpStay,
    RaiseAndChange,
    RaiseToNearestAndChange,
    BlazeDWUS,
}

/// <summary>platstatus_e (p_spec.h:308-313).</summary>
public enum PlatStatus
{
    Up = 0,
    Down = 1,
    Waiting = 2,
    InStasis = 3,
}

/// <summary>
/// plat_t (p_spec.h:596-608) — the platform thinker.
/// </summary>
public sealed class PlatThinker : Thinker
{
    public int SectorIndex;
    public PlatKind Kind;
    public int Speed;
    public int Low;
    public int High;
    public int Wait;
    public int Count;
    public PlatStatus Status;
    public PlatStatus OldStatus;
    public bool Crush;
    public int Tag;

    /// <summary>T_PlatRaise (p_plats.c:52-131).</summary>
    public override void Think()
    {
        Plats.PlatRaise(this);
    }
}

/// <summary>
/// Port of p_plats.c: T_PlatRaise, EV_DoPlat, P_ActivateInStasis,
/// EV_StopPlat and the activeplats[] registry.
/// </summary>
public static class Plats
{
    private static ILogger Log => Serilog.Log.ForContext(typeof(Plats));

    /// <summary>PLATSPEED (p_spec.h:305).</summary>
    public const int PlatSpeed = FixedPoint.FracUnit;

    /// <summary>PLATWAIT (p_spec.h:307).</summary>
    public const int PlatWait = 3 * 35;

    /// <summary>activeplats[MAXPLATS] (p_plats.c:45).</summary>
    public static readonly PlatThinker?[] ActivePlats = new PlatThinker?[SectorSpecials.MaxPlats];

    /// <summary>Resets the active plat registry (tests / level teardown).</summary>
    public static void ResetActivePlats()
    {
        Array.Clear(ActivePlats);
    }

    /// <summary>T_PlatRaise (p_plats.c:52-131): move a plat up and down.</summary>
    public static void PlatRaise(PlatThinker plat)
    {
        MoveResult res;

        switch (plat.Status)
        {
            case PlatStatus.Up:
                res = SectorSpecials.MovePlane(
                    MapObject.Level!.Sectors[plat.SectorIndex],
                    plat.Speed,
                    plat.High,
                    plat.Crush, 0, 1);

                if (plat.Kind == PlatKind.RaiseAndChange
                    || plat.Kind == PlatKind.RaiseToNearestAndChange)
                {
                    if ((MapObject.LevelTime & 7) == 0)
                    {
                        GameContext.StartSoundAt(GameLevel.SectorSoundOrigins[plat.SectorIndex], SfxId.StnMov);
                    }
                }

                if (res == MoveResult.Crushed && !plat.Crush)
                {
                    plat.Count = plat.Wait;
                    plat.Status = PlatStatus.Down;
                    GameContext.StartSoundAt(GameLevel.SectorSoundOrigins[plat.SectorIndex], SfxId.Pstart);
                }
                else
                {
                    if (res == MoveResult.PastDest)
                    {
                        plat.Count = plat.Wait;
                        plat.Status = PlatStatus.Waiting;
                        GameContext.StartSoundAt(GameLevel.SectorSoundOrigins[plat.SectorIndex], SfxId.Pstop);

                        switch (plat.Kind)
                        {
                            case PlatKind.BlazeDWUS:
                            case PlatKind.DownWaitUpStay:
                            case PlatKind.RaiseAndChange:
                            case PlatKind.RaiseToNearestAndChange:
                                RemoveActivePlat(plat);
                                break;
                        }
                    }
                }
                break;

            case PlatStatus.Down:
                res = SectorSpecials.MovePlane(
                    MapObject.Level!.Sectors[plat.SectorIndex],
                    plat.Speed,
                    plat.Low,
                    false, 0, -1);

                if (res == MoveResult.PastDest)
                {
                    plat.Count = plat.Wait;
                    plat.Status = PlatStatus.Waiting;
                    GameContext.StartSoundAt(GameLevel.SectorSoundOrigins[plat.SectorIndex], SfxId.Pstop);
                }
                break;

            case PlatStatus.Waiting:
                if (--plat.Count == 0)
                {
                    if (MapObject.Level!.Sectors[plat.SectorIndex].FloorHeight == plat.Low)
                    {
                        plat.Status = PlatStatus.Up;
                    }
                    else
                    {
                        plat.Status = PlatStatus.Down;
                    }
                    GameContext.StartSoundAt(GameLevel.SectorSoundOrigins[plat.SectorIndex], SfxId.Pstart);
                }
                break;

            case PlatStatus.InStasis:
                break;
        }
    }

    /// <summary>
    /// EV_DoPlat (p_plats.c:138-254): do platforms — "amount" is only
    /// used for SOME platforms.
    /// </summary>
    public static int DoPlat(Line line, PlatKind type, int amount)
    {
        int secnum = -1;
        int rtn = 0;

        // Activate all <type> plats that are in_stasis
        if (type == PlatKind.PerpetualRaise)
        {
            ActivateInStasis(line.Tag);
        }

        while ((secnum = SectorSpecials.FindSectorFromLineTag(line, secnum)) >= 0)
        {
            var sec = MapObject.Level!.Sectors[secnum];

            if (GameLevel.SectorSpecialData[secnum] is not null)
            {
                continue;
            }

            // Find lowest & highest floors around sector
            rtn = 1;
            var plat = new PlatThinker();
            Thinker.AddThinker(MapObject.ThinkerCap, plat);

            plat.Kind = type;
            plat.SectorIndex = secnum;
            GameLevel.SectorSpecialData[secnum] = plat;
            plat.Crush = false;
            plat.Tag = line.Tag;

            switch (type)
            {
                case PlatKind.RaiseToNearestAndChange:
                    plat.Speed = PlatSpeed / 2;
                    sec.FloorFlat = MapObject.Level.Sectors[MapObject.Level.Sides[line.Sidenum[0]].Sector].FloorFlat;
                    plat.High = SectorSpecials.FindNextHighestFloor(sec, sec.FloorHeight);
                    plat.Wait = 0;
                    plat.Status = PlatStatus.Up;
                    // NO MORE DAMAGE, IF APPLICABLE
                    sec.Special = 0;

                    GameContext.StartSoundAt(GameLevel.SectorSoundOrigins[secnum], SfxId.StnMov);
                    break;

                case PlatKind.RaiseAndChange:
                    plat.Speed = PlatSpeed / 2;
                    sec.FloorFlat = MapObject.Level.Sectors[MapObject.Level.Sides[line.Sidenum[0]].Sector].FloorFlat;
                    plat.High = sec.FloorHeight + amount * FixedPoint.FracUnit;
                    plat.Wait = 0;
                    plat.Status = PlatStatus.Up;

                    GameContext.StartSoundAt(GameLevel.SectorSoundOrigins[secnum], SfxId.StnMov);
                    break;

                case PlatKind.DownWaitUpStay:
                    plat.Speed = PlatSpeed * 4;
                    plat.Low = SectorSpecials.FindLowestFloorSurrounding(sec);

                    if (plat.Low > sec.FloorHeight)
                    {
                        plat.Low = sec.FloorHeight;
                    }

                    plat.High = sec.FloorHeight;
                    plat.Wait = 35 * PlatWait;
                    plat.Status = PlatStatus.Down;
                    GameContext.StartSoundAt(GameLevel.SectorSoundOrigins[secnum], SfxId.Pstart);
                    break;

                case PlatKind.BlazeDWUS:
                    plat.Speed = PlatSpeed * 8;
                    plat.Low = SectorSpecials.FindLowestFloorSurrounding(sec);

                    if (plat.Low > sec.FloorHeight)
                    {
                        plat.Low = sec.FloorHeight;
                    }

                    plat.High = sec.FloorHeight;
                    plat.Wait = 35 * PlatWait;
                    plat.Status = PlatStatus.Down;
                    GameContext.StartSoundAt(GameLevel.SectorSoundOrigins[secnum], SfxId.Pstart);
                    break;

                case PlatKind.PerpetualRaise:
                    plat.Speed = PlatSpeed;
                    plat.Low = SectorSpecials.FindLowestFloorSurrounding(sec);

                    if (plat.Low > sec.FloorHeight)
                    {
                        plat.Low = sec.FloorHeight;
                    }

                    plat.High = SectorSpecials.FindHighestFloorSurrounding(sec);

                    if (plat.High < sec.FloorHeight)
                    {
                        plat.High = sec.FloorHeight;
                    }

                    plat.Wait = 35 * PlatWait;
                    plat.Status = (PlatStatus)(MapObject.PRandom() & 1);

                    GameContext.StartSoundAt(GameLevel.SectorSoundOrigins[secnum], SfxId.Pstart);
                    break;
            }

            AddActivePlat(plat);
        }

        return rtn;
    }

    /// <summary>P_ActivateInStasis (p_plats.c:258-271).</summary>
    public static void ActivateInStasis(int tag)
    {
        for (int i = 0; i < SectorSpecials.MaxPlats; i++)
        {
            if (ActivePlats[i] is { } plat
                && plat.Tag == tag
                && plat.Status == PlatStatus.InStasis)
            {
                plat.Status = plat.OldStatus;
            }
        }
    }

    /// <summary>EV_StopPlat (p_plats.c:273-286).</summary>
    public static void StopPlat(Line line)
    {
        for (int j = 0; j < SectorSpecials.MaxPlats; j++)
        {
            if (ActivePlats[j] is { } plat
                && plat.Status != PlatStatus.InStasis
                && plat.Tag == line.Tag)
            {
                plat.OldStatus = plat.Status;
                plat.Status = PlatStatus.InStasis;
            }
        }
    }

    /// <summary>P_AddActivePlat (p_plats.c:288-299).</summary>
    public static void AddActivePlat(PlatThinker plat)
    {
        for (int i = 0; i < SectorSpecials.MaxPlats; i++)
        {
            if (ActivePlats[i] is null)
            {
                ActivePlats[i] = plat;
                return;
            }
        }

        throw new DoomFatalException("P_AddActivePlat: no more plats!");
    }

    /// <summary>P_RemoveActivePlat (p_plats.c:301-314).</summary>
    public static void RemoveActivePlat(PlatThinker plat)
    {
        for (int i = 0; i < SectorSpecials.MaxPlats; i++)
        {
            if (plat == ActivePlats[i])
            {
                GameLevel.SectorSpecialData[plat.SectorIndex] = null;
                Thinker.RemoveThinker(plat);
                ActivePlats[i] = null;

                return;
            }
        }

        throw new DoomFatalException("P_RemoveActivePlat: can't find plat!");
    }
}

