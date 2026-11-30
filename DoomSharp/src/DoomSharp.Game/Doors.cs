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
//      Port of p_doors.c: door animation code (opening/closing).
//
//-----------------------------------------------------------------------------

using DoomSharp.Core;
using DoomSharp.Data;
using DoomSharp.Platform;
using Serilog;
using Serilog.Events;

namespace DoomSharp.Game;

/// <summary>
/// vldoor_t (p_doors.c:601-614) — the vertical door thinker.
/// </summary>
public sealed class VerticalDoorThinker : Thinker
{
    public int SectorIndex;
    public DoorKind Type;
    public int TopHeight;
    public int Speed;
    public int Direction;       // 1 = up, 0 = waiting, -1 = down, 2 = initial wait
    public int TopWait;         // tics to wait at the top
    public int TopCountdown;    // when it is 0, the door opens

    /// <summary>T_VerticalDoor (p_doors.c:63-198).</summary>
    public override void Think()
    {
        Doors.VerticalDoorThink(this);
    }
}

/// <summary>
/// Port of p_doors.c: T_VerticalDoor, EV_DoDoor, EV_DoLockedDoor,
/// EV_VerticalDoor, P_SpawnDoorCloseIn30, P_SpawnDoorRaiseIn5Mins.
/// </summary>
public static class Doors
{
    private static ILogger Log => Serilog.Log.ForContext(typeof(Doors));

    /// <summary>VDOORSPEED (p_doors.c:562).</summary>
    public const int DoorSpeed = FixedPoint.FracUnit * 2;

    /// <summary>VDOORWAIT (p_doors.c:563).</summary>
    public const int DoorWait = 150;

    /// <summary>T_VerticalDoor (p_doors.c:63-198).</summary>
    public static void VerticalDoorThink(VerticalDoorThinker door)
    {
        switch (door.Direction)
        {
            case 0:
                // WAITING
                if (--door.TopCountdown == 0)
                {
                    switch (door.Type)
                    {
                        case DoorKind.BlazeRaise:
                            door.Direction = -1; // time to go back down
                            GameContext.StartSoundAt(GameLevel.SectorSoundOrigins[door.SectorIndex], SfxId.Bdcls);
                            break;

                        case DoorKind.Normal:
                            door.Direction = -1; // time to go back down
                            GameContext.StartSoundAt(GameLevel.SectorSoundOrigins[door.SectorIndex], SfxId.Dorcls);
                            break;

                        case DoorKind.Close30ThenOpen:
                            door.Direction = 1;
                            GameContext.StartSoundAt(GameLevel.SectorSoundOrigins[door.SectorIndex], SfxId.Doropn);
                            break;
                    }
                }
                break;

            case 2:
                // INITIAL WAIT
                if (--door.TopCountdown == 0)
                {
                    switch (door.Type)
                    {
                        case DoorKind.RaiseIn5Mins:
                            door.Direction = 1;
                            door.Type = DoorKind.Normal;
                            GameContext.StartSoundAt(GameLevel.SectorSoundOrigins[door.SectorIndex], SfxId.Doropn);
                            break;
                    }
                }
                break;

            case -1:
                // DOWN
                var res = SectorSpecials.MovePlane(
                    MapObject.Level!.Sectors[door.SectorIndex],
                    door.Speed,
                    MapObject.Level.Sectors[door.SectorIndex].FloorHeight,
                    false, 1, door.Direction);

                if (res == MoveResult.PastDest)
                {
                    switch (door.Type)
                    {
                        case DoorKind.BlazeRaise:
                        case DoorKind.BlazeClose:
                            GameLevel.SectorSpecialData[door.SectorIndex] = null;
                            Thinker.RemoveThinker(door);   // unlink and free
                            GameContext.StartSoundAt(GameLevel.SectorSoundOrigins[door.SectorIndex], SfxId.Bdcls);
                            break;

                        case DoorKind.Normal:
                        case DoorKind.Close:
                            GameLevel.SectorSpecialData[door.SectorIndex] = null;
                            Thinker.RemoveThinker(door);   // unlink and free
                            break;

                        case DoorKind.Close30ThenOpen:
                            door.Direction = 0;
                            door.TopCountdown = 35 * 30;
                            break;
                    }
                }
                else if (res == MoveResult.Crushed)
                {
                    switch (door.Type)
                    {
                        case DoorKind.BlazeClose:
                        case DoorKind.Close:       // DO NOT GO BACK UP!
                            break;

                        default:
                            door.Direction = 1;
                            GameContext.StartSoundAt(GameLevel.SectorSoundOrigins[door.SectorIndex], SfxId.Doropn);
                            break;
                    }
                }
                break;

            case 1:
                // UP
                var resUp = SectorSpecials.MovePlane(
                    MapObject.Level!.Sectors[door.SectorIndex],
                    door.Speed,
                    door.TopHeight,
                    false, 1, door.Direction);

                if (resUp == MoveResult.PastDest)
                {
                    switch (door.Type)
                    {
                        case DoorKind.BlazeRaise:
                        case DoorKind.Normal:
                            door.Direction = 0; // wait at top
                            door.TopCountdown = door.TopWait;
                            break;

                        case DoorKind.Close30ThenOpen:
                        case DoorKind.BlazeOpen:
                        case DoorKind.Open:
                            GameLevel.SectorSpecialData[door.SectorIndex] = null;
                            Thinker.RemoveThinker(door);   // unlink and free
                            break;
                    }
                }
                break;
        }
    }

