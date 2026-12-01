using DoomSharp.Core;
using DoomSharp.Data;
using Serilog;
using Serilog.Events;

namespace DoomSharp.Game;

/// <summary>
/// Port of p_mobj.c (part 1): constants, globals, and state transitions.
/// Movement is in MapObjectMovement.cs; spawning is in MapObjectSpawn.cs;
/// missiles and teleport moves are in MapObjectCombat.cs.
/// </summary>
public static partial class MapObject
{
    private static ILogger Log => Serilog.Log.ForContext(typeof(MapObject));

    /// <summary>FRICTION (p_mobj.c:112).</summary>
    public const int Friction = 0xe800;

    /// <summary>STOPSPEED (p_mobj.c:111).</summary>
    public const int StopSpeed = 0x1000;

    /// <summary>MAXMOVE (p_local.h:54).</summary>
    public const int MaxMove = 30 * FixedPoint.FracUnit;

    /// <summary>ONFLOORZ (p_local.h:95).</summary>
    public const int OnFloorZ = int.MinValue;

    /// <summary>ONCEILINGZ (p_local.h:96).</summary>
    public const int OnCeilingZ = int.MaxValue;

    /// <summary>MAXSTEPTHROUGH — 24*FRACUNIT (p_local.h:56).</summary>
    public const int MaxStepHeight = 24 * FixedPoint.FracUnit;

    /// <summary>FLOATSPEED (p_local.h:58).</summary>
    public const int FloatSpeed = 4 * FixedPoint.FracUnit;

    /// <summary>GRAVITY (p_local.h / p_mobj.c — GRAVITY = FRACUNIT).</summary>
    public const int Gravity = FixedPoint.FracUnit;

    /// <summary>ITEMQUESIZE (p_mobj.c:536).</summary>
    public const int ItemQueSize = 32;

    /// <summary>
    /// Safety limit on zero-tic state chaining (user-approved deviation):
    /// a malformed state graph whose states all have tics == 0 would spin
    /// forever in the C; here it is fatal per ADR-002.
    /// </summary>
    public const int MaxZeroTicChain = 1000;

    // Item respawn queue (p_mobj.c:535-539).
    public static readonly MapThing[] ItemRespawnQueue = new MapThing[ItemQueSize];
    public static readonly int[] ItemRespawnTime = new int[ItemQueSize];
    public static int IqueHead;
    public static int IqueTail;

    /// <summary>totalkills / totalitems / totalsecret (g_game.c:125).</summary>
    public static int TotalKills;
    public static int TotalItems;
    public static int TotalSecret;

    /// <summary>playerstarts (p_mobj.c:717-731).</summary>
    public static readonly MapThing[] PlayerStarts = new MapThing[4];

    /// <summary>deathmatchstarts (max 10, p_mobj.c:719-725).</summary>
    public static readonly MapThing[] DeathmatchStarts = new MapThing[10];
    public static int DeathmatchStartCount;

    /// <summary>
    /// P_Random source injected by the host. Demo-deterministic: the C's
    /// P_Random (prndclass), not M_Random.
    /// </summary>
    public static Func<int> PRandom { get; set; } = static () => 0;

    /// <summary>nomonsters flag (p_mobj.c:775).</summary>
    public static bool NoMonsters { get; set; }

    /// <summary>deathmatch / netgame flags (d_main.c globals).</summary>
    public static bool Deathmatch { get; set; }
    public static bool NetGame { get; set; }

    /// <summary>respawnmonsters (nightmare respawn, p_mobj.c).</summary>
    public static bool RespawnMonsters { get; set; }

    /// <summary>gameskill.</summary>
    public static SkillKind GameSkill { get; set; } = SkillKind.Medium;

    /// <summary>leveltime.</summary>
    public static int LevelTime;

    /// <summary>validcount (p_local.h) — game-side dedup counter.</summary>
    public static int ValidCount;

    /// <summary>The level the mobjs live in.</summary>
    public static LevelData? Level;

    /// <summary>Sector thing lists (bridged to the renderer).</summary>
    public static DoomSharp.Rendering.SectorThings? Things;

    /// <summary>The thinker list cap (thinkercap).</summary>
    public static Thinker ThinkerCap = new ThinkerCapNode();

    private sealed class ThinkerCapNode : Thinker
    {
    }

    /// <summary>
    /// P_SetMobjState (p_mobj.c:55-90) — sets the state, calls the
    /// action function (p_mobj.c:429-436 in the "modified handling"
    /// comment of the original) and chains through zero-tic states
    /// exactly like the C's <c>while (!mobj->tics)</c>. Returns true if
    /// the mobj is still present.
    /// </summary>
    /// <remarks>
    /// Deviations (user-approved): the re-entrant <c>Removed</c> check
    /// returns false when the action removed the mobj (the C would keep
    /// writing into freed zone memory), and chains longer than
    /// <see cref="MaxZeroTicChain"/> steps are fatal instead of hanging.
    /// </remarks>
    public static bool SetMobjState(Mobj mobj, int state)
    {
        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("SetMobjState(type={Type}, state={State})", mobj.Type, state);
        }

        int steps = 0;
        do
        {
            if (state == PlayerStates.Null)      // S_NULL
            {
                mobj.State = default;
                mobj.StateIndex = 0;
                RemoveMobj(mobj);
                return false;
            }

            var st = InfoTables.States[state];
            mobj.State = st;
            mobj.StateIndex = state;
            mobj.Tics = st.Tics;
            mobj.Sprite = st.Sprite;
            mobj.Frame = st.Frame;

            // Modified handling: call action functions when the state is set.
            if (st.Action != StateAction.None)
            {
                StateActionDispatcher.RunMobjAction(mobj);

                if (mobj.Removed)
                {
                    return false;   // action removed the mobj (re-entrant guard)
                }
            }

            state = st.NextState;

            if (++steps > MaxZeroTicChain)
            {
                throw new DoomFatalException(
                    $"P_SetMobjState: zero-tic state chain exceeded {MaxZeroTicChain} steps (type {mobj.Type}, state {state})");
            }
        }
        while (mobj.Tics == 0);

        return true;
    }

    /// <summary>P_ExplodeMissile (p_mobj.c:95-115).</summary>
    public static void ExplodeMissile(Mobj mo)
    {
        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("ExplodeMissile(type={Type})", mo.Type);
        }

        mo.MomX = mo.MomY = mo.MomZ = 0;

        SetMobjState(mo, InfoTables.MobjInfo[mo.Type].DeathState);

        mo.Tics -= PRandom() & 3;

        if (mo.Tics < 1)
        {
            mo.Tics = 1;
        }

        mo.Flags &= ~MobjFlags.Missile;

        if (mo.Info.DeathSound != 0)
        {
            GameContext.StartSoundAt(SoundOriginOf(mo), mo.Info.DeathSound);
        }
    }
}
