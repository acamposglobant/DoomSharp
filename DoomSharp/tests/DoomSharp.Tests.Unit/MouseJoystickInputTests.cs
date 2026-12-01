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
//      DOOM-040c tests: G_Responder mouse/joystick cases and
//      G_BuildTiccmd translation (g_game.c:240-437, 576-592) —
//      sensitivity scaling, strafe modifier, button bindings, joystick
//      axes, MAXPLMOVE clamping, and double-click use detection.
//      Headless: no OS windowing APIs involved.
//
//-----------------------------------------------------------------------------

using DoomSharp.Game;
using DoomSharp.Platform;
using Xunit;

namespace DoomSharp.Tests.Unit;

/// <summary>
/// Headless tests for the mouse/joystick input path. GameInput statics
/// are process-global, so the suite runs serially.
/// </summary>
[Collection("CombatSerial")]
public class MouseJoystickInputTests
{
    private static readonly bool[] Keys = new bool[256];

    private static void ResetInput()
    {
        GameInput.ResetInput();
        GameInput.MouseSensitivity = 0;
        GameInput.MouseBFire = 0;
        GameInput.MouseBStrafe = 1;
        GameInput.MouseBForward = 2;
        GameInput.JoyBFire = 0;
        GameInput.JoyBStrafe = 1;
        GameInput.JoyBUse = 3;
        GameInput.JoyBSpeed = 2;
        GameInput.NoVert = false;
        GameInput.Turbo = 100;
        Array.Clear(GameInput.ForwardMove, 0, GameInput.ForwardMove.Length);
        GameInput.ForwardMove[0] = 0x19;
        GameInput.ForwardMove[1] = 0x32;
        GameInput.SideMove[0] = 0x18;
        GameInput.SideMove[1] = 0x28;
    }

    private static TicCmd Build(bool[]? keys = null, int ticdup = 1)
    {
        var cmd = new TicCmd();
        GameInput.BuildTiccmd(cmd, keys ?? Keys, ticdup);
        return cmd;
    }

    // ------------------------------------------------------------------
    // G_Responder scaling (g_game.c:576-581)
    // ------------------------------------------------------------------

    [Fact]
    public void RespondMouse_scales_delta_by_sensitivity()
    {
        ResetInput();
        GameInput.MouseSensitivity = 5;     // (5+5)/10 = 1: identity scale

        GameInput.RespondMouse(new DoomEvent(EventType.Mouse, 1, 40, -20));

        Assert.Equal(40, GameInput.MouseX);
        Assert.Equal(-20, GameInput.MouseY);
        Assert.Equal(1, GameInput.MouseButtons);
    }

    [Fact]
    public void RespondMouse_sensitivity_zero_scales_by_half()
    {
        ResetInput();
        GameInput.MouseSensitivity = 0;     // (0+5)/10 = 0.5

        GameInput.RespondMouse(new DoomEvent(EventType.Mouse, 0, 40, 0));

        Assert.Equal(20, GameInput.MouseX);
    }

    [Fact]
    public void RespondJoystick_latches_buttons_and_axis_signs()
    {
        ResetInput();

        GameInput.RespondJoystick(new DoomEvent(EventType.Joystick, 0b1010, -1, 1));

        Assert.Equal(0b1010, GameInput.JoyButtons);
        Assert.Equal(-1, GameInput.JoyXMove);
        Assert.Equal(1, GameInput.JoyYMove);
    }

    // ------------------------------------------------------------------
    // Mouse X: turning vs strafe-modifier lateral movement
    // ------------------------------------------------------------------

    [Fact]
    public void MouseX_turns_when_not_strafing()
    {
        ResetInput();
        GameInput.MouseSensitivity = 5;     // scale 1
        GameInput.RespondMouse(new DoomEvent(EventType.Mouse, 0, 10, 0));

        var cmd = Build();

        // angleturn -= mousex*0x8 (g_game.c:409); mousex = 10*1 = 10.
        Assert.Equal(-10 * 0x8, cmd.AngleTurn);
        Assert.Equal(0, cmd.SideMove);
    }

