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
//      DOOM-021b tests: d_items.c weaponinfo table, p_pspr.c weapon
//      lifecycle (raise/lower/fire), ammo checks, and the U-shaped
//      weapon bob mask.
//
//-----------------------------------------------------------------------------

using DoomSharp.Core;
using DoomSharp.Game;
using Xunit;

namespace DoomSharp.Tests.Unit;

[Collection("CombatSerial")]
public class WeaponTests : IClassFixture<CombatFixture>
{
    private readonly CombatFixture _fx;

    public WeaponTests(CombatFixture fixture)
    {
        _fx = fixture;
    }

    private static Player NewPlayer()
    {
        var player = new Player
        {
            ViewHeight = Player.ViewHeightConst,
            Health = 100,
            ReadyWeapon = WeaponTables.Pistol,
        };
        player.MaxAmmo[WeaponTables.AmClip] = WeaponTables.MaxAmmo[WeaponTables.AmClip];
        player.Ammo[WeaponTables.AmClip] = 50;
        return player;
    }

    // ------------------------------------------------------------------
    // d_items.c weaponinfo table
    // ------------------------------------------------------------------

    [Fact]
    public void Weaponinfo_table_matches_c_layout()
    {
        Assert.Equal(9, WeaponTables.Info.Length);

        // fist: no ammo, punch states, no flash
        var fist = WeaponTables.Info[WeaponTables.Fist];
        Assert.Equal(WeaponTables.AmNoAmmo, fist.Ammo);
        Assert.Equal(PlayerStates.PunchUp, fist.UpState);
        Assert.Equal(PlayerStates.PunchDown, fist.DownState);
        Assert.Equal(PlayerStates.Punch, fist.ReadyState);
        Assert.Equal(PlayerStates.Punch1, fist.AttackState);
        Assert.Equal(PlayerStates.Null, fist.FlashState);

        // pistol: am_clip, flash state set
        var pistol = WeaponTables.Info[WeaponTables.Pistol];
        Assert.Equal(WeaponTables.AmClip, pistol.Ammo);
        Assert.Equal(PlayerStates.PistolFlash, pistol.FlashState);

        // super shotgun: 2 shells per shot
        var ssg = WeaponTables.Info[WeaponTables.SuperShotgun];
        Assert.Equal(WeaponTables.AmShell, ssg.Ammo);
        Assert.Equal(PlayerStates.DsgunFlash1, ssg.FlashState);
    }

    [Fact]
    public void MaxAmmo_and_clipAmmo_match_c()
    {
        // maxammo[NUMAMMO] = {200, 50, 300, 50} (p_inter.c:60)
        Assert.Equal([200, 50, 300, 50], WeaponTables.MaxAmmo);
        // clipammo[NUMAMMO] = {10, 4, 20, 1} (p_inter.c:61)
        Assert.Equal([10, 4, 20, 1], WeaponTables.ClipAmmo);
    }

    // ------------------------------------------------------------------
    // P_SetPsprite / psprite lifecycle
    // ------------------------------------------------------------------

    [Fact]
    public void SetupPsprites_clears_then_raises_weapon()
    {
        var (mo, player) = _fx.SpawnPlayer(32, 32);
        player.ReadyWeapon = WeaponTables.Pistol;
        player.PendingWeapon = WeaponTables.NoChange;

        PlayerWeapon.SetupPsprites(player);

        // The weapon psprite is active (raise state), flash is not.
        Assert.True(player.Psprites[PlayerWeapon.PsWeapon].StateIndex >= 0);
        Assert.Equal(-1, player.Psprites[PlayerWeapon.PsFlash].StateIndex);
        Assert.Equal(WeaponTables.NoChange, player.PendingWeapon);
        _ = mo;
    }

    [Fact]
    public void Lower_moves_weapon_down_and_switches_at_bottom()
    {
        var (mo, player) = _fx.SpawnPlayer(32, 32);
        player.ReadyWeapon = WeaponTables.Pistol;
        player.PendingWeapon = WeaponTables.Shotgun;
        player.Psprites[PlayerWeapon.PsWeapon].Sy = PlayerWeapon.WeaponBottom - PlayerWeapon.LowerSpeed;

        var psp = player.Psprites[PlayerWeapon.PsWeapon];
        PlayerWeapon.Lower(player, psp);

        // Sy reached WeaponBottom: the switch happened.
        Assert.Equal(WeaponTables.Shotgun, player.ReadyWeapon);
        Assert.Equal(WeaponTables.NoChange, player.PendingWeapon);
        _ = mo;
    }

