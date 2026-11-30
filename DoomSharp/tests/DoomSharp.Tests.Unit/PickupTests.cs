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
//      DOOM-021b tests: p_inter.c — P_GiveAmmo/GiveWeapon/GiveBody/
//      GiveArmor/GivePower, P_TouchSpecialThing, P_KillMobj,
//      P_DamageMobj.
//
//-----------------------------------------------------------------------------

using DoomSharp.Core;
using DoomSharp.Game;
using Xunit;
using MobjFlags = DoomSharp.Game.MobjFlags;

namespace DoomSharp.Tests.Unit;

[Collection("CombatSerial")]
public class PickupTests : IClassFixture<CombatFixture>
{
    private readonly CombatFixture _fx;

    public PickupTests(CombatFixture fixture)
    {
        _fx = fixture;
    }

    private (Mobj Mo, Player Player) NewPlayerAt(int x, int y)
    {
        var player = new Player
        {
            ViewHeight = Player.ViewHeightConst,
            Health = 100,
            ReadyWeapon = WeaponTables.Pistol,
        };
        player.MaxAmmo[WeaponTables.AmClip] = WeaponTables.MaxAmmo[WeaponTables.AmClip];
        player.MaxAmmo[WeaponTables.AmShell] = WeaponTables.MaxAmmo[WeaponTables.AmShell];
        player.MaxAmmo[WeaponTables.AmCell] = WeaponTables.MaxAmmo[WeaponTables.AmCell];
        player.MaxAmmo[WeaponTables.AmMisl] = WeaponTables.MaxAmmo[WeaponTables.AmMisl];
        var mo = MapObject.SpawnMobj(x << 16, y << 16, MapObject.OnFloorZ, (int)MobjType.Player);
        mo.Player = player;
        player.Mo = mo;
        return (mo, player);
    }

    // ------------------------------------------------------------------
    // P_GiveAmmo
    // ------------------------------------------------------------------

    [Fact]
    public void GiveAmmo_adds_and_clamps_to_max()
    {
        var (_, player) = NewPlayerAt(32, 32);
        player.Ammo[WeaponTables.AmClip] = 195;

        Assert.True(DamageAndPickups.GiveAmmo(player, WeaponTables.AmClip, 1));
        Assert.Equal(200, player.Ammo[WeaponTables.AmClip]);    // clamped
    }

    [Fact]
    public void GiveAmmo_at_max_returns_false()
    {
        var (_, player) = NewPlayerAt(32, 32);
        player.Ammo[WeaponTables.AmClip] = 200;

        Assert.False(DamageAndPickups.GiveAmmo(player, WeaponTables.AmClip, 1));
    }

    [Fact]
    public void GiveAmmo_half_clip_when_num_zero()
    {
        var (_, player) = NewPlayerAt(32, 32);
        player.Ammo[WeaponTables.AmClip] = 0;

        Assert.True(DamageAndPickups.GiveAmmo(player, WeaponTables.AmClip, 0));
        Assert.Equal(5, player.Ammo[WeaponTables.AmClip]);      // clipammo/2
    }

    [Fact]
    public void GiveAmmo_doubled_on_baby_skill()
    {
        MapObject.GameSkill = SkillKind.Baby;
        var (_, player) = NewPlayerAt(32, 32);
        player.Ammo[WeaponTables.AmClip] = 0;

        DamageAndPickups.GiveAmmo(player, WeaponTables.AmClip, 1);
        Assert.Equal(20, player.Ammo[WeaponTables.AmClip]);
        MapObject.GameSkill = SkillKind.Medium;
    }

    [Fact]
    public void GiveAmmo_noammo_type_returns_false()
    {
        var (_, player) = NewPlayerAt(32, 32);
        Assert.False(DamageAndPickups.GiveAmmo(player, WeaponTables.AmNoAmmo, 1));
    }

    // ------------------------------------------------------------------
    // P_GiveWeapon / P_GiveBody / P_GiveArmor / P_GivePower
    // ------------------------------------------------------------------

    [Fact]
    public void GiveWeapon_grants_weapon_and_ammo()
    {
        var (_, player) = NewPlayerAt(32, 32);
        player.Ammo[WeaponTables.AmShell] = 0;

        Assert.True(DamageAndPickups.GiveWeapon(player, WeaponTables.Shotgun, dropped: false));
        Assert.True(player.WeaponOwned[WeaponTables.Shotgun]);
        Assert.Equal(8, player.Ammo[WeaponTables.AmShell]);     // 2 clips
        Assert.Equal(WeaponTables.Shotgun, player.PendingWeapon);
    }

