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
//      DOOM-040d: heads-up display — HU_Ticker / HU_Drawer
//      (hu_stuff.c:486-616). Headless: the message queue and timers
//      live here; the renderer reads the snapshot.
//
//-----------------------------------------------------------------------------

using Serilog;
using Serilog.Events;

namespace DoomSharp.Game;

/// <summary>
/// HU_ (hu_stuff.c) — top-left pickup/secret messages. Headless: the
/// Drawer returns the current message for the renderer.
/// </summary>
public static class Hud
{
    private static ILogger Log => Serilog.Log.ForContext(typeof(Hud));

    /// <summary>hu_msg timeout (HU_MSGTIMEOUT, hu_stuff.h).</summary>
    public const int MsgTimeout = 4 * 35;

    /// <summary>Current message being displayed (hu_msg).</summary>
    public static string? CurrentMessage;

    /// <summary>message counter (hu_stuff.c:505-560).</summary>
    public static int MsgCounter;

    /// <summary>showMessages (m_menu.c:77) — messages toggle.</summary>
    public static bool ShowMessages = true;

    /// <summary>
    /// HU_Ticker (hu_stuff.c:505-560): drains player.Message into the
    /// display slot and counts down the timeout.
    /// </summary>
    public static void Ticker()
    {
        var player = GameContext.Players[GameContext.ConsolePlayer];
        if (player is null)
        {
            return;
        }

        // new message? (hu_stuff.c:520-560)
        if (player.Message is { } msg)
        {
            CurrentMessage = msg;
            player.Message = null;
            MsgCounter = MsgTimeout;
        }

        if (--MsgCounter < 0)
        {
            MsgCounter = 0;
            CurrentMessage = null;
        }
    }

    /// <summary>HU_Start (hu_stuff.c:419-484): reset per-level state.</summary>
    public static void Start()
    {
        CurrentMessage = null;
        MsgCounter = 0;
    }

    /// <summary>HU_Drawer (hu_stuff.c:486-503): the renderer reads this.</summary>
    public static string? Drawer() => ShowMessages ? CurrentMessage : null;
}