    // ------------------------------------------------------------------
    // EV_DoLockedDoor (p_doors.c:206-260)
    // ------------------------------------------------------------------

    /// <summary>EV_DoLockedDoor (p_doors.c:206-260): move a locked door up/down.</summary>
    public static int DoLockedDoor(Line line, DoorKind type, Mobj thing)
    {
        var p = thing.Player;

        if (p is null)
        {
            return 0;
        }

        switch (line.Special)
        {
            case 99:    // Blue Lock
            case 133:
                if (!p.Cards[WeaponTables.ItBlueCard] && !p.Cards[WeaponTables.ItBlueSkull])
                {
                    p.Message = PdStrings.BlueO;
                    GameContext.StartSoundAt(null, SfxId.Oof);
                    return 0;
                }
                break;

            case 134:   // Red Lock
            case 135:
                if (!p.Cards[WeaponTables.ItRedCard] && !p.Cards[WeaponTables.ItRedSkull])
                {
                    p.Message = PdStrings.RedO;
                    GameContext.StartSoundAt(null, SfxId.Oof);
                    return 0;
                }
                break;

            case 136:   // Yellow Lock
            case 137:
                if (!p.Cards[WeaponTables.ItYellowCard] && !p.Cards[WeaponTables.ItYellowSkull])
                {
                    p.Message = PdStrings.YellowO;
                    GameContext.StartSoundAt(null, SfxId.Oof);
                    return 0;
                }
                break;
        }

        return DoDoor(line, type);
    }

    /// <summary>PD_* messages (dstrings.h:396-410).</summary>
    public static class PdStrings
    {
        public const string BlueK = "PD_BLUEK";
        public const string YellowK = "PD_YELLOWK";
        public const string RedK = "PD_REDK";
        public const string BlueO = "PD_BLUEO";
        public const string RedO = "PD_REDO";
        public const string YellowO = "PD_YELLOWO";
    }