    [Fact]
    public void MouseX_strafes_when_strafe_modifier_held()
    {
        ResetInput();
        GameInput.MouseSensitivity = 5;
        GameInput.RespondMouse(new DoomEvent(EventType.Mouse, 0, 10, 0));
        Keys[DoomKeys.Strafe] = true;       // alt-strafe modifier

        try
        {
            var cmd = Build();

            // side += mousex*2; no angle turn. mousex = 10.
            Assert.Equal(10 * 2, cmd.SideMove);
            Assert.Equal(0, cmd.AngleTurn);
        }
        finally
        {
            Keys[DoomKeys.Strafe] = false;
        }
    }

    [Fact]
    public void MouseX_strafe_via_right_mouse_button()
    {
        ResetInput();
        GameInput.MouseSensitivity = 5;
        // mousebstrafe = 1 (middle button, m_misc.c:270)
        GameInput.RespondMouse(new DoomEvent(EventType.Mouse, 2, 20, 0));

        var cmd = Build();

        // side = 20*2 = 40, under the MAXPLMOVE clamp (0x32 = 50).
        Assert.Equal(40, cmd.SideMove);
        Assert.Equal(0, cmd.AngleTurn);
    }

    [Fact]
    public void Mouse_sensitivity_scales_turning()
    {
        ResetInput();
        // Sensitivity 0: (0+5)/10 → 40 raw → 20 scaled → 20*8 turn.
        GameInput.MouseSensitivity = 0;
        GameInput.RespondMouse(new DoomEvent(EventType.Mouse, 0, 40, 0));
        var slow = Build();
        Assert.Equal(-20 * 0x8, slow.AngleTurn);

        // Sensitivity 9: (9+5)/10 → 40*14/10 = 56 → 56*8 turn.
        ResetInput();
        GameInput.MouseSensitivity = 9;
        GameInput.RespondMouse(new DoomEvent(EventType.Mouse, 0, 40, 0));
        var fast = Build();
        Assert.Equal(-56 * 0x8, fast.AngleTurn);
    }

    [Fact]
    public void MouseX_zero_delta_produces_no_turn()
    {
        ResetInput();
        GameInput.MouseSensitivity = 5;
        GameInput.RespondMouse(new DoomEvent(EventType.Mouse, 0, 0, 0));

        var cmd = Build();

        Assert.Equal(0, cmd.AngleTurn);
        Assert.Equal(0, cmd.SideMove);
        Assert.Equal(0, cmd.ForwardMove);
    }

    // ------------------------------------------------------------------
    // Mouse Y / novert
    // ------------------------------------------------------------------

    [Fact]
    public void MouseY_feeds_forward_classic_behavior()
    {
        ResetInput();
        GameInput.MouseSensitivity = 5;
        GameInput.RespondMouse(new DoomEvent(EventType.Mouse, 0, 0, 10));

        var cmd = Build();

        Assert.Equal(10, cmd.ForwardMove);  // mousey added to forward
    }

    [Fact]
    public void NoVert_ignores_vertical_motion()
    {
        ResetInput();
        GameInput.NoVert = true;
        GameInput.MouseSensitivity = 5;
        GameInput.RespondMouse(new DoomEvent(EventType.Mouse, 0, 0, 30));

        var cmd = Build();

        Assert.Equal(0, cmd.ForwardMove);
    }

    [Fact]
    public void MouseBForward_button_moves_forward()
    {
        ResetInput();
        // mousebforward = 2 (right button, m_misc.c:271)
        GameInput.RespondMouse(new DoomEvent(EventType.Mouse, 4, 0, 0));

        var cmd = Build();

        Assert.Equal(GameInput.ForwardMove[0], cmd.ForwardMove);
    }

    // ------------------------------------------------------------------
    // Button mapping
    // ------------------------------------------------------------------

    [Fact]
    public void MouseFire_sets_bt_attack()
    {
        ResetInput();
        GameInput.RespondMouse(new DoomEvent(EventType.Mouse, 1, 0, 0));    // bit0 = left

        var cmd = Build();

        Assert.Equal(TicCmdButtons.Attack, cmd.Buttons & TicCmdButtons.Attack);
    }

