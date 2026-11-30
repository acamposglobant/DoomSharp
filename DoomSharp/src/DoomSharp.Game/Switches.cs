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
//      Port of p_switch.c: switch/button handling and P_UseSpecialLine.
//
//-----------------------------------------------------------------------------

using DoomSharp.Core;
using DoomSharp.Data;
using DoomSharp.Platform;
using Serilog;
using Serilog.Events;

namespace DoomSharp.Game;

/// <summary>bwhere_e (p_spec.h:231-236).</summary>
public enum ButtonWhere
{
    Top,
    Middle,
    Bottom,
}

/// <summary>button_t (p_spec.h:238-243).</summary>
public sealed class ButtonState
{
    public Line? Line;
    public ButtonWhere Where;
    public int BTexture;
    public int BTimer;
    public SoundOrigin SoundOrigin;
}

/// <summary>
/// Port of p_switch.c: alphSwitchList, P_InitSwitchList, P_StartButton,
/// P_ChangeSwitchTexture, P_UseSpecialLine and the buttonlist[] timers.
/// </summary>
public static class Switches
{
    private static ILogger Log => Serilog.Log.ForContext(typeof(Switches));

    /// <summary>MAXSWITCHES (p_spec.h:229).</summary>
    public const int MaxSwitches = 20;

    /// <summary>alphSwitchList[] (p_switch.c:48-97).</summary>
    private static readonly (string Name1, string Name2, int Episode)[] AlphaSwitchList =
    [
        // Doom shareware episode 1 switches
        ("SW1BRCOM", "SW2BRCOM", 1),
        ("SW1BRN1", "SW2BRN1", 1),
        ("SW1BRN2", "SW2BRN2", 1),
        ("SW1BRNGN", "SW2BRNGN", 1),
        ("SW1BROWN", "SW2BROWN", 1),
        ("SW1COMM", "SW2COMM", 1),
        ("SW1COMP", "SW2COMP", 1),
        ("SW1DIRT", "SW2DIRT", 1),
        ("SW1EXIT", "SW2EXIT", 1),
        ("SW1GRAY", "SW2GRAY", 1),
        ("SW1GRAY1", "SW2GRAY1", 1),
        ("SW1METAL", "SW2METAL", 1),
        ("SW1PIPE", "SW2PIPE", 1),
        ("SW1SLAD", "SW2SLAD", 1),
        ("SW1STARG", "SW2STARG", 1),
        ("SW1STON1", "SW2STON1", 1),
        ("SW1STON2", "SW2STON2", 1),
        ("SW1STONE", "SW2STONE", 1),
        ("SW1STRTN", "SW2STRTN", 1),

        // Doom registered episodes 2&3 switches
        ("SW1BLUE", "SW2BLUE", 2),
        ("SW1CMT", "SW2CMT", 2),
        ("SW1GARG", "SW2GARG", 2),
        ("SW1GSTON", "SW2GSTON", 2),
        ("SW1HOT", "SW2HOT", 2),
        ("SW1LION", "SW2LION", 2),
        ("SW1SATYR", "SW2SATYR", 2),
        ("SW1SKIN", "SW2SKIN", 2),
        ("SW1VINE", "SW2VINE", 2),
        ("SW1WOOD", "SW2WOOD", 2),

        // Doom II switches
        ("SW1PANEL", "SW2PANEL", 3),
        ("SW1ROCK", "SW2ROCK", 3),
        ("SW1MET2", "SW2MET2", 3),
        ("SW1WDMET", "SW2WDMET", 3),
        ("SW1BRIK", "SW2BRIK", 3),
        ("SW1MOD1", "SW2MOD1", 3),
        ("SW1ZIM", "SW2ZIM", 3),
        ("SW1STON6", "SW2STON6", 3),
        ("SW1TEK", "SW2TEK", 3),
        ("SW1MARB", "SW2MARB", 3),
        ("SW1SKULL", "SW2SKULL", 3),
    ];

    /// <summary>switchlist[MAXSWITCHES * 2] (p_switch.c:99).</summary>
    public static readonly int[] SwitchList = new int[MaxSwitches * 2];
    public static int NumSwitches;

    /// <summary>buttonlist[MAXBUTTONS] (p_switch.c:101).</summary>
    public static readonly ButtonState?[] ButtonList = new ButtonState?[SectorSpecials.MaxButtons];

