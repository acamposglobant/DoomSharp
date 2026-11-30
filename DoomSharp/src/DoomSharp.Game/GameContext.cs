using DoomSharp.Data;
using DoomSharp.Platform;
using Serilog;
using Serilog.Events;

namespace DoomSharp.Game;

/// <summary>
/// Game-side facade over the platform SoundManager (S_StartSound /
/// S_StopSound in s_sound.c) plus the game-mode globals the C keeps in
/// doomstat.h / d_main.c / g_game.c (gamemode, gameskill, gameepisode,
/// gamemap, gametic, fastparm, netgame, deathmatch, playeringame,
/// players, consoleplayer).
/// </summary>
public static class GameContext
{
    private static ILogger Log => Serilog.Log.ForContext(typeof(GameContext));

    /// <summary>The platform sound manager instance (set by the App host).</summary>
    public static SoundManager? Sound { get; set; }

    // d_main.c / g_game.c game-state globals
    public static GameMode GameMode { get; set; } = GameMode.Shareware;
    public static bool FastParm { get; set; }
    public static int GameEpisode { get; set; } = 1;
    public static int GameMap { get; set; } = 1;

    /// <summary>
    /// deathmatch (g_game.c): 0 = off, 1 = deathmatch, 2 = altdeath.
    /// Mirrors <see cref="MapObject.Deathmatch"/> (the boolean view the
    /// spawner uses).
    /// </summary>
    public static int DeathmatchMode { get; set; }

    /// <summary>gametic (d_main.c) — advanced by the host's tic loop.</summary>
    public static int GameTic { get; set; }

    /// <summary>playeringame[] (d_player.h).</summary>
    public static readonly bool[] PlayerInGame = [true, false, false, false];

    /// <summary>players[] (d_player.h).</summary>
    public static readonly Player?[] Players = new Player?[4];

    /// <summary>consoleplayer (d_main.c).</summary>
    public static int ConsolePlayer { get; set; }

    /// <summary>MAXPLAYERS (doomdef.h).</summary>
    public const int MaxPlayers = 4;

    /// <summary>S_StartSound (s_sound.c:397-408). A null origin plays at full volume.</summary>
    public static void StartSoundAt(SoundOrigin? origin, int sfxId)
    {
        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("StartSoundAt(origin={HasOrigin}, sfx={Sfx})", origin is not null, sfxId);
        }

        Sound?.StartSound(origin, sfxId);
    }

    /// <summary>S_StopSound (s_sound.c:471-484).</summary>
    public static void StopSoundAt(SoundOrigin? origin)
    {
        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("StopSoundAt(origin={HasOrigin})", origin is not null);
        }

        Sound?.StopSound(origin);
    }

    /// <summary>Resets the per-game globals to the single-player defaults (tests/hosts).</summary>
    public static void ResetForNewGame()
    {
        Log.Verbose("ResetForNewGame()");
        GameTic = 0;
        DeathmatchMode = 0;
        ConsolePlayer = 0;
        for (int i = 0; i < MaxPlayers; i++)
        {
            PlayerInGame[i] = i == 0;
            Players[i] = null;
        }
    }
}

/// <summary>gamemode_t (d_mode.h / doomdef.h).</summary>
public enum GameMode
{
    Shareware = 0,
    Registered = 1,
    Commercial = 2,
    Retail = 3,
    Indetermined = 4,
}

/// <summary>vldoor_e (p_spec.h:552-561).</summary>
public enum DoorKind
{
    Normal,
    Close30ThenOpen,
    Close,
    Open,
    RaiseIn5Mins,
    BlazeRaise,
    BlazeOpen,
    BlazeClose,
}

/// <summary>
/// Integration seams for the line/sector special subsystem (p_spec.c /
/// p_doors.c / p_floor.c — DOOM-022) and the game-flow layer (g_game.c
/// — DOOM-023). The combat slice calls these exactly where the C calls
/// <c>P_UseSpecialLine</c>, <c>P_ShootSpecialLine</c>,
/// <c>P_PlayerInSpecialSector</c>, <c>EV_DoDoor</c>, <c>EV_DoFloor</c>
/// and <c>G_ExitLevel</c>. DOOM-022 installs the real implementations
/// by default (InstallDefaults); the hooks remain overridable for tests.
/// </summary>
public static class LevelSpecials
{
    private static ILogger Log => Serilog.Log.ForContext(typeof(LevelSpecials));

