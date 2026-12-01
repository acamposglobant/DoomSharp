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
//      DOOM-040d: the full game state machine — gamestate_t lifecycle,
//      G_Ticker (g_game.c:617-760), G_DoNewGame / G_DoLoadLevel /
//      G_DoCompleted / G_DoWorldDone / G_DoReborn, the attract loop
//      (D_PageTicker / D_DoAdvanceDemo, d_main.c:414-530), and the
//      vanilla .lmp demo playback path (G_DoPlayDemo /
//      G_CheckDemoStatus). Headless: no renderer or windowing here.
//
//-----------------------------------------------------------------------------

using DoomSharp.Core;
using Serilog;
using Serilog.Events;

namespace DoomSharp.Game;

/// <summary>gamestate_t (d_main.h:31-38).</summary>
public enum GameState
{
    Level,
    Intermission,
    Finale,
    DemoScreen,
}

/// <summary>gameaction_t (d_main.h:41-53).</summary>
public enum GameAction
{
    Nothing,
    LoadLevel,
    NewGame,
    LoadGame,
    SaveGame,
    PlayDemo,
    Completed,
    Victory,
    WorldDone,
    Screenshot,
}

/// <summary>wbplayerstruct_t (d_player.h).</summary>
public sealed class WbPlayer
{
    public bool In;
    public int Skills;
    public int SItems;
    public int SSecret;
    public int STime;
    public int[] Frags = new int[GameContext.MaxPlayers];
}

/// <summary>wbstartstruct_t (wi_stuff.h) — the intermission data block.</summary>
public sealed class WbStartStruct
{
    public int Epsd;
    public int Last;
    public int Next;
    public int MaxKills;
    public int MaxItems;
    public int MaxSecret;
    public int MaxFrags;
    public int ParTime;
    public int Pnum;
    public int DidSecret;
    public readonly WbPlayer[] Plyr = [new(), new(), new(), new()];
}

/// <summary>
/// G_ (g_game.c) — the game state machine: gameaction/gamestate, the
/// G_Do* transitions, par times, demo playback, and the per-tic
/// dispatch to P/ST/HU/WI/F tickers. All headless.
/// </summary>
public static class GameLoop
{
    private static ILogger Log => Serilog.Log.ForContext(typeof(GameLoop));

    // ---- gamestate_t / gameaction_t (g_game.c:97-98) -----------------------

    public static GameState GameState;
    public static GameAction GameAction;

    /// <summary>wipegamestate (g_game.c:443) — -1 forces a wipe.</summary>
    public static int WipeGameState = -1;

    /// <summary>usergame (g_game.c:100) — false during demos/title.</summary>
    public static bool UserGame;

    /// <summary>paused (g_game.c:107).</summary>
    public static bool Paused;

    /// <summary>viewactive (g_game.c:110).</summary>
    public static bool ViewActive = true;

    /// <summary>netgame (g_game.c:99) — DOOM-040e sets this for real.</summary>
    public static bool NetGame;

    // ---- level identity (g_game.c:100-104) ---------------------------------

    public static int GameEpisode;
    public static int GameMap;
    public static int LevelStartTic;
    public static bool SecretExit;

    // ---- demo state (g_game.c:96-101, 1487-1488) ---------------------------

    public static bool DemoPlayback;
    public static bool DemoRecording;
    public static bool TimingDemo;
    public static bool Singletics;
    public static bool SingleDemo;
    public static byte[]? DemoBuffer;
    public static int DemoP;
    public static string DefDemoName = string.Empty;
    public const byte DemoMarker = 0x80;

    /// <summary>VERSION (d_main.h:24) — the demo format version byte.</summary>
    public const byte DemoVersion = 110;

    /// <summary>Set when a demo ends so the host can advance the attract loop.</summary>
    public static bool DemoEnded;

    /// <summary>Set when a demo/quit path requests host shutdown (I_Quit).</summary>
    public static bool QuitRequested;

    // ---- sendpause/sendsave (g_game.c:180-181, wired from DOOM-040c) -------

    public static bool SendPause;
    public static bool SendSave;

    /// <summary>savegameslot (g_game.c:107) + description.</summary>
    public static int SaveGameSlot;
    public static string SaveDescription = string.Empty;

    // ---- par times (g_game.c:1008-1022) ------------------------------------

