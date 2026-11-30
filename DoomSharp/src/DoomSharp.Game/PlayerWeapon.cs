using DoomSharp.Core;
using DoomSharp.Platform;
using DoomSharp.Rendering;
using Serilog;
using Serilog.Events;

namespace DoomSharp.Game;

/// <summary>
/// Port of p_pspr.c: weapon sprite animation, weapon objects, and the
/// psprite (acp2) action functions.
/// </summary>
public static class PlayerWeapon
{
    private static ILogger Log => Serilog.Log.ForContext(typeof(PlayerWeapon));

    /// <summary>LOWERSPEED / RAISESPEED (p_pspr.c:45-46).</summary>
    public const int LowerSpeed = FixedPoint.FracUnit * 6;
    public const int RaiseSpeed = FixedPoint.FracUnit * 6;

    /// <summary>WEAPONBOTTOM / WEAPONTOP (p_pspr.c:48-49).</summary>
    public const int WeaponBottom = 128 * FixedPoint.FracUnit;
    public const int WeaponTop = 32 * FixedPoint.FracUnit;

    /// <summary>BFGCELLS — plasma cells for a bfg attack (p_pspr.c:53).</summary>
    public const int BfgCells = 40;

    /// <summary>psprnum_t (p_pspr.h:58-63).</summary>
    public const int PsWeapon = 0;
    public const int PsFlash = 1;
    public const int NumPsprites = 2;

    /// <summary>bulletslope (p_pspr.c:605).</summary>
    public static int BulletSlope;

    /// <summary>swingx / swingy (p_pspr.c:111-112).</summary>
    public static int SwingX;
    public static int SwingY;

    private static SoundOrigin PlayerOrigin(Player player) => MapObject.SoundOriginOf(player.Mo!);

    // ------------------------------------------------------------------
    // P_SetPsprite (p_pspr.c:59-100)
    // ------------------------------------------------------------------

    public static void SetPsprite(Player player, int position, int stnum)
    {
        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("SetPsprite(position={Position}, state={State})", position, stnum);
        }

        var psp = player.Psprites[position];

