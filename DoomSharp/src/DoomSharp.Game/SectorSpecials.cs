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
//      Port of p_spec.c: texture/flat animation, line tag handling,
//      line and sector triggers, T_MovePlane + P_ChangeSector.
//
//-----------------------------------------------------------------------------

using DoomSharp.Core;
using DoomSharp.Data;
using DoomSharp.Rendering;
using Serilog;
using Serilog.Events;

namespace DoomSharp.Game;

/// <summary>result_e (p_spec.h:602-608).</summary>
public enum MoveResult
{
    Ok = 0,
    Crushed = 1,
    PastDest = 2,
}

/// <summary>anim_t (p_spec.c:60-68).</summary>
public sealed class AnimDef
{
    public bool IsTexture;
    public int PicNum;
    public int BasePic;
    public int NumPics;
    public int Speed;
}

/// <summary>
/// Port of p_spec.c: the P_Find* surrounding-height helpers, T_MovePlane,
/// P_ChangeSector, the line trigger dispatch (P_CrossSpecialLine /
/// P_ShootSpecialLine), P_PlayerInSpecialSector, pic animation
/// (P_InitPicAnims / P_UpdateSpecials) and P_SpawnSpecials.
/// </summary>
public static class SectorSpecials
{
    private static ILogger Log => Serilog.Log.ForContext(typeof(SectorSpecials));

    // ------------------------------------------------------------------
    // Constants (p_spec.h)
    // ------------------------------------------------------------------

    /// <summary>MAX_ADJOINING_SECTORS (p_spec.c:326).</summary>
    public const int MaxAdjoiningSectors = 20;

    /// <summary>FLOORSPEED (p_spec.h:600).</summary>
    public const int FloorSpeed = FixedPoint.FracUnit;

    /// <summary>CEILSPEED (p_spec.h:516).</summary>
    public const int CeilSpeed = FixedPoint.FracUnit;

    /// <summary>CEILWAIT (p_spec.h:517).</summary>
    public const int CeilWait = 150;

    /// <summary>MAXCEILINGS (p_spec.h:518).</summary>
    public const int MaxCeilings = 30;

    /// <summary>MAXPLATS (p_spec.h:306).</summary>
    public const int MaxPlats = 30;

    /// <summary>MAXBUTTONS (p_spec.h:244).</summary>
    public const int MaxButtons = 16;

    /// <summary>BUTTONTIME (p_spec.h:247) — 1 second in tics.</summary>
    public const int ButtonTime = 35;

    /// <summary>MAXANIMS (p_spec.c:83).</summary>
    public const int MaxAnims = 32;

    /// <summary>MAXLINEANIMS (p_spec.c:141).</summary>
    public const int MaxLineAnims = 64;

    /// <summary>GLOWSPEED / STROBEBRIGHT / FASTDARK / SLOWDARK (p_spec.h:176-179).</summary>
    public const int GlowSpeed = 8;
    public const int StrobeBright = 5;
    public const int FastDark = 15;
    public const int SlowDark = 35;

    /// <summary>MO_TELEPORTMAN (p_spec.h:38).</summary>
    public const int MoTeleportMan = 14;

    /// <summary>levelTimer / levelTimeCount (p_spec.c:1080-1081).</summary>
    public static bool LevelTimer;
    public static int LevelTimeCount;

    /// <summary>anims[] / lastanim (p_spec.c:134-135).</summary>
    public static readonly AnimDef[] Anims = new AnimDef[MaxAnims];
    public static int LastAnim;

    /// <summary>linespeciallist[] / numlinespecials (p_spec.c:1234-1235).</summary>
    public static readonly Line?[] LineSpecialList = new Line[MaxLineAnims];
    public static int NumLineSpecials;

    /// <summary>totalsecret (p_spec.c:1305).</summary>
    public static int TotalSecret;

    /// <summary>animdefs[] (p_spec.c:101-132).</summary>
    private static readonly (bool IsTexture, string EndName, string StartName, int Speed)[] AnimDefs =
    [
        (false, "NUKAGE3", "NUKAGE1", 8),
        (false, "FWATER4", "FWATER1", 8),
        (false, "SWATER4", "SWATER1", 8),
        (false, "LAVA4", "LAVA1", 8),
        (false, "BLOOD3", "BLOOD1", 8),

        // DOOM II flat animations.
        (false, "RROCK08", "RROCK05", 8),
        (false, "SLIME04", "SLIME01", 8),
        (false, "SLIME08", "SLIME05", 8),
        (false, "SLIME12", "SLIME09", 8),

        (true, "BLODGR4", "BLODGR1", 8),
        (true, "SLADRIP3", "SLADRIP1", 8),

        (true, "BLODRIP4", "BLODRIP1", 8),
        (true, "FIREWALL", "FIREWALA", 8),
        (true, "GSTFONT3", "GSTFONT1", 8),
        (true, "FIRELAVA", "FIRELAV3", 8),
        (true, "FIREMAG3", "FIREMAG1", 8),
        (true, "FIREBLU2", "FIREBLU1", 8),
        (true, "ROCKRED3", "ROCKRED1", 8),

        (true, "BFALL4", "BFALL1", 8),
        (true, "SFALL4", "SFALL1", 8),
        (true, "WFALL4", "WFALL1", 8),
        (true, "DBRAIN4", "DBRAIN1", 8),
    ];

    /// <summary>The TextureManager used for texture name lookups and animation.</summary>
    public static TextureManager? Textures { get; set; }

    /// <summary>The WAD used for flat name lookups (R_FlatNumForName needs it).</summary>
    public static WadDirectory? Wad { get; set; }