    /// <summary>Resets the button list (tests / level teardown).</summary>
    public static void ResetButtons()
    {
        Array.Clear(ButtonList);
    }

    /// <summary>P_InitSwitchList (p_switch.c:107-148): only called at game initialization.</summary>
    public static void InitSwitchList()
    {
        int episode = 1;
        if (GameContext.GameMode == GameMode.Registered)
        {
            episode = 2;
        }
        else if (GameContext.GameMode == GameMode.Commercial)
        {
            episode = 3;
        }

        int index = 0;
        for (int i = 0; i < MaxSwitches; i++)
        {
            if (i >= AlphaSwitchList.Length || AlphaSwitchList[i].Episode == 0)
            {
                NumSwitches = index / 2;
                SwitchList[index] = -1;
                break;
            }

            var (name1, name2, switchEpisode) = AlphaSwitchList[i];
            if (switchEpisode <= episode)
            {
                SwitchList[index++] = SectorSpecials.Textures!.TextureNumForName(name1);
                SwitchList[index++] = SectorSpecials.Textures.TextureNumForName(name2);
            }
        }
    }

    /// <summary>P_StartButton (p_switch.c:154-190): start a button counting down till it turns off.</summary>
    public static void StartButton(Line line, ButtonWhere where, int texture, int time)
    {
        // See if button is already pressed
        for (int i = 0; i < SectorSpecials.MaxButtons; i++)
        {
            if (ButtonList[i] is { } existing && existing.BTimer != 0 && existing.Line == line)
            {
                return;
            }
        }

        for (int i = 0; i < SectorSpecials.MaxButtons; i++)
        {
            if (ButtonList[i] is null)
            {
                ButtonList[i] = new ButtonState
                {
                    Line = line,
                    Where = where,
                    BTexture = texture,
                    BTimer = time,
                    SoundOrigin = GameLevel.SectorSoundOrigins[MapObject.Level!.Sides[line.Sidenum[0]].Sector],
                };
                return;
            }
        }

        throw new DoomFatalException("P_StartButton: no button slots left!");
    }

    /// <summary>P_ChangeSwitchTexture (p_switch.c:200-263): change the texture of a wall switch to its opposite.</summary>
    public static void ChangeSwitchTexture(Line line, bool useAgain)
    {
        if (!useAgain)
        {
            line.Special = 0;
        }

        var side = MapObject.Level!.Sides[line.Sidenum[0]];
        int texTop = side.TopTextureIndex;
        int texMid = side.MidTextureIndex;
        int texBot = side.BottomTextureIndex;

        int sound = SfxId.Swtchn;

        // EXIT SWITCH?
        if (line.Special == 11)
        {
            sound = SfxId.Swtchx;
        }

        for (int i = 0; i < NumSwitches * 2; i++)
        {
            if (SwitchList[i] == texTop)
            {
                GameContext.StartSoundAt(ButtonList[0]?.SoundOrigin, sound);
                side.TopTextureIndex = SwitchList[i ^ 1];

                if (useAgain)
                {
                    StartButton(line, ButtonWhere.Top, SwitchList[i], SectorSpecials.ButtonTime);
                }

                return;
            }

            if (SwitchList[i] == texMid)
            {
                GameContext.StartSoundAt(ButtonList[0]?.SoundOrigin, sound);
                side.MidTextureIndex = SwitchList[i ^ 1];

                if (useAgain)
                {
                    StartButton(line, ButtonWhere.Middle, SwitchList[i], SectorSpecials.ButtonTime);
                }

                return;
            }

            if (SwitchList[i] == texBot)
            {
                GameContext.StartSoundAt(ButtonList[0]?.SoundOrigin, sound);
                side.BottomTextureIndex = SwitchList[i ^ 1];

                if (useAgain)
                {
                    StartButton(line, ButtonWhere.Bottom, SwitchList[i], SectorSpecials.ButtonTime);
                }

                return;
            }
        }
    }

