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
//      DOOM-040d: intermission — WI_Ticker / WI_Drawer state machine
//      (wi_stuff.c:1318-1547, single-player stats path). Headless: the
//      counters and state transitions live here; the renderer reads
//      the snapshot.
//
//-----------------------------------------------------------------------------

using Serilog;
using Serilog.Events;

namespace DoomSharp.Game;

/// <summary>stateenum_t (wi_stuff.c:160-166).</summary>
public enum WiState
{
    /// <summary>No state — splash wait state.</summary>
    NoState,
    /// <summary>Counting up the stats.</summary>
    StatCount,
    /// <summary>Showing next location.</summary>
    ShowNextLoc,
}

/// <summary>
/// WI_ (wi_stuff.c) — the intermission tally screen: kill/item/secret
/// percentage counters with the accelerated-count animation, par-time
/// comparison, and the "entering" splash. Headless.
/// </summary>
public static class Intermission
{
    private static ILogger Log => Serilog.Log.ForContext(typeof(Intermission));

    // ---- state (wi_stuff.c:309-330) ----------------------------------------

    public static WiState State;
    public static int NgState;
    public static int AccelerateStage;
    public static int NoStateTic;
    public static int CntKills;
    public static int CntItems;
    public static int CntSecret;
    public static int CntTime;
    public static int CntPar;
    public static WbStartStruct Wbs = new();

    private static bool LastAttackDown;
    private static bool LastUse;

    /// <summary>WAIT (wi_stuff.c:318) — NoState pause tics.</summary>
    public const int Wait = 150;

    /// <summary>SHOWNEXTLOCDELAY (wi_stuff.c:317).</summary>
    public const int ShowNextLocDelay = 3 * 35;

    // ------------------------------------------------------------------
    // WI_Start (wi_stuff.c:1503-1547)
    // ------------------------------------------------------------------

    /// <summary>WI_Start (wi_stuff.c:1503-1547): snapshot the wminfo.</summary>
    public static void Start(WbStartStruct wb)
    {
        Wbs = wb;
        State = WiState.StatCount;
        AccelerateStage = 0;
        CntKills = CntItems = CntSecret = -1;
        CntTime = CntPar = -1;
        NgState = 1;
        LastAttackDown = LastUse = false;
    }

    /// <summary>WI_End (wi_stuff.c:724-728).</summary>
    public static void End()
    {
    }

    // ------------------------------------------------------------------
    // WI_Ticker (wi_stuff.c:1503-1547)
    // ------------------------------------------------------------------

    /// <summary>WI_Ticker (wi_stuff.c:1503-1547).</summary>
    public static void Ticker()
    {
        CheckForAccelerate();

        switch (State)
        {
            case WiState.StatCount:
                UpdateStats();
                break;

            case WiState.ShowNextLoc:
                UpdateShowNextLoc();
                break;

            case WiState.NoState:
                UpdateNoState();
                break;
        }
    }

    /// <summary>WI_checkForAccelerate (wi_stuff.c:1470-1500).</summary>
    private static void CheckForAccelerate()
    {
        var player = GameContext.Players[GameContext.ConsolePlayer];
        if (player is null)
        {
            return;
        }

        if ((player.Cmd.Buttons & TicCmdButtons.Attack) != 0)
        {
            if (!LastAttackDown)
            {
                AccelerateStage = 1;
            }

            LastAttackDown = true;
        }
        else
        {
            LastAttackDown = false;
        }

        if ((player.Cmd.Buttons & TicCmdButtons.Use) != 0)
        {
            if (!LastUse)
            {
                AccelerateStage = 1;
            }

            LastUse = true;
        }
        else
        {
            LastUse = false;
        }
    }

    // ------------------------------------------------------------------
    // WI_updateStats (wi_stuff.c:1330-1436) — single-player tally
    // ------------------------------------------------------------------

    /// <summary>WI_updateStats (wi_stuff.c:1330-1436).</summary>
    private static void UpdateStats()
    {
        if (NgState == 1)
        {
            // init counters
            CntKills = 0;
            CntItems = 0;
            CntSecret = 0;
            CntTime = 0;
            CntPar = 0;
            NgState = 2;
        }

        if (NgState == 2)
        {
            // count kills/items/secrets up (wi_stuff.c:1136-1160)
            if ((GameContext.GameTic & 3) == 0)
            {
                CntKills += 2;
                CntItems += 2;
                CntSecret += 2;

                var kills = Percent(Wbs.Plyr[0].Skills, Wbs.MaxKills);
                var items = Percent(Wbs.Plyr[0].SItems, Wbs.MaxItems);
                var secret = Percent(Wbs.Plyr[0].SSecret, Wbs.MaxSecret);

                if (CntKills >= kills)
                {
                    CntKills = kills;
                }

                if (CntItems >= items)
                {
                    CntItems = items;
                }

                if (CntSecret >= secret)
                {
                    CntSecret = secret;
                }

                if (CntKills >= kills && CntItems >= items && CntSecret >= secret)
                {
                    NgState = 4;
                }
            }
        }
        else if (NgState == 4)
        {
            // count up time and par (wi_stuff.c:1162-1200)
            if ((GameContext.GameTic & 3) == 0)
            {
                CntTime += 3;
                if (CntTime >= Wbs.Plyr[0].STime)
                {
                    CntTime = Wbs.Plyr[0].STime;
                }

                CntPar += 3;
                if (CntPar >= Wbs.ParTime / 35)
                {
                    CntPar = Wbs.ParTime / 35;
                }
            }

            if (CntTime >= Wbs.Plyr[0].STime && CntPar >= Wbs.ParTime / 35)
            {
                NgState = 6;
            }
        }
        else if (NgState == 6)
        {
            // wait a beat, then show the next location
            if (++NoStateTic >= Wait)
            {
                InitShowNextLoc();
            }
        }
        else if (NgState == 10)
        {
            // wait for accelerate or timeout
            if (AccelerateStage != 0 || GameContext.GameTic >= 6 * 35)
            {
                GameLoop.WorldDone();
            }
        }
    }

    /// <summary>
    /// Percentage with 0-total division safety (the C divides by
    /// wbs->maxkills etc., which can be 0 on monster-free maps).
    /// </summary>
    public static int Percent(int value, int total) => total == 0 ? 100 : (value * 100) / total;

    // ------------------------------------------------------------------
    // NoState / ShowNextLoc (wi_stuff.c:724-812)
    // ------------------------------------------------------------------

    private static void InitNoState()
    {
        State = WiState.NoState;
        NoStateTic = Wait;
    }

    private static void UpdateNoState()
    {
        UpdateAnimatedBack();
        if (--NoStateTic == 0)
        {
            GameLoop.WorldDone();
        }
    }

    private static void InitShowNextLoc()
    {
        State = WiState.ShowNextLoc;
        NoStateTic = ShowNextLocDelay;
    }

    private static void UpdateShowNextLoc()
    {
        UpdateAnimatedBack();
        if (--NoStateTic == 0 || AccelerateStage != 0)
        {
            InitNoState();
        }
    }

    private static void UpdateAnimatedBack()
    {
        // The splat/pointer animation is renderer-side (WI_drawAnimatedBack).
    }

    // ------------------------------------------------------------------
    // WI_Drawer snapshot (wi_stuff.c:1436-1468)
    // ------------------------------------------------------------------

    /// <summary>WI_drawStats snapshot: the renderer reads these.</summary>
    public static (int Kills, int Items, int Secrets, int Time, int Par) Drawer() =>
        (CntKills, CntItems, CntSecret, CntTime, CntPar);
}
