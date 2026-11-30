using DoomSharp.Core;
using Serilog;
using Serilog.Events;

namespace DoomSharp.Game;

/// <summary>
/// Dispatch for the 74 state action functions of info.c. The C stores
/// them as a union of two function-pointer types: <c>acp1</c> (mobj
/// actions, called from P_SetMobjState) and <c>acp2</c> (psprite
/// actions, called from P_SetPsprite). A state whose action belongs to
/// the other signature would be undefined behavior in the C; here it is
/// fatal per ADR-002.
/// </summary>
public static class StateActionDispatcher
{
    private static ILogger Log => Serilog.Log.ForContext(typeof(StateActionDispatcher));

    /// <summary>acp1: mobj action (p_mobj.c:429-436 call site).</summary>
    public static void RunMobjAction(Mobj actor)
    {
        var action = InfoTables.States[actor.StateIndex].Action;

        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("RunMobjAction({Action}, type={Type}, state={State})", action, actor.Type, actor.StateIndex);
        }

        switch (action)
        {
            case StateAction.None: break;

            // ---- p_enemy.c: thinking / movement ----
            case StateAction.A_Look: EnemyAI.Look(actor); break;
            case StateAction.A_Chase: EnemyAI.Chase(actor); break;
            case StateAction.A_FaceTarget: EnemyAI.FaceTarget(actor); break;
            case StateAction.A_Hoof: EnemyAI.Hoof(actor); break;
            case StateAction.A_Metal: EnemyAI.Metal(actor); break;
            case StateAction.A_BabyMetal: EnemyAI.BabyMetal(actor); break;

            // ---- p_enemy.c: attacks ----
            case StateAction.A_PosAttack: EnemyAI.PosAttack(actor); break;
            case StateAction.A_SPosAttack: EnemyAI.SPosAttack(actor); break;
            case StateAction.A_CPosAttack: EnemyAI.CPosAttack(actor); break;
            case StateAction.A_CPosRefire: EnemyAI.CPosRefire(actor); break;
            case StateAction.A_SpidRefire: EnemyAI.SpidRefire(actor); break;
            case StateAction.A_BspiAttack: EnemyAI.BspiAttack(actor); break;
            case StateAction.A_TroopAttack: EnemyAI.TroopAttack(actor); break;
            case StateAction.A_SargAttack: EnemyAI.SargAttack(actor); break;
            case StateAction.A_HeadAttack: EnemyAI.HeadAttack(actor); break;
            case StateAction.A_CyberAttack: EnemyAI.CyberAttack(actor); break;
            case StateAction.A_BruisAttack: EnemyAI.BruisAttack(actor); break;
            case StateAction.A_SkelMissile: EnemyAI.SkelMissile(actor); break;
            case StateAction.A_Tracer: EnemyAI.Tracer(actor); break;
            case StateAction.A_SkelWhoosh: EnemyAI.SkelWhoosh(actor); break;
            case StateAction.A_SkelFist: EnemyAI.SkelFist(actor); break;
            case StateAction.A_VileChase: EnemyAI.VileChase(actor); break;
            case StateAction.A_VileStart: EnemyAI.VileStart(actor); break;
            case StateAction.A_StartFire: EnemyAI.StartFire(actor); break;
            case StateAction.A_FireCrackle: EnemyAI.FireCrackle(actor); break;
            case StateAction.A_Fire: EnemyAI.Fire(actor); break;
            case StateAction.A_VileTarget: EnemyAI.VileTarget(actor); break;
            case StateAction.A_VileAttack: EnemyAI.VileAttack(actor); break;
            case StateAction.A_FatRaise: EnemyAI.FatRaise(actor); break;
            case StateAction.A_FatAttack1: EnemyAI.FatAttack1(actor); break;
            case StateAction.A_FatAttack2: EnemyAI.FatAttack2(actor); break;
            case StateAction.A_FatAttack3: EnemyAI.FatAttack3(actor); break;
            case StateAction.A_SkullAttack: EnemyAI.SkullAttack(actor); break;
            case StateAction.A_PainAttack: EnemyAI.PainAttack(actor); break;
            case StateAction.A_PainDie: EnemyAI.PainDie(actor); break;

            // ---- p_enemy.c: death / sounds / specials ----
            case StateAction.A_Scream: EnemyAI.Scream(actor); break;
            case StateAction.A_XScream: EnemyAI.XScream(actor); break;
            case StateAction.A_Pain: EnemyAI.Pain(actor); break;
            case StateAction.A_Fall: EnemyAI.Fall(actor); break;
            case StateAction.A_Explode: EnemyAI.Explode(actor); break;
            case StateAction.A_KeenDie: EnemyAI.KeenDie(actor); break;
            case StateAction.A_BossDeath: EnemyAI.BossDeath(actor); break;
            case StateAction.A_PlayerScream: EnemyAI.PlayerScream(actor); break;

            // ---- p_enemy.c: boss brain ----
            case StateAction.A_BrainAwake: EnemyAI.BrainAwake(actor); break;
            case StateAction.A_BrainPain: EnemyAI.BrainPain(actor); break;
            case StateAction.A_BrainScream: EnemyAI.BrainScream(actor); break;
            case StateAction.A_BrainExplode: EnemyAI.BrainExplode(actor); break;
            case StateAction.A_BrainDie: EnemyAI.BrainDie(actor); break;
            case StateAction.A_BrainSpit: EnemyAI.BrainSpit(actor); break;
            case StateAction.A_SpawnSound: EnemyAI.SpawnSound(actor); break;
            case StateAction.A_SpawnFly: EnemyAI.SpawnFly(actor); break;

            // ---- p_pspr.c: the one mobj-side weapon action ----
            case StateAction.A_BFGSpray: LineAttack.BfgSpray(actor); break;

            default:
                throw new DoomFatalException(
                    $"P_SetMobjState: action {action} is a psprite (acp2) action, not a mobj action (state {actor.StateIndex})");
        }
    }

    /// <summary>acp2: psprite action (p_pspr.c:84-89 call site).</summary>
    public static void RunPspriteAction(Player player, PspDef psp)
    {
        var action = InfoTables.States[psp.StateIndex].Action;

        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("RunPspriteAction({Action}, state={State})", action, psp.StateIndex);
        }

        switch (action)
        {
            case StateAction.None: break;

            case StateAction.A_WeaponReady: PlayerWeapon.WeaponReady(player, psp); break;
            case StateAction.A_Lower: PlayerWeapon.Lower(player, psp); break;
            case StateAction.A_Raise: PlayerWeapon.Raise(player, psp); break;
            case StateAction.A_ReFire: PlayerWeapon.ReFire(player, psp); break;
            case StateAction.A_CheckReload: PlayerWeapon.CheckReload(player, psp); break;
            case StateAction.A_GunFlash: PlayerWeapon.GunFlash(player, psp); break;
            case StateAction.A_Punch: PlayerWeapon.Punch(player, psp); break;
            case StateAction.A_Saw: PlayerWeapon.Saw(player, psp); break;
            case StateAction.A_FirePistol: PlayerWeapon.FirePistol(player, psp); break;
            case StateAction.A_FireShotgun: PlayerWeapon.FireShotgun(player, psp); break;
            case StateAction.A_FireShotgun2: PlayerWeapon.FireShotgun2(player, psp); break;
            case StateAction.A_OpenShotgun2: PlayerWeapon.OpenShotgun2(player, psp); break;
            case StateAction.A_LoadShotgun2: PlayerWeapon.LoadShotgun2(player, psp); break;
            case StateAction.A_CloseShotgun2: PlayerWeapon.CloseShotgun2(player, psp); break;
            case StateAction.A_FireCGun: PlayerWeapon.FireCGun(player, psp); break;
            case StateAction.A_FireMissile: PlayerWeapon.FireMissile(player, psp); break;
            case StateAction.A_FirePlasma: PlayerWeapon.FirePlasma(player, psp); break;
            case StateAction.A_FireBFG: PlayerWeapon.FireBFG(player, psp); break;
            case StateAction.A_BFGsound: PlayerWeapon.BFGsound(player, psp); break;
            case StateAction.A_Light0: PlayerWeapon.Light0(player, psp); break;
            case StateAction.A_Light1: PlayerWeapon.Light1(player, psp); break;
            case StateAction.A_Light2: PlayerWeapon.Light2(player, psp); break;

            default:
                throw new DoomFatalException(
                    $"P_SetPsprite: action {action} is a mobj (acp1) action, not a psprite action (state {psp.StateIndex})");
        }
    }

    /// <summary>The acp2 (psprite) action set — every other named action is acp1.</summary>
    public static bool IsPspriteAction(StateAction action) => action switch
    {
        StateAction.A_WeaponReady or StateAction.A_Lower or StateAction.A_Raise or StateAction.A_ReFire
            or StateAction.A_CheckReload or StateAction.A_GunFlash or StateAction.A_Punch or StateAction.A_Saw
            or StateAction.A_FirePistol or StateAction.A_FireShotgun or StateAction.A_FireShotgun2
            or StateAction.A_OpenShotgun2 or StateAction.A_LoadShotgun2 or StateAction.A_CloseShotgun2
            or StateAction.A_FireCGun or StateAction.A_FireMissile or StateAction.A_FirePlasma
            or StateAction.A_FireBFG or StateAction.A_BFGsound or StateAction.A_Light0 or StateAction.A_Light1
            or StateAction.A_Light2 => true,
        _ => false,
    };
}