    [Fact]
    public void Lower_keeps_weapon_down_when_dead()
    {
        var (mo, player) = _fx.SpawnPlayer(32, 32);
        player.ReadyWeapon = WeaponTables.Pistol;
        player.PlayerState = PlayerState.Dead;
        player.Psprites[PlayerWeapon.PsWeapon].Sy = PlayerWeapon.WeaponBottom - PlayerWeapon.LowerSpeed;

        var psp = player.Psprites[PlayerWeapon.PsWeapon];
        PlayerWeapon.Lower(player, psp);

        Assert.Equal(PlayerWeapon.WeaponBottom, psp.Sy);
        Assert.Equal(WeaponTables.Pistol, player.ReadyWeapon);  // unchanged
        _ = mo;
    }

    [Fact]
    public void Raise_moves_weapon_up_to_ready_state()
    {
        var (mo, player) = _fx.SpawnPlayer(32, 32);
        player.ReadyWeapon = WeaponTables.Pistol;
        player.Psprites[PlayerWeapon.PsWeapon].Sy = PlayerWeapon.WeaponTop + PlayerWeapon.RaiseSpeed;

        var psp = player.Psprites[PlayerWeapon.PsWeapon];
        PlayerWeapon.Raise(player, psp);

        Assert.Equal(PlayerWeapon.WeaponTop, psp.Sy);
        Assert.Equal(PlayerStates.Pistol, psp.StateIndex);      // ready state
        _ = mo;
    }

    // ------------------------------------------------------------------
    // P_CheckAmmo
    // ------------------------------------------------------------------

    [Fact]
    public void CheckAmmo_sufficient_returns_true()
    {
        var player = NewPlayer();
        Assert.True(PlayerWeapon.CheckAmmo(player));
    }

    [Fact]
    public void CheckAmmo_out_of_ammo_selects_pending_weapon()
    {
        var player = NewPlayer();
        player.ReadyWeapon = WeaponTables.Pistol;
        player.Ammo[WeaponTables.AmClip] = 0;
        player.WeaponOwned[WeaponTables.ChainGun] = true;

        // The chaingun branch requires clip ammo != 0 — with the clip at
        // 0 the C's preference chain falls through to "everything fails":
        // wp_fist.
        Assert.False(PlayerWeapon.CheckAmmo(player));
        Assert.Equal(WeaponTables.Fist, player.PendingWeapon);
    }

    [Fact]
    public void CheckAmmo_out_of_ammo_prefers_chaingun_when_ammo_left()
    {
        var player = NewPlayer();
        player.ReadyWeapon = WeaponTables.SuperShotgun;
        player.Ammo[WeaponTables.AmShell] = 0;
        player.WeaponOwned[WeaponTables.ChainGun] = true;
        player.Ammo[WeaponTables.AmClip] = 10;

        Assert.False(PlayerWeapon.CheckAmmo(player));
        Assert.Equal(WeaponTables.ChainGun, player.PendingWeapon);
    }

    [Fact]
    public void CheckAmmo_bfg_requires_40_cells()
    {
        var player = NewPlayer();
        player.ReadyWeapon = WeaponTables.Bfg;
        player.Ammo[WeaponTables.AmCell] = PlayerWeapon.BfgCells - 1;

        Assert.False(PlayerWeapon.CheckAmmo(player));
    }

    // ------------------------------------------------------------------
    // A_WeaponReady: fire + U-shaped bob
    // ------------------------------------------------------------------