    /// <summary>pars[4][10] — DOOM 1 par times in seconds.</summary>
    public static readonly int[][] Pars =
    [
        [0],
        [0, 30, 75, 120, 90, 165, 180, 180, 30, 165],
        [0, 90, 90, 90, 120, 90, 360, 240, 30, 170],
        [0, 90, 45, 90, 150, 90, 90, 165, 30, 135],
    ];

    /// <summary>cpars[32] — DOOM II par times.</summary>
    public static readonly int[] CPars =
    [
        30, 90, 120, 120, 90, 150, 120, 120, 270, 90,      //  1-10
        210, 150, 150, 150, 210, 150, 420, 150, 210, 150,  // 11-20
        240, 150, 180, 150, 150, 300, 330, 420, 300, 180,  // 21-30
        120, 30,                                           // 31-32
    ];

    // ---- intermission data (wminfo, wi_stuff.h) ----------------------------

    public static readonly WbStartStruct Wminfo = new();

    // ---- host hooks (ADR-005 boundary: WAD/renderer live above the core) ---

    /// <summary>
    /// Host callback: load and set up level (gameepisode, gamemap,
    /// gameskill) — P_SetupLevel. Must spawn the player and reset
    /// per-level state.
    /// </summary>
    public static Action<int, int>? LoadLevelHook;

    /// <summary>Demo lump provider (W_CacheLumpName); tests pass raw bytes.</summary>
    public static Func<string, byte[]>? CacheLumpNameHook;

    // ------------------------------------------------------------------
    // G_Ticker (g_game.c:617-760)
    // ------------------------------------------------------------------

    /// <summary>
    /// G_Ticker: drains the gameaction queue, reads demo ticcmds, checks
    /// the special buttons (BTS_PAUSE/BTS_SAVEGAME), and dispatches the
    /// per-state tickers.
    /// </summary>
    public static void Ticker()
    {
        // do player reborns if needed (g_game.c:610-615)
        for (var i = 0; i < GameContext.MaxPlayers; i++)
        {
            if (GameContext.PlayerInGame[i] && GameContext.Players[i] is { } rp
                && rp.PlayerState == PlayerState.Reborn)
            {
                DoReborn(i);
            }
        }

        // do player reborn / level reload actions (g_game.c:617-648)
        while (GameAction != GameAction.Nothing)
        {
            var action = GameAction;
            GameAction = GameAction.Nothing;
            switch (action)
            {
                case GameAction.LoadLevel:
                    DoLoadLevel();
                    break;
                case GameAction.NewGame:
                    DoNewGame();
                    break;
                case GameAction.PlayDemo:
                    DoPlayDemo();
                    break;
                case GameAction.Completed:
                    DoCompleted();
                    break;
                case GameAction.Victory:
                    Finale.StartFinale();
                    break;
                case GameAction.WorldDone:
                    DoWorldDone();
                    break;
                case GameAction.LoadGame:
                case GameAction.SaveGame:
                case GameAction.Screenshot:
                    // Save/load needs a serialization layer (out of scope
                    // for DOOM-040d); consume the action.
                    break;
            }
        }

        // get commands: demo playback overrides the built ticcmd
        for (var i = 0; i < GameContext.MaxPlayers; i++)
        {
            if (!GameContext.PlayerInGame[i] || GameContext.Players[i] is not { } player)
            {
                continue;
            }

            if (DemoPlayback)
            {
                ReadDemoTiccmd(player.Cmd);
            }

            // check for turbo cheats (g_game.c:672-681)
            if (player.Cmd.ForwardMove > 0x20
                && (GameContext.GameTic & 31) == 0
                && ((GameContext.GameTic >> 5) & 3) == i)
            {
                player.Message = $"{GameContext.PlayerNames[i]} is turbo!";
            }
        }

        // check for special buttons (g_game.c:719-746)
        for (var i = 0; i < GameContext.MaxPlayers; i++)
        {
            if (!GameContext.PlayerInGame[i] || GameContext.Players[i] is not { } p)
            {
                continue;
            }

            if ((p.Cmd.Buttons & TicCmdButtons.Special) != 0)
            {
                switch (p.Cmd.Buttons & TicCmdButtons.SpecialMask)
                {
                    case TicCmdButtons.BtsPause:
                        Paused ^= true;
                        break;

                    case TicCmdButtons.BtsSaveGame:
                        SaveGameSlot = (p.Cmd.Buttons & TicCmdButtons.BtsSaveMask) >> TicCmdButtons.BtsSaveShift;
                        GameAction = GameAction.SaveGame;
                        break;
                }
            }
        }

        // do main actions (g_game.c:727-759)
        switch (GameState)
        {
            case GameState.Level:
                GameTicker.Ticker();
                StatusBar.Ticker();
                Hud.Ticker();
                break;

            case GameState.Intermission:
                Intermission.Ticker();
                break;

            case GameState.Finale:
                Finale.Ticker();
                break;

            case GameState.DemoScreen:
                PageTicker();
                break;
        }

        GameContext.GameTic++;
    }