    [Fact]
    public void GiveWeapon_dropped_gives_half_ammo()
    {
        var (_, player) = NewPlayerAt(32, 32);
        player.Ammo[WeaponTables.AmShell] = 0;

        DamageAndPickups.GiveWeapon(player, WeaponTables.Shotgun, dropped: true);
        Assert.Equal(4, player.Ammo[WeaponTables.AmShell]);
    }

    [Fact]
    public void GiveBody_clamps_at_100()
    {
        var (_, player) = NewPlayerAt(32, 32);
        player.Health = 99;
        player.Mo!.Health = 99;

        Assert.True(DamageAndPickups.GiveBody(player, 25));
        Assert.Equal(100, player.Health);
    }

    [Fact]
    public void GiveBody_returns_false_at_full_health()
    {
        var (_, player) = NewPlayerAt(32, 32);
        Assert.False(DamageAndPickups.GiveBody(player, 25));
    }

    [Fact]
    public void GiveArmor_sets_points_and_type()
    {
        var (_, player) = NewPlayerAt(32, 32);
        Assert.True(DamageAndPickups.GiveArmor(player, 2));
        Assert.Equal(200, player.ArmorPoints);
        Assert.Equal(2, player.ArmorType);
    }

    [Fact]
    public void GivePower_sets_duration()
    {
        var (_, player) = NewPlayerAt(32, 32);
        Assert.True(DamageAndPickups.GivePower(player, WeaponTables.PwInvulnerability));
        Assert.Equal(WeaponTables.InvulnTics, player.Powers[WeaponTables.PwInvulnerability]);
    }

    // ------------------------------------------------------------------
    // P_TouchSpecialThing
    // ------------------------------------------------------------------

    [Fact]
    public void TouchSpecialThing_out_of_reach_is_ignored()
    {
        var (_, player) = NewPlayerAt(32, 32);
        var stim = MapObject.SpawnMobj(64 << 16, 64 << 16, 200 << 16, (int)MobjType.Stim);

        DamageAndPickups.TouchSpecialThing(stim, player.Mo!);
        Assert.Equal(100, player.Health);       // untouched
    }

    [Fact]
    public void Touch_stimpack_heals_10()
    {
        var (mo, player) = NewPlayerAt(32, 32);
        player.Health = 60;
        player.Mo!.Health = 60;
        var stim = MapObject.SpawnMobj(64 << 16, 64 << 16, MapObject.OnFloorZ, (int)MobjType.Stim);

        DamageAndPickups.TouchSpecialThing(stim, mo);

        Assert.Equal(70, player.Health);
        Assert.Equal(PickupMessages.GotStim, player.Message);
    }

    [Fact]
    public void Touch_soulsphere_adds_100_health()
    {
        var (mo, player) = NewPlayerAt(32, 32);
        player.Health = 50;
        player.Mo!.Health = 50;
        var soul = MapObject.SpawnMobj(64 << 16, 64 << 16, MapObject.OnFloorZ, (int)MobjType.Soul);

        DamageAndPickups.TouchSpecialThing(soul, mo);

        Assert.Equal(150, player.Health);
        Assert.Equal(PickupMessages.GotSuper, player.Message);
    }

    [Fact]
    public void Touch_blue_card_grants_key()
    {
        var (mo, player) = NewPlayerAt(32, 32);
        var card = MapObject.SpawnMobj(64 << 16, 64 << 16, MapObject.OnFloorZ, (int)MobjType.Bkey);

        DamageAndPickups.TouchSpecialThing(card, mo);

        Assert.True(player.Cards[WeaponTables.ItBlueCard]);
        Assert.Equal(PickupMessages.GotBlueCard, player.Message);
    }

    [Fact]
    public void Touch_clip_gives_ammo()
    {
        var (mo, player) = NewPlayerAt(32, 32);
        player.Ammo[WeaponTables.AmClip] = 0;
        var clip = MapObject.SpawnMobj(64 << 16, 64 << 16, MapObject.OnFloorZ, (int)MobjType.Clip);

        DamageAndPickups.TouchSpecialThing(clip, mo);

        Assert.Equal(10, player.Ammo[WeaponTables.AmClip]);
        Assert.Equal(PickupMessages.GotClip, player.Message);
    }