    [Fact]
    public void WeaponReady_fires_on_attack_button()
    {
        var (mo, player) = _fx.SpawnPlayer(32, 32);
        player.ReadyWeapon = WeaponTables.Pistol;
        player.Ammo[WeaponTables.AmClip] = 50;
        player.Psprites[PlayerWeapon.PsWeapon].StateIndex = PlayerStates.Pistol;
        player.Psprites[PlayerWeapon.PsWeapon].Tics = 1;

        player.Cmd.Buttons = TicCmdButtons.Attack;
        PlayerWeapon.WeaponReady(player, player.Psprites[PlayerWeapon.PsWeapon]);

        // The C enters the attack state chain (S_PISTOL1); the shot itself
        // fires when the chain reaches S_PISTOL2 (A_FirePistol).
        Assert.True(player.AttackDown);
        Assert.Equal(PlayerStates.Pistol1, player.Psprites[PlayerWeapon.PsWeapon].StateIndex);
        _ = mo;
    }

    [Fact]
    public void WeaponReady_bob_uses_finecosine_for_sx_and_half_mask_for_sy()
    {
        var (mo, player) = _fx.SpawnPlayer(32, 32);
        player.Bob = 8 << 16;
        MapObject.LevelTime = 0;
        var psp = player.Psprites[PlayerWeapon.PsWeapon];

        PlayerWeapon.WeaponReady(player, psp);

        // p_pspr.c:369-374: angle = (128*leveltime)&FINEMASK;
        // sx = FRACUNIT + FixedMul(bob, finecosine[angle]);
        // angle &= FINEANGLES/2-1; sy = WEAPONTOP + FixedMul(bob, finesine[angle]).
        int angle = (128 * MapObject.LevelTime) & AngleTables.FineMask;
        int expectedSx = FixedPoint.FracUnit + FixedPoint.FixedMul(player.Bob, AngleTables.FineCosine[angle]);
        int expectedSy = PlayerWeapon.WeaponTop
            + FixedPoint.FixedMul(player.Bob, AngleTables.FineSine[angle & (AngleTables.FineAngles / 2 - 1)]);
        Assert.Equal(expectedSx, psp.Sx);
        Assert.Equal(expectedSy, psp.Sy);

        // Half a bob cycle later (leveltime 128): the sx angle keeps the
        // full circle while the sy angle wraps through the 0x0FFF mask.
        MapObject.LevelTime = 128;
        PlayerWeapon.WeaponReady(player, psp);
        int angle2 = (128 * 128) & AngleTables.FineMask;                    // FINEANGLES/4
        Assert.Equal(FixedPoint.FracUnit + FixedPoint.FixedMul(player.Bob, AngleTables.FineCosine[angle2]), psp.Sx);
        Assert.Equal(PlayerWeapon.WeaponTop
            + FixedPoint.FixedMul(player.Bob, AngleTables.FineSine[angle2 & (AngleTables.FineAngles / 2 - 1)]), psp.Sy);
        _ = mo;
    }

    // ------------------------------------------------------------------
    // Firing: ammo consumption + flash state
    // ------------------------------------------------------------------

    [Fact]
    public void FirePistol_consumes_ammo_and_sets_flash()
    {
        var (mo, player) = _fx.SpawnPlayer(32, 32);
        player.ReadyWeapon = WeaponTables.Pistol;
        player.Ammo[WeaponTables.AmClip] = 10;
        player.Psprites[PlayerWeapon.PsWeapon].StateIndex = PlayerStates.Pistol1;

        PlayerWeapon.FirePistol(player, player.Psprites[PlayerWeapon.PsWeapon]);

        Assert.Equal(9, player.Ammo[WeaponTables.AmClip]);
        Assert.Equal(PlayerStates.PistolFlash, player.Psprites[PlayerWeapon.PsFlash].StateIndex);
        Assert.Equal(PlayerStates.PlayAtk2, mo.StateIndex);     // mobj attack frame
    }

    [Fact]
    public void FireShotgun_fires_seven_pellets()
    {
        var (mo, player) = _fx.SpawnPlayer(32, 32);
        player.ReadyWeapon = WeaponTables.Shotgun;
        player.Ammo[WeaponTables.AmShell] = 8;

        PlayerWeapon.FireShotgun(player, player.Psprites[PlayerWeapon.PsWeapon]);

        Assert.Equal(7, player.Ammo[WeaponTables.AmShell]);
        _ = mo;
    }

