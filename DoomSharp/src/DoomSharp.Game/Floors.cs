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
//      Port of p_floor.c: floor animation to straight up/down, stairs,
//      and donut movers.
//
//-----------------------------------------------------------------------------

using DoomSharp.Core;
using DoomSharp.Data;
using DoomSharp.Platform;
using Serilog;
using Serilog.Events;

namespace DoomSharp.Game;

/// <summary>floor_e (p_spec.h:522-545).</summary>
public enum FloorKind
{
    LowerFloor,
    LowerFloorToLowest,
    TurboLower,
    RaiseFloorCrush,
    RaiseFloor,
    RaiseFloorTurbo,
    RaiseFloorToNearest,
    RaiseFloor24,
    RaiseFloor512,
    RaiseFloor24AndChange,
    RaiseToTexture,
    LowerAndChange,
    DonutRaise,
}

/// <summary>stair_e (p_spec.h:273-276).</summary>
public enum StairKind
{
    Build8,
    Turbo16,
}

/// <summary>
/// floormove_t (p_spec.h:611-621) — the floor mover thinker.
/// </summary>
public sealed class FloorMoveThinker : Thinker
{
    public int SectorIndex;
    public FloorKind Type;
    public bool Crush;
    public int Direction;
    public int SectorSpecial;
    public int Texture;
    public int FloorDestHeight;
    public int Speed;

    /// <summary>T_MoveFloor (p_floor.c:209-254).</summary>
    public override void Think()
    {
        Floors.MoveFloorThink(this);
    }
}

/// <summary>
/// Port of p_floor.c: T_MoveFloor, EV_DoFloor, EV_BuildStairs.
/// </summary>
public static class Floors
{
    private static ILogger Log => Serilog.Log.ForContext(typeof(Floors));

    /// <summary>T_MoveFloor (p_floor.c:209-254): move a floor to its destination (up or down).</summary>
    public static void MoveFloorThink(FloorMoveThinker floor)
    {
        var res = SectorSpecials.MovePlane(
            MapObject.Level!.Sectors[floor.SectorIndex],
            floor.Speed,
            floor.FloorDestHeight,
            floor.Crush, 0, floor.Direction);

        if ((MapObject.LevelTime & 7) == 0)
        {
            GameContext.StartSoundAt(GameLevel.SectorSoundOrigins[floor.SectorIndex], SfxId.StnMov);
        }

        if (res == MoveResult.PastDest)
        {
            GameLevel.SectorSpecialData[floor.SectorIndex] = null;

            if (floor.Direction == 1)
            {
                switch (floor.Type)
                {
                    case FloorKind.DonutRaise:
                        MapObject.Level.Sectors[floor.SectorIndex].Special = (short)floor.SectorSpecial;
                        MapObject.Level.Sectors[floor.SectorIndex].FloorFlat = floor.Texture;
                        break;
                }
            }
            else if (floor.Direction == -1)
            {
                switch (floor.Type)
                {
                    case FloorKind.LowerAndChange:
                        MapObject.Level.Sectors[floor.SectorIndex].Special = (short)floor.SectorSpecial;
                        MapObject.Level.Sectors[floor.SectorIndex].FloorFlat = floor.Texture;
                        break;
                }
            }

            Thinker.RemoveThinker(floor);

            GameContext.StartSoundAt(GameLevel.SectorSoundOrigins[floor.SectorIndex], SfxId.Pstop);
        }
    }

