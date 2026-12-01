// Emacs style mode select   -*- C# -*-
//-----------------------------------------------------------------------------
//
// Copyright (C) 1993-1996 by id Software, Inc.
//
// This source is available for distribution and/or modification
// only under the terms of the GNU General Public License 2.0 as
// published by the Free Software Foundation.
//
// DESCRIPTION:
//      DOOM-040c: mouse/joystick input state and ticcmd building.
//      G_Responder's ev_mouse/ev_joystick cases (g_game.c:576-592),
//      G_BuildTiccmd (g_game.c:240-437) including the mouse/joy button
//      bindings, double-click use detection, and the MAXPLMOVE clamps.
//      Headless: no OS windowing APIs — the App layer feeds DoomEvents.
//
//-----------------------------------------------------------------------------

using DoomSharp.Platform;

namespace DoomSharp.Game;

/// <summary>
/// G_BuildTiccmd input state (g_game.c:183-238): gamekeydown[] is owned
/// by the caller (the App loop tracks key events); this class owns the
/// mouse/joystick state, the bindings, and the ticcmd assembly.
/// </summary>
public static class GameInput
{
    // ---- movement tables (g_game.c:161-163) --------------------------------

    /// <summary>forwardmove[2] — walk/run speeds (*2048 for move).</summary>
    public static readonly int[] ForwardMove = [0x19, 0x32];

    /// <summary>sidemove[2] — walk/run strafe speeds (*2048 for move).</summary>
    public static readonly int[] SideMove = [0x18, 0x28];

    /// <summary>angleturn[3] — slow/normal/fast turn deltas (&lt;&lt;16).</summary>
    public static readonly int[] AngleTurn = [640, 1280, 320];

    /// <summary>SLOWTURNTICS (g_game.c:158).</summary>
    public const int SlowTurnTics = 6;

    /// <summary>MAXPLMOVE (g_game.c:171) — the run-speed clamp.</summary>
    public static int MaxPlMove => ForwardMove[1];

    // ---- bindings and settings (g_game.c:143-170, d_main.c:884-901) --------

    /// <summary>mouseSensitivity (g_game.c:174); d_main default 0.</summary>
    public static int MouseSensitivity { get; set; }

    /// <summary>mousebfire (g_game.c:176); -1 = unbound.</summary>
    public static int MouseBFire { get; set; } = 0;

    /// <summary>mousebstrafe (g_game.c:177, m_misc.c:270); -1 = unbound.</summary>
    public static int MouseBStrafe { get; set; } = 1;

    /// <summary>mousebforward (g_game.c:177, m_misc.c:271); -1 = unbound.</summary>
    public static int MouseBForward { get; set; } = 2;

    /// <summary>joybfire (g_game.c:164, m_misc.c:274); -1 = unbound.</summary>
    public static int JoyBFire { get; set; } = 0;

    /// <summary>joybstrafe (g_game.c:165, m_misc.c:275); -1 = unbound.</summary>
    public static int JoyBStrafe { get; set; } = 1;

    /// <summary>joybuse (g_game.c:166, m_misc.c:276); -1 = unbound.</summary>
    public static int JoyBUse { get; set; } = 3;

    /// <summary>joybspeed (g_game.c:167, m_misc.c:277); -1 = unbound.</summary>
    public static int JoyBSpeed { get; set; } = 2;

    /// <summary>
    /// -turbo scale percent (d_main.c:884-901), clamped 10..400; applied
    /// to the movement tables at startup. 100 = vanilla.
    /// </summary>
    public static int Turbo { get; set; } = 100;

    /// <summary>
    /// novert toggle (later-port extension, not in linuxdoom-1.10): when
    /// true, vertical mouse motion is ignored instead of feeding
    /// forwardmove. Default false = classic behavior.
    /// </summary>
    public static bool NoVert { get; set; }

    // ---- mouse/joystick state (g_game.c:183-204) ---------------------------

    /// <summary>mousebuttons[3] as a bitmask: bit0 = left, 1 = middle, 2 = right.</summary>
    public static int MouseButtons { get; set; }

    /// <summary>joybuttons[4] as a bitmask.</summary>
    public static int JoyButtons { get; set; }

    /// <summary>mousex — scaled horizontal delta, consumed per tic.</summary>
    public static int MouseX { get; set; }

    /// <summary>mousey — scaled vertical delta, consumed per tic.</summary>
    public static int MouseY { get; set; }

    /// <summary>joyxmove — joystick x axis sign (-1/0/+1).</summary>
    public static int JoyXMove { get; set; }

    /// <summary>joyymove — joystick y axis sign (-1/0/+1).</summary>
    public static int JoyYMove { get; set; }