    /// <summary>P_UpdateSpecials button section (p_spec.c:1140-1156): run the button revert timers.</summary>
    public static void UpdateButtons()
    {
        for (int i = 0; i < SectorSpecials.MaxButtons; i++)
        {
            if (ButtonList[i] is not { } button)
            {
                continue;
            }

            button.BTimer--;
            if (button.BTimer == 0)
            {
                switch (button.Where)
                {
                    case ButtonWhere.Top:
                        MapObject.Level!.Sides[button.Line!.Sidenum[0]].TopTextureIndex = button.BTexture;
                        break;

                    case ButtonWhere.Middle:
                        MapObject.Level!.Sides[button.Line!.Sidenum[0]].MidTextureIndex = button.BTexture;
                        break;

                    case ButtonWhere.Bottom:
                        MapObject.Level!.Sides[button.Line!.Sidenum[0]].BottomTextureIndex = button.BTexture;
                        break;
                }

                GameContext.StartSoundAt(button.SoundOrigin, SfxId.Swtchn);
                ButtonList[i] = null;
            }
        }
    }

    /// <summary>
    /// P_UseSpecialLine (p_switch.c:275-653): called when a thing uses a
    /// special line. Only the front sides of lines are usable.
    /// </summary>
    public static bool UseSpecialLine(Mobj thing, Line line, int side)
    {
        // Err...
        // Use the back sides of VERY SPECIAL lines...
        if (side != 0)
        {
            switch (line.Special)
            {
                case 124:
                    // Sliding door open&close — UNUSED?
                    break;

                default:
                    return false;
            }
        }

        // Switches that other things can activate.
        if (thing.Player is null)
        {
            // never open secret doors
            if ((line.Flags & LineDefFlags.Secret) != 0)
            {
                return false;
            }

            switch (line.Special)
            {
                case 1:     // MANUAL DOOR RAISE
                case 32:    // MANUAL BLUE
                case 33:    // MANUAL RED
                case 34:    // MANUAL YELLOW
                    break;

                default:
                    return false;
            }
        }

        // do something
        switch (line.Special)
        {
            // MANUALS
            case 1:     // Vertical Door
            case 26:    // Blue Door/Locked
            case 27:    // Yellow Door /Locked
            case 28:    // Red Door /Locked

            case 31:    // Manual door open
            case 32:    // Blue locked door open
            case 33:    // Red locked door open
            case 34:    // Yellow locked door open

            case 117:   // Blazing door raise
            case 118:   // Blazing door open
                Doors.VerticalDoor(line, thing);
                break;

            // SWITCHES
            case 7:
                // Build Stairs
                if (Floors.BuildStairs(line, StairKind.Build8) != 0)
                {
                    ChangeSwitchTexture(line, false);
                }
                break;

            case 9:
                // Change Donut
                if (SectorSpecials.DoDonut(line) != 0)
                {
                    ChangeSwitchTexture(line, false);
                }
                break;

            case 11:
                // Exit level
                ChangeSwitchTexture(line, false);
                LevelSpecials.CallExitLevel();
                break;

            case 14:
                // Raise Floor 32 and change texture
                if (Plats.DoPlat(line, PlatKind.RaiseAndChange, 32) != 0)
                {
                    ChangeSwitchTexture(line, false);
                }
                break;

            case 15:
                // Raise Floor 24 and change texture
                if (Plats.DoPlat(line, PlatKind.RaiseAndChange, 24) != 0)
                {
                    ChangeSwitchTexture(line, false);
                }
                break;

            case 18:
                // Raise Floor to next highest floor
                if (Floors.DoFloor(line, FloorKind.RaiseFloorToNearest) != 0)
                {
                    ChangeSwitchTexture(line, false);
                }
                break;

            case 20:
                // Raise Plat next highest floor and change texture
                if (Plats.DoPlat(line, PlatKind.RaiseToNearestAndChange, 0) != 0)
                {
                    ChangeSwitchTexture(line, false);
                }
                break;

            case 21:
                // PlatDownWaitUpStay
                if (Plats.DoPlat(line, PlatKind.DownWaitUpStay, 0) != 0)
                {
                    ChangeSwitchTexture(line, false);
                }
                break;

            case 23:
                // Lower Floor to Lowest
                if (Floors.DoFloor(line, FloorKind.LowerFloorToLowest) != 0)
                {
                    ChangeSwitchTexture(line, false);
                }
                break;

            case 29:
                // Raise Door
                if (Doors.DoDoor(line, DoorKind.Normal) != 0)
                {
                    ChangeSwitchTexture(line, false);
                }
                break;

            case 41:
                // Lower Ceiling to Floor
                if (Ceilings.DoCeiling(line, CeilingKind.LowerToFloor) != 0)
                {
                    ChangeSwitchTexture(line, false);
                }
                break;

            case 71:
                // Turbo Lower Floor
                if (Floors.DoFloor(line, FloorKind.TurboLower) != 0)
                {
                    ChangeSwitchTexture(line, false);
                }
                break;

            case 49:
                // Ceiling Crush And Raise
                if (Ceilings.DoCeiling(line, CeilingKind.CrushAndRaise) != 0)
                {
                    ChangeSwitchTexture(line, false);
                }
                break;

            case 50:
                // Close Door
                if (Doors.DoDoor(line, DoorKind.Close) != 0)
                {
                    ChangeSwitchTexture(line, false);
                }
                break;

            case 51:
                // Secret EXIT
                ChangeSwitchTexture(line, false);
                LevelSpecials.CallSecretExitLevel();
                break;

            case 55:
                // Raise Floor Crush
                if (Floors.DoFloor(line, FloorKind.RaiseFloorCrush) != 0)
                {
                    ChangeSwitchTexture(line, false);
                }
                break;

            case 101:
                // Raise Floor
                if (Floors.DoFloor(line, FloorKind.RaiseFloor) != 0)
                {
                    ChangeSwitchTexture(line, false);
                }
                break;

            case 102:
                // Lower Floor to Surrounding floor height
                if (Floors.DoFloor(line, FloorKind.LowerFloor) != 0)
                {
                    ChangeSwitchTexture(line, false);
                }
                break;

            case 103:
                // Open Door
                if (Doors.DoDoor(line, DoorKind.Open) != 0)
                {
                    ChangeSwitchTexture(line, false);
                }
                break;

            case 111:
                // Blazing Door Raise (faster than TURBO!)
                if (Doors.DoDoor(line, DoorKind.BlazeRaise) != 0)
                {
                    ChangeSwitchTexture(line, false);
                }
                break;

            case 112:
                // Blazing Door Open (faster than TURBO!)
                if (Doors.DoDoor(line, DoorKind.BlazeOpen) != 0)
                {
                    ChangeSwitchTexture(line, false);
                }
                break;

            case 113:
                // Blazing Door Close (faster than TURBO!)
                if (Doors.DoDoor(line, DoorKind.BlazeClose) != 0)
                {
                    ChangeSwitchTexture(line, false);
                }
                break;

            case 122:
                // Blazing PlatDownWaitUpStay
                if (Plats.DoPlat(line, PlatKind.BlazeDWUS, 0) != 0)
                {
                    ChangeSwitchTexture(line, false);
                }
                break;

            case 127:
                // Build Stairs Turbo 16
                if (Floors.BuildStairs(line, StairKind.Turbo16) != 0)
                {
                    ChangeSwitchTexture(line, false);
                }
                break;

            case 131:
                // Raise Floor Turbo
                if (Floors.DoFloor(line, FloorKind.RaiseFloorTurbo) != 0)
                {
                    ChangeSwitchTexture(line, false);
                }
                break;

            case 133:   // BlzOpenDoor BLUE
            case 135:   // BlzOpenDoor RED
            case 137:   // BlzOpenDoor YELLOW
                if (Doors.DoLockedDoor(line, DoorKind.BlazeOpen, thing) != 0)
                {
                    ChangeSwitchTexture(line, false);
                }
                break;

            case 140:
                // Raise Floor 512
                if (Floors.DoFloor(line, FloorKind.RaiseFloor512) != 0)
                {
                    ChangeSwitchTexture(line, false);
                }
                break;

            // BUTTONS
            case 42:
                // Close Door
                if (Doors.DoDoor(line, DoorKind.Close) != 0)
                {
                    ChangeSwitchTexture(line, true);
                }
                break;

            case 43:
                // Lower Ceiling to Floor
                if (Ceilings.DoCeiling(line, CeilingKind.LowerToFloor) != 0)
                {
                    ChangeSwitchTexture(line, true);
                }
                break;

            case 45:
                // Lower Floor to Surrounding floor height
                if (Floors.DoFloor(line, FloorKind.LowerFloor) != 0)
                {
                    ChangeSwitchTexture(line, true);
                }
                break;

            case 60:
                // Lower Floor to Lowest
                if (Floors.DoFloor(line, FloorKind.LowerFloorToLowest) != 0)
                {
                    ChangeSwitchTexture(line, true);
                }
                break;

            case 61:
                // Open Door
                if (Doors.DoDoor(line, DoorKind.Open) != 0)
                {
                    ChangeSwitchTexture(line, true);
                }
                break;

            case 62:
                // PlatDownWaitUpStay
                if (Plats.DoPlat(line, PlatKind.DownWaitUpStay, 0) != 0)
                {
                    ChangeSwitchTexture(line, true);
                }
                break;

            case 63:
                // Raise Door
                if (Doors.DoDoor(line, DoorKind.Normal) != 0)
                {
                    ChangeSwitchTexture(line, true);
                }
                break;

            case 64:
                // Raise Floor to ceiling
                if (Floors.DoFloor(line, FloorKind.RaiseFloor) != 0)
                {
                    ChangeSwitchTexture(line, true);
                }
                break;

            case 66:
                // Raise Floor 24 and change texture
                if (Plats.DoPlat(line, PlatKind.RaiseAndChange, 24) != 0)
                {
                    ChangeSwitchTexture(line, true);
                }
                break;

            case 67:
                // Raise Floor 32 and change texture
                if (Plats.DoPlat(line, PlatKind.RaiseAndChange, 32) != 0)
                {
                    ChangeSwitchTexture(line, true);
                }
                break;

            case 65:
                // Raise Floor Crush
                if (Floors.DoFloor(line, FloorKind.RaiseFloorCrush) != 0)
                {
                    ChangeSwitchTexture(line, true);
                }
                break;

            case 68:
                // Raise Plat to next highest floor and change texture
                if (Plats.DoPlat(line, PlatKind.RaiseToNearestAndChange, 0) != 0)
                {
                    ChangeSwitchTexture(line, true);
                }
                break;

            case 69:
                // Raise Floor to next highest floor
                if (Floors.DoFloor(line, FloorKind.RaiseFloorToNearest) != 0)
                {
                    ChangeSwitchTexture(line, true);
                }
                break;

            case 70:
                // Turbo Lower Floor
                if (Floors.DoFloor(line, FloorKind.TurboLower) != 0)
                {
                    ChangeSwitchTexture(line, true);
                }
                break;

            case 114:
                // Blazing Door Raise (faster than TURBO!)
                if (Doors.DoDoor(line, DoorKind.BlazeRaise) != 0)
                {
                    ChangeSwitchTexture(line, true);
                }
                break;

            case 115:
                // Blazing Door Open (faster than TURBO!)
                if (Doors.DoDoor(line, DoorKind.BlazeOpen) != 0)
                {
                    ChangeSwitchTexture(line, true);
                }
                break;

            case 116:
                // Blazing Door Close (faster than TURBO!)
                if (Doors.DoDoor(line, DoorKind.BlazeClose) != 0)
                {
                    ChangeSwitchTexture(line, true);
                }
                break;

            case 123:
                // Blazing PlatDownWaitUpStay
                if (Plats.DoPlat(line, PlatKind.BlazeDWUS, 0) != 0)
                {
                    ChangeSwitchTexture(line, true);
                }
                break;

            case 132:
                // Raise Floor Turbo
                if (Floors.DoFloor(line, FloorKind.RaiseFloorTurbo) != 0)
                {
                    ChangeSwitchTexture(line, true);
                }
                break;

            case 99:    // BlzOpenDoor BLUE
            case 134:   // BlzOpenDoor RED
            case 136:   // BlzOpenDoor YELLOW
                if (Doors.DoLockedDoor(line, DoorKind.BlazeOpen, thing) != 0)
                {
                    ChangeSwitchTexture(line, true);
                }
                break;

            case 138:
                // Light Turn On
                Lights.LightTurnOn(line, 255);
                ChangeSwitchTexture(line, true);
                break;

            case 139:
                // Light Turn Off
                Lights.LightTurnOn(line, 35);
                ChangeSwitchTexture(line, true);
                break;
        }

        return true;
    }
}