    // ------------------------------------------------------------------
    // G_DoLoadLevel (g_game.c:440-489)
    // ------------------------------------------------------------------

    private static void DoLoadLevel()
    {
        GameAction = GameAction.Nothing;

        LevelStartTic = GameContext.GameTic;

        if ((int)WipeGameState == (int)GameState.Level)
        {
            WipeGameState = -1;             // force a wipe
        }

        GameState = GameState.Level;

        for (var i = 0; i < GameContext.MaxPlayers; i++)
        {
            if (GameContext.PlayerInGame[i] && GameContext.Players[i] is { } p
                && p.PlayerState == PlayerState.Dead)
            {
                p.PlayerState = PlayerState.Reborn;
            }

            if (GameContext.Players[i] is { } pl)
            {
                Array.Clear(pl.Frags);
            }
        }

        LoadLevelHook?.Invoke(GameEpisode, GameMap);

        // clear cmd building stuff (g_game.c:483-486)
        GameInput.ResetInput();
        SendPause = false;
        SendSave = false;
        Paused = false;
    }

    // ------------------------------------------------------------------
    // G_DoNewGame / G_DeferedInitNew / G_InitNew (g_game.c:830-860, 1380-1500)
    // ------------------------------------------------------------------

    public static int PendingSkill;
    public static int PendingEpisode;
    public static int PendingMap;

    /// <summary>G_DeferedInitNew (g_game.c:830-836).</summary>
    public static void DeferedInitNew(SkillKind skill, int episode, int map)
    {
        PendingSkill = Math.Clamp((int)skill, 0, 4);
        PendingEpisode = episode;
        PendingMap = map;
        GameAction = GameAction.NewGame;
    }

    private static void DoNewGame()
    {
        GameAction = GameAction.Nothing;
        GameContext.GameTic = 0;
        InitNew((SkillKind)PendingSkill, PendingEpisode, PendingMap);
    }

    /// <summary>
    /// G_InitNew (g_game.c:1380-1500) minus the WAD-dependent sky setup
    /// (the host's LoadLevelHook handles textures). Nightmare speedups
    /// mutate the shared state tables exactly like the C — here via a
    /// mutable overlay, because the C# tables are immutable records.
    /// </summary>
    public static void InitNew(SkillKind skill, int episode, int map)
    {
        if (GameContext.FastParm || (skill == SkillKind.Nightmare && GameContext.GameSkill != SkillKind.Nightmare))
        {
            for (var i = PlayerStates.SargRun1; i <= PlayerStates.SargPain2; i++)
            {
                InfoTables.States[i] = InfoTables.States[i] with { Tics = InfoTables.States[i].Tics >> 1 };
            }

            InfoTables.MobjInfo[(int)MobjType.BruiserShot] = InfoTables.MobjInfo[(int)MobjType.BruiserShot] with { Speed = 20 * FixedPoint.FracUnit };
            InfoTables.MobjInfo[(int)MobjType.HeadShot] = InfoTables.MobjInfo[(int)MobjType.HeadShot] with { Speed = 20 * FixedPoint.FracUnit };
            InfoTables.MobjInfo[(int)MobjType.TroopShot] = InfoTables.MobjInfo[(int)MobjType.TroopShot] with { Speed = 20 * FixedPoint.FracUnit };
        }
        else if (skill != SkillKind.Nightmare && GameContext.GameSkill == SkillKind.Nightmare)
        {
            for (var i = PlayerStates.SargRun1; i <= PlayerStates.SargPain2; i++)
            {
                InfoTables.States[i] = InfoTables.States[i] with { Tics = InfoTables.States[i].Tics << 1 };
            }

            InfoTables.MobjInfo[(int)MobjType.BruiserShot] = InfoTables.MobjInfo[(int)MobjType.BruiserShot] with { Speed = 15 * FixedPoint.FracUnit };
            InfoTables.MobjInfo[(int)MobjType.HeadShot] = InfoTables.MobjInfo[(int)MobjType.HeadShot] with { Speed = 10 * FixedPoint.FracUnit };
            InfoTables.MobjInfo[(int)MobjType.TroopShot] = InfoTables.MobjInfo[(int)MobjType.TroopShot] with { Speed = 10 * FixedPoint.FracUnit };
        }

        // force players to be initialized upon first level load
        for (var i = 0; i < GameContext.MaxPlayers; i++)
        {
            if (GameContext.Players[i] is { } p)
            {
                p.PlayerState = PlayerState.Reborn;
            }
        }

        UserGame = true;                    // will be set false if a demo
        Paused = false;
        DemoPlayback = false;
        ViewActive = true;
        GameEpisode = episode;
        GameMap = map;
        GameContext.GameSkill = skill;

        DoLoadLevel();
    }