    // ---- double-click state (g_game.c:216-226) -----------------------------

    private static int _dclicks;
    private static int _dclicktime;
    private static int _dclickstate;
    private static int _dclicks2;
    private static int _dclicktime2;
    private static int _dclickstate2;

    /// <summary>turnheld (g_game.c:205) — accelerative turning timer.</summary>
    public static int TurnHeld { get; set; }

    /// <summary>
    /// G_Responder ev_mouse case (g_game.c:576-581): latch the button
    /// bitmask and scale the motion deltas by (mouseSensitivity+5)/10.
    /// </summary>
    public static void RespondMouse(in DoomEvent ev)
    {
        MouseButtons = ev.Data1;
        MouseX = ev.Data2 * (MouseSensitivity + 5) / 10;
        MouseY = ev.Data3 * (MouseSensitivity + 5) / 10;
    }

    /// <summary>
    /// G_Responder ev_joystick case (g_game.c:583-591): latch the button
    /// bitmask and the axis signs.
    /// </summary>
    public static void RespondJoystick(in DoomEvent ev)
    {
        JoyButtons = ev.Data1;
        JoyXMove = ev.Data2;
        JoyYMove = ev.Data3;
    }

    /// <summary>
    /// G_DoLoadLevel input clearing (g_game.c:492-496): zero the mouse
    /// and joystick state between levels.
    /// </summary>
    public static void ResetInput()
    {
        MouseButtons = 0;
        JoyButtons = 0;
        MouseX = 0;
        MouseY = 0;
        JoyXMove = 0;
        JoyYMove = 0;
        TurnHeld = 0;
        _dclicks = _dclicktime = _dclickstate = 0;
        _dclicks2 = _dclicktime2 = _dclickstate2 = 0;
    }

    /// <summary>mousebuttons[b] with -1 = unbound (g_game.c:187).</summary>
    public static bool IsMouseDown(int button) =>
        button >= 0 && (MouseButtons & (1 << button)) != 0;

    /// <summary>joybuttons[b] with -1 = unbound (g_game.c:204).</summary>
    public static bool IsJoyDown(int button) =>
        button >= 0 && (JoyButtons & (1 << button)) != 0;

    // ------------------------------------------------------------------
    // G_BuildTiccmd (g_game.c:240-437)
    // ------------------------------------------------------------------