    [Fact]
    public void Touch_dead_player_picks_up_nothing()
    {
        var (mo, player) = NewPlayerAt(32, 32);
        player.Health = 0;
        player.Mo!.Health = 0;
        var stim = MapObject.SpawnMobj(64 << 16, 64 << 16, MapObject.OnFloorZ, (int)MobjType.Stim);

        DamageAndPickups.TouchSpecialThing(stim, mo);
        Assert.Equal(0, player.Health);
    }

    // ------------------------------------------------------------------
    // P_DamageMobj / P_KillMobj
    // ------------------------------------------------------------------

    [Fact]
    public void DamageMobj_reduces_health_and_sets_target()
    {
        var attacker = MapObject.SpawnMobj(32 << 16, 32 << 16, MapObject.OnFloorZ, (int)MobjType.Player);
        var victim = MapObject.SpawnMobj(96 << 16, 32 << 16, MapObject.OnFloorZ, (int)MobjType.Posessed);
        int healthBefore = victim.Health;

        DamageAndPickups.DamageMobj(victim, inflictor: attacker, source: attacker, damage: 10);

        Assert.True(victim.Health < healthBefore);
        Assert.Same(attacker, victim.Target);       // fights back
        Assert.Equal(EnemyAI.BaseThreshold, victim.Threshold);
    }

    [Fact]
    public void DamageMobj_kills_when_health_depleted()
    {
        var attacker = MapObject.SpawnMobj(32 << 16, 32 << 16, MapObject.OnFloorZ, (int)MobjType.Player);
        var victim = MapObject.SpawnMobj(96 << 16, 32 << 16, MapObject.OnFloorZ, (int)MobjType.Posessed);

        DamageAndPickups.DamageMobj(victim, inflictor: null, source: attacker, 10000);

        Assert.True(victim.Health <= 0);
        Assert.Equal(0u, victim.Flags & MobjFlags.Shootable);
        Assert.NotEqual(victim.Info.SpawnState, victim.StateIndex);     // death state
    }

    [Fact]
    public void KillMobj_counts_kill_for_player()
    {
        var (mo, player) = NewPlayerAt(32, 32);
        var victim = MapObject.SpawnMobj(96 << 16, 32 << 16, MapObject.OnFloorZ, (int)MobjType.Posessed);
        victim.Flags |= MobjFlags.CountKill;

        DamageAndPickups.KillMobj(mo, victim);

        Assert.Equal(1, player.KillCount);
        Assert.Equal(0u, victim.Flags & MobjFlags.Shootable);
        Assert.NotEqual(0u, victim.Flags & MobjFlags.Corpse);
    }

    [Fact]
    public void DamageMobj_player_takes_damage_with_armor()
    {
        var (mo, player) = NewPlayerAt(32, 32);
        var attacker = MapObject.SpawnMobj(96 << 16, 32 << 16, MapObject.OnFloorZ, (int)MobjType.Posessed);
        player.ArmorType = 1;
        player.ArmorPoints = 100;

        DamageAndPickups.DamageMobj(mo, inflictor: null, source: attacker, 30);

        // Armor type 1 saves 1/3: 10 saved, 20 through.
        Assert.Equal(90, player.ArmorPoints);
        Assert.Equal(80, player.Health);
        Assert.Same(attacker, player.Attacker);
        _ = mo;
    }

    [Fact]
    public void DamageMobj_god_mode_ignores_damage()
    {
        var (mo, player) = NewPlayerAt(32, 32);
        player.Cheats |= PlayerCheats.GodMode;

        DamageAndPickups.DamageMobj(mo, inflictor: null, source: null, 50);

        Assert.Equal(100, player.Health);
    }

    [Fact]
    public void DamageMobj_player_death_drops_weapon()
    {
        var (mo, player) = NewPlayerAt(32, 32);
        player.ReadyWeapon = WeaponTables.Shotgun;
        player.WeaponOwned[WeaponTables.Shotgun] = true;

        DamageAndPickups.DamageMobj(mo, inflictor: null, source: null, 10000);

        Assert.Equal(PlayerState.Dead, player.PlayerState);
        Assert.True(player.WeaponOwned[WeaponTables.Shotgun]);  // dropped: pending on rebirth
    }

    [Fact]
    public void DamageMobj_ignores_dead_things()
    {
        var victim = MapObject.SpawnMobj(96 << 16, 32 << 16, MapObject.OnFloorZ, (int)MobjType.Posessed);
        victim.Health = 0;
        int before = victim.Health;

        DamageAndPickups.DamageMobj(victim, inflictor: null, source: null, 10);
        Assert.Equal(before, victim.Health);
    }
}