    // ------------------------------------------------------------------
    // G_DoReborn (g_game.c:912-960)
    // ------------------------------------------------------------------

    /// <summary>G_DoReborn (g_game.c:912-918): single player reloads the level.</summary>
    public static void DoReborn(int playerNum)
    {
        if (!NetGame)
        {
            // reload the level from scratch
            GameAction = GameAction.LoadLevel;
        }

        // netgame respawn is DOOM-040e (network play).
    }

    // ------------------------------------------------------------------
    // Exit / completion (g_game.c:1005-1160)
    // ------------------------------------------------------------------

    /// <summary>G_ExitLevel (g_game.c:1012-1016).</summary>
    public static void ExitLevel()
    {
        SecretExit = false;
        GameAction = GameAction.Completed;
    }

    /// <summary>G_SecretExitLevel (g_game.c:1016-1024).</summary>
    public static void SecretExitLevel()
    {
        // IF NO WOLF3D LEVELS, NO SECRET EXIT!
        if (GameContext.GameMode == GameMode.Commercial
            && GameContext.Wad?.CheckNumForName("map31") < 0)
        {
            SecretExit = false;
        }
        else
        {
            SecretExit = true;
        }

        GameAction = GameAction.Completed;
    }

    /// <summary>G_DoCompleted (g_game.c:1014-1140).</summary>
    private static void DoCompleted()
    {
        GameAction = GameAction.Nothing;

        for (var i = 0; i < GameContext.MaxPlayers; i++)
        {
            if (GameContext.PlayerInGame[i])
            {
                PlayerTic.FinishLevel(GameContext.Players[i]!);
            }
        }

        if (GameContext.GameMode != GameMode.Commercial)
        {
            switch (GameMap)
            {
                case 8:
                    GameAction = GameAction.Victory;
                    return;
                case 9:
                    for (var i = 0; i < GameContext.MaxPlayers; i++)
                    {
                        GameContext.Players[i]!.DidSecret = true;
                    }

                    break;
            }
        }

        Wminfo.DidSecret = GameContext.Players[0]?.DidSecret == true ? 1 : 0;
        Wminfo.Epsd = GameEpisode - 1;
        Wminfo.Last = GameMap - 1;

        // wminfo.next is 0 biased, unlike gamemap
        if (GameContext.GameMode == GameMode.Commercial)
        {
            if (SecretExit)
            {
                switch (GameMap)
                {
                    case 15: Wminfo.Next = 30; break;
                    case 31: Wminfo.Next = 31; break;
                }
            }
            else
            {
                switch (GameMap)
                {
                    case 31:
                    case 32:
                        Wminfo.Next = 15;
                        break;
                    default:
                        Wminfo.Next = GameMap;
                        break;
                }
            }
        }
        else
        {
            if (SecretExit)
            {
                Wminfo.Next = 8;            // go to secret level
            }
            else if (GameMap == 9)
            {
                // returning from secret level
                Wminfo.Next = GameEpisode switch
                {
                    1 => 3,
                    2 => 5,
                    3 => 6,
                    4 => 2,
                    _ => 3,
                };
            }
            else
            {
                Wminfo.Next = GameMap;      // go to next level
            }
        }

        Wminfo.MaxKills = MapObject.TotalKills;
        Wminfo.MaxItems = MapObject.TotalItems;
        Wminfo.MaxSecret = MapObject.TotalSecret;
        Wminfo.MaxFrags = 0;
        Wminfo.ParTime = GameContext.GameMode == GameMode.Commercial
            ? 35 * CPars[GameMap - 1]
            : 35 * Pars[GameEpisode][GameMap];
        Wminfo.Pnum = 0;

        for (var i = 0; i < GameContext.MaxPlayers; i++)
        {
            if (!GameContext.PlayerInGame[i])
            {
                continue;
            }

            var p = GameContext.Players[i]!;
            Wminfo.Plyr[i].In = true;
            Wminfo.Plyr[i].Skills = p.KillCount;
            Wminfo.Plyr[i].SItems = p.ItemCount;
            Wminfo.Plyr[i].SSecret = p.SecretCount;
            Wminfo.Plyr[i].STime = MapObject.LevelTime;
            Wminfo.Plyr[i].Frags = p.Frags;
        }

        GameState = GameState.Intermission;
        ViewActive = false;

        Intermission.Start(Wminfo);
    }