    /// <summary>
    /// EV_DoFloor (p_floor.c:259-444): handle floor types.
    /// </summary>
    public static int DoFloor(Line line, FloorKind floortype)
    {
        int secnum = -1;
        int rtn = 0;

        while ((secnum = SectorSpecials.FindSectorFromLineTag(line, secnum)) >= 0)
        {
            var sec = MapObject.Level!.Sectors[secnum];

            // ALREADY MOVING?  IF SO, KEEP GOING...
            if (GameLevel.SectorSpecialData[secnum] is not null)
            {
                continue;
            }

            // new floor thinker
            rtn = 1;
            var floor = new FloorMoveThinker();
            Thinker.AddThinker(MapObject.ThinkerCap, floor);
            GameLevel.SectorSpecialData[secnum] = floor;
            floor.Type = floortype;
            floor.Crush = false;
            floor.SectorIndex = secnum;

            switch (floortype)
            {
                case FloorKind.LowerFloor:
                    floor.Direction = -1;
                    floor.Speed = SectorSpecials.FloorSpeed;
                    floor.FloorDestHeight = SectorSpecials.FindHighestFloorSurrounding(sec);
                    break;

                case FloorKind.LowerFloorToLowest:
                    floor.Direction = -1;
                    floor.Speed = SectorSpecials.FloorSpeed;
                    floor.FloorDestHeight = SectorSpecials.FindLowestFloorSurrounding(sec);
                    break;

                case FloorKind.TurboLower:
                    floor.Direction = -1;
                    floor.Speed = SectorSpecials.FloorSpeed * 4;
                    floor.FloorDestHeight = SectorSpecials.FindHighestFloorSurrounding(sec);
                    if (floor.FloorDestHeight != sec.FloorHeight)
                    {
                        floor.FloorDestHeight += 8 * FixedPoint.FracUnit;
                    }
                    break;

                case FloorKind.RaiseFloorCrush:
                    floor.Crush = true;
                    goto case FloorKind.RaiseFloor;

                case FloorKind.RaiseFloor:
                    floor.Direction = 1;
                    floor.Speed = SectorSpecials.FloorSpeed;
                    floor.FloorDestHeight = SectorSpecials.FindLowestCeilingSurrounding(sec);
                    if (floor.FloorDestHeight > sec.CeilingHeight)
                    {
                        floor.FloorDestHeight = sec.CeilingHeight;
                    }
                    floor.FloorDestHeight -= (8 * FixedPoint.FracUnit) * (floortype == FloorKind.RaiseFloorCrush ? 1 : 0);
                    break;

                case FloorKind.RaiseFloorTurbo:
                    floor.Direction = 1;
                    floor.Speed = SectorSpecials.FloorSpeed * 4;
                    floor.FloorDestHeight = SectorSpecials.FindNextHighestFloor(sec, sec.FloorHeight);
                    break;

                case FloorKind.RaiseFloorToNearest:
                    floor.Direction = 1;
                    floor.Speed = SectorSpecials.FloorSpeed;
                    floor.FloorDestHeight = SectorSpecials.FindNextHighestFloor(sec, sec.FloorHeight);
                    break;

                case FloorKind.RaiseFloor24:
                    floor.Direction = 1;
                    floor.Speed = SectorSpecials.FloorSpeed;
                    floor.FloorDestHeight = sec.FloorHeight + 24 * FixedPoint.FracUnit;
                    break;

                case FloorKind.RaiseFloor512:
                    floor.Direction = 1;
                    floor.Speed = SectorSpecials.FloorSpeed;
                    floor.FloorDestHeight = sec.FloorHeight + 512 * FixedPoint.FracUnit;
                    break;

                case FloorKind.RaiseFloor24AndChange:
                    floor.Direction = 1;
                    floor.Speed = SectorSpecials.FloorSpeed;
                    floor.FloorDestHeight = sec.FloorHeight + 24 * FixedPoint.FracUnit;
                    sec.FloorFlat = MapObject.Level.Sectors[MapObject.Level.Sides[line.Sidenum[0]].Sector].FloorFlat;
                    sec.Special = MapObject.Level.Sectors[MapObject.Level.Sides[line.Sidenum[0]].Sector].Special;
                    break;

                case FloorKind.RaiseToTexture:
                {
                    int minSize = int.MaxValue;

                    floor.Direction = 1;
                    floor.Speed = SectorSpecials.FloorSpeed;
                    for (int i = 0; i < GameLevel.SectorLines[secnum].Length; i++)
                    {
                        if (SectorSpecials.TwoSided(secnum, i))
                        {
                            var side0 = GetSide(secnum, i, 0);
                            if (side0.BottomTextureIndex >= 0
                                && SectorSpecials.Textures!.TextureHeight[side0.BottomTextureIndex] < minSize)
                            {
                                minSize = SectorSpecials.Textures.TextureHeight[side0.BottomTextureIndex];
                            }

                            var side1 = GetSide(secnum, i, 1);
                            if (side1.BottomTextureIndex >= 0
                                && SectorSpecials.Textures!.TextureHeight[side1.BottomTextureIndex] < minSize)
                            {
                                minSize = SectorSpecials.Textures.TextureHeight[side1.BottomTextureIndex];
                            }
                        }
                    }
                    floor.FloorDestHeight = sec.FloorHeight + minSize;
                }
                break;

                case FloorKind.LowerAndChange:
                    floor.Direction = -1;
                    floor.Speed = SectorSpecials.FloorSpeed;
                    floor.FloorDestHeight = SectorSpecials.FindLowestFloorSurrounding(sec);
                    floor.Texture = sec.FloorFlat;

                    for (int i = 0; i < GameLevel.SectorLines[secnum].Length; i++)
                    {
                        if (SectorSpecials.TwoSided(secnum, i))
                        {
                            if (MapObject.Level.Sides[MapObject.Level.Lines[GameLevel.SectorLines[secnum][i]].Sidenum[0]].Sector == secnum)
                            {
                                var other = SectorSpecials.GetSector(secnum, i, 1);
                                if (other.FloorHeight == floor.FloorDestHeight)
                                {
                                    floor.Texture = other.FloorFlat;
                                    floor.SectorSpecial = other.Special;
                                    break;
                                }
                            }
                            else
                            {
                                var other = SectorSpecials.GetSector(secnum, i, 0);
                                if (other.FloorHeight == floor.FloorDestHeight)
                                {
                                    floor.Texture = other.FloorFlat;
                                    floor.SectorSpecial = other.Special;
                                    break;
                                }
                            }
                        }
                    }
                    break;
            }
        }

        return rtn;
    }

