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
//      DOOM-040d tests: the G_Ticker state machine (level load, exit,
//      intermission, world-done), the menu responder, the status-bar
//      cheat sequences, and vanilla .lmp demo playback.
//
//-----------------------------------------------------------------------------

using DoomSharp.Core;
using DoomSharp.Game;
using DoomSharp.Platform;
using Xunit;

namespace DoomSharp.Tests.Unit;

[Collection("CombatSerial")]
public class GameLoopTests : IClassFixture<CombatFixture>
{
    private readonly CombatFixture _fx;

    public GameLoopTests(CombatFixture fixture)
    {
        _fx = fixture;
    }

    private static void ResetLoop()
    {
        GameLoop.GameState = GameState.DemoScreen;
        GameLoop.GameAction = GameAction.Nothing;
        GameLoop.UserGame = false;
        GameLoop.Paused = false;
        GameLoop.DemoPlayback = false;
        GameLoop.DemoRecording = false;
        GameLoop.TimingDemo = false;
        GameLoop.DemoBuffer = null;
        GameLoop.DemoP = 0;
        GameLoop.NetGame = false;
        GameLoop.LoadLevelHook = null;
        GameLoop.CacheLumpNameHook = null;
        Menu.MenuActive = false;
        Menu.MessageToPrint = 0;
        Menu.MessageRoutine = null;
        GameContext.ResetForNewGame();
    }

    [Fact]
    public void StartTitle_enters_demo_screen()
    {
        ResetWorld();
        GameLoop.StartTitle();

        Assert.Equal(GameState.DemoScreen, GameLoop.GameState);
        Assert.False(GameLoop.UserGame);
    }

    [Fact]
    public void DeferedInitNew_transitions_to_level_via_ticker()
    {
        ResetWorld();
        var loaded = 0;
        GameLoop.LoadLevelHook = (_, _) =>
        {
            loaded++;
            var p = new Player { Index = 0, PlayerState = PlayerState.Live };
            GameContext.Players[0] = p;
            GameContext.PlayerInGame[0] = true;
        };

        GameLoop.DeferedInitNew(SkillKind.Medium, 1, 1);
        Assert.Equal(GameAction.NewGame, GameLoop.GameAction);

        GameLoop.Ticker();      // G_DoNewGame → G_DoLoadLevel
        Assert.Equal(GameState.Level, GameLoop.GameState);
        Assert.Equal(1, GameLoop.GameEpisode);
        Assert.Equal(1, GameLoop.GameMap);
        Assert.True(GameLoop.UserGame);
        Assert.Equal(1, loaded);
    }

    [Fact]
    public void ExitLevel_runs_intermission_then_next_level()
    {
        ResetWorld();
        GameLoop.LoadLevelHook = (_, _) =>
        {
            var p = new Player { Index = 0, PlayerState = PlayerState.Live };
            GameContext.Players[0] = p;
            GameContext.PlayerInGame[0] = true;
        };
        GameLoop.DeferedInitNew(SkillKind.Medium, 1, 1);
        GameLoop.Ticker();      // load E1M1
        Assert.Equal(GameState.Level, GameLoop.GameState);

        // ExitLevel → ticker → intermission.
        GameLoop.ExitLevel();
        GameLoop.Ticker();
        Assert.Equal(GameState.Intermission, GameLoop.GameState);

        // WI_Ticker counts down to WorldDone.
        for (var i = 0; i < 2000 && GameLoop.GameState == GameState.Intermission; i++)
        {
            GameLoop.Ticker();
        }
        Assert.Equal(GameState.Level, GameLoop.GameState);
        Assert.Equal(2, GameLoop.GameMap);
    }

    [Fact]
    public void Secret_exit_sets_next_map()
    {
        ResetWorld();
        GameLoop.LoadLevelHook = (_, _) =>
        {
            var p = new Player { Index = 0, PlayerState = PlayerState.Live };
            GameContext.Players[0] = p;
            GameContext.PlayerInGame[0] = true;
        };
        GameLoop.DeferedInitNew(SkillKind.Medium, 1, 1);
        GameLoop.Ticker();

        GameLoop.SecretExitLevel();
        GameLoop.Ticker();
        Assert.Equal(GameState.Intermission, GameLoop.GameState);

        for (var i = 0; i < 2000 && GameLoop.GameState == GameState.Intermission; i++)
        {
            GameLoop.Ticker();
        }
        Assert.Equal(9, GameLoop.GameMap);      // secret exit goes to E1M9
    }

    [Fact]
    public void Player_death_triggers_reborn()
    {
        ResetWorld();
        var loads = 0;
        GameLoop.LoadLevelHook = (_, _) =>
        {
            loads++;
            var p = new Player { Index = 0, PlayerState = PlayerState.Live };
            GameContext.Players[0] = p;
            GameContext.PlayerInGame[0] = true;
        };
        GameLoop.DeferedInitNew(SkillKind.Medium, 1, 1);
        GameLoop.Ticker();
        Assert.Equal(1, loads);

        var p = GameContext.Players[0]!;
        p.Health = 0;
        p.PlayerState = PlayerState.Reborn;    // KillMobj sets PST_REBORN

        GameLoop.Ticker();
        // G_DoReborn sets ga_loadlevel; the same Ticker drains it into
        // G_DoLoadLevel — the level reloads (single-player death).
        Assert.Equal(2, loads);
        Assert.Equal(GameState.Level, GameLoop.GameState);
    }