        do
        {
            if (stnum == PlayerStates.Null)
            {
                // object removed itself
                psp.StateIndex = -1;
                break;
            }

            var state = InfoTables.States[stnum];
            psp.StateIndex = stnum;
            psp.Tics = state.Tics;      // could be 0

            if (state.Misc1 != 0)
            {
                // coordinate set
                psp.Sx = state.Misc1 << FixedPoint.FracBits;
                psp.Sy = state.Misc2 << FixedPoint.FracBits;
            }

            // Call action routine. Modified handling.
            if (state.Action != StateAction.None)
            {
                StateActionDispatcher.RunPspriteAction(player, psp);
                if (psp.StateIndex < 0)
                {
                    break;
                }
            }

            stnum = InfoTables.States[psp.StateIndex].NextState;
        }
        while (psp.Tics == 0);
        // an initial state of 0 could cycle through
    }

    // ------------------------------------------------------------------
    // P_CalcSwing (p_pspr.c:114-130) — unused by the 1.10 game loop but
    // part of the module.
    // ------------------------------------------------------------------

    public static void CalcSwing(Player player)
    {
        Log.Verbose("CalcSwing()");

        int swing = player.Bob;

        int angle = (AngleTables.FineAngles / 70 * MapObject.LevelTime) & AngleTables.FineMask;
        SwingX = FixedPoint.FixedMul(swing, AngleTables.FineSine[angle]);

        angle = (AngleTables.FineAngles / 70 * MapObject.LevelTime + AngleTables.FineAngles / 2) & AngleTables.FineMask;
        SwingY = -FixedPoint.FixedMul(SwingX, AngleTables.FineSine[angle]);
    }

    // ------------------------------------------------------------------
    // P_BringUpWeapon (p_pspr.c:139-158)
    // ------------------------------------------------------------------

    /// <summary>Starts bringing the pending weapon up from the bottom of the screen.</summary>
    public static void BringUpWeapon(Player player)
    {
        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("BringUpWeapon(pending={Pending}, ready={Ready})", player.PendingWeapon, player.ReadyWeapon);
        }

        if (player.PendingWeapon == WeaponTables.NoChange)
        {
            player.PendingWeapon = player.ReadyWeapon;
        }

        if (player.PendingWeapon == WeaponTables.ChainSaw)
        {
            GameContext.StartSoundAt(PlayerOrigin(player), SfxId.SawUp);
        }

        int newState = WeaponTables.Info[player.PendingWeapon].UpState;

        player.PendingWeapon = WeaponTables.NoChange;
        player.Psprites[PsWeapon].Sy = WeaponBottom;

        SetPsprite(player, PsWeapon, newState);
    }

    // ------------------------------------------------------------------
    // P_CheckAmmo (p_pspr.c:166-247)
    // ------------------------------------------------------------------

    /// <summary>
    /// Returns true if there is enough ammo to shoot. If not, selects
    /// the next weapon to use.
    /// </summary>
    public static bool CheckAmmo(Player player)
    {
        int ammo = WeaponTables.Info[player.ReadyWeapon].Ammo;

        // Minimal amount for one shot varies.
        int count;
        if (player.ReadyWeapon == WeaponTables.Bfg)
        {
            count = BfgCells;
        }
        else if (player.ReadyWeapon == WeaponTables.SuperShotgun)
        {
            count = 2;      // Double barrel.
        }
        else
        {
            count = 1;      // Regular.
        }

        // Some do not need ammunition anyway.
        // Return if current ammunition sufficient.
        if (ammo == WeaponTables.AmNoAmmo || player.Ammo[ammo] >= count)
        {
            return true;
        }

        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("CheckAmmo: out of ammo for weapon {Weapon}", player.ReadyWeapon);
        }

        // Out of ammo, pick a weapon to change to.
        // Preferences are set here.
        do
        {
            if (player.WeaponOwned[WeaponTables.Plasma]
                && player.Ammo[WeaponTables.AmCell] != 0
                && !MapObject.Shareware)
            {
                player.PendingWeapon = WeaponTables.Plasma;
            }
            else if (player.WeaponOwned[WeaponTables.SuperShotgun]
                && player.Ammo[WeaponTables.AmShell] > 2
                && MapObject.Commercial)
            {
                player.PendingWeapon = WeaponTables.SuperShotgun;
            }
            else if (player.WeaponOwned[WeaponTables.ChainGun]
                && player.Ammo[WeaponTables.AmClip] != 0)
            {
                player.PendingWeapon = WeaponTables.ChainGun;
            }
            else if (player.WeaponOwned[WeaponTables.Shotgun]
                && player.Ammo[WeaponTables.AmShell] != 0)
            {
                player.PendingWeapon = WeaponTables.Shotgun;
            }
            else if (player.Ammo[WeaponTables.AmClip] != 0)
            {
                player.PendingWeapon = WeaponTables.Pistol;
            }
            else if (player.WeaponOwned[WeaponTables.ChainSaw])
            {
                player.PendingWeapon = WeaponTables.ChainSaw;
            }
            else if (player.WeaponOwned[WeaponTables.Missile]
                && player.Ammo[WeaponTables.AmMisl] != 0)
            {
                player.PendingWeapon = WeaponTables.Missile;
            }
            else if (player.WeaponOwned[WeaponTables.Bfg]
                && player.Ammo[WeaponTables.AmCell] > 40
                && !MapObject.Shareware)
            {
                player.PendingWeapon = WeaponTables.Bfg;
            }
            else
            {
                // If everything fails.
                player.PendingWeapon = WeaponTables.Fist;
            }
        }
        while (player.PendingWeapon == WeaponTables.NoChange);

        // Now set appropriate weapon overlay.
        SetPsprite(player, PsWeapon, WeaponTables.Info[player.ReadyWeapon].DownState);

        return false;
    }

    // ------------------------------------------------------------------
    // P_FireWeapon (p_pspr.c:253-266)
    // ------------------------------------------------------------------

    public static void FireWeapon(Player player)
    {
        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("FireWeapon(weapon={Weapon})", player.ReadyWeapon);
        }

        if (!CheckAmmo(player))
        {
            return;
        }

        MapObject.SetMobjState(player.Mo!, PlayerStates.PlayAtk1);
        int newState = WeaponTables.Info[player.ReadyWeapon].AttackState;
        SetPsprite(player, PsWeapon, newState);
        EnemyAI.NoiseAlert(player.Mo!, player.Mo!);
    }

    // ------------------------------------------------------------------
    // P_DropWeapon (p_pspr.c:274-280)
    // ------------------------------------------------------------------

    /// <summary>Player died, so put the weapon away.</summary>
    public static void DropWeapon(Player player)
    {
        Log.Verbose("DropWeapon()");
        SetPsprite(player, PsWeapon, WeaponTables.Info[player.ReadyWeapon].DownState);
    }

    // ------------------------------------------------------------------
    // A_WeaponReady (p_pspr.c:290-340)
    // ------------------------------------------------------------------

    /// <summary>
    /// The player can fire the weapon or change to another weapon at
    /// this time. Follows after getting weapon up, or after previous
    /// attack/fire sequence.
    /// </summary>
    public static void WeaponReady(Player player, PspDef psp)
    {
        // get out of attack state
        if (player.Mo!.StateIndex == PlayerStates.PlayAtk1
            || player.Mo.StateIndex == PlayerStates.PlayAtk2)
        {
            MapObject.SetMobjState(player.Mo, PlayerStates.Play);
        }

        if (player.ReadyWeapon == WeaponTables.ChainSaw
            && psp.StateIndex == PlayerStates.Saw)
        {
            GameContext.StartSoundAt(PlayerOrigin(player), SfxId.SawIdl);
        }

        // check for change
        //  if player is dead, put the weapon away
        if (player.PendingWeapon != WeaponTables.NoChange || player.Health == 0)
        {
            // change weapon (pending weapon should already be validated)
            int newState = WeaponTables.Info[player.ReadyWeapon].DownState;
            SetPsprite(player, PsWeapon, newState);
            return;
        }

        // check for fire
        //  the missile launcher and bfg do not auto fire
        if ((player.Cmd.Buttons & TicCmdButtons.Attack) != 0)
        {
            if (!player.AttackDown
                || (player.ReadyWeapon != WeaponTables.Missile
                    && player.ReadyWeapon != WeaponTables.Bfg))
            {
                player.AttackDown = true;
                FireWeapon(player);
                return;
            }
        }
        else
        {
            player.AttackDown = false;
        }

        // bob the weapon based on movement speed (p_pspr.c:369-374):
        // finecosine over the full circle for sx, the half-circle mask
        // (FINEANGLES/2-1) with finesine for sy — the U-shaped path.
        int angle = (128 * MapObject.LevelTime) & AngleTables.FineMask;
        psp.Sx = FixedPoint.FracUnit + FixedPoint.FixedMul(player.Bob, AngleTables.FineCosine[angle]);
        angle &= AngleTables.FineAngles / 2 - 1;
        psp.Sy = WeaponTop + FixedPoint.FixedMul(player.Bob, AngleTables.FineSine[angle]);
    }

    // ------------------------------------------------------------------
    // A_ReFire (p_pspr.c:347-368)
    // ------------------------------------------------------------------

    /// <summary>The player can re-fire the weapon without lowering it entirely.</summary>
    public static void ReFire(Player player, PspDef psp)
    {
        // check for fire
        //  (if a weaponchange is pending, let it go through instead)
        if ((player.Cmd.Buttons & TicCmdButtons.Attack) != 0
            && player.PendingWeapon == WeaponTables.NoChange
            && player.Health != 0)
        {
            player.Refire++;
            FireWeapon(player);
        }
        else
        {
            player.Refire = 0;
            CheckAmmo(player);
        }
    }

    /// <summary>A_CheckReload (p_pspr.c:371-380).</summary>
    public static void CheckReload(Player player, PspDef psp)
    {
        CheckAmmo(player);
    }

    // ------------------------------------------------------------------
    // A_Lower (p_pspr.c:389-425)
    // ------------------------------------------------------------------

    /// <summary>Lowers current weapon, and changes weapon at bottom.</summary>
    public static void Lower(Player player, PspDef psp)
    {
        psp.Sy += LowerSpeed;

        // Is already down.
        if (psp.Sy < WeaponBottom)
        {
            return;
        }

        // Player is dead.
        if (player.PlayerState == PlayerState.Dead)
        {
            psp.Sy = WeaponBottom;

            // don't bring weapon back up
            return;
        }

        // The old weapon has been lowered off the screen,
        // so change the weapon and start raising it
        if (player.Health == 0)
        {
            // Player is dead, so keep the weapon off screen.
            SetPsprite(player, PsWeapon, PlayerStates.Null);
            return;
        }

        player.ReadyWeapon = player.PendingWeapon;

        BringUpWeapon(player);
    }

    // ------------------------------------------------------------------
    // A_Raise (p_pspr.c:431-452)
    // ------------------------------------------------------------------

    public static void Raise(Player player, PspDef psp)
    {
        psp.Sy -= RaiseSpeed;

        if (psp.Sy > WeaponTop)
        {
            return;
        }

        psp.Sy = WeaponTop;

        // The weapon has been raised all the way,
        //  so change to the ready state.
        int newState = WeaponTables.Info[player.ReadyWeapon].ReadyState;

        SetPsprite(player, PsWeapon, newState);
    }

    // ------------------------------------------------------------------
    // A_GunFlash (p_pspr.c:459-466)
    // ------------------------------------------------------------------

    public static void GunFlash(Player player, PspDef psp)
    {
        MapObject.SetMobjState(player.Mo!, PlayerStates.PlayAtk2);
        SetPsprite(player, PsFlash, WeaponTables.Info[player.ReadyWeapon].FlashState);
    }

    // ------------------------------------------------------------------
    // WEAPON ATTACKS
    // ------------------------------------------------------------------

    /// <summary>A_Punch (p_pspr.c:477-507).</summary>
    public static void Punch(Player player, PspDef psp)
    {
        Log.Verbose("A_Punch()");

        int damage = (MapObject.PRandom() % 10 + 1) << 1;

        if (player.Powers[WeaponTables.PwStrength] != 0)
        {
            damage *= 10;
        }

        uint angle = player.Mo!.Angle;
        angle += (uint)((MapObject.PRandom() - MapObject.PRandom()) << 18);
        int slope = LineAttack.AimLineAttack(player.Mo, angle, LineAttack.MeleeRange);
        LineAttack.Attack(player.Mo, angle, LineAttack.MeleeRange, slope, damage);

        // turn to face target
        if (LineAttack.LineTarget is not null)
        {
            GameContext.StartSoundAt(PlayerOrigin(player), SfxId.Punch);
            player.Mo.Angle = RendererMath.PointToAngle2(
                player.Mo.X, player.Mo.Y, LineAttack.LineTarget.X, LineAttack.LineTarget.Y);
        }
    }

    /// <summary>A_Saw (p_pspr.c:513-562).</summary>
    public static void Saw(Player player, PspDef psp)
    {
        Log.Verbose("A_Saw()");

        int damage = 2 * (MapObject.PRandom() % 10 + 1);
        uint angle = player.Mo!.Angle;
        angle += (uint)((MapObject.PRandom() - MapObject.PRandom()) << 18);

        // use meleerange + 1 se the puff doesn't skip the flash
        int slope = LineAttack.AimLineAttack(player.Mo, angle, LineAttack.MeleeRange + 1);
        LineAttack.Attack(player.Mo, angle, LineAttack.MeleeRange + 1, slope, damage);

        if (LineAttack.LineTarget is null)
        {
            GameContext.StartSoundAt(PlayerOrigin(player), SfxId.Sawful);
            return;
        }
        GameContext.StartSoundAt(PlayerOrigin(player), SfxId.SawHit);

        // turn to face target
        angle = RendererMath.PointToAngle2(
            player.Mo.X, player.Mo.Y, LineAttack.LineTarget.X, LineAttack.LineTarget.Y);
        if (angle - player.Mo.Angle > AngleTables.Ang180)
        {
            if (angle - player.Mo.Angle < unchecked(0u - AngleTables.Ang90 / 20))
            {
                player.Mo.Angle = angle + AngleTables.Ang90 / 21;
            }
            else
            {
                player.Mo.Angle -= AngleTables.Ang90 / 20;
            }
        }
        else
        {
            if (angle - player.Mo.Angle > AngleTables.Ang90 / 20)
            {
                player.Mo.Angle = angle - AngleTables.Ang90 / 21;
            }
            else
            {
                player.Mo.Angle += AngleTables.Ang90 / 20;
            }
        }
        player.Mo.Flags |= MobjFlags.JustAttacked;
    }

    /// <summary>A_FireMissile (p_pspr.c:569-577).</summary>
    public static void FireMissile(Player player, PspDef psp)
    {
        Log.Verbose("A_FireMissile()");
        player.Ammo[WeaponTables.Info[player.ReadyWeapon].Ammo]--;
        MapObject.SpawnPlayerMissile(player.Mo!, MobjType.Rocket);
    }

    /// <summary>A_FireBFG (p_pspr.c:583-591).</summary>
    public static void FireBFG(Player player, PspDef psp)
    {
        Log.Verbose("A_FireBFG()");
        player.Ammo[WeaponTables.Info[player.ReadyWeapon].Ammo] -= BfgCells;
        MapObject.SpawnPlayerMissile(player.Mo!, MobjType.Bfg);
    }

    /// <summary>A_FirePlasma (p_pspr.c:598-612).</summary>
    public static void FirePlasma(Player player, PspDef psp)
    {
        Log.Verbose("A_FirePlasma()");
        player.Ammo[WeaponTables.Info[player.ReadyWeapon].Ammo]--;

        SetPsprite(player, PsFlash,
            WeaponTables.Info[player.ReadyWeapon].FlashState + (MapObject.PRandom() & 1));

        MapObject.SpawnPlayerMissile(player.Mo!, MobjType.Plasma);
    }

    // ------------------------------------------------------------------
    // P_BulletSlope (p_pspr.c:620-643)
    // ------------------------------------------------------------------

    /// <summary>
    /// Sets a slope so a near miss is at aproximately the height of the
    /// intended target.
    /// </summary>
    public static void SetBulletSlope(Mobj mo)
    {
        // see which target is to be aimed at
        uint an = mo.Angle;
        BulletSlope = LineAttack.AimLineAttack(mo, an, 16 * 64 * FixedPoint.FracUnit);

        if (LineAttack.LineTarget is null)
        {
            an += 1u << 26;
            BulletSlope = LineAttack.AimLineAttack(mo, an, 16 * 64 * FixedPoint.FracUnit);
            if (LineAttack.LineTarget is null)
            {
                an -= 2u << 26;
                BulletSlope = LineAttack.AimLineAttack(mo, an, 16 * 64 * FixedPoint.FracUnit);
            }
        }
    }

    // ------------------------------------------------------------------
    // P_GunShot (p_pspr.c:649-665)
    // ------------------------------------------------------------------

    public static void GunShot(Mobj mo, bool accurate)
    {
        int damage = 5 * (MapObject.PRandom() % 3 + 1);
        uint angle = mo.Angle;

        if (!accurate)
        {
            angle += (uint)((MapObject.PRandom() - MapObject.PRandom()) << 18);
        }

        LineAttack.Attack(mo, angle, LineAttack.MissileRange, BulletSlope, damage);
    }

    /// <summary>A_FirePistol (p_pspr.c:671-689).</summary>
    public static void FirePistol(Player player, PspDef psp)
    {
        Log.Verbose("A_FirePistol()");

        GameContext.StartSoundAt(PlayerOrigin(player), SfxId.Pistol);

        MapObject.SetMobjState(player.Mo!, PlayerStates.PlayAtk2);
        player.Ammo[WeaponTables.Info[player.ReadyWeapon].Ammo]--;

        SetPsprite(player, PsFlash, WeaponTables.Info[player.ReadyWeapon].FlashState);

        SetBulletSlope(player.Mo!);
        GunShot(player.Mo!, player.Refire == 0);
    }

    /// <summary>A_FireShotgun (p_pspr.c:695-717).</summary>
    public static void FireShotgun(Player player, PspDef psp)
    {
        Log.Verbose("A_FireShotgun()");

        GameContext.StartSoundAt(PlayerOrigin(player), SfxId.Shotgn);
        MapObject.SetMobjState(player.Mo!, PlayerStates.PlayAtk2);

        player.Ammo[WeaponTables.Info[player.ReadyWeapon].Ammo]--;

        SetPsprite(player, PsFlash, WeaponTables.Info[player.ReadyWeapon].FlashState);

        SetBulletSlope(player.Mo!);

        for (int i = 0; i < 7; i++)
        {
            GunShot(player.Mo!, accurate: false);
        }
    }

    /// <summary>A_FireShotgun2 (p_pspr.c:724-758).</summary>
    public static void FireShotgun2(Player player, PspDef psp)
    {
        Log.Verbose("A_FireShotgun2()");

        GameContext.StartSoundAt(PlayerOrigin(player), SfxId.Dshtgn);
        MapObject.SetMobjState(player.Mo!, PlayerStates.PlayAtk2);

        player.Ammo[WeaponTables.Info[player.ReadyWeapon].Ammo] -= 2;

        SetPsprite(player, PsFlash, WeaponTables.Info[player.ReadyWeapon].FlashState);

        SetBulletSlope(player.Mo!);

        for (int i = 0; i < 20; i++)
        {
            int damage = 5 * (MapObject.PRandom() % 3 + 1);
            uint angle = player.Mo!.Angle;
            angle += (uint)((MapObject.PRandom() - MapObject.PRandom()) << 19);
            LineAttack.Attack(player.Mo, angle, LineAttack.MissileRange,
                BulletSlope + ((MapObject.PRandom() - MapObject.PRandom()) << 5), damage);
        }
    }

    /// <summary>A_FireCGun (p_pspr.c:765-792).</summary>
    public static void FireCGun(Player player, PspDef psp)
    {
        Log.Verbose("A_FireCGun()");

        GameContext.StartSoundAt(PlayerOrigin(player), SfxId.Pistol);

        if (player.Ammo[WeaponTables.Info[player.ReadyWeapon].Ammo] == 0)
        {
            return;
        }

        MapObject.SetMobjState(player.Mo!, PlayerStates.PlayAtk2);
        player.Ammo[WeaponTables.Info[player.ReadyWeapon].Ammo]--;

        SetPsprite(player, PsFlash,
            WeaponTables.Info[player.ReadyWeapon].FlashState
            + psp.StateIndex
            - PlayerStates.Chain1);

        SetBulletSlope(player.Mo!);

        GunShot(player.Mo!, player.Refire == 0);
    }

    /// <summary>A_Light0 / A_Light1 / A_Light2 (p_pspr.c:799-812).</summary>
    public static void Light0(Player player, PspDef psp) => player.ExtraLight = 0;
    public static void Light1(Player player, PspDef psp) => player.ExtraLight = 1;
    public static void Light2(Player player, PspDef psp) => player.ExtraLight = 2;

    /// <summary>A_BFGsound (p_pspr.c:856-862).</summary>
    public static void BFGsound(Player player, PspDef psp)
    {
        GameContext.StartSoundAt(PlayerOrigin(player), SfxId.Bfg);
    }

    /// <summary>A_OpenShotgun2 / A_LoadShotgun2 / A_CloseShotgun2 (p_enemy.c:1777-1805).</summary>
    public static void OpenShotgun2(Player player, PspDef psp)
    {
        GameContext.StartSoundAt(PlayerOrigin(player), SfxId.Dbopn);
    }

    public static void LoadShotgun2(Player player, PspDef psp)
    {
        GameContext.StartSoundAt(PlayerOrigin(player), SfxId.Dbload);
    }

    public static void CloseShotgun2(Player player, PspDef psp)
    {
        GameContext.StartSoundAt(PlayerOrigin(player), SfxId.Dbcls);
        ReFire(player, psp);
    }

    // ------------------------------------------------------------------
    // P_SetupPsprites (p_pspr.c:870-882)
    // ------------------------------------------------------------------

    /// <summary>Called at start of level for each player.</summary>
    public static void SetupPsprites(Player player)
    {
        Log.Verbose("SetupPsprites(ready={Ready})", player.ReadyWeapon);

        // remove all psprites
        for (int i = 0; i < NumPsprites; i++)
        {
            player.Psprites[i].StateIndex = -1;
        }

        // spawn the gun
        player.PendingWeapon = player.ReadyWeapon;
        BringUpWeapon(player);
    }

    // ------------------------------------------------------------------
    // P_MovePsprites (p_pspr.c:890-916)
    // ------------------------------------------------------------------

    /// <summary>Called every tic by player thinking routine.</summary>
    public static void MovePsprites(Player player)
    {
        for (int i = 0; i < NumPsprites; i++)
        {
            var psp = player.Psprites[i];

            // a null state means not active
            if (psp.StateIndex >= 0)
            {
                // drop tic count and possibly change state

                // a -1 tic count never changes
                if (psp.Tics != -1)
                {
                    psp.Tics--;
                    if (psp.Tics == 0)
                    {
                        SetPsprite(player, i, InfoTables.States[psp.StateIndex].NextState);
                    }
                }
            }
        }

        player.Psprites[PsFlash].Sx = player.Psprites[PsWeapon].Sx;
        player.Psprites[PsFlash].Sy = player.Psprites[PsWeapon].Sy;
    }
}
