using Serilog;
using Serilog.Events;

namespace DoomSharp.Game;

/// <summary>
/// Port of p_tick.c P_Ticker and the game-tic orchestration.
/// </summary>
public static class GameTicker
{
    private static ILogger Log => Serilog.Log.ForContext(typeof(GameTicker));

    /// <summary>
    /// P_Ticker (p_tick.c:130-158) — runs every in-game player's think,
    /// P_UpdateSpecials, the thinkers, and advances leveltime. Pause/menu
    /// handling is host-side; P_RespawnSpecials is DOOM-023.
    /// The host's tic loop also advances gametic (d_net.c TryRunTics),
    /// which the Revenant tracer reads.
    /// </summary>
    public static void Ticker()
    {
        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("Ticker(leveltime={LevelTime}, gametic={GameTic})", MapObject.LevelTime, GameContext.GameTic);
        }

        for (int i = 0; i < GameContext.MaxPlayers; i++)
        {
            if (GameContext.PlayerInGame[i] && GameContext.Players[i] is { } player)
            {
                PlayerTic.PlayerThink(player);
            }
        }

        // P_UpdateSpecials (p_tick.c:141): animate planes, scroll walls,
        // run the button revert timers (DOOM-022).
        SectorSpecials.UpdateSpecials();

        Thinker.RunThinkers(MapObject.ThinkerCap);

        // for par times
        MapObject.LevelTime++;
        GameContext.GameTic++;
    }

    /// <summary>
    /// Single-player convenience: registers <paramref name="player"/> as
    /// players[0] and runs one tic.
    /// </summary>
    public static void Ticker(Player player)
    {
        GameContext.Players[0] = player;
        GameContext.PlayerInGame[0] = true;
        Ticker();
    }
}