    /// <summary>G_WorldDone (g_game.c:1133-1152).</summary>
    public static void WorldDone()
    {
        GameAction = GameAction.WorldDone;

        if (SecretExit)
        {
            GameContext.Players[0]!.DidSecret = true;
        }

        if (GameContext.GameMode == GameMode.Commercial)
        {
            switch (GameMap)
            {
                case 15:
                case 31:
                    if (!SecretExit)
                    {
                        break;
                    }

                    goto case 6;
                case 6:
                case 11:
                case 20:
                case 30:
                    Finale.StartFinale();
                    break;
            }
        }
    }

    /// <summary>G_DoWorldDone (g_game.c:1154-1162).</summary>
    private static void DoWorldDone()
    {
        GameState = GameState.Level;
        GameMap = Wminfo.Next + 1;
        DoLoadLevel();
        GameAction = GameAction.Nothing;
        ViewActive = true;
    }

    // ------------------------------------------------------------------
    // Demo playback (g_game.c:1490-1690)
    // ------------------------------------------------------------------

    /// <summary>G_DeferedPlayDemo (g_game.c:1568-1572).</summary>
    public static void DeferedPlayDemo(string name)
    {
        DefDemoName = name;
        GameAction = GameAction.PlayDemo;
    }

    /// <summary>
    /// Test hook: plays a demo from raw bytes instead of a WAD lump
    /// (the C reads the lump in G_DoPlayDemo; tests inject the bytes).
    /// </summary>
    public static void PlayDemoBuffer(byte[] data)
    {
        DefDemoName = "__buffer__";
        DemoLumpHook = () => data;
        GameAction = GameAction.PlayDemo;
    }

    /// <summary>Test hook: raw demo bytes override the WAD lookup.</summary>
    public static Func<byte[]>? DemoLumpHook;

    /// <summary>G_DoPlayDemo (g_game.c:1578-1630).</summary>
    private static void DoPlayDemo()
    {
        GameAction = GameAction.Nothing;

        var data = DemoLumpHook?.Invoke() ?? CacheLumpNameHook?.Invoke(DefDemoName);
        if (data is null || data.Length < 13)
        {
            Log.Warning("G_DoPlayDemo: demo {Name} missing or truncated", DefDemoName);
            CheckDemoStatus();
            return;
        }

        DemoBuffer = data;
        DemoP = 0;

        if (data[DemoP++] != DemoVersion)
        {
            Log.Warning("Demo is from a different game version!");
            return;
        }

        PendingSkill = data[DemoP++];
        PendingEpisode = data[DemoP++];
        PendingMap = data[DemoP++];
        GameContext.DeathMatch = data[DemoP++] != 0;
        GameContext.RespawnParm = data[DemoP++] != 0;
        GameContext.FastParm = data[DemoP++] != 0;
        GameContext.NoMonsters = data[DemoP++] != 0;
        GameContext.ConsolePlayer = data[DemoP++];

        for (var i = 0; i < GameContext.MaxPlayers; i++)
        {
            GameContext.PlayerInGame[i] = data[DemoP++] != 0;
        }

        if (GameContext.PlayerInGame[1])
        {
            GameContext.NetGame = true;
            GameContext.NetDemo = true;
        }

        // don't spend a lot of time in loadlevel
        InitNew((SkillKind)PendingSkill, PendingEpisode, PendingMap);

        UserGame = false;
        DemoPlayback = true;
    }

