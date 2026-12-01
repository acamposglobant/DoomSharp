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
//      DOOM-040d: finale — F_StartFinale / F_Ticker / F_TextWrite
//      (f_finale.c:94-300). Headless: text timing and the cast
//      sequence state live here; the renderer reads the snapshot.
//
//-----------------------------------------------------------------------------

using DoomSharp.Core;
using Serilog;
using Serilog.Events;

namespace DoomSharp.Game;

/// <summary>
/// F_ (f_finale.c) — the story text and cast sequence after the last
/// level of an episode. Headless: text timing and stage transitions
/// live here; the renderer reads the snapshot.
/// </summary>
public static class Finale
{
    private static ILogger Log => Serilog.Log.ForContext(typeof(Finale));

    // ---- finale state (f_finale.c:52-60) -----------------------------------

    /// <summary>finalestage (f_finale.c:52): 0=text, 1=art, 2=cast.</summary>
    public static int FinaleStage;

    /// <summary>finalecount (f_finale.c:54).</summary>
    public static int FinaleCount;

    /// <summary>finaletext/finaleflat (f_finale.c:56-57).</summary>
    public static string FinaleText = string.Empty;
    public static string FinaleFlat = string.Empty;

    /// <summary>TEXTSPEED/TEXTWAIT (f_finale.c:56-57).</summary>
    public const int TextSpeed = 3;
    public const int TextWait = 250;

    // ---- cast sequence (f_finale.c:60-90) ----------------------------------

    /// <summary>castinfo_t (f_finale.c:60-70).</summary>
    public sealed record CastInfo(string Name, int Type);

    public static readonly CastInfo[] CastOrder =
    [
        new("Zombieman", MobjType.Posessed),
        new("Shotgun Guy", MobjType.ShotGuy),
        new("Heavy Weapon Dude", 10),       // MT_CHAINGUY
        new("Imp", (int)MobjType.Troop),
        new("Demon", (int)MobjType.Shadows),
        new("Lost Soul", (int)MobjType.Skull),
        new("Cacodemon", (int)MobjType.Head),
        new("Baron of Hell", (int)MobjType.Bruiser),
        new("Our Hero...", (int)MobjType.Player),
    ];

    public static int CastNum;
    public static int CastTics;
    public static Mobj? CastMobj;
    public static bool CastAtEnd;

    // ------------------------------------------------------------------
    // F_StartFinale (f_finale.c:96-190)
    // ------------------------------------------------------------------

    /// <summary>F_StartFinale (f_finale.c:96-190).</summary>
    public static void StartFinale()
    {
        GameLoop.GameAction = GameAction.Nothing;
        GameLoop.GameState = GameState.Finale;
        GameLoop.ViewActive = false;

        // pick the text by episode/map (f_finale.c:100-190)
        var mode = GameContext.GameMode;
        var map = GameLoop.GameMap;

        if (mode == GameMode.Commercial)
        {
            switch (map)
            {
                case 6:
                    FinaleText = "C1TEXT";
                    FinaleFlat = "FLOOR4_8";
                    break;
                case 11:
                    FinaleText = "C2TEXT";
                    FinaleFlat = "GRNROCK";
                    break;
                case 20:
                    FinaleText = "C3TEXT";
                    FinaleFlat = "FLOOR5_9";
                    break;
                case 30:
                    FinaleText = "C4TEXT";
                    FinaleFlat = "RROCK19";
                    break;
                case 15:
                    FinaleText = "C4TEXT";
                    FinaleFlat = "RROCK19";
                    break;
                case 31:
                    FinaleText = "C5TEXT";
                    FinaleFlat = "RROCK10";
                    break;
                case 32:
                    FinaleText = "C6TEXT";
                    FinaleFlat = "SFLR6_4";
                    break;
            }
        }
        else
        {
            switch (GameLoop.GameEpisode)
            {
                case 1:
                    FinaleText = "E1TEXT";
                    FinaleFlat = "FLOOR4_8";
                    break;
                case 2:
                    FinaleText = "E2TEXT";
                    FinaleFlat = "SFLR6_1";
                    break;
                case 3:
                    FinaleText = "E3TEXT";
                    FinaleFlat = "FLOOR5_9";
                    break;
                case 4:
                    FinaleText = "E4TEXT";
                    FinaleFlat = "FLOOR5_9";
                    break;
            }
        }

        FinaleStage = 0;
        FinaleCount = 0;
        CastNum = 0;
        CastMobj = null;
        CastAtEnd = false;
    }

    // ------------------------------------------------------------------
    // F_Ticker (f_finale.c:207-260)
    // ------------------------------------------------------------------

    /// <summary>F_Ticker (f_finale.c:207-260).</summary>
    public static void Ticker()
    {
        FinaleCount++;

        if (FinaleStage == 2)
        {
            CastTicker();
        }

        // check for skipping (f_finale.c:213-230)
        var player = GameContext.Players[GameContext.ConsolePlayer];
        if (player is { } p)
        {
            var press = (p.Cmd.Buttons & (TicCmdButtons.Attack | TicCmdButtons.Use)) != 0;

            if (FinaleStage == 2)
            {
                // F_CastResponder: fire = next monster
                if (press)
                {
                    NextCast();
                }
            }
            else if (FinaleStage == 0 && FinaleCount > (FinaleText.Length * TextSpeed) + TextWait)
            {
                // advance to the art screen (f_finale.c:241-246)
                FinaleCount = 0;
                FinaleStage = 1;
            }
            else if (FinaleStage == 1 && FinaleCount > 50)
            {
                // F_Ticker: after the art screen, world done
                GameLoop.WorldDone();
            }
        }
    }

    // ------------------------------------------------------------------
    // F_CastTicker (f_finale.c:352-420) — the monster cast sequence
    // ------------------------------------------------------------------

    /// <summary>F_CastTicker (f_finale.c:352-420).</summary>
    private static void CastTicker()
    {
        if (--CastTics > 0)
        {
            return;
        }

        if (CastMobj is { } cast)
        {
            cast.Tics = 255;
            cast.StateIndex = InfoTables.States[cast.StateIndex].NextState;
            CastTics = InfoTables.States[cast.StateIndex].Tics;
        }
    }

    /// <summary>F_CastResponder fire → next monster (f_finale.c:195-205).</summary>
    private static void NextCast()
    {
        CastNum++;
        if (CastNum >= CastOrder.Length)
        {
            CastAtEnd = true;
            return;
        }

        SpawnCastMobj();
    }

    private static void SpawnCastMobj()
    {
        var info = CastOrder[CastNum];
        CastMobj = MapObject.SpawnMobj(0, 0, 0, info.Type);
        CastTics = InfoTables.States[CastMobj.StateIndex].Tics;
    }

    // ---- text drawing snapshot (f_finale.c:261-300) ------------------------

    /// <summary>F_TextWrite snapshot: chars revealed so far.</summary>
    public static int TextChars => Math.Max(0, (FinaleCount - 10) / TextSpeed);

    /// <summary>F_Drawer snapshot for the renderer.</summary>
    public static (int Stage, int Count, string Text, string Flat) Drawer() =>
        (FinaleStage, FinaleCount, FinaleText, FinaleFlat);
}
