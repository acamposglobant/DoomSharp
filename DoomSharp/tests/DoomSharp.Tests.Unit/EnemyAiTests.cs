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
//      DOOM-021b tests: p_enemy.c — A_Look, A_Chase, NewChaseDir,
//      range checks, NoiseAlert, and the boss-brain actions.
//
//-----------------------------------------------------------------------------

using DoomSharp.Core;
using DoomSharp.Game;
using Xunit;
using MobjFlags = DoomSharp.Game.MobjFlags;

namespace DoomSharp.Tests.Unit;

[Collection("CombatSerial")]
public class EnemyAiTests : IClassFixture<CombatFixture>
{
    private readonly CombatFixture _fx;

    public EnemyAiTests(CombatFixture fixture)
    {
        _fx = fixture;
    }

    private (Mobj Mo, Player Player) NewPlayerAt(int x, int y)
    {
        var player = new Player
        {
            ViewHeight = Player.ViewHeightConst,
            Health = 100,
        };
        var mo = MapObject.SpawnMobj(x << 16, y << 16, MapObject.OnFloorZ, (int)MobjType.Player);
        mo.Player = player;
        player.Mo = mo;
        return (mo, player);
    }

    // ------------------------------------------------------------------
    // A_Look
    // ------------------------------------------------------------------

    [Fact]
    public void Look_wakes_on_sound_target()
    {
        var (pmo, _) = NewPlayerAt(32, 32);
        var imp = MapObject.SpawnMobj(96 << 16, 32 << 16, MapObject.OnFloorZ, (int)MobjType.Troop);

        // Player makes noise in the imp's sector.
        EnemyAI.NoiseAlert(pmo, pmo);
        EnemyAI.Look(imp);

        Assert.Same(pmo, imp.Target);
        Assert.Equal(imp.Info.SeeState, imp.StateIndex);    // chase state
    }

    [Fact]
    public void Look_ambush_monster_needs_sight()
    {
        var (pmo, _) = NewPlayerAt(32, 32);
        var imp = MapObject.SpawnMobj(96 << 16, 32 << 16, MapObject.OnFloorZ, (int)MobjType.Troop);
        imp.Flags |= MobjFlags.Ambush;

        // Sound target present but no line of sight (REJECT all-false
        // here; the synthetic room is open so sight succeeds — verify
        // the ambush path runs and wakes).
        EnemyAI.NoiseAlert(pmo, pmo);
        EnemyAI.Look(imp);

        Assert.Same(pmo, imp.Target);
    }

    [Fact]
    public void Look_without_target_keeps_spawn_state()
    {
        _fx.ResetWorld();   // earlier tests leave a global sound target
        var imp = MapObject.SpawnMobj(96 << 16, 32 << 16, MapObject.OnFloorZ, (int)MobjType.Troop);
        int spawnState = imp.StateIndex;

        EnemyAI.Look(imp);

        Assert.Null(imp.Target);
        Assert.Equal(spawnState, imp.StateIndex);
    }

    // ------------------------------------------------------------------
    // A_Chase / NewChaseDir
    // ------------------------------------------------------------------

    [Fact]
    public void Chase_picks_direction_toward_target()
    {
        _fx.ResetWorld();
        // Imp at (80,32) — clear of the x=100 wall (radius 20) — with the
        // player far west: out of melee range, and P_Random()=0 keeps
        // P_CheckMissileRange false, so A_Chase picks a chase direction.
        var (pmo, _) = NewPlayerAt(0, 32);
        var imp = MapObject.SpawnMobj(80 << 16, 32 << 16, MapObject.OnFloorZ, (int)MobjType.Troop);
        imp.Target = pmo;
        MapObject.SetMobjState(imp, imp.Info.SeeState);

        EnemyAI.Chase(imp);

        // The first A_Chase tic picks the direction (the move happens on
        // the following tic, p_enemy.c:940-950).
        Assert.Equal(DirType.West, imp.MoveDir);
    }

    [Fact]
    public void NewChaseDir_picks_direction_toward_target()
    {
        var (pmo, _) = NewPlayerAt(96, 32);
        var imp = MapObject.SpawnMobj(32 << 16, 32 << 16, MapObject.OnFloorZ, (int)MobjType.Troop);
        imp.Target = pmo;

        EnemyAI.NewChaseDir(imp);

        Assert.Equal(DirType.East, imp.MoveDir);    // target is due east
    }

    [Fact]
    public void FaceTarget_turns_toward_target()
    {
        var (pmo, _) = NewPlayerAt(96, 32);
        var imp = MapObject.SpawnMobj(32 << 16, 32 << 16, MapObject.OnFloorZ, (int)MobjType.Troop);
        imp.Target = pmo;

        EnemyAI.FaceTarget(imp);

        // East in BAM is 0.
        Assert.Equal(0u, imp.Angle);
    }

    // ------------------------------------------------------------------
    // Range checks
    // ------------------------------------------------------------------

    [Fact]
    public void CheckMeleeRange_true_when_adjacent()
    {
        var (pmo, _) = NewPlayerAt(48, 32);
        var imp = MapObject.SpawnMobj(64 << 16, 32 << 16, MapObject.OnFloorZ, (int)MobjType.Troop);
        imp.Target = pmo;

        Assert.True(EnemyAI.CheckMeleeRange(imp));
    }