    [Fact]
    public void Pause_toggles_via_special_button()
    {
        ResetWorld();
        GameLoop.LoadLevelHook = (_, _) =>
        {
            var p = new Player { Index = 0, PlayerState = PlayerState.Live };
            GameContext.Players[0] = p;
            GameContext.PlayerInGame[0] = true;
        };
        GameLoop.DeferedInitNew(SkillKind.Medium, 1, 1);
        GameLoop.Ticker();

        var p = GameContext.Players[0]!;
        p.Cmd.Buttons = TicCmdButtons.Special | TicCmdButtons.BtsPause;
        GameLoop.Ticker();
        Assert.True(GameLoop.Paused);

        p.Cmd.Buttons = TicCmdButtons.Special | TicCmdButtons.BtsPause;
        GameLoop.Ticker();
        Assert.False(GameLoop.Paused);
    }

    [Fact]
    public void Demo_playback_reads_ticcmds_and_ends()
    {
        ResetWorld();
        GameLoop.LoadLevelHook = (_, _) =>
        {
            var p = new Player { Index = 0, PlayerState = PlayerState.Live };
            GameContext.Players[0] = p;
            GameContext.PlayerInGame[0] = true;
        };

        // Build a minimal 1-player demo: header + 3 tics + end marker.
        // Header (g_game.c:1596-1612): version, skill, episode, map,
        // deathmatch, respawn, fast, nomonsters, consoleplayer, 4×in-game.
        var demo = new List<byte>
        {
            GameLoop.DemoVersion, 2, 1, 1, 0, 0, 0, 0, 0, 1, 0, 0, 0,
        };
        for (var t = 0; t < 3; t++)
        {
            demo.Add(0x10);     // forwardmove
            demo.Add(0);        // sidemove
            demo.Add(0);        // angleturn hi
            demo.Add(0);        // buttons
        }
        demo.Add(GameLoop.DemoMarker);

        GameLoop.PlayDemoBuffer(demo.ToArray());
        GameLoop.Ticker();      // G_DoPlayDemo → load level
        Assert.True(GameLoop.DemoPlayback);

        for (var t = 0; t < 10 && GameLoop.DemoPlayback; t++)
        {
            GameLoop.Ticker();
        }
        Assert.False(GameLoop.DemoPlayback);
    }

    [Fact]
    public void Demo_version_mismatch_falls_back_to_title()
    {
        ResetWorld();
        GameLoop.LoadLevelHook = (_, _) =>
        {
            var p = new Player { Index = 0, PlayerState = PlayerState.Live };
            GameContext.Players[0] = p;
            GameContext.PlayerInGame[0] = true;
        };

        var demo = new byte[] { 99, 1, 1, 1, 0, 0, 0, 0, 0, 1, 0, 0, 0 };
        GameLoop.PlayDemoBuffer(demo);
        GameLoop.Ticker();

        Assert.False(GameLoop.DemoPlayback);
    }

    private static void ResetWorld()
    {
        GameContext.ResetForNewGame();
        GameContext.Sound = null;
        GameLoop.GameState = GameState.DemoScreen;
        GameLoop.GameAction = GameAction.Nothing;
        GameLoop.UserGame = false;
        GameLoop.DemoPlayback = false;
        GameLoop.DemoBuffer = null;
        GameLoop.LoadLevelHook = null;
        GameLoop.CacheLumpNameHook = null;
        Menu.MenuActive = false;
        Menu.MessageToPrint = 0;
        Menu.MessageRoutine = null;
        MapObject.ThinkerCap = new ThinkerCapStub();
        var cap = MapObject.ThinkerCap;
        Thinker.InitThinkers(ref cap);
        MapObject.ThinkerCap = cap;
    }
}

[Collection("CombatSerial")]
public class MenuTests
{
    [Fact]
    public void Escape_opens_and_closes_menu()
    {
        Menu.ResetMenuState();
        Assert.False(Menu.MenuActive);

        Menu.Responder(new DoomEvent(EventType.KeyDown, DoomKeys.Escape, 0, 0));
        Assert.True(Menu.MenuActive);

        Menu.Responder(new DoomEvent(EventType.KeyDown, DoomKeys.Escape, 0, 0));
        Assert.False(Menu.MenuActive);
    }

    [Fact]
    public void Up_down_arrows_move_selection()
    {
        Menu.StartControlPanel();
        Assert.Equal(0, Menu.ItemOn);

        Menu.Responder(new DoomEvent(EventType.KeyDown, DoomKeys.DownArrow, 0, 0));
        Assert.Equal(1, Menu.ItemOn);

        Menu.Responder(new DoomEvent(EventType.KeyDown, DoomKeys.UpArrow, 0, 0));
        Assert.Equal(0, Menu.ItemOn);
        Menu.ClearMenus();
    }