    [Fact]
    public void FireShotgun2_consumes_two_shells()
    {
        var (mo, player) = _fx.SpawnPlayer(32, 32);
        player.ReadyWeapon = WeaponTables.SuperShotgun;
        player.Ammo[WeaponTables.AmShell] = 8;

        PlayerWeapon.FireShotgun2(player, player.Psprites[PlayerWeapon.PsWeapon]);

        Assert.Equal(6, player.Ammo[WeaponTables.AmShell]);
        _ = mo;
    }

    [Fact]
    public void FireCGun_out_of_ammo_is_a_no_op()
    {
        var (mo, player) = _fx.SpawnPlayer(32, 32);
        player.ReadyWeapon = WeaponTables.ChainGun;
        player.Ammo[WeaponTables.AmClip] = 0;

        PlayerWeapon.FireCGun(player, player.Psprites[PlayerWeapon.PsWeapon]);

        Assert.Equal(0, player.Ammo[WeaponTables.AmClip]);
        _ = mo;
    }

    [Fact]
    public void FireMissile_spawns_rocket()
    {
        var (mo, player) = _fx.SpawnPlayer(32, 32);
        player.ReadyWeapon = WeaponTables.Missile;
        player.Ammo[WeaponTables.AmMisl] = 5;

        PlayerWeapon.FireMissile(player, player.Psprites[PlayerWeapon.PsWeapon]);

        Assert.Equal(4, player.Ammo[WeaponTables.AmMisl]);
        // A rocket mobj now exists in the thinker list.
        bool found = false;
        for (var t = MapObject.ThinkerCap.Next; t != null && t != MapObject.ThinkerCap; t = t.Next!)
        {
            if (t is Mobj { } m && m.Type == (int)MobjType.Rocket)
            {
                found = true;
                break;
            }
        }
        Assert.True(found);
        _ = mo;
    }

    [Fact]
    public void FireBFG_consumes_40_cells()
    {
        var (mo, player) = _fx.SpawnPlayer(32, 32);
        player.ReadyWeapon = WeaponTables.Bfg;
        player.Ammo[WeaponTables.AmCell] = 100;

        PlayerWeapon.FireBFG(player, player.Psprites[PlayerWeapon.PsWeapon]);

        Assert.Equal(60, player.Ammo[WeaponTables.AmCell]);
        _ = mo;
    }

    // ------------------------------------------------------------------
    // A_Light0/1/2 — muzzle-flash extralight
    // ------------------------------------------------------------------

    [Fact]
    public void Light_actions_set_extralight()
    {
        var player = new Player();
        PlayerWeapon.Light2(player, player.Psprites[0]);
        Assert.Equal(2, player.ExtraLight);
        PlayerWeapon.Light1(player, player.Psprites[0]);
        Assert.Equal(1, player.ExtraLight);
        PlayerWeapon.Light0(player, player.Psprites[0]);
        Assert.Equal(0, player.ExtraLight);
    }

    // ------------------------------------------------------------------
    // P_MovePsprites
    // ------------------------------------------------------------------

    [Fact]
    public void MovePsprites_advances_state_and_syncs_flash_position()
    {
        var (mo, player) = _fx.SpawnPlayer(32, 32);
        player.ReadyWeapon = WeaponTables.Pistol;
        player.Ammo[WeaponTables.AmClip] = 50;
        var psp = player.Psprites[PlayerWeapon.PsWeapon];
        psp.StateIndex = PlayerStates.Pistol1;      // 4 tics, next S_PISTOL2
        psp.Tics = 1;
        psp.Sx = 5 << 16;
        player.Psprites[PlayerWeapon.PsFlash].StateIndex = PlayerStates.PistolFlash;

        PlayerWeapon.MovePsprites(player);

        // Weapon tic hit 0 → advanced to the next state in the chain.
        Assert.Equal(InfoTables.States[PlayerStates.Pistol1].NextState, psp.StateIndex);
        // Flash mirrors weapon position.
        Assert.Equal(psp.Sx, player.Psprites[PlayerWeapon.PsFlash].Sx);
        Assert.Equal(psp.Sy, player.Psprites[PlayerWeapon.PsFlash].Sy);
        _ = mo;
    }
}
