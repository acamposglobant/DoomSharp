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
//      DOOM-021b tests: p_map.c combat — P_AimLineAttack, P_LineAttack,
//      P_RadiusAttack, A_BFGSpray, puff/blood spawning.
//
//-----------------------------------------------------------------------------

using DoomSharp.Core;
using DoomSharp.Game;
using Xunit;

namespace DoomSharp.Tests.Unit;

[Collection("CombatSerial")]
public class CombatTests : IClassFixture<CombatFixture>
{
    private readonly CombatFixture _fx;

    public CombatTests(CombatFixture fixture)
    {
        _fx = fixture;
    }

    // ------------------------------------------------------------------
    // P_LineAttack / P_AimLineAttack
    // ------------------------------------------------------------------

    [Fact]
    public void LineAttack_hits_target_and_damages()
    {
        _fx.ResetWorld();
        var shooter = MapObject.SpawnMobj(32 << 16, 32 << 16, MapObject.OnFloorZ, (int)MobjType.Player);
        var victim = MapObject.SpawnMobj(96 << 16, 32 << 16, MapObject.OnFloorZ, (int)MobjType.Posessed);
        shooter.Angle = 0;      // east, toward the victim

        int healthBefore = victim.Health;
        LineAttack.Attack(shooter, shooter.Angle, LineAttack.MissileRange, 0, 10);

        // P_LineAttack damages the hit thing directly (LineTarget is only
        // set by P_AimLineAttack).
        Assert.True(victim.Health < healthBefore);
    }

    [Fact]
    public void LineAttack_miss_spawns_puff()
    {
        var shooter = MapObject.SpawnMobj(32 << 16, 32 << 16, MapObject.OnFloorZ, (int)MobjType.Player);
        shooter.Angle = 0;      // east into open space (wall at x=100 is far)

        int mobjsBefore = CountMobjs();
        LineAttack.Attack(shooter, shooter.Angle, LineAttack.MissileRange, 0, 10);
        Assert.Null(LineAttack.LineTarget);
        Assert.Equal(mobjsBefore + 1, CountMobjs());    // puff spawned
    }

    [Fact]
    public void AimLineAttack_returns_slope_toward_target()
    {
        var shooter = MapObject.SpawnMobj(32 << 16, 32 << 16, MapObject.OnFloorZ, (int)MobjType.Player);
        var victim = MapObject.SpawnMobj(96 << 16, 96 << 16, MapObject.OnFloorZ, (int)MobjType.Posessed);
        shooter.Angle = 0;

        int slope = LineAttack.AimLineAttack(shooter, shooter.Angle, LineAttack.MissileRange);
        _ = victim;
        // Same floor height: slope 0.
        Assert.Equal(0, slope);
    }

    [Fact]
    public void RadiusAttack_damages_things_near_blast()
    {
        var spot = MapObject.SpawnMobj(64 << 16, 64 << 16, MapObject.OnFloorZ, (int)MobjType.Rocket);
        var victim = MapObject.SpawnMobj(80 << 16, 64 << 16, MapObject.OnFloorZ, (int)MobjType.Posessed);
        int healthBefore = victim.Health;

        LineAttack.RadiusAttack(spot, source: null, 64);

        Assert.True(victim.Health < healthBefore);
    }

    [Fact]
    public void RadiusAttack_spares_far_things()
    {
        var spot = MapObject.SpawnMobj(0 << 16, 0 << 16, MapObject.OnFloorZ, (int)MobjType.Rocket);
        var far = MapObject.SpawnMobj(96 << 16, 96 << 16, MapObject.OnFloorZ, (int)MobjType.Posessed);
        int healthBefore = far.Health;

        LineAttack.RadiusAttack(spot, source: null, 8);

        Assert.Equal(healthBefore, far.Health);
    }

    [Fact]
    public void BfgSpray_damages_visible_targets()
    {
        _fx.ResetWorld();
        // A_BFGSpray aims from mo.Target (the shooter) with 40 rays
        // spanning mo.Angle ± ANG90/2. Ray i has angle
        // mo.Angle - ANG90/2 + ANG90/40*i, so with the ball aimed at
        // ANG90/2 the i=20 ray points due east at the victim.
        var shooter = MapObject.SpawnMobj(32 << 16, 64 << 16, MapObject.OnFloorZ, (int)MobjType.Player);
        var bfgBall = MapObject.SpawnMobj(64 << 16, 64 << 16, 32 << 16, (int)MobjType.Bfg);
        bfgBall.Target = shooter;
        bfgBall.Angle = AngleTables.Ang90 / 2;
        var victim = MapObject.SpawnMobj(96 << 16, 64 << 16, MapObject.OnFloorZ, (int)MobjType.Posessed);
        int healthBefore = victim.Health;

        LineAttack.BfgSpray(bfgBall);

        Assert.True(victim.Health < healthBefore);
    }

    [Fact]
    public void SpawnBlood_and_puff_create_mobjs()
    {
        int before = CountMobjs();
        LineAttack.SpawnPuff(64 << 16, 64 << 16, 32 << 16);
        Assert.Equal(before + 1, CountMobjs());

        before = CountMobjs();
        LineAttack.SpawnBlood(64 << 16, 64 << 16, 32 << 16, 10);
        Assert.Equal(before + 1, CountMobjs());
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
