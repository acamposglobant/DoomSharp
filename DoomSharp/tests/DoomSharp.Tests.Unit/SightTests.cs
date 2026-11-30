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
//      DOOM-021b tests: p_sight.c — P_CheckSight REJECT fast path and
//      BSP cross-line traversal.
//
//-----------------------------------------------------------------------------

using DoomSharp.Core;
using DoomSharp.Game;
using Xunit;

namespace DoomSharp.Tests.Unit;

[Collection("CombatSerial")]
public class SightTests : IClassFixture<CombatFixture>
{
    private readonly CombatFixture _fx;

    public SightTests(CombatFixture fixture)
    {
        _fx = fixture;
    }

    private static Mobj SpawnAt(int x, int y)
    {
        return MapObject.SpawnMobj(x << 16, y << 16, MapObject.OnFloorZ, (int)MobjType.Player);
    }

    [Fact]
    public void CheckSight_true_in_open_room()
    {
        var a = SpawnAt(32, 32);
        var b = SpawnAt(96, 96);

        Assert.True(EnemyAI.CheckSight(a, b));
    }

    [Fact]
    public void CheckSight_reject_table_blocks_sight()
    {
        var a = SpawnAt(32, 32);
        var b = SpawnAt(96, 32);

        // Set the REJECT bit for s1 -> s2 and s2 -> s1.
        var level = MapObject.Level!;
        int n = level.Sectors.Length;
        var reject = new byte[(n * n + 7) / 8];
        int p1 = a.SectorIndex * n + b.SectorIndex;
        int p2 = b.SectorIndex * n + a.SectorIndex;
        reject[p1 >> 3] |= (byte)(1 << (p1 & 7));
        reject[p2 >> 3] |= (byte)(1 << (p2 & 7));
        level.Reject = reject;

        try
        {
            int bspTraversalsBefore = EnemyAI.SightCounts[1];
            Assert.False(EnemyAI.CheckSight(a, b));
            // The REJECT fast path was taken (no BSP traversal).
            Assert.Equal(bspTraversalsBefore, EnemyAI.SightCounts[1]);
        }
        finally
        {
            level.Reject = new byte[0];     // restore: no rejection
        }
    }

    [Fact]
    public void CheckSight_blocked_by_solid_wall()
    {
        // The fixture's single-sided wall sits at x=100. Two things on
        // opposite sides of it cannot see each other.
        var a = SpawnAt(64, 32);        // west of the wall
        var b = MapObject.SpawnMobj(110 << 16, 32 << 16, MapObject.OnFloorZ, (int)MobjType.Posessed);

        Assert.False(EnemyAI.CheckSight(a, b));
    }

    [Fact]
    public void CheckSight_increments_counters()
    {
        int before = EnemyAI.SightCounts[1];
        var a = SpawnAt(32, 32);
        var b = SpawnAt(96, 96);

        EnemyAI.CheckSight(a, b);

        Assert.Equal(before + 1, EnemyAI.SightCounts[1]);
    }

    [Fact]
    public void CheckSight_reject_bit_clear_restores_bsp_sight()
    {
        // With one sector, pnum = s1*n + s2 is always 0 — the C's
        // row-major layout degenerates. Verify that clearing the bit
        // restores the BSP traversal path.
        var a = SpawnAt(32, 32);
        var b = SpawnAt(96, 32);
        var level = MapObject.Level!;
        int n = level.Sectors.Length;
        var reject = new byte[(n * n + 7) / 8];
        reject[0] = 0x01;
        level.Reject = reject;

        try
        {
            Assert.False(EnemyAI.CheckSight(a, b));     // bit set: rejected
            level.Reject = new byte[(n * n + 7) / 8];   // bit clear
            Assert.True(EnemyAI.CheckSight(a, b));      // BSP traversal
        }
        finally
        {
            level.Reject = new byte[0];
        }
    }
}