    /// <summary>
    /// G_BuildTiccmd: builds one ticcmd from the keyboard state and the
    /// mouse/joystick state. <paramref name="gameKeyDown"/> is the
    /// gamekeydown[] array indexed by translated Doom key codes.
    /// </summary>
    public static void BuildTiccmd(TicCmd cmd, bool[] gameKeyDown, int ticdup)
    {
        bool strafe;
        bool bstrafe;
        int speed;
        int forward;
        int side;

        cmd.Consistancy = 0;    // consistancy[consoleplayer][maketic%BACKUPTICS] — net play is DOOM-040e

        strafe = gameKeyDown[DoomKeys.Strafe]
                 || IsMouseDown(MouseBStrafe)
                 || IsJoyDown(JoyBStrafe);
        speed = gameKeyDown[DoomKeys.Speed] ? 1 : 0;
        if (IsJoyDown(JoyBSpeed))
        {
            speed = 1;
        }

        forward = 0;
        side = 0;

        // buttons
        if (gameKeyDown[DoomKeys.Fire]
            || IsMouseDown(MouseBFire)
            || IsJoyDown(JoyBFire))
        {
            cmd.Buttons |= TicCmdButtons.Attack;
        }

        if (gameKeyDown[DoomKeys.Use] || IsJoyDown(JoyBUse))
        {
            cmd.Buttons |= TicCmdButtons.Use;
            // clear double clicks if hit use button
            _dclicks = 0;
        }

        // chainsaw overrides
        for (var i = 0; i < WeaponTables.NumWeapons - 1; i++)
        {
            if (gameKeyDown['1' + i])
            {
                cmd.Buttons |= TicCmdButtons.Change;
                cmd.Buttons |= (byte)(i << TicCmdButtons.WeaponShift);
                break;
            }
        }

        // use two stage accelerative turning on the keyboard and joystick
        // (g_game.c:262-275)
        var keyRight = gameKeyDown[DoomKeys.RightArrow];
        var keyLeft = gameKeyDown[DoomKeys.LeftArrow];
        if (JoyXMove != 0 || keyRight || keyLeft)
        {
            TurnHeld += ticdup;
        }
        else
        {
            TurnHeld = 0;
        }

        var tspeed = TurnHeld < SlowTurnTics ? 2 : speed;

        // let movement keys cancel each other out (g_game.c:277-323)
        if (strafe)
        {
            if (gameKeyDown[DoomKeys.RightArrow])
            {
                side += SideMove[speed];
            }

            if (gameKeyDown[DoomKeys.LeftArrow])
            {
                side -= SideMove[speed];
            }

            if (JoyXMove > 0)
            {
                side += SideMove[speed];
            }

            if (JoyXMove < 0)
            {
                side -= SideMove[speed];
            }
        }
        else
        {
            if (gameKeyDown[DoomKeys.RightArrow])
            {
                cmd.AngleTurn -= (short)AngleTurn[tspeed];
            }

            if (gameKeyDown[DoomKeys.LeftArrow])
            {
                cmd.AngleTurn += (short)AngleTurn[tspeed];
            }

            if (JoyXMove > 0)
            {
                cmd.AngleTurn -= (short)AngleTurn[tspeed];
            }

            if (JoyXMove < 0)
            {
                cmd.AngleTurn += (short)AngleTurn[tspeed];
            }
        }

        if (gameKeyDown[DoomKeys.UpArrow])
        {
            forward += ForwardMove[speed];
        }

        if (gameKeyDown[DoomKeys.DownArrow])
        {
            forward -= ForwardMove[speed];
        }

        if (JoyYMove < 0)
        {
            forward += ForwardMove[speed];
        }

        if (JoyYMove > 0)
        {
            forward -= ForwardMove[speed];
        }

        if (gameKeyDown[DoomKeys.StrafeRight])
        {
            side += SideMove[speed];
        }

        if (gameKeyDown[DoomKeys.StrafeLeft])
        {
            side -= SideMove[speed];
        }

        // mouse
        if (IsMouseDown(MouseBForward))
        {
            forward += ForwardMove[speed];
        }

        // forward double click
        var mouseForward = IsMouseDown(MouseBForward) ? 1 : 0;
        if (mouseForward != _dclickstate && _dclicktime > 1)
        {
            _dclickstate = mouseForward;
            if (_dclickstate != 0)
            {
                _dclicks++;
            }

            if (_dclicks == 2)
            {
                cmd.Buttons |= TicCmdButtons.Use;
                _dclicks = 0;
            }
            else
            {
                _dclicktime = 0;
            }
        }
        else
        {
            _dclicktime += ticdup;
            if (_dclicktime > 20)
            {
                _dclicks = 0;
                _dclickstate = 0;
            }
        }

        // strafe double click
        bstrafe = IsMouseDown(MouseBStrafe) || IsJoyDown(JoyBStrafe);
        var bstrafeState = bstrafe ? 1 : 0;
        if (bstrafeState != _dclickstate2 && _dclicktime2 > 1)
        {
            _dclickstate2 = bstrafeState;
            if (_dclickstate2 != 0)
            {
                _dclicks2++;
            }

            if (_dclicks2 == 2)
            {
                cmd.Buttons |= TicCmdButtons.Use;
                _dclicks2 = 0;
            }
            else
            {
                _dclicktime2 = 0;
            }
        }
        else
        {
            _dclicktime2 += ticdup;
            if (_dclicktime2 > 20)
            {
                _dclicks2 = 0;
                _dclickstate2 = 0;
            }
        }

        // novert: later-port toggle; the C always adds mousey to forward.
        if (!NoVert)
        {
            forward += MouseY;
        }

        if (strafe)
        {
            side += MouseX * 2;
        }
        else
        {
            cmd.AngleTurn -= (short)(MouseX * 0x8);
        }

        MouseX = 0;
        MouseY = 0;

        if (forward > MaxPlMove)
        {
            forward = MaxPlMove;
        }
        else if (forward < -MaxPlMove)
        {
            forward = -MaxPlMove;
        }

        if (side > MaxPlMove)
        {
            side = MaxPlMove;
        }
        else if (side < -MaxPlMove)
        {
            side = -MaxPlMove;
        }

        cmd.ForwardMove += (sbyte)forward;
        cmd.SideMove += (sbyte)side;

        // special buttons (sendpause/sendsave are handled by the caller —
        // pause/save live in the menu layer, DOOM-040d).
    }

    /// <summary>
    /// Applies the -turbo scale to the movement tables (d_main.c:884-901).
    /// </summary>
    public static void ApplyTurbo()
    {
        var scale = Math.Clamp(Turbo, 10, 400);
        ForwardMove[0] = ForwardMove[0] * scale / 100;
        ForwardMove[1] = ForwardMove[1] * scale / 100;
        SideMove[0] = SideMove[0] * scale / 100;
        SideMove[1] = SideMove[1] * scale / 100;
    }
}