    [Fact]
    public void JoyFire_and_JoyUse_set_buttons()
    {
        ResetInput();
        // joybfire=0, joybuse=3 (m_misc.c:274-276)
        GameInput.RespondJoystick(new DoomEvent(EventType.Joystick, 0b1001, 0, 0));

        var cmd = Build();

        Assert.Equal(TicCmdButtons.Attack | TicCmdButtons.Use, cmd.Buttons);
    }

    [Fact]
    public void JoySpeed_selects_run_speed()
    {
        ResetInput();
        GameInput.RespondJoystick(new DoomEvent(EventType.Joystick, 1 << 2, 0, -1));    // joybspeed=2 + stick up

        var cmd = Build();

        Assert.Equal(GameInput.ForwardMove[1], cmd.ForwardMove);    // run speed
    }

    [Fact]
    public void Unbound_button_never_fires()
    {
        ResetInput();
        GameInput.MouseBFire = -1;
        GameInput.RespondMouse(new DoomEvent(EventType.Mouse, 7, 0, 0));    // all buttons

        var cmd = Build();

        Assert.Equal(0, cmd.Buttons & TicCmdButtons.Attack);
    }

    // ------------------------------------------------------------------
    // Joystick axes: turning, strafe, deadzone semantics
    // ------------------------------------------------------------------

    [Fact]
    public void JoyX_turns_when_not_strafing()
    {
        ResetInput();
        GameInput.RespondJoystick(new DoomEvent(EventType.Joystick, 0, 1, 0));  // stick right

        var cmd = Build();

        Assert.Equal(-GameInput.AngleTurn[2], cmd.AngleTurn);   // slow turn (turnheld < 6)
        Assert.Equal(0, cmd.SideMove);
    }

    [Fact]
    public void JoyX_strafes_when_strafe_modifier_held()
    {
        ResetInput();
        GameInput.RespondJoystick(new DoomEvent(EventType.Joystick, 1 << 1, 1, 0)); // joybstrafe=1 + stick right
        Keys[DoomKeys.Strafe] = false;

        var cmd = Build();

        Assert.Equal(GameInput.SideMove[0], cmd.SideMove);
        Assert.Equal(0, cmd.AngleTurn);
    }

    [Fact]
    public void JoyY_forward_and_backward()
    {
        ResetInput();

        GameInput.RespondJoystick(new DoomEvent(EventType.Joystick, 0, 0, -1));
        var fwd = Build();
        Assert.Equal(GameInput.ForwardMove[0], fwd.ForwardMove);

        GameInput.RespondJoystick(new DoomEvent(EventType.Joystick, 0, 0, 1));
        var back = Build();
        Assert.Equal(-GameInput.ForwardMove[0], back.ForwardMove);
    }

    [Fact]
    public void JoyX_accumulates_turnheld_for_fast_turn()
    {
        ResetInput();
        GameInput.RespondJoystick(new DoomEvent(EventType.Joystick, 0, 1, 0));

        // Hold right: after SLOWTURNTICS tics the fast turn kicks in.
        for (var i = 0; i < GameInput.SlowTurnTics; i++)
        {
            Build();
        }

        var cmd = Build();
        Assert.Equal(-GameInput.AngleTurn[0], cmd.AngleTurn);   // speed tier (tspeed=speed=0), not the slow tier [2]
    }

    // ------------------------------------------------------------------
    // Clamping and combined input
    // ------------------------------------------------------------------

    [Fact]
    public void Simultaneous_keyboard_and_mouse_clamp_to_maxplmove()
    {
        ResetInput();
        GameInput.MouseSensitivity = 5;
        Keys[DoomKeys.UpArrow] = true;      // +0x32 (run)
        GameInput.RespondMouse(new DoomEvent(EventType.Mouse, 0, 0, 100));  // +100 forward

        try
        {
            var cmd = Build();

            // forward = 0x32 + 100 → clamped to MAXPLMOVE = forwardmove[1].
            Assert.Equal(GameInput.MaxPlMove, cmd.ForwardMove);
        }
        finally
        {
            Keys[DoomKeys.UpArrow] = false;
        }
    }