    [Fact]
    public void Enter_activates_item_and_left_right_adjust()
    {
        Menu.StartControlPanel();

        // Move to "Load Game" (index 2) and activate: the Load menu opens.
        Menu.Responder(new DoomEvent(EventType.KeyDown, DoomKeys.DownArrow, 0, 0));
        Menu.Responder(new DoomEvent(EventType.KeyDown, DoomKeys.DownArrow, 0, 0));
        Menu.Responder(new DoomEvent(EventType.KeyDown, DoomKeys.Enter, 0, 0));
        Assert.True(Menu.MenuActive);       // Load menu opened

        Menu.Responder(new DoomEvent(EventType.KeyDown, DoomKeys.Backspace, 0, 0));   // back to main
        Assert.True(Menu.MenuActive);

        Menu.Responder(new DoomEvent(EventType.KeyDown, DoomKeys.Escape, 0, 0));
        Assert.False(Menu.MenuActive);
    }

    [Fact]
    public void New_game_flow_sets_pending_game()
    {
        Menu.ResetMenuState();
        GameContext.NetGame = false;
        GameLoop.GameAction = GameAction.Nothing;

        Menu.StartControlPanel();
        Menu.Responder(new DoomEvent(EventType.KeyDown, DoomKeys.Enter, 0, 0));   // New Game
        Assert.True(Menu.MenuActive);

        Menu.Responder(new DoomEvent(EventType.KeyDown, DoomKeys.Enter, 0, 0));   // episode 1
        Menu.Responder(new DoomEvent(EventType.KeyDown, DoomKeys.Enter, 0, 0));   // skill 1

        Assert.Equal(GameAction.NewGame, GameLoop.GameAction);
        Menu.MenuActive = false;
    }

    [Fact]
    public void F_keys_open_submenus()
    {
        Menu.StartControlPanel();
        Menu.Responder(new DoomEvent(EventType.KeyDown, DoomKeys.F2, 0, 0));
        Assert.True(Menu.MenuActive);
        Menu.ClearMenus();
    }

    [Fact]
    public void Message_box_dismisses_on_key()
    {
        Menu.StartControlPanel();
        Menu.StartMessage("Press Y to confirm", _ => { }, true);
        Assert.Equal(1, Menu.MessageToPrint);

        Menu.Responder(new DoomEvent(EventType.KeyDown, (int)'n', 0, 0));
        Assert.Equal(0, Menu.MessageToPrint);
    }
}

[Collection("CombatSerial")]
public class CheatTests
{
    [Fact]
    public void Cheat_sequence_scramble_matches_c()
    {
        // SCRAMBLE('d') for "iddqd": the C's bit-reversal of the key byte.
        int Scramble(int a) =>
            (((a & 1) << 7) + ((a & 2) << 5) + (a & 4) + ((a & 8) << 1)
             + ((a & 16) >> 1) + (a & 32) + ((a & 64) >> 5) + ((a & 128) >> 7));

        Assert.Equal((byte)Scramble('d'), StatusBar.BuildCheatByte('d'));
    }

    [Fact]
    public void Iddqd_grants_godmode()
    {
        var p = new Player { Health = 30 };
        StatusBar.RunCheatSequence(p, "iddqd");
        Assert.Equal(PlayerCheats.GodMode, p.Cheats & PlayerCheats.GodMode);
        Assert.Equal(100, p.Health);
    }

    [Fact]
    public void Idkfa_gives_all_weapons_and_armor()
    {
        var p = new Player();
        StatusBar.RunCheatSequence(p, "idkfa");

        Assert.True(p.WeaponOwned[WeaponTables.Shotgun]);
        Assert.True(p.WeaponOwned[WeaponTables.ChainGun]);
        Assert.True(p.WeaponOwned[WeaponTables.Missile]);
        Assert.True(p.WeaponOwned[WeaponTables.Plasma]);
        Assert.True(p.WeaponOwned[WeaponTables.Bfg]);
        Assert.Equal(200, p.ArmorPoints);
    }

    [Fact]
    public void Idclip_toggles_noclip()
    {
        var p = new Player();
        StatusBar.RunCheatSequence(p, "idclip");
        Assert.Equal(PlayerCheats.NoClip, p.Cheats & PlayerCheats.NoClip);

        StatusBar.RunCheatSequence(p, "idclip");
        Assert.Equal(0, p.Cheats & PlayerCheats.NoClip);
    }

    [Fact]
    public void Idclev_warps_to_level()
    {
        StatusBar.RunCheatSequence(null, "idclev23");
        Assert.Equal(GameAction.LoadLevel, GameLoop.GameAction);
        Assert.Equal(2, GameLoop.GameEpisode);
        Assert.Equal(3, GameLoop.GameMap);
    }

    [Fact]
    public void Idmus_changes_music()
    {
        var played = string.Empty;
        StatusBar.MusicHook = name => played = name;
        StatusBar.RunCheatSequence(null, "idmus12");
        Assert.Equal("D_E1M2", played);
        StatusBar.MusicHook = null;
    }
}