    /// <summary>G_TimeDemo (g_game.c:1632-1643).</summary>
    public static void TimeDemo(string name)
    {
        TimingDemo = true;
        Singletics = true;
        DefDemoName = name;
        GameAction = GameAction.PlayDemo;
    }

    /// <summary>G_ReadDemoTiccmd (g_game.c:1490-1505).</summary>
    private static void ReadDemoTiccmd(TicCmd cmd)
    {
        if (DemoP >= DemoBuffer!.Length || DemoBuffer[DemoP] == DemoMarker)
        {
            // end of demo data stream
            CheckDemoStatus();
            return;
        }

        cmd.ForwardMove = (sbyte)DemoBuffer[DemoP++];
        cmd.SideMove = (sbyte)DemoBuffer[DemoP++];
        cmd.AngleTurn = (short)(DemoBuffer[DemoP++] << 8);
        cmd.Buttons = DemoBuffer[DemoP++];
    }

    /// <summary>G_CheckDemoStatus (g_game.c:1640-1685).</summary>
    public static bool CheckDemoStatus()
    {
        if (TimingDemo)
        {
            Log.Information("timed {GameTics} gametics in {RealTics} realtics",
                GameContext.GameTic, GameContext.GameTic - LevelStartTic);
            TimingDemo = false;
            return true;
        }

        if (DemoPlayback)
        {
            if (SingleDemo)
            {
                // I_Quit — the host loop observes this and exits.
                QuitRequested = true;
                return true;
            }

            DemoPlayback = false;
            GameContext.NetGame = false;
            GameContext.DeathMatch = false;
            GameContext.PlayerInGame[1] = false;
            GameContext.PlayerInGame[2] = false;
            GameContext.PlayerInGame[3] = false;
            GameContext.RespawnParm = false;
            GameContext.FastParm = false;
            GameContext.NoMonsters = false;
            GameContext.ConsolePlayer = 0;
            AdvanceDemo();
            return true;
        }

        return false;
    }

    // ------------------------------------------------------------------
    // Attract loop (d_main.c:414-530)
    // ------------------------------------------------------------------

    /// <summary>demosequence (d_main.c:414).</summary>
    public static int DemoSequence = -1;

    /// <summary>pagetic (d_main.c:415).</summary>
    public static int PageTic;

    /// <summary>pagename (d_main.c:416).</summary>
    public static string PageName = "TITLEPIC";

    /// <summary>D_PageTicker (d_main.c:423-428).</summary>
    public static void PageTicker()
    {
        if (--PageTic < 0)
        {
            AdvanceDemo();
        }
    }

    /// <summary>D_AdvanceDemo + D_DoAdvanceDemo (d_main.c:444-517).</summary>
    public static void AdvanceDemo()
    {
        // players[consoleplayer].playerstate = PST_LIVE (d_main.c:486)
        if (GameContext.Players[GameContext.ConsolePlayer] is { } p)
        {
            p.PlayerState = PlayerState.Live;
        }

        UserGame = false;
        Paused = false;
        GameAction = GameAction.Nothing;

        DemoSequence = GameContext.GameMode == GameMode.Retail
            ? (DemoSequence + 1) % 7
            : (DemoSequence + 1) % 6;

        switch (DemoSequence)
        {
            case 0:
                PageTic = GameContext.GameMode == GameMode.Commercial ? 35 * 11 : 170;
                GameState = GameState.DemoScreen;
                PageName = "TITLEPIC";
                break;

            case 1:
                DeferedPlayDemo("demo1");
                break;

            case 2:
                PageTic = 200;
                GameState = GameState.DemoScreen;
                PageName = "CREDIT";
                break;

            case 3:
                DeferedPlayDemo("demo2");
                break;

            case 4:
                GameState = GameState.DemoScreen;
                if (GameContext.GameMode == GameMode.Commercial)
                {
                    PageTic = 35 * 11;
                    PageName = "TITLEPIC";
                }
                else
                {
                    PageTic = 200;
                    PageName = GameContext.GameMode == GameMode.Retail ? "CREDIT" : "HELP2";
                }

                break;

            case 5:
                DeferedPlayDemo("demo3");
                break;

            // THE DEFINITIVE DOOM Special Edition demo
            case 6:
                DeferedPlayDemo("demo4");
                break;
        }
    }

    /// <summary>D_StartTitle (d_main.c:522-527).</summary>
    public static void StartTitle()
    {
        GameAction = GameAction.Nothing;
        DemoSequence = -1;
        AdvanceDemo();
    }
}
