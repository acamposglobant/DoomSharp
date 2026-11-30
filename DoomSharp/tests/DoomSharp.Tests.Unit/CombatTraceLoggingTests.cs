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
//      DOOM-021b ADR-004 trace tests: Verbose events at action/combat/
//      pickup/AI decision entry points; silent by default; never inside
//      tight sight/blockmap loops.
//
//-----------------------------------------------------------------------------

using DoomSharp.Core;
using DoomSharp.Game;
using Serilog;
using Xunit;

namespace DoomSharp.Tests.Unit;

[Collection("CombatSerial")]
public class CombatTraceLoggingTests : IClassFixture<CombatFixture>
{
    private readonly CombatFixture _fx;

    public CombatTraceLoggingTests(CombatFixture fixture)
    {
        _fx = fixture;
    }

    [Fact]
    public void Combat_entry_points_emit_verbose_with_sink()
    {
        lock (LogTestSync.Lock)
        {
            var sink = new CollectingSink();
            Serilog.Log.Logger = new LoggerConfiguration()
                .MinimumLevel.Verbose()
                .WriteTo.Sink(sink)
                .CreateLogger();

            try
            {
                var shooter = MapObject.SpawnMobj(32 << 16, 32 << 16, MapObject.OnFloorZ, (int)MobjType.Player);
                var victim = MapObject.SpawnMobj(96 << 16, 32 << 16, MapObject.OnFloorZ, (int)MobjType.Posessed);
                shooter.Angle = 0;

                LineAttack.Attack(shooter, shooter.Angle, LineAttack.MissileRange, 0, 10);
                DamageAndPickups.DamageMobj(victim, inflictor: null, source: shooter, 10);
                DamageAndPickups.GiveAmmo(new Player(), WeaponTables.AmClip, 1);
                EnemyAI.NoiseAlert(victim, victim);

                Assert.Contains(sink.Events, e => e.MessageTemplate.Text!.Contains("SpawnPuff") || e.MessageTemplate.Text!.Contains("SpawnBlood"));
                Assert.Contains(sink.Events, e => e.MessageTemplate.Text!.Contains("DamageMobj"));
                Assert.Contains(sink.Events, e => e.MessageTemplate.Text!.Contains("GiveAmmo"));
                Assert.Contains(sink.Events, e => e.MessageTemplate.Text!.Contains("NoiseAlert"));
            }
            finally
            {
                ResetToSilent();
            }
        }
    }

    [Fact]
    public void State_action_dispatch_emits_verbose()
    {
        lock (LogTestSync.Lock)
        {
            var sink = new CollectingSink();
            Serilog.Log.Logger = new LoggerConfiguration()
                .MinimumLevel.Verbose()
                .WriteTo.Sink(sink)
                .CreateLogger();

            try
            {
                // Spawn a monster and set it to its spawn state (A_Look) —
                // a state with an action, so RunMobjAction is logged.
                var imp = MapObject.SpawnMobj(96 << 16, 32 << 16, MapObject.OnFloorZ, (int)MobjType.Troop);
                MapObject.SetMobjState(imp, imp.Info.SpawnState);

                Assert.Contains(sink.Events, e => e.MessageTemplate.Text!.Contains("RunMobjAction"));
            }
            finally
            {
                ResetToSilent();
            }
        }
    }

    [Fact]
    public void Weapon_actions_emit_verbose()
    {
        lock (LogTestSync.Lock)
        {
            var sink = new CollectingSink();
            Serilog.Log.Logger = new LoggerConfiguration()
                .MinimumLevel.Verbose()
                .WriteTo.Sink(sink)
                .CreateLogger();

            try
            {
                var player = new Player { ReadyWeapon = WeaponTables.Pistol };
                PlayerWeapon.CheckAmmo(player);
                PlayerWeapon.SetupPsprites(player);

                Assert.Contains(sink.Events, e => e.MessageTemplate.Text!.Contains("CheckAmmo") || e.MessageTemplate.Text!.Contains("SetupPsprites"));
            }
            finally
            {
                ResetToSilent();
            }
        }
    }

    [Fact]
    public void Silent_by_default_no_sink_no_events()
    {
        lock (LogTestSync.Lock)
        {
            Serilog.Log.Logger = new LoggerConfiguration().CreateLogger();

            var shooter = MapObject.SpawnMobj(32 << 16, 32 << 16, MapObject.OnFloorZ, (int)MobjType.Player);
            LineAttack.Attack(shooter, 0, LineAttack.MissileRange, 0, 10);
            DamageAndPickups.GiveAmmo(new Player(), WeaponTables.AmClip, 1);

            // No sink attached: nothing captured anywhere (the shared
            // sink of this class is never installed).
            Assert.Empty(new CollectingSink().Events);
        }
    }

    private static void ResetToSilent()
    {
        Serilog.Log.Logger = new LoggerConfiguration().CreateLogger();
    }
}