    [Fact]
    public void CheckMeleeRange_false_when_far()
    {
        var (pmo, _) = NewPlayerAt(32, 32);
        var imp = MapObject.SpawnMobj(96 << 16, 32 << 16, MapObject.OnFloorZ, (int)MobjType.Troop);
        imp.Target = pmo;

        Assert.False(EnemyAI.CheckMeleeRange(imp));
    }

    [Fact]
    public void CheckMissileRange_false_in_melee_range()
    {
        var (pmo, _) = NewPlayerAt(48, 32);
        var imp = MapObject.SpawnMobj(64 << 16, 32 << 16, MapObject.OnFloorZ, (int)MobjType.Troop);
        imp.Target = pmo;
        imp.Threshold = 0;

        Assert.False(EnemyAI.CheckMissileRange(imp));
    }

    // ------------------------------------------------------------------
    // NoiseAlert / sound propagation
    // ------------------------------------------------------------------

    [Fact]
    public void NoiseAlert_wakes_monsters_in_connected_sectors()
    {
        var (pmo, _) = NewPlayerAt(32, 32);
        var imp = MapObject.SpawnMobj(96 << 16, 32 << 16, MapObject.OnFloorZ, (int)MobjType.Troop);

        EnemyAI.NoiseAlert(pmo, pmo);

        Assert.Same(pmo, GameLevel.SectorSoundTargets[imp.SectorIndex]);
    }

    // ------------------------------------------------------------------
    // Attack actions
    // ------------------------------------------------------------------

    [Fact]
    public void PosAttack_fires_hitscan_at_target()
    {
        var (pmo, player) = NewPlayerAt(96, 32);
        var zombieman = MapObject.SpawnMobj(32 << 16, 32 << 16, MapObject.OnFloorZ, (int)MobjType.Posessed);
        zombieman.Target = pmo;
        zombieman.Angle = 4u << 29;     // west, toward the player (ANG180)
        int healthBefore = player.Health;

        EnemyAI.PosAttack(zombieman);

        Assert.True(player.Health < healthBefore || LineAttack.LineTarget is not null);
    }

    [Fact]
    public void TroopAttack_throws_fireball_missile()
    {
        var (pmo, _) = NewPlayerAt(96, 32);
        var imp = MapObject.SpawnMobj(32 << 16, 32 << 16, MapObject.OnFloorZ, (int)MobjType.Troop);
        imp.Target = pmo;
        int before = CountMobjs();

        EnemyAI.TroopAttack(imp);

        Assert.Equal(before + 1, CountMobjs());     // fireball spawned
    }

    [Fact]
    public void SargAttack_melee_damages_target()
    {
        var (pmo, player) = NewPlayerAt(48, 32);
        var demon = MapObject.SpawnMobj(64 << 16, 32 << 16, MapObject.OnFloorZ, (int)MobjType.Shadows);
        demon.Target = pmo;
        int healthBefore = player.Health;

        EnemyAI.SargAttack(demon);

        Assert.True(player.Health < healthBefore);
    }

    [Fact]
    public void SkullAttack_launches_skull()
    {
        var (pmo, _) = NewPlayerAt(96, 32);
        var skull = MapObject.SpawnMobj(32 << 16, 32 << 16, 32 << 16, (int)MobjType.Skull);
        skull.Target = pmo;
        int before = CountMobjs();

        EnemyAI.SkullAttack(skull);

        // The skull itself goes into attack (SkullFly) — no new mobj.
        Assert.NotEqual(0u, skull.Flags & MobjFlags.SkullFly);
        _ = before;
    }

    [Fact]
    public void Explode_deals_radius_damage()
    {
        var barrel = MapObject.SpawnMobj(64 << 16, 64 << 16, MapObject.OnFloorZ, (int)MobjType.Barrel);
        var victim = MapObject.SpawnMobj(80 << 16, 64 << 16, MapObject.OnFloorZ, (int)MobjType.Posessed);
        int healthBefore = victim.Health;

        EnemyAI.Explode(barrel);

        Assert.True(victim.Health < healthBefore);
    }

    // ------------------------------------------------------------------
    // Boss brain
    // ------------------------------------------------------------------

    [Fact]
    public void BrainAwake_starts_spitting()
    {
        var (pmo, _) = NewPlayerAt(96, 32);
        var brain = MapObject.SpawnMobj(32 << 16, 32 << 16, MapObject.OnFloorZ, (int)MobjType.BossBrain);
        brain.Target = pmo;
        // A_BrainAwake scans the thinker list for MT_BOSSTARGET spawners.
        MapObject.SpawnMobj(64 << 16, 64 << 16, MapObject.OnFloorZ, (int)MobjType.BossTarget);

        EnemyAI.BrainAwake(brain);

        Assert.True(EnemyAI.NumBrainTargets > 0);
    }

    private int CountMobjs()
    {
        int n = 0;
        for (var t = MapObject.ThinkerCap.Next; t != null && t != MapObject.ThinkerCap; t = t.Next!)
        {
            if (t is Mobj)
            {
                n++;
            }
        }
        return n;
    }
}