    /// <summary>
    /// EV_DoDoor (p_doors.c:263-347): move all doors with the line's tag.
    /// </summary>
    public static int DoDoor(Line line, DoorKind type)
    {
        int secnum = -1;
        int rtn = 0;

        while ((secnum = SectorSpecials.FindSectorFromLineTag(line, secnum)) >= 0)
        {
            int secIndex = secnum;
            var sec = MapObject.Level!.Sectors[secnum];
            if (GameLevel.SectorSpecialData[secnum] is not null)
            {
                continue;
            }

            // new door thinker
            rtn = 1;
            var door = new VerticalDoorThinker();
            Thinker.AddThinker(MapObject.ThinkerCap, door);
            GameLevel.SectorSpecialData[secnum] = door;
            door.SectorIndex = secnum;
            door.Type = type;
            door.TopWait = DoorWait;
            door.Speed = DoorSpeed;

            switch (type)
            {
                case DoorKind.BlazeClose:
                    door.TopHeight = SectorSpecials.FindLowestCeilingSurrounding(sec);
                    door.TopHeight -= 4 * FixedPoint.FracUnit;
                    door.Direction = -1;
                    door.Speed = DoorSpeed * 4;
                    GameContext.StartSoundAt(GameLevel.SectorSoundOrigins[secIndex], SfxId.Bdcls);
                    break;

                case DoorKind.Close:
                    door.TopHeight = SectorSpecials.FindLowestCeilingSurrounding(sec);
                    door.TopHeight -= 4 * FixedPoint.FracUnit;
                    door.Direction = -1;
                    GameContext.StartSoundAt(GameLevel.SectorSoundOrigins[secnum], SfxId.Dorcls);
                    break;

                case DoorKind.Close30ThenOpen:
                    door.TopHeight = sec.CeilingHeight;
                    door.Direction = -1;
                    GameContext.StartSoundAt(GameLevel.SectorSoundOrigins[secnum], SfxId.Dorcls);
                    break;

                case DoorKind.BlazeRaise:
                case DoorKind.BlazeOpen:
                    door.Direction = 1;
                    door.TopHeight = SectorSpecials.FindLowestCeilingSurrounding(sec);
                    door.TopHeight -= 4 * FixedPoint.FracUnit;
                    door.Speed = DoorSpeed * 4;
                    if (door.TopHeight != sec.CeilingHeight)
                    {
                        GameContext.StartSoundAt(GameLevel.SectorSoundOrigins[secnum], SfxId.Bdopn);
                    }
                    break;

                case DoorKind.Normal:
                case DoorKind.Open:
                    door.Direction = 1;
                    door.TopHeight = SectorSpecials.FindLowestCeilingSurrounding(sec);
                    door.TopHeight -= 4 * FixedPoint.FracUnit;
                    if (door.TopHeight != sec.CeilingHeight)
                    {
                        GameContext.StartSoundAt(GameLevel.SectorSoundOrigins[secnum], SfxId.Doropn);
                    }
                    break;
            }
        }

        return rtn;
    }

    /// <summary>EV_DoLockedDoor dispatch used by P_UseSpecialLine (99/133/134/135/136/137).</summary>
    public static int UnlockDoor(Line line, DoorKind type, Mobj thing)
    {
        return DoLockedDoor(line, type, thing);
    }