    [Fact]
    public void Strafe_side_clamps_to_maxplmove()
    {
        ResetInput();
        GameInput.MouseSensitivity = 5;
        GameInput.RespondMouse(new DoomEvent(EventType.Mouse, 0, 0, 0));
        GameInput.MouseX = 500;             // huge delta
        Keys[DoomKeys.Strafe] = true;

        try
        {
            var cmd = Build();

            // side = 500*2 = 1000 → clamped to MAXPLMOVE.
            Assert.Equal(GameInput.MaxPlMove, cmd.SideMove);
        }
        finally
        {
            Keys[DoomKeys.Strafe] = false;
        }
    }

    [Fact]
    public void MouseX_consumed_after_each_tic()
    {
        ResetInput();
        GameInput.MouseSensitivity = 5;
        GameInput.RespondMouse(new DoomEvent(EventType.Mouse, 0, 30, 0));

        _ = Build();
        var cmd = Build();                  // no new motion

        Assert.Equal(0, cmd.AngleTurn);     // mousex was zeroed
    }

    [Fact]
    public void ResetInput_clears_all_state()
    {
        ResetInput();
        GameInput.RespondMouse(new DoomEvent(EventType.Mouse, 7, 50, 50));
        GameInput.RespondJoystick(new DoomEvent(EventType.Joystick, 15, 1, -1));

        GameInput.ResetInput();

        Assert.Equal(0, GameInput.MouseButtons);
        Assert.Equal(0, GameInput.JoyButtons);
        Assert.Equal(0, GameInput.MouseX);
        Assert.Equal(0, GameInput.MouseY);
        Assert.Equal(0, GameInput.JoyXMove);
        Assert.Equal(0, GameInput.JoyYMove);
    }

    // ------------------------------------------------------------------
    // Turbo scaling (d_main.c:884-901)
    // ------------------------------------------------------------------

    [Fact]
    public void Turbo_scales_movement_tables()
    {
        ResetInput();
        GameInput.Turbo = 200;
        GameInput.ApplyTurbo();

        try
        {
            Assert.Equal(0x19 * 2, GameInput.ForwardMove[0]);
            Assert.Equal(0x32 * 2, GameInput.ForwardMove[1]);
            Assert.Equal(0x18 * 2, GameInput.SideMove[0]);
            Assert.Equal(0x28 * 2, GameInput.SideMove[1]);
        }
        finally
        {
            GameInput.Turbo = 100;
            GameInput.ApplyTurbo();
        }
    }

    [Fact]
    public void Turbo_clamped_to_10_400()
    {
        ResetInput();
        GameInput.Turbo = 1000;
        GameInput.ApplyTurbo();
        Assert.Equal(0x32 * 4, GameInput.ForwardMove[1]);   // 400%

        ResetInput();
        GameInput.Turbo = 1;
        GameInput.ApplyTurbo();
        Assert.Equal(0x19 * 10 / 100, GameInput.ForwardMove[0]);    // 10%
    }

    // ------------------------------------------------------------------
    // Double-click use (g_game.c:352-398)
    // ------------------------------------------------------------------

    [Fact]
    public void Forward_double_click_issues_use()
    {
        ResetInput();
        GameInput.MouseBForward = 2;
        var cmd = new TicCmd();

        // Press/release with >1-tic gaps (g_game.c:352-372): each press
        // transition detected with dclicktime>1 counts a click; the
        // second counted press issues BT_USE.
        for (var step = 0; step < 11; step++)
        {
            var buttons = step switch
            {
                0 => 4, 1 => 0, 2 => 0, 3 => 4, 4 => 0, 5 => 0, 6 => 0,
                7 => 4, 8 => 0, 9 => 0, 10 => 4, _ => 0,
            };
            GameInput.RespondMouse(new DoomEvent(EventType.Mouse, buttons, 0, 0));
            GameInput.BuildTiccmd(cmd, Keys, 1);
        }

        Assert.Equal(TicCmdButtons.Use, cmd.Buttons & TicCmdButtons.Use);
    }
}