    /// <summary>getSide (p_spec.c:203-210).</summary>
    private static Side GetSide(int currentSector, int line, int side)
    {
        var level = MapObject.Level!;
        var ld = level.Lines[GameLevel.SectorLines[currentSector][line]];
        return level.Sides[ld.Sidenum[side]];
    }

    /// <summary>
    /// EV_BuildStairs (p_floor.c:452-554): build a staircase!
    /// </summary>
    public static int BuildStairs(Line line, StairKind type)
    {
        int secnum = -1;
        int rtn = 0;

        while ((secnum = SectorSpecials.FindSectorFromLineTag(line, secnum)) >= 0)
        {
            var sec = MapObject.Level!.Sectors[secnum];

            // ALREADY MOVING?  IF SO, KEEP GOING...
            if (GameLevel.SectorSpecialData[secnum] is not null)
            {
                continue;
            }

            // new floor thinker
            rtn = 1;
            var floor = new FloorMoveThinker();
            Thinker.AddThinker(MapObject.ThinkerCap, floor);
            GameLevel.SectorSpecialData[secnum] = floor;
            floor.Direction = 1;
            floor.SectorIndex = secnum;

            int speed = 0;
            int stairSize = 0;
            switch (type)
            {
                case StairKind.Build8:
                    speed = SectorSpecials.FloorSpeed / 4;
                    stairSize = 8 * FixedPoint.FracUnit;
                    break;
                case StairKind.Turbo16:
                    speed = SectorSpecials.FloorSpeed * 4;
                    stairSize = 16 * FixedPoint.FracUnit;
                    break;
            }
            floor.Speed = speed;
            int height = sec.FloorHeight + stairSize;
            floor.FloorDestHeight = height;

            int texture = sec.FloorFlat;

            // Find next sector to raise
            // 1. Find 2-sided line with same sector side[0]
            // 2. Other side is the next sector to raise
            bool ok;
            do
            {
                ok = false;
                for (int i = 0; i < GameLevel.SectorLines[secnum].Length; i++)
                {
                    var ld = MapObject.Level.Lines[GameLevel.SectorLines[secnum][i]];
                    if ((ld.Flags & LineDefFlags.TwoSided) == 0)
                    {
                        continue;
                    }

                    int tsecNum = ld.FrontSector;
                    if (secnum != tsecNum)
                    {
                        continue;
                    }

                    tsecNum = ld.BackSector;
                    var tsec = MapObject.Level.Sectors[tsecNum];

                    if (tsec.FloorFlat != texture)
                    {
                        continue;
                    }

                    height += stairSize;

                    if (GameLevel.SectorSpecialData[tsecNum] is not null)
                    {
                        continue;
                    }

                    sec = tsec;
                    secnum = tsecNum;
                    floor = new FloorMoveThinker();

                    Thinker.AddThinker(MapObject.ThinkerCap, floor);

                    GameLevel.SectorSpecialData[secnum] = floor;
                    floor.Direction = 1;
                    floor.SectorIndex = secnum;
                    floor.Speed = speed;
                    floor.FloorDestHeight = height;
                    ok = true;
                    break;
                }
            }
            while (ok);
        }

        return rtn;
    }
}