    /// <summary>
    /// EV_VerticalDoor (p_doors.c:352-499): open a door as a result of a
    /// manual trigger (P_UseSpecialLine).
    /// </summary>
    public static void VerticalDoor(Line line, Mobj thing)
    {
        int side = 0;   // only front sides can be used

        // Check for locks
        var player = thing.Player;

        switch (line.Special)
        {
            case 26: // Blue Lock
            case 32:
                if (player is null)
                {
                    return;
                }

                if (!player.Cards[WeaponTables.ItBlueCard] && !player.Cards[WeaponTables.ItBlueSkull])
                {
                    player.Message = PdStrings.BlueK;
                    GameContext.StartSoundAt(null, SfxId.Oof);
                    return;
                }
                break;

            case 27: // Yellow Lock
            case 34:
                if (player is null)
                {
                    return;
                }

                if (!player.Cards[WeaponTables.ItYellowCard] && !player.Cards[WeaponTables.ItYellowSkull])
                {
                    player.Message = PdStrings.YellowK;
                    GameContext.StartSoundAt(null, SfxId.Oof);
                    return;
                }
                break;

            case 28: // Red Lock
            case 33:
                if (player is null)
                {
                    return;
                }

                if (!player.Cards[WeaponTables.ItRedCard] && !player.Cards[WeaponTables.ItRedSkull])
                {
                    player.Message = PdStrings.RedK;
                    GameContext.StartSoundAt(null, SfxId.Oof);
                    return;
                }
                break;
        }

        // if the sector has an active thinker, use it
        int secnum = MapObject.Level!.Sides[line.Sidenum[side ^ 1]].Sector;
        var sec = MapObject.Level.Sectors[secnum];

        if (GameLevel.SectorSpecialData[secnum] is VerticalDoorThinker door)
        {
            switch (line.Special)
            {
                case 1:  // ONLY FOR "RAISE" DOORS, NOT "OPEN"s
                case 26:
                case 27:
                case 28:
                case 117:
                    if (door.Direction == -1)
                    {
                        door.Direction = 1;     // go back up
                    }
                    else
                    {
                        if (thing.Player is null)
                        {
                            return;             // JDC: bad guys never close doors
                        }

                        door.Direction = -1;    // start going down immediately
                    }
                    return;
            }
        }

        // for proper sound
        switch (line.Special)
        {
            case 117:   // BLAZING DOOR RAISE
            case 118:   // BLAZING DOOR OPEN
                GameContext.StartSoundAt(GameLevel.SectorSoundOrigins[secnum], SfxId.Bdopn);
                break;

            case 1:     // NORMAL DOOR SOUND
            case 31:
                GameContext.StartSoundAt(GameLevel.SectorSoundOrigins[secnum], SfxId.Doropn);
                break;

            default:    // LOCKED DOOR SOUND
                GameContext.StartSoundAt(GameLevel.SectorSoundOrigins[secnum], SfxId.Doropn);
                break;
        }

        // new door thinker
        var newDoor = new VerticalDoorThinker();
        Thinker.AddThinker(MapObject.ThinkerCap, newDoor);
        GameLevel.SectorSpecialData[secnum] = newDoor;
        newDoor.SectorIndex = secnum;
        newDoor.Direction = 1;
        newDoor.Speed = DoorSpeed;
        newDoor.TopWait = DoorWait;

        switch (line.Special)
        {
            case 1:
            case 26:
            case 27:
            case 28:
                newDoor.Type = DoorKind.Normal;
                break;

            case 31:
            case 32:
            case 33:
            case 34:
                newDoor.Type = DoorKind.Open;
                line.Special = 0;
                break;

            case 117:   // blazing door raise
                newDoor.Type = DoorKind.BlazeRaise;
                newDoor.Speed = DoorSpeed * 4;
                break;

            case 118:   // blazing door open
                newDoor.Type = DoorKind.BlazeOpen;
                line.Special = 0;
                newDoor.Speed = DoorSpeed * 4;
                break;
        }

        // find the top and bottom of the movement range
        newDoor.TopHeight = SectorSpecials.FindLowestCeilingSurrounding(sec);
        newDoor.TopHeight -= 4 * FixedPoint.FracUnit;
    }

    /// <summary>P_SpawnDoorCloseIn30 (p_doors.c:505-522): spawn a door that closes after 30 seconds.</summary>
    public static void SpawnDoorCloseIn30(Sector sec)
    {
        int secnum = Array.IndexOf(MapObject.Level!.Sectors, sec);
        var door = new VerticalDoorThinker();

        Thinker.AddThinker(MapObject.ThinkerCap, door);

        GameLevel.SectorSpecialData[secnum] = door;
        sec.Special = 0;

        door.SectorIndex = secnum;
        door.Direction = 0;
        door.Type = DoorKind.Normal;
        door.Speed = DoorSpeed;
        door.TopCountdown = 30 * 35;
    }

    /// <summary>P_SpawnDoorRaiseIn5Mins (p_doors.c:527-550): spawn a door that opens after 5 minutes.</summary>
    public static void SpawnDoorRaiseIn5Mins(Sector sec, int secnum)
    {
        var door = new VerticalDoorThinker();

        Thinker.AddThinker(MapObject.ThinkerCap, door);

        GameLevel.SectorSpecialData[secnum] = door;
        MapObject.Level!.Sectors[secnum].Special = 0;

        door.SectorIndex = secnum;
        door.Direction = 2;
        door.Type = DoorKind.RaiseIn5Mins;
        door.Speed = DoorSpeed;
        door.TopHeight = SectorSpecials.FindLowestCeilingSurrounding(sec);
        door.TopHeight -= 4 * FixedPoint.FracUnit;
        door.TopWait = DoorWait;
        door.TopCountdown = 5 * 60 * 35;
    }
}