    /// <summary>P_UseSpecialLine(thing, line, side) → true when the line was used.</summary>
    public static Func<Mobj, Line, int, bool>? UseSpecialLine { get; set; }

    /// <summary>P_ShootSpecialLine(thing, line).</summary>
    public static Action<Mobj, Line>? ShootSpecialLine { get; set; }

    /// <summary>P_PlayerInSpecialSector(player).</summary>
    public static Action<Player>? PlayerInSpecialSector { get; set; }

    /// <summary>EV_DoDoor(line with tag, type) keyed by tag.</summary>
    public static Action<int, DoorKind>? DoDoorByTag { get; set; }

    /// <summary>EV_DoFloor(line with tag, type) keyed by tag.</summary>
    public static Action<int, FloorKind>? DoFloorByTag { get; set; }

    /// <summary>G_ExitLevel().</summary>
    public static Action? ExitLevel { get; set; }

    /// <summary>G_SecretExitLevel().</summary>
    public static Action? SecretExitLevel { get; set; }

    /// <summary>Set when an action requested G_ExitLevel and no handler was installed.</summary>
    public static bool ExitLevelRequested { get; set; }

    /// <summary>Set when an action requested G_SecretExitLevel and no handler was installed.</summary>
    public static bool SecretExitRequested { get; set; }

    /// <summary>
    /// Installs the DOOM-022 implementations behind the hooks (called by
    /// the App host at level setup; tests may install their own).
    /// </summary>
    public static void InstallDefaults()
    {
        UseSpecialLine = Switches.UseSpecialLine;
        ShootSpecialLine = (thing, line) => SectorSpecials.ShootSpecialLine(thing, line);
        PlayerInSpecialSector = SectorSpecials.PlayerInSpecialSector;
        DoDoorByTag = (tag, kind) =>
        {
            var line = new Line { Tag = (short)tag };
            Doors.DoDoor(line, kind);
        };
        DoFloorByTag = (tag, kind) =>
        {
            var line = new Line { Tag = (short)tag };
            Floors.DoFloor(line, kind);
        };
    }

    internal static bool CallUseSpecialLine(Mobj thing, Line line, int side)
    {
        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("UseSpecialLine(special={Special}, side={Side})", line.Special, side);
        }

        return UseSpecialLine?.Invoke(thing, line, side) ?? false;
    }

    internal static void CallShootSpecialLine(Mobj thing, Line line)
    {
        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("ShootSpecialLine(special={Special})", line.Special);
        }

        ShootSpecialLine?.Invoke(thing, line);
    }

    internal static void CallPlayerInSpecialSector(Player player)
    {
        Log.Verbose("PlayerInSpecialSector()");
        PlayerInSpecialSector?.Invoke(player);
    }

    internal static void CallDoDoor(int tag, DoorKind kind)
    {
        Log.Verbose("DoDoor(tag={Tag}, kind={Kind})", tag, kind);
        DoDoorByTag?.Invoke(tag, kind);
    }

    internal static void CallDoFloor(int tag, FloorKind kind)
    {
        Log.Verbose("DoFloor(tag={Tag}, kind={Kind})", tag, kind);
        DoFloorByTag?.Invoke(tag, kind);
    }

    internal static void CallExitLevel()
    {
        Log.Verbose("ExitLevel()");
        if (ExitLevel is null)
        {
            ExitLevelRequested = true;
            return;
        }

        ExitLevel();
    }

    internal static void CallSecretExitLevel()
    {
        Log.Verbose("SecretExitLevel()");
        if (SecretExitLevel is null)
        {
            SecretExitRequested = true;
            return;
        }

        SecretExitLevel();
    }

    /// <summary>Clears all hooks and the pending-exit flags (tests).</summary>
    public static void Reset()
    {
        UseSpecialLine = null;
        ShootSpecialLine = null;
        PlayerInSpecialSector = null;
        DoDoorByTag = null;
        DoFloorByTag = null;
        ExitLevel = null;
        SecretExitLevel = null;
        ExitLevelRequested = false;
        SecretExitRequested = false;
    }
}