    /// <summary>Clears all specials state (tests / level teardown).</summary>
    public static void Reset()
    {
        LastAnim = 0;
        NumLineSpecials = 0;
        LevelTimer = false;
        LevelTimeCount = 0;
        TotalSecret = 0;
        Array.Clear(Anims);
        Array.Clear(LineSpecialList);
    }

    // ------------------------------------------------------------------
    // P_InitPicAnims (p_spec.c:148-187)
    // ------------------------------------------------------------------

    /// <summary>
    /// P_InitPicAnims: builds the animation table from animdefs[],
    /// skipping entries whose start texture/flat is missing from the WAD.
    /// </summary>
    public static void InitPicAnims()
    {
        if (Textures is null || Wad is null)
        {
            return;
        }

        LastAnim = 0;
        foreach (var (isTexture, endName, startName, speed) in AnimDefs)
        {
            if (isTexture)
            {
                // different episode?
                if (Textures.CheckTextureNumForName(startName) == -1)
                {
                    continue;
                }

                Anims[LastAnim] = new AnimDef
                {
                    IsTexture = true,
                    PicNum = Textures.TextureNumForName(endName),
                    BasePic = Textures.TextureNumForName(startName),
                };
            }
            else
            {
                if (Textures.CheckFlatNumForName(Wad, startName) == -1)
                {
                    continue;
                }

                Anims[LastAnim] = new AnimDef
                {
                    IsTexture = false,
                    PicNum = Textures.FlatNumForName(Wad, endName),
                    BasePic = Textures.FlatNumForName(Wad, startName),
                };
            }

            Anims[LastAnim].NumPics = Anims[LastAnim].PicNum - Anims[LastAnim].BasePic + 1;

            if (Anims[LastAnim].NumPics < 2)
            {
                throw new DoomFatalException(
                    $"P_InitPicAnims: bad cycle from {startName} to {endName}");
            }

            Anims[LastAnim].Speed = speed;
            LastAnim++;
        }

        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("InitPicAnims({Count} animations)", LastAnim);
        }
    }

    // ------------------------------------------------------------------
    // UTILITIES (p_spec.c:196-476)
    // ------------------------------------------------------------------

    /// <summary>getSector (p_spec.c:219-226).</summary>
    public static Sector GetSector(int currentSector, int line, int side)
    {
        var level = MapObject.Level!;
        var ld = level.Lines[GameLevel.SectorLines[currentSector][line]];
        int sideIndex = ld.Sidenum[side];
        return level.Sectors[level.Sides[sideIndex].Sector];
    }

    /// <summary>twoSided (p_spec.c:234-240).</summary>
    public static bool TwoSided(int sector, int line)
    {
        return (MapObject.Level!.Lines[GameLevel.SectorLines[sector][line]].Flags & LineDefFlags.TwoSided) != 0;
    }

    /// <summary>getNextSector (p_spec.c:250-262).</summary>
    public static Sector? GetNextSector(Line line, Sector sec)
    {
        if ((line.Flags & LineDefFlags.TwoSided) == 0)
        {
            return null;
        }

        var level = MapObject.Level!;
        int secIndex = Array.IndexOf(level.Sectors, sec);
        if (line.FrontSector == secIndex)
        {
            return line.BackSector >= 0 ? level.Sectors[line.BackSector] : null;
        }

        return level.Sectors[line.FrontSector];
    }

    /// <summary>P_FindLowestFloorSurrounding (p_spec.c:270-289).</summary>
    public static int FindLowestFloorSurrounding(Sector sec)
    {
        int sectorIndex = Array.IndexOf(MapObject.Level!.Sectors, sec);
        int floor = sec.FloorHeight;

        foreach (int lineIndex in GameLevel.SectorLines[sectorIndex])
        {
            var other = GetNextSector(MapObject.Level.Lines[lineIndex], sec);
            if (other is null)
            {
                continue;
            }

            if (other.FloorHeight < floor)
            {
                floor = other.FloorHeight;
            }
        }

        return floor;
    }

    /// <summary>P_FindHighestFloorSurrounding (p_spec.c:297-316).</summary>
    public static int FindHighestFloorSurrounding(Sector sec)
    {
        int sectorIndex = Array.IndexOf(MapObject.Level!.Sectors, sec);
        int floor = -500 * FixedPoint.FracUnit;

        foreach (int lineIndex in GameLevel.SectorLines[sectorIndex])
        {
            var other = GetNextSector(MapObject.Level.Lines[lineIndex], sec);
            if (other is null)
            {
                continue;
            }

            if (other.FloorHeight > floor)
            {
                floor = other.FloorHeight;
            }
        }

        return floor;
    }

    /// <summary>P_FindNextHighestFloor (p_spec.c:328-375).</summary>
    public static int FindNextHighestFloor(Sector sec, int currentHeight)
    {
        int sectorIndex = Array.IndexOf(MapObject.Level!.Sectors, sec);
        Span<int> heightList = stackalloc int[MaxAdjoiningSectors];
        int h = 0;

        foreach (int lineIndex in GameLevel.SectorLines[sectorIndex])
        {
            var other = GetNextSector(MapObject.Level.Lines[lineIndex], sec);
            if (other is null)
            {
                continue;
            }

            if (other.FloorHeight > currentHeight)
            {
                heightList[h++] = other.FloorHeight;
            }

            // Check for overflow. Exit.
            if (h >= MaxAdjoiningSectors)
            {
                Log.Warning("Sector with more than 20 adjoining sectors");
                break;
            }
        }

        // Find lowest height in list
        if (h == 0)
        {
            return currentHeight;
        }

        int min = heightList[0];
        for (int i = 1; i < h; i++)
        {
            if (heightList[i] < min)
            {
                min = heightList[i];
            }
        }

        return min;
    }

    /// <summary>P_FindLowestCeilingSurrounding (p_spec.c:382-401).</summary>
    public static int FindLowestCeilingSurrounding(Sector sec)
    {
        int sectorIndex = Array.IndexOf(MapObject.Level!.Sectors, sec);
        int height = int.MaxValue;      // MAXINT

        foreach (int lineIndex in GameLevel.SectorLines[sectorIndex])
        {
            var other = GetNextSector(MapObject.Level.Lines[lineIndex], sec);
            if (other is null)
            {
                continue;
            }

            if (other.CeilingHeight < height)
            {
                height = other.CeilingHeight;
            }
        }

        return height;
    }

    /// <summary>P_FindHighestCeilingSurrounding (p_spec.c:407-426).</summary>
    public static int FindHighestCeilingSurrounding(Sector sec)
    {
        int sectorIndex = Array.IndexOf(MapObject.Level!.Sectors, sec);
        int height = 0;

        foreach (int lineIndex in GameLevel.SectorLines[sectorIndex])
        {
            var other = GetNextSector(MapObject.Level.Lines[lineIndex], sec);
            if (other is null)
            {
                continue;
            }

            if (other.CeilingHeight > height)
            {
                height = other.CeilingHeight;
            }
        }

        return height;
    }

    /// <summary>P_FindSectorFromLineTag (p_spec.c:433-445).</summary>
    public static int FindSectorFromLineTag(Line line, int start)
    {
        var level = MapObject.Level!;
        for (int i = start + 1; i < level.Sectors.Length; i++)
        {
            if (level.Sectors[i].Tag == line.Tag)
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>P_FindMinSurroundingLight (p_spec.c:453-476).</summary>
    public static int FindMinSurroundingLight(Sector sector, int max)
    {
        int min = max;
        foreach (int lineIndex in GameLevel.SectorLines[Array.IndexOf(MapObject.Level!.Sectors, sector)])
        {
            var check = GetNextSector(MapObject.Level.Lines[lineIndex], sector);
            if (check is null)
            {
                continue;
            }

            if (check.LightLevel < min)
            {
                min = check.LightLevel;
            }
        }

        return min;
    }

    // ------------------------------------------------------------------
    // T_MovePlane (p_floor.c:48-203)
    // ------------------------------------------------------------------

    /// <summary>
    /// T_MovePlane (p_floor.c:48-203): move a floor or ceiling plane and
    /// check the things in the sector for blocking/crushing.
    /// floorOrCeiling: 0 = floor, 1 = ceiling. direction: -1 down, 1 up.
    /// </summary>
    public static MoveResult MovePlane(Sector sector, int speed, int dest, bool crush, int floorOrCeiling, int direction)
    {
        bool flag;
        int lastpos;

        if (floorOrCeiling == 0)
        {
            // FLOOR
            switch (direction)
            {
                case -1:
                    // DOWN
                    if (sector.FloorHeight - speed < dest)
                    {
                        lastpos = sector.FloorHeight;
                        sector.FloorHeight = dest;
                        flag = ChangeSector(sector, crush);
                        if (flag)
                        {
                            sector.FloorHeight = lastpos;
                            ChangeSector(sector, crush);
                            //return crushed;
                        }

                        return MoveResult.PastDest;
                    }
                    else
                    {
                        lastpos = sector.FloorHeight;
                        sector.FloorHeight -= speed;
                        flag = ChangeSector(sector, crush);
                        if (flag)
                        {
                            sector.FloorHeight = lastpos;
                            ChangeSector(sector, crush);
                            return MoveResult.Crushed;
                        }
                    }

                    break;

                case 1:
                    // UP
                    if (sector.FloorHeight + speed > dest)
                    {
                        lastpos = sector.FloorHeight;
                        sector.FloorHeight = dest;
                        flag = ChangeSector(sector, crush);
                        if (flag)
                        {
                            sector.FloorHeight = lastpos;
                            ChangeSector(sector, crush);
                            //return crushed;
                        }

                        return MoveResult.PastDest;
                    }
                    else
                    {
                        // COULD GET CRUSHED
                        lastpos = sector.FloorHeight;
                        sector.FloorHeight += speed;
                        flag = ChangeSector(sector, crush);
                        if (flag)
                        {
                            if (crush)
                            {
                                return MoveResult.Crushed;
                            }

                            sector.FloorHeight = lastpos;
                            ChangeSector(sector, crush);
                            return MoveResult.Crushed;
                        }
                    }

                    break;
            }
        }
        else
        {
            // CEILING
            switch (direction)
            {
                case -1:
                    // DOWN
                    if (sector.CeilingHeight - speed < dest)
                    {
                        lastpos = sector.CeilingHeight;
                        sector.CeilingHeight = dest;
                        flag = ChangeSector(sector, crush);
                        if (flag)
                        {
                            sector.CeilingHeight = lastpos;
                            ChangeSector(sector, crush);
                            //return crushed;
                        }

                        return MoveResult.PastDest;
                    }
                    else
                    {
                        // COULD GET CRUSHED
                        lastpos = sector.CeilingHeight;
                        sector.CeilingHeight -= speed;
                        flag = ChangeSector(sector, crush);

                        if (flag)
                        {
                            if (crush)
                            {
                                return MoveResult.Crushed;
                            }

                            sector.CeilingHeight = lastpos;
                            ChangeSector(sector, crush);
                            return MoveResult.Crushed;
                        }
                    }

                    break;

                case 1:
                    // UP
                    if (sector.CeilingHeight + speed > dest)
                    {
                        lastpos = sector.CeilingHeight;
                        sector.CeilingHeight = dest;
                        flag = ChangeSector(sector, crush);
                        if (flag)
                        {
                            sector.CeilingHeight = lastpos;
                            ChangeSector(sector, crush);
                            //return crushed;
                        }

                        return MoveResult.PastDest;
                    }
                    else
                    {
                        lastpos = sector.CeilingHeight;
                        sector.CeilingHeight += speed;
                        flag = ChangeSector(sector, crush);
                        // UNUSED
                        // if (flag == true) { ... return crushed; }
                    }

                    break;
            }
        }

        return MoveResult.Ok;
    }

    // ------------------------------------------------------------------
    // P_ChangeSector (p_map.c:1250-1338)
    // ------------------------------------------------------------------

    private static bool _crushChange;
    private static bool _noFit;

    /// <summary>PIT_ChangeSector (p_map.c:1257-1313).</summary>
    private static bool ChangeSectorPit(Mobj thing)
    {
        if (ThingHeightClip(thing))
        {
            // keep checking
            return true;
        }

        // crunch bodies to giblets
        if (thing.Health <= 0)
        {
            MapObject.SetMobjState(thing, PlayerStates.Gibs);

            thing.Flags &= ~MobjFlags.Solid;
            thing.Height = 0;
            thing.Radius = 0;

            // keep checking
            return true;
        }

        // crunch dropped items
        if ((thing.Flags & MobjFlags.Dropped) != 0)
        {
            MapObject.RemoveMobj(thing);

            // keep checking
            return true;
        }

        if ((thing.Flags & MobjFlags.Shootable) == 0)
        {
            // assume it is bloody gibs or something
            return true;
        }

        _noFit = true;

        if (_crushChange && (MapObject.LevelTime & 3) == 0)
        {
            DamageAndPickups.DamageMobj(thing, null, null, 10);

            // spray blood in a random direction
            var mo = MapObject.SpawnMobj(
                thing.X,
                thing.Y,
                thing.Z + thing.Height / 2,
                MobjType.Blood);

            mo.MomX = (MapObject.PRandom() - MapObject.PRandom()) << 12;
            mo.MomY = (MapObject.PRandom() - MapObject.PRandom()) << 12;
        }

        // keep checking (crush other things)
        return true;
    }

    /// <summary>
    /// P_ChangeSector (p_map.c:1320-1338): re-check heights for all things
    /// near the moving sector. Returns true when something doesn't fit.
    /// </summary>
    public static bool ChangeSector(Sector sector, bool crunch)
    {
        _noFit = false;
        _crushChange = crunch;

        int sectorIndex = Array.IndexOf(MapObject.Level!.Sectors, sector);
        var blockBox = GameLevel.SectorBlockBoxes[sectorIndex];

        // re-check heights for all things near the moving sector
        for (int x = blockBox[BBox.Left]; x <= blockBox[BBox.Right]; x++)
        {
            for (int y = blockBox[BBox.Bottom]; y <= blockBox[BBox.Top]; y++)
            {
                MapObject.BlockThingsIterator(x, y, ChangeSectorPit);
            }
        }

        return _noFit;
    }

    /// <summary>
    /// P_ThingHeightClip (p_map.c:530-558): adjusts floorz/ceilingz and
    /// possibly z; returns false when the thing no longer fits.
    /// </summary>
    private static bool ThingHeightClip(Mobj thing)
    {
        bool onfloor = thing.Z == thing.FloorZ;

        MapObject.CheckPosition(thing, thing.X, thing.Y);
        // what about stranding a monster partially off an edge?

        thing.FloorZ = MapObject.TmFloorZValue;
        thing.CeilingZ = MapObject.TmCeilingZValue;

        if (onfloor)
        {
            // walking monsters rise and fall with the floor
            thing.Z = thing.FloorZ;
        }
        else
        {
            // don't adjust a floating monster unless forced to
            if (thing.Z + thing.Height > thing.CeilingZ)
            {
                thing.Z = thing.CeilingZ - thing.Height;
            }
        }

        if (thing.CeilingZ - thing.FloorZ < thing.Height)
        {
            return false;
        }

        return true;
    }

    // ------------------------------------------------------------------
    // EVENTS (p_spec.c:484-1078)
    // ------------------------------------------------------------------

    /// <summary>
    /// P_CrossSpecialLine (p_spec.c:487-950): walk-over line triggers.
    /// W1* triggers (special &lt; 100) clear the line special after firing;
    /// WR* triggers (100+) repeat.
    /// </summary>
    public static void CrossSpecialLine(int lineIndex, int side, Mobj thing)
    {
        var line = MapObject.Level!.Lines[lineIndex];

        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("CrossSpecialLine(special={Special}, tag={Tag}, side={Side})", line.Special, line.Tag, side);
        }

        // Triggers that other things can activate.
        if (thing.Player is null)
        {
            // Things that should NOT trigger specials...
            switch (thing.Type)
            {
                case MobjType.Rocket:
                case MobjType.Plasma:
                case MobjType.Bfg:
                case MobjType.TroopShot:
                case MobjType.HeadShot:
                case MobjType.BruiserShot:
                    return;
            }

            bool ok = line.Special switch
            {
                39 or 97 or 125 or 126 or 4 or 10 or 88 => true,
                _ => false,
            };
            if (!ok)
            {
                return;
            }
        }

        switch (line.Special)
        {
            case 2:   // Open Door
                Doors.DoDoor(line, DoorKind.Open);
                line.Special = 0;
                break;

            case 3:   // Close Door
                Doors.DoDoor(line, DoorKind.Close);
                line.Special = 0;
                break;

            case 4:   // Raise Door
                Doors.DoDoor(line, DoorKind.Normal);
                line.Special = 0;
                break;

            case 5:   // Raise Floor
                Floors.DoFloor(line, FloorKind.RaiseFloor);
                line.Special = 0;
                break;

            case 6:   // Fast Ceiling Crush & Raise
                Ceilings.DoCeiling(line, CeilingKind.FastCrushAndRaise);
                line.Special = 0;
                break;

            case 8:   // Build Stairs
                Floors.BuildStairs(line, StairKind.Build8);
                line.Special = 0;
                break;

            case 10:  // PlatDownWaitUp
                Plats.DoPlat(line, PlatKind.DownWaitUpStay, 0);
                line.Special = 0;
                break;

            case 12:  // Light Turn On - brightest near
                Lights.LightTurnOn(line, 0);
                line.Special = 0;
                break;

            case 13:  // Light Turn On 255
                Lights.LightTurnOn(line, 255);
                line.Special = 0;
                break;

            case 16:  // Close Door 30
                Doors.DoDoor(line, DoorKind.Close30ThenOpen);
                line.Special = 0;
                break;

            case 17:  // Start Light Strobing
                Lights.StartLightStrobing(line);
                line.Special = 0;
                break;

            case 19:  // Lower Floor
                Floors.DoFloor(line, FloorKind.LowerFloor);
                line.Special = 0;
                break;

            case 22:  // Raise floor to nearest height and change texture
                Plats.DoPlat(line, PlatKind.RaiseToNearestAndChange, 0);
                line.Special = 0;
                break;

            case 25:  // Ceiling Crush and Raise
                Ceilings.DoCeiling(line, CeilingKind.CrushAndRaise);
                line.Special = 0;
                break;

            case 30:  // Raise floor to shortest texture height
                Floors.DoFloor(line, FloorKind.RaiseToTexture);
                line.Special = 0;
                break;

            case 35:  // Lights Very Dark
                Lights.LightTurnOn(line, 35);
                line.Special = 0;
                break;

            case 36:  // Lower Floor (TURBO)
                Floors.DoFloor(line, FloorKind.TurboLower);
                line.Special = 0;
                break;

            case 37:  // LowerAndChange
                Floors.DoFloor(line, FloorKind.LowerAndChange);
                line.Special = 0;
                break;

            case 38:  // Lower Floor To Lowest
                Floors.DoFloor(line, FloorKind.LowerFloorToLowest);
                line.Special = 0;
                break;

            case 39:  // TELEPORT!
                Teleport(line, side, thing);
                line.Special = 0;
                break;

            case 40:  // RaiseCeilingLowerFloor
                Ceilings.DoCeiling(line, CeilingKind.RaiseToHighest);
                Floors.DoFloor(line, FloorKind.LowerFloorToLowest);
                line.Special = 0;
                break;

            case 44:  // Ceiling Crush
                Ceilings.DoCeiling(line, CeilingKind.LowerAndCrush);
                line.Special = 0;
                break;

            case 52:  // EXIT!
                LevelSpecials.CallExitLevel();
                break;

            case 53:  // Perpetual Platform Raise
                Plats.DoPlat(line, PlatKind.PerpetualRaise, 0);
                line.Special = 0;
                break;

            case 54:  // Platform Stop
                Plats.StopPlat(line);
                line.Special = 0;
                break;

            case 56:  // Raise Floor Crush
                Floors.DoFloor(line, FloorKind.RaiseFloorCrush);
                line.Special = 0;
                break;

            case 57:  // Ceiling Crush Stop
                Ceilings.CeilingCrushStop(line);
                line.Special = 0;
                break;

            case 58:  // Raise Floor 24
                Floors.DoFloor(line, FloorKind.RaiseFloor24);
                line.Special = 0;
                break;

            case 59:  // Raise Floor 24 And Change
                Floors.DoFloor(line, FloorKind.RaiseFloor24AndChange);
                line.Special = 0;
                break;

            case 104: // Turn lights off in sector(tag)
                Lights.TurnTagLightsOff(line);
                line.Special = 0;
                break;

            case 108: // Blazing Door Raise (faster than TURBO!)
                Doors.DoDoor(line, DoorKind.BlazeRaise);
                line.Special = 0;
                break;

            case 109: // Blazing Door Open (faster than TURBO!)
                Doors.DoDoor(line, DoorKind.BlazeOpen);
                line.Special = 0;
                break;

            case 100: // Build Stairs Turbo 16
                Floors.BuildStairs(line, StairKind.Turbo16);
                line.Special = 0;
                break;

            case 110: // Blazing Door Close (faster than TURBO!)
                Doors.DoDoor(line, DoorKind.BlazeClose);
                line.Special = 0;
                break;

            case 119: // Raise floor to nearest surr. floor
                Floors.DoFloor(line, FloorKind.RaiseFloorToNearest);
                line.Special = 0;
                break;

            case 121: // Blazing PlatDownWaitUpStay
                Plats.DoPlat(line, PlatKind.BlazeDWUS, 0);
                line.Special = 0;
                break;

            case 124: // Secret EXIT
                LevelSpecials.CallSecretExitLevel();
                break;

            case 125: // TELEPORT MonsterONLY
                if (thing.Player is null)
                {
                    Teleport(line, side, thing);
                    line.Special = 0;
                }
                break;

            case 130: // Raise Floor Turbo
                Floors.DoFloor(line, FloorKind.RaiseFloorTurbo);
                line.Special = 0;
                break;

            case 141: // Silent Ceiling Crush & Raise
                Ceilings.DoCeiling(line, CeilingKind.SilentCrushAndRaise);
                line.Special = 0;
                break;

            // RETRIGGERS.  All from here till end.
            case 72:  // Ceiling Crush
                Ceilings.DoCeiling(line, CeilingKind.LowerAndCrush);
                break;

            case 73:  // Ceiling Crush and Raise
                Ceilings.DoCeiling(line, CeilingKind.CrushAndRaise);
                break;

            case 74:  // Ceiling Crush Stop
                Ceilings.CeilingCrushStop(line);
                break;

            case 75:  // Close Door
                Doors.DoDoor(line, DoorKind.Close);
                break;

            case 76:  // Close Door 30
                Doors.DoDoor(line, DoorKind.Close30ThenOpen);
                break;

            case 77:  // Fast Ceiling Crush & Raise
                Ceilings.DoCeiling(line, CeilingKind.FastCrushAndRaise);
                break;

            case 79:  // Lights Very Dark
                Lights.LightTurnOn(line, 35);
                break;

            case 80:  // Light Turn On - brightest near
                Lights.LightTurnOn(line, 0);
                break;

            case 81:  // Light Turn On 255
                Lights.LightTurnOn(line, 255);
                break;

            case 82:  // Lower Floor To Lowest
                Floors.DoFloor(line, FloorKind.LowerFloorToLowest);
                break;

            case 83:  // Lower Floor
                Floors.DoFloor(line, FloorKind.LowerFloor);
                break;

            case 84:  // LowerAndChange
                Floors.DoFloor(line, FloorKind.LowerAndChange);
                break;

            case 86:  // Open Door
                Doors.DoDoor(line, DoorKind.Open);
                break;

            case 87:  // Perpetual Platform Raise
                Plats.DoPlat(line, PlatKind.PerpetualRaise, 0);
                break;

            case 88:  // PlatDownWaitUp
                Plats.DoPlat(line, PlatKind.DownWaitUpStay, 0);
                break;

            case 89:  // Platform Stop
                Plats.StopPlat(line);
                break;

            case 90:  // Raise Door
                Doors.DoDoor(line, DoorKind.Normal);
                break;

            case 91:  // Raise Floor
                Floors.DoFloor(line, FloorKind.RaiseFloor);
                break;

            case 92:  // Raise Floor 24
                Floors.DoFloor(line, FloorKind.RaiseFloor24);
                break;

            case 93:  // Raise Floor 24 And Change
                Floors.DoFloor(line, FloorKind.RaiseFloor24AndChange);
                break;

            case 94:  // Raise Floor Crush
                Floors.DoFloor(line, FloorKind.RaiseFloorCrush);
                break;

            case 95:  // Raise floor to nearest height and change texture
                Plats.DoPlat(line, PlatKind.RaiseToNearestAndChange, 0);
                break;

            case 96:  // Raise floor to shortest texture height
                Floors.DoFloor(line, FloorKind.RaiseToTexture);
                break;

            case 97:  // TELEPORT!
                Teleport(line, side, thing);
                break;

            case 98:  // Lower Floor (TURBO)
                Floors.DoFloor(line, FloorKind.TurboLower);
                break;

            case 105: // Blazing Door Raise (faster than TURBO!)
                Doors.DoDoor(line, DoorKind.BlazeRaise);
                break;

            case 106: // Blazing Door Open (faster than TURBO!)
                Doors.DoDoor(line, DoorKind.BlazeOpen);
                break;

            case 107: // Blazing Door Close (faster than TURBO!)
                Doors.DoDoor(line, DoorKind.BlazeClose);
                break;

            case 120: // Blazing PlatDownWaitUpStay
                Plats.DoPlat(line, PlatKind.BlazeDWUS, 0);
                break;

            case 126: // TELEPORT MonsterONLY
                if (thing.Player is null)
                {
                    Teleport(line, side, thing);
                }
                break;

            case 128: // Raise To Nearest Floor
                Floors.DoFloor(line, FloorKind.RaiseFloorToNearest);
                break;

            case 129: // Raise Floor Turbo
                Floors.DoFloor(line, FloorKind.RaiseFloorTurbo);
                break;

            default:
                break;
        }
    }

    /// <summary>
    /// P_ShootSpecialLine (p_spec.c:954-1000): impact specials — called
    /// when a thing shoots a special line.
    /// </summary>
    public static void ShootSpecialLine(Mobj thing, Line line)
    {
        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("ShootSpecialLine(special={Special})", line.Special);
        }

        // Impacts that other things can activate.
        if (thing.Player is null)
        {
            if (line.Special != 46)
            {
                return;
            }
        }

        switch (line.Special)
        {
            case 24:  // RAISE FLOOR
                Floors.DoFloor(line, FloorKind.RaiseFloor);
                Switches.ChangeSwitchTexture(line, false);
                break;

            case 46:  // OPEN DOOR
                Doors.DoDoor(line, DoorKind.Open);
                Switches.ChangeSwitchTexture(line, true);
                break;

            case 47:  // RAISE FLOOR NEAR AND CHANGE
                Plats.DoPlat(line, PlatKind.RaiseToNearestAndChange, 0);
                Switches.ChangeSwitchTexture(line, false);
                break;
        }
    }

    /// <summary>
    /// P_PlayerInSpecialSector (p_spec.c:1009-1071): called every tic that
    /// the player origin is in a special sector.
    /// </summary>
    public static void PlayerInSpecialSector(Player player)
    {
        var sector = MapObject.Level!.Sectors[player.Mo!.SectorIndex];

        // Falling, not all the way down yet?
        if (player.Mo.Z != sector.FloorHeight)
        {
            return;
        }

        // Has hit ground.
        switch (sector.Special)
        {
            case 5:
                // HELLSLIME DAMAGE
                if (player.Powers[WeaponTables.PwIronFeet] == 0 && (MapObject.LevelTime & 0x1f) == 0)
                {
                    DamageAndPickups.DamageMobj(player.Mo, null, null, 10);
                }
                break;

            case 7:
                // NUKAGE DAMAGE
                if (player.Powers[WeaponTables.PwIronFeet] == 0 && (MapObject.LevelTime & 0x1f) == 0)
                {
                    DamageAndPickups.DamageMobj(player.Mo, null, null, 5);
                }
                break;

            case 16:
            case 4:
                // SUPER HELLSLIME DAMAGE / STROBE HURT
                if (player.Powers[WeaponTables.PwIronFeet] == 0 || MapObject.PRandom() < 5)
                {
                    if ((MapObject.LevelTime & 0x1f) == 0)
                    {
                        DamageAndPickups.DamageMobj(player.Mo, null, null, 20);
                    }
                }
                break;

            case 9:
                // SECRET SECTOR
                player.SecretCount++;
                sector.Special = 0;
                break;

            case 11:
                // EXIT SUPER DAMAGE! (for E1M8 finale)
                player.Cheats &= ~PlayerCheats.GodMode;

                if ((MapObject.LevelTime & 0x1f) == 0)
                {
                    DamageAndPickups.DamageMobj(player.Mo, null, null, 20);
                }

                if (player.Health <= 10)
                {
                    LevelSpecials.CallExitLevel();
                }
                break;

            default:
                throw new DoomFatalException(
                    $"P_PlayerInSpecialSector: unknown special {sector.Special}");
        }
    }

    // ------------------------------------------------------------------
    // EV_Teleport (p_telept.c:47-131)
    // ------------------------------------------------------------------

    /// <summary>
    /// EV_Teleport (p_telept.c:47-131): teleport a thing to the
    /// teleport destination in the sector with the line's tag.
    /// </summary>
    public static bool Teleport(Line line, int side, Mobj thing)
    {
        // don't teleport missiles
        if ((thing.Flags & MobjFlags.Missile) != 0)
        {
            return false;
        }

        // Don't teleport if hit back of line,
        //  so you can get out of teleporter.
        if (side == 1)
        {
            return false;
        }

        int tag = line.Tag;
        for (int i = 0; i < MapObject.Level!.Sectors.Length; i++)
        {
            if (MapObject.Level.Sectors[i].Tag == tag)
            {
                for (var thinker = MapObject.ThinkerCap.Next!; thinker != MapObject.ThinkerCap; thinker = thinker.Next!)
                {
                    // not a mobj
                    if (thinker is not Mobj m)
                    {
                        continue;
                    }

                    // not a teleportman
                    if (m.Type != MobjType.TeleportMan)
                    {
                        continue;
                    }

                    // wrong sector
                    if (m.SectorIndex != i)
                    {
                        continue;
                    }

                    int oldX = thing.X;
                    int oldY = thing.Y;
                    int oldZ = thing.Z;

                    if (!MapObject.TeleportMove(thing, m.X, m.Y))
                    {
                        return false;
                    }

                    thing.Z = thing.FloorZ;
                    if (thing.Player is not null)
                    {
                        thing.Player.ViewZ = thing.Z + thing.Player.ViewHeight;
                    }

                    // spawn teleport fog at source and destination
                    var fog = MapObject.SpawnMobj(oldX, oldY, oldZ, MobjType.TFog);
                    GameContext.StartSoundAt(
                        new DoomSharp.Platform.SoundOrigin(fog.X, fog.Y, 0u),
                        DoomSharp.Platform.SfxId.Telept);
                    int an = (int)((uint)m.Angle >> AngleTables.AngleToFineShift);
                    fog = MapObject.SpawnMobj(
                        m.X + 20 * AngleTables.FineCosine[an],
                        m.Y + 20 * AngleTables.FineSine[an],
                        thing.Z, MobjType.TFog);

                    // emit sound, where?
                    GameContext.StartSoundAt(
                        new DoomSharp.Platform.SoundOrigin(fog.X, fog.Y, 0u),
                        DoomSharp.Platform.SfxId.Telept);

                    // don't move for a bit
                    if (thing.Player is not null)
                    {
                        thing.ReactionTime = 18;
                    }

                    thing.Angle = m.Angle;
                    thing.MomX = thing.MomY = thing.MomZ = 0;
                    return true;
                }
            }
        }
        return false;
    }

    // ------------------------------------------------------------------
    // P_UpdateSpecials (p_spec.c:1083-1156)
    // ------------------------------------------------------------------

    /// <summary>
    /// P_UpdateSpecials (p_spec.c:1083-1156): animate planes, scroll
    /// walls, run the button revert timers.
    /// </summary>
    public static void UpdateSpecials()
    {
        // LEVEL TIMER
        if (LevelTimer)
        {
            LevelTimeCount--;
            if (LevelTimeCount == 0)
            {
                LevelSpecials.CallExitLevel();
            }
        }

        // ANIMATE FLATS AND TEXTURES GLOBALLY
        for (int a = 0; a < LastAnim; a++)
        {
            var anim = Anims[a];
            for (int i = anim.BasePic; i < anim.BasePic + anim.NumPics; i++)
            {
                int pic = anim.BasePic + ((MapObject.LevelTime / anim.Speed + i) % anim.NumPics);
                if (anim.IsTexture)
                {
                    Textures!.TextureTranslation[i] = pic;
                }
                else
                {
                    Textures!.FlatTranslation[i] = pic;
                }
            }
        }

        // ANIMATE LINE SPECIALS
        for (int i = 0; i < NumLineSpecials; i++)
        {
            var line = LineSpecialList[i]!;
            switch (line.Special)
            {
                case 48:
                    // EFFECT FIRSTCOL SCROLL +
                    MapObject.Level!.Sides[line.Sidenum[0]].TextureOffset += FixedPoint.FracUnit;
                    break;
            }
        }

        // DO BUTTONS
        Switches.UpdateButtons();
    }

    /// <summary>
    /// EV_DoDonut (p_spec.c:1163-1221): special stuff that can not be
    /// categorized — the donut (rising slime + lowering hole).
    /// </summary>
    public static int DoDonut(Line line)
    {
        int secnum = -1;
        int rtn = 0;
        while ((secnum = FindSectorFromLineTag(line, secnum)) >= 0)
        {
            var s1 = MapObject.Level!.Sectors[secnum];

            // ALREADY MOVING?  IF SO, KEEP GOING...
            if (GameLevel.SectorSpecialData[secnum] is not null)
            {
                continue;
            }

            rtn = 1;
            var s2 = GetNextSector(MapObject.Level.Lines[GameLevel.SectorLines[secnum][0]], s1)!;
            int s2Index = Array.IndexOf(MapObject.Level.Sectors, s2);
            for (int i = 0; i < GameLevel.SectorLines[s2Index].Length; i++)
            {
                var ld = MapObject.Level.Lines[GameLevel.SectorLines[s2Index][i]];
                if ((ld.Flags & LineDefFlags.TwoSided) == 0 ||
                    ld.BackSector == secnum)
                {
                    continue;
                }

                var s3 = MapObject.Level.Sectors[ld.BackSector];

                // Spawn rising slime
                var floor = new FloorMoveThinker();
                Thinker.AddThinker(MapObject.ThinkerCap, floor);
                GameLevel.SectorSpecialData[s2Index] = floor;
                floor.SectorIndex = s2Index;
                floor.Type = FloorKind.DonutRaise;
                floor.Speed = FloorSpeed / 2;
                floor.FloorDestHeight = s3.FloorHeight;
                floor.Texture = s3.FloorFlat;
                floor.SectorSpecial = 0;
                floor.Direction = 1;

                // Spawn lowering donut-hole
                var hole = new FloorMoveThinker();
                Thinker.AddThinker(MapObject.ThinkerCap, hole);
                GameLevel.SectorSpecialData[secnum] = hole;
                hole.SectorIndex = secnum;
                hole.Type = FloorKind.LowerFloor;
                hole.Speed = FloorSpeed / 2;
                hole.FloorDestHeight = s3.FloorHeight;
                break;
            }
        }

        return rtn;
    }

    // ------------------------------------------------------------------
    // P_SpawnSpecials (p_spec.c:1239-1362)
    // ------------------------------------------------------------------

    /// <summary>
    /// P_SpawnSpecials (p_spec.c:1239-1362): after the map has been
    /// loaded, scan for specials that spawn thinkers.
    /// </summary>
    public static void SpawnSpecials()
    {
        // Init special SECTORs.
        for (int i = 0; i < MapObject.Level!.Sectors.Length; i++)
        {
            var sector = MapObject.Level.Sectors[i];
            if (sector.Special == 0)
            {
                continue;
            }

            switch (sector.Special)
            {
                case 1:
                    // FLICKERING LIGHTS
                    Lights.SpawnLightFlash(sector);
                    break;

                case 2:
                    // STROBE FAST
                    Lights.SpawnStrobeFlash(sector, FastDark, false);
                    break;

                case 3:
                    // STROBE SLOW
                    Lights.SpawnStrobeFlash(sector, SlowDark, false);
                    break;

                case 4:
                    // STROBE FAST/DEATH SLIME
                    Lights.SpawnStrobeFlash(sector, FastDark, false);
                    sector.Special = 4;
                    break;

                case 8:
                    // GLOWING LIGHT
                    Lights.SpawnGlowingLight(sector);
                    break;

                case 9:
                    // SECRET SECTOR
                    TotalSecret++;
                    break;

                case 10:
                    // DOOR CLOSE IN 30 SECONDS
                    Doors.SpawnDoorCloseIn30(sector);
                    break;

                case 12:
                    // SYNC STROBE SLOW
                    Lights.SpawnStrobeFlash(sector, SlowDark, true);
                    break;

                case 13:
                    // SYNC STROBE FAST
                    Lights.SpawnStrobeFlash(sector, FastDark, true);
                    break;

                case 14:
                    // DOOR RAISE IN 5 MINUTES
                    Doors.SpawnDoorRaiseIn5Mins(sector, i);
                    break;

                case 17:
                    Lights.SpawnFireFlicker(sector);
                    break;
            }
        }

        // Init line EFFECTs
        NumLineSpecials = 0;
        for (int i = 0; i < MapObject.Level.Lines.Length; i++)
        {
            switch (MapObject.Level.Lines[i].Special)
            {
                case 48:
                    // EFFECT FIRSTCOL SCROLL+
                    LineSpecialList[NumLineSpecials++] = MapObject.Level.Lines[i];
                    break;
            }
        }

        // Init other misc stuff
        Ceilings.ResetActiveCeilings();
        Plats.ResetActivePlats();
        Switches.ResetButtons();
    }
}


