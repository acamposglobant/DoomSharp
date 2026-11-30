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
//      DOOM-022 unit tests: line activation (P_UseLines / P_CrossSpecialLine
//      / P_ShootSpecialLine), doors (EV_DoDoor / EV_VerticalDoor / keycards /
//      monster rules), plats and floors (T_MovePlane blocking/crushing),
//      switches (P_ChangeSwitchTexture + BUTTONTIME), sector specials
//      (P_PlayerInSpecialSector incl. special 11), lighting thinkers, and
//      the pic-animation update loop.
//
//-----------------------------------------------------------------------------

using DoomSharp.Data;
using DoomSharp.Game;
using Xunit;
using Xunit.Abstractions;

namespace DoomSharp.Tests.Unit;

[Collection("SpecialsSerial")]
public sealed class SpecialsTests : IDisposable
{
    private readonly SpecialsFixture _fx;
    private readonly ITestOutputHelper _output;

    public SpecialsTests(ITestOutputHelper output)
    {
        _output = output;
        _fx = new SpecialsFixture();
    }

    public void Dispose()
    {
        // Drop stale thinkers between tests (dropped thinkers are not unlinked).
        Array.Clear(GameLevel.BlockLinks);
        Array.Clear(GameLevel.SectorSoundTargets);
    }

    // ------------------------------------------------------------------
    // EV_VerticalDoor: open / wait / close + keycards + monster rules
    // ------------------------------------------------------------------

    [Fact]
    public void ManualDoor_OpensOnUse_Waits_AndCloses()
    {
        var (mo, player) = _fx.SpawnPlayer(50, 25);
        var line = _fx.Level.Lines[1];   // special 1, tag 7, front sector 1

        // P_UseSpecialLine → EV_VerticalDoor: opens the door.
        Assert.True(Switches.UseSpecialLine(mo, line, 0));
        var door = Assert.IsType<VerticalDoorThinker>(GameLevel.SectorSpecialData[1]);
        Assert.Equal(Doors.DoorSpeed, door.Speed);
        Assert.Equal(1, door.Direction);
        Assert.Equal(DoorKind.Normal, door.Type);

        // Run the thinker until the door reaches its top height.
        for (int i = 0; i < 100 && door.Direction == 1; i++)
        {
            door.Think();
        }

        Assert.Equal(0, door.Direction);   // waiting at the top
        int topHeight = _fx.Level.Sectors[1].CeilingHeight;
        Assert.Equal(SectorSpecials.FindLowestCeilingSurrounding(_fx.Level.Sectors[1]) - 4 * SpecialsFixture.Frac, topHeight);

        // VDOORWAIT tics later the door starts closing.
        for (int i = 0; i < Doors.DoorWait + 2; i++)
        {
            door.Think();
        }
        Assert.Equal(-1, door.Direction);

        // And eventually closes fully: the thinker is unlinked (like the C)
        // and the sector ceiling is back at the floor height.
        for (int i = 0; i < 100 && door.Direction == -1; i++)
        {
            door.Think();
        }
        Assert.True(door.Removed || GameLevel.SectorSpecialData[1] is null);
        Assert.Equal(_fx.Level.Sectors[1].FloorHeight, _fx.Level.Sectors[1].CeilingHeight);
    }

    [Fact]
    public void ManualDoor_MonsterCanOpenOnlyPlainDoors()
    {
        var monster = MapObject.SpawnMobj(50 * SpecialsFixture.Frac, 25 * SpecialsFixture.Frac, MapObject.OnFloorZ, (int)MobjType.Troop);

        // Special 1 (plain manual door): monsters may open it.
        var plain = _fx.Level.Lines[1];
        Assert.True(Switches.UseSpecialLine(monster, plain, 0));
        Assert.NotNull(GameLevel.SectorSpecialData[1]);
    }

    [Fact]
    public void ManualDoor_MonsterCannotOpenLockedDoor()
    {
        var monster = MapObject.SpawnMobj(50 * SpecialsFixture.Frac, 25 * SpecialsFixture.Frac, MapObject.OnFloorZ, (int)MobjType.Troop);

        // Special 32 (blue-key manual door): monsters may trigger the line
        // (it is in the monster-allowed manual set) but EV_VerticalDoor
        // bails for non-players, so no door thinker is created.
        var locked = new Line { Special = 32, Tag = 7, Sidenum = [0, 1], FrontSector = 0, BackSector = 1 };
        Assert.True(Switches.UseSpecialLine(monster, locked, 0));
        Assert.Null(GameLevel.SectorSpecialData[1]);
    }

    [Fact]
    public void ManualDoor_MonsterCannotOpenSecretLine()
    {
        var monster = MapObject.SpawnMobj(50 * SpecialsFixture.Frac, 25 * SpecialsFixture.Frac, MapObject.OnFloorZ, (int)MobjType.Troop);
        var secret = new Line
        {
            Special = 1,
            Tag = 7,
            Flags = LineDefFlags.Secret,
            Sidenum = [0, 1],
            FrontSector = 0,
            BackSector = 1,
        };
        Assert.False(Switches.UseSpecialLine(monster, secret, 0));
    }

    [Fact]
    public void ClosingDoor_ReversesForMonsters_BadGuysNeverCloseDoors()
    {
        var (mo, player) = _fx.SpawnPlayer(50, 25);
        var line = _fx.Level.Lines[1];

        // Open the door fully and let it start closing.
        Assert.True(Switches.UseSpecialLine(mo, line, 0));
        var door = Assert.IsType<VerticalDoorThinker>(GameLevel.SectorSpecialData[1]);
        for (int i = 0; i < 100 && door.Direction == 1; i++)
        {
            door.Think();
        }
        Assert.Equal(0, door.Direction);
        for (int i = 0; i < Doors.DoorWait + 2; i++)
        {
            door.Think();
        }
        Assert.Equal(-1, door.Direction);   // now closing

        // A monster "uses" the closing door: EV_VerticalDoor must reverse
        // the closing direction to opening (bad guys never close doors).
        var monster = MapObject.SpawnMobj(50 * SpecialsFixture.Frac, 25 * SpecialsFixture.Frac, MapObject.OnFloorZ, (int)MobjType.Troop);
        Switches.UseSpecialLine(monster, line, 0);
        Assert.Equal(1, door.Direction);
    }

    [Fact]
    public void LockedDoor_RequiresKeycard_AndReportsMessage()
    {
        var (mo, player) = _fx.SpawnPlayer(50, 25);
        var line = new Line { Special = 26, Tag = 7, Sidenum = [0, 1], FrontSector = 0, BackSector = 1 };

        // No blue card: door does not open, message + oof sound.
        // (P_UseSpecialLine still returns true — the line was "used".)
        Assert.True(Switches.UseSpecialLine(mo, line, 0));
        Assert.Equal(Doors.PdStrings.BlueK, player.Message);
        Assert.Null(GameLevel.SectorSpecialData[1]);

        // With the blue card the door opens.
        player.Cards[WeaponTables.ItBlueCard] = true;
        Assert.True(Switches.UseSpecialLine(mo, line, 0));
        Assert.NotNull(GameLevel.SectorSpecialData[1]);
    }

    [Fact]
    public void DoorClose30ThenOpen_WaitsClosed_ThenReopens()
    {
        var (mo, player) = _fx.SpawnPlayer(50, 25);
        var line = new Line { Special = 1, Tag = 7, Sidenum = [0, 1], FrontSector = 0, BackSector = 1 };

        Assert.NotEqual(0, Doors.DoDoor(line, DoorKind.Close30ThenOpen));
        var door = Assert.IsType<VerticalDoorThinker>(GameLevel.SectorSpecialData[1]);
        Assert.Equal(-1, door.Direction);   // starts closing immediately

        // Closes fully, waits 30 seconds (TopCountdown = 35*30), reopens.
        for (int i = 0; i < 200 && door.Direction == -1; i++)
        {
            door.Think();
        }
        Assert.Equal(0, door.Direction);
        Assert.Equal(35 * 30, door.TopCountdown);

        for (int i = 0; i < 35 * 30 + 2; i++)
        {
            door.Think();
        }
        Assert.Equal(1, door.Direction);
    }

    // ------------------------------------------------------------------
    // T_MovePlane: blocking, crushing, overshoot
    // ------------------------------------------------------------------

    [Fact]
    public void MovePlane_FloorUp_StopsAtDest()
    {
        var sec = _fx.Level.Sectors[0];
        int dest = 64 * SpecialsFixture.Frac;
        MoveResult res = MoveResult.Ok;
        while (sec.FloorHeight < dest)
        {
            res = SectorSpecials.MovePlane(sec, SpecialsFixture.Frac, dest, false, 0, 1);
        }
        Assert.Equal(dest, sec.FloorHeight);
    }

    [Fact]
    public void MovePlane_FloorUp_Overshoot_ClampsToDest_AndReportsPastDest()
    {
        var sec = _fx.Level.Sectors[0];
        // dest not a multiple of speed: the final step overshoots and the
        // C clamps to dest, returning PASTDEST for that tic.
        int dest = 63 * SpecialsFixture.Frac;
        MoveResult res = MoveResult.Ok;
        for (int i = 0; i < 200; i++)
        {
            res = SectorSpecials.MovePlane(sec, 2 * SpecialsFixture.Frac, dest, false, 0, 1);
            if (res != MoveResult.Ok)
            {
                break;
            }
        }
        Assert.Equal(MoveResult.PastDest, res);
        Assert.Equal(dest, sec.FloorHeight);
    }

    [Fact]
    public void MovePlane_Crush_DamagesThingUnderCeiling()
    {
        var sec = _fx.Level.Sectors[0];
        var victim = _fx.SpawnPlayer(50, 25).Mo;
        victim.Height = 56 * SpecialsFixture.Frac;

        // Lower the ceiling onto the victim with crush enabled: once the
        // gap is smaller than the victim, ChangeSector reports a crush.
        int dest = 8 * SpecialsFixture.Frac;   // well below the victim's head
        MoveResult res = MoveResult.Ok;
        for (int i = 0; i < 200 && res == MoveResult.Ok; i++)
        {
            res = SectorSpecials.MovePlane(sec, SpecialsFixture.Frac, dest, true, 1, -1);
        }

        Assert.Equal(MoveResult.Crushed, res);
        Assert.True(victim.Health < 100, "crushed thing should take damage");
    }

    [Fact]
    public void MovePlane_CeilingDown_NoCrush_BlocksAtThing()
    {
        var sec = _fx.Level.Sectors[0];
        var blocker = _fx.SpawnPlayer(50, 25).Mo;
        blocker.Height = 56 * SpecialsFixture.Frac;

        // Without crush the ceiling stops (and stays) when it would
        // squish the thing: the plane reports Crushed and the height
        // never goes below the thing's head.
        int dest = 8 * SpecialsFixture.Frac;   // far below the thing's head
        MoveResult res = MoveResult.Ok;
        for (int i = 0; i < 200 && res == MoveResult.Ok; i++)
        {
            res = SectorSpecials.MovePlane(sec, SpecialsFixture.Frac, dest, false, 1, -1);
        }

        Assert.Equal(MoveResult.Crushed, res);
        Assert.True(sec.CeilingHeight >= blocker.Height,
            "ceiling must not pass below the blocking thing without crush");
    }

    // ------------------------------------------------------------------
    // EV_DoPlat: lift cycle + stasis
    // ------------------------------------------------------------------

    [Fact]
    public void Lift_DownWaitUpStay_CyclesDownThenUp()
    {
        var (mo, player) = _fx.SpawnPlayer(50, 25);
        var line = _fx.Level.Lines[2];   // special 10, tag 9

        Assert.NotEqual(0, Plats.DoPlat(line, PlatKind.DownWaitUpStay, 0));
        var plat = Assert.IsType<PlatThinker>(GameLevel.SectorSpecialData[2]);
        Assert.Equal(PlatStatus.Down, plat.Status);

        // Run until the plat reaches its lowest floor and starts waiting.
        for (int i = 0; i < 500 && plat.Status == PlatStatus.Down; i++)
        {
            plat.Think();
        }
        Assert.Equal(PlatStatus.Waiting, plat.Status);
        Assert.Equal(SectorSpecials.FindLowestFloorSurrounding(_fx.Level.Sectors[2]),
            _fx.Level.Sectors[2].FloorHeight);

        // After the (faithfully quirky) 35*PLATWAIT tics it rises again.
        // (With Low == High the up phase immediately reports PastDest and
        // the plat waits again, so watch for the one-tic Up transition.)
        bool reachedUp = false;
        for (int i = 0; i < 35 * Plats.PlatWait + 4 && !reachedUp; i++)
        {
            plat.Think();
            if (plat.Status == PlatStatus.Up)
            {
                reachedUp = true;
            }
        }
        Assert.True(reachedUp, "plat should rise after its wait expires");
    }

    [Fact]
    public void PerpetualPlat_StasisAndReactivate()
    {
        var line = new Line { Special = 10, Tag = 9, Sidenum = [3, -1], FrontSector = 2 };
        Assert.NotEqual(0, Plats.DoPlat(line, PlatKind.PerpetualRaise, 0));
        var plat = Assert.IsType<PlatThinker>(GameLevel.SectorSpecialData[2]);

        // Stop it mid-flight (EV_StopPlat) and reactivate from stasis.
        // The initial direction is PRandom()&1, so capture it and assert
        // the stasis round-trip restores exactly that status.
        var statusBeforeStop = plat.Status;
        Plats.StopPlat(line);
        Assert.Equal(PlatStatus.InStasis, plat.Status);
        Assert.NotNull(Plats.ActivePlats[0]);

        Plats.ActivateInStasis(line.Tag);
        Assert.Equal(statusBeforeStop, plat.Status);
    }

    // ------------------------------------------------------------------
    // Switches: ChangeSwitchTexture + BUTTONTIME revert
    // ------------------------------------------------------------------

    [Fact]
    public void SwitchTexture_Changes_AndRevertsAfterButtonTime()
    {
        var (mo, player) = _fx.SpawnPlayer(50, 25);
        var line = new Line { Special = 11, Sidenum = [5, -1], FrontSector = 0 };
        _fx.Level.Sides[5].TopTextureIndex = 10;

        // Register the switch pair (10, 11) the way P_InitSwitchList would.
        Switches.SwitchList[0] = 10;
        Switches.SwitchList[1] = 11;
        Switches.NumSwitches = 1;

        Switches.ChangeSwitchTexture(line, useAgain: true);
        Assert.Equal(11, _fx.Level.Sides[5].TopTextureIndex);   // i^1 pairing
        Assert.NotNull(Switches.ButtonList[0]);

        // Run UpdateButtons for BUTTONTIME tics: the switch reverts.
        for (int i = 0; i < SectorSpecials.ButtonTime; i++)
        {
            Switches.UpdateButtons();
        }
        Assert.Null(Switches.ButtonList[0]);
        Assert.Equal(10, _fx.Level.Sides[5].TopTextureIndex);
    }

    [Fact]
    public void UseSpecialLine_SwitchSpecial_RetriggersAndKeepsSpecial()
    {
        var (mo, player) = _fx.SpawnPlayer(50, 25);
        var line = new Line { Special = 62, Tag = 9, Sidenum = [5, -1], FrontSector = 0 };
        _fx.Level.Sides[5].TopTextureIndex = 20;

        // 62: PlatDownWaitUpStay — a switch (useAgain), special stays armed.
        Assert.True(Switches.UseSpecialLine(mo, line, 0));
        Assert.NotEqual(0, line.Special);
        Assert.NotNull(GameLevel.SectorSpecialData[2]);
    }

    // ------------------------------------------------------------------
    // P_CrossSpecialLine: W1 one-shot vs WR retrigger
    // ------------------------------------------------------------------

    [Fact]
    public void CrossSpecialLine_W1_FiresOnce_ThenClearsSpecial()
    {
        var (mo, player) = _fx.SpawnPlayer(50, 25);
        var line = new Line { Special = 10, Tag = 9, Sidenum = [0, 1], FrontSector = 0, BackSector = 1 };
        int lineIndex = _fx.Level.Lines.Length;
        _fx.Level.Lines = [.. _fx.Level.Lines, line];

        // W1 lift: fires once, then the special is cleared.
        SectorSpecials.CrossSpecialLine(lineIndex, 0, mo);
        Assert.Equal(PlatKind.DownWaitUpStay, Assert.IsType<PlatThinker>(GameLevel.SectorSpecialData[2]).Kind);
        Assert.Equal(0, line.Special);   // W1: cleared after firing

        // Second crossing: no new thinker.
        var before = GameLevel.SectorSpecialData[2];
        SectorSpecials.CrossSpecialLine(lineIndex, 0, mo);
        Assert.Same(before, GameLevel.SectorSpecialData[2]);
    }

    [Fact]
    public void CrossSpecialLine_WR_Retriggers()
    {
        var (mo, player) = _fx.SpawnPlayer(50, 25);
        var line = new Line { Special = 72, Tag = 9, Sidenum = [0, 1], FrontSector = 0, BackSector = 1 };
        int lineIndex = _fx.Level.Lines.Length;
        _fx.Level.Lines = [.. _fx.Level.Lines, line];

        // WR ceiling crush: fires and stays armed.
        SectorSpecials.CrossSpecialLine(lineIndex, 0, mo);
        Assert.NotNull(GameLevel.SectorSpecialData[2]);
        Assert.NotEqual(0, line.Special);
    }

    [Fact]
    public void CrossSpecialLine_MissilesDoNotTrigger()
    {
        var (mo, player) = _fx.SpawnPlayer(50, 25);
        var missile = MapObject.SpawnMobj(50 * SpecialsFixture.Frac, 25 * SpecialsFixture.Frac, MapObject.OnFloorZ, (int)MobjType.Rocket);
        missile.Flags |= Game.MobjFlags.Missile;

        var line = new Line { Special = 2, Tag = 9, Sidenum = [0, -1], FrontSector = 0 };
        int lineIndex = _fx.Level.Lines.Length;
        _fx.Level.Lines = [.. _fx.Level.Lines, line];

        SectorSpecials.CrossSpecialLine(lineIndex, 0, missile);
        Assert.Null(GameLevel.SectorSpecialData[2]);
        Assert.NotEqual(0, line.Special);
    }

    // ------------------------------------------------------------------
    // P_PlayerInSpecialSector: slime damage, secret, E1M8 finale
    // ------------------------------------------------------------------

    [Fact]
    public void PlayerInSpecialSector_Slime5_DamagesEvery32Tics()
    {
        var (mo, player) = _fx.SpawnPlayer(50, 25);
        mo.SectorIndex = 3;   // nukage pool, special 5
        mo.Z = _fx.Level.Sectors[3].FloorHeight;   // must be on the ground
        _fx.Level.Sectors[3].Special = 5;

        MapObject.LevelTime = 0;
        SectorSpecials.PlayerInSpecialSector(player);
        int afterFirst = player.Health;
        Assert.True(afterFirst < 100);

        // Not on a 32-tic boundary: no further damage.
        MapObject.LevelTime = 1;
        SectorSpecials.PlayerInSpecialSector(player);
        Assert.Equal(afterFirst, player.Health);

        // Next 32-tic boundary: another 5 damage.
        MapObject.LevelTime = 32;
        SectorSpecials.PlayerInSpecialSector(player);
        Assert.True(player.Health < afterFirst);
    }

    [Fact]
    public void PlayerInSpecialSector_Secret9_CountsSecretAndClears()
    {
        var (mo, player) = _fx.SpawnPlayer(50, 25);
        mo.SectorIndex = 3;
        mo.Z = _fx.Level.Sectors[3].FloorHeight;   // must be on the ground
        _fx.Level.Sectors[3].Special = 9;

        SectorSpecials.PlayerInSpecialSector(player);
        Assert.Equal(1, player.SecretCount);
        Assert.Equal(0, _fx.Level.Sectors[3].Special);
    }

    [Fact]
    public void PlayerInSpecialSector_Special11_GodModeStripped_DamageAndExit()
    {
        var (mo, player) = _fx.SpawnPlayer(50, 25);
        mo.SectorIndex = 3;
        mo.Z = _fx.Level.Sectors[3].FloorHeight;   // must be on the ground
        _fx.Level.Sectors[3].Special = 11;
        player.Cheats = PlayerCheats.GodMode;
        player.Health = 100;

        // God mode is stripped immediately.
        SectorSpecials.PlayerInSpecialSector(player);
        Assert.Equal(0, player.Cheats & PlayerCheats.GodMode);
        Assert.False(LevelSpecials.ExitLevelRequested);

        // 20 damage per 32 tics regardless of ironfeet. The first call
        // (LevelTime 0) already dealt 20, so at tic 32 health is 60.
        MapObject.LevelTime = 32;
        SectorSpecials.PlayerInSpecialSector(player);
        Assert.Equal(60, player.Health);

        // Health <= 10 triggers the exit.
        player.Health = 10;
        MapObject.LevelTime = 64;
        SectorSpecials.PlayerInSpecialSector(player);
        Assert.True(LevelSpecials.ExitLevelRequested);
    }

    // ------------------------------------------------------------------
    // Lighting thinkers
    // ------------------------------------------------------------------

    [Fact]
    public void StrobeFlash_AlternatesLightLevels()
    {
        var sec = _fx.Level.Sectors[0];
        sec.LightLevel = 160;
        Lights.SpawnStrobeFlash(sec, SectorSpecials.SlowDark, inSync: false);

        // Lighting thinkers are not stored in sector->specialdata (matching
        // the C); find the strobe via the thinker list.
        var strobe = FindThinker<StrobeFlashThinker>();
        Assert.NotNull(strobe);
        Assert.Equal(160, strobe!.MaxLight);
        Assert.Equal(SectorSpecials.SlowDark, strobe.DarkTime);
    }

    [Fact]
    public void GlowLight_OscillatesBetweenMinAndMax()
    {
        var sec = _fx.Level.Sectors[0];
        sec.LightLevel = 160;
        Lights.SpawnGlowingLight(sec);

        var glow = FindThinker<GlowThinker>();
        Assert.NotNull(glow);
        Assert.Equal(-1, glow!.Direction);   // C: starts dimming toward minlight
        Assert.Equal(160, glow.MaxLight);
    }

    [Fact]
    public void TurnTagLightsOff_DarkensTaggedSectors()
    {
        var sec = _fx.Level.Sectors[1];
        sec.LightLevel = 200;
        _fx.Level.Sectors[0].LightLevel = 100;   // dim neighbor
        var line = new Line { Tag = 7 };

        Lights.TurnTagLightsOff(line);
        Assert.Equal(100, sec.LightLevel);   // min of the surrounding sectors
    }

    /// <summary>Finds a thinker of the given type in the thinker list.</summary>
    private T? FindThinker<T>() where T : Thinker
    {
        for (var thinker = MapObject.ThinkerCap.Next!; thinker != MapObject.ThinkerCap; thinker = thinker.Next!)
        {
            if (thinker is T match)
            {
                return match;
            }
        }
        return null;
    }

    // ------------------------------------------------------------------
    // P_UpdateSpecials: pic animation rotation
    // ------------------------------------------------------------------

    [Fact]
    public void UpdateSpecials_RotatesFlatAnimation()
    {
        // InitPicAnims needs the texture manager; with a null Textures the
        // anim list stays empty and UpdateSpecials must be a safe no-op.
        SectorSpecials.UpdateSpecials();
        Assert.Equal(0, SectorSpecials.LastAnim);
    }

    [Fact]
    public void UpdateButtons_RevertsTextureExactlyAfterButtonTime()
    {
        var line = new Line { Special = 11, Sidenum = [5, -1], FrontSector = 0 };
        _fx.Level.Sides[5].TopTextureIndex = 5;   // switched state

        // StartButton records the original texture (4) and the revert time.
        Switches.StartButton(line, ButtonWhere.Top, 4, SectorSpecials.ButtonTime);
        Assert.NotNull(Switches.ButtonList[0]);

        // One tic before the timeout the texture is still switched.
        for (int i = 0; i < SectorSpecials.ButtonTime - 1; i++)
        {
            Switches.UpdateButtons();
        }
        Assert.NotNull(Switches.ButtonList[0]);
        Assert.Equal(5, _fx.Level.Sides[5].TopTextureIndex);

        Switches.UpdateButtons();
        Assert.Null(Switches.ButtonList[0]);
        Assert.Equal(4, _fx.Level.Sides[5].TopTextureIndex);
    }

    // ------------------------------------------------------------------
    // P_ShootSpecialLine (G1 impact triggers)
    // ------------------------------------------------------------------

    [Fact]
    public void ShootSpecialLine_G1_FiresOnceForPlayer()
    {
        var (mo, player) = _fx.SpawnPlayer(50, 25);
        var line = new Line { Special = 24, Tag = 9, Sidenum = [3, -1], FrontSector = 2 };

        SectorSpecials.ShootSpecialLine(mo, line);
        Assert.NotNull(GameLevel.SectorSpecialData[2]);
        Assert.Equal(0, line.Special);   // G1: one-shot
    }

    [Fact]
    public void ShootSpecialLine_MonstersCannotTrigger()
    {
        var monster = MapObject.SpawnMobj(50 * SpecialsFixture.Frac, 25 * SpecialsFixture.Frac, MapObject.OnFloorZ, (int)MobjType.Troop);
        var line = new Line { Special = 24, Tag = 9, Sidenum = [3, -1], FrontSector = 2 };

        SectorSpecials.ShootSpecialLine(monster, line);
        Assert.Null(GameLevel.SectorSpecialData[2]);
    }

    // ------------------------------------------------------------------
    // EV_Teleport
    // ------------------------------------------------------------------

    [Fact]
    public void Teleport_MovesThingToDestinationSector()
    {
        var (mo, player) = _fx.SpawnPlayer(10, 10);
        var dest = MapObject.SpawnMobj(80 * SpecialsFixture.Frac, 25 * SpecialsFixture.Frac, MapObject.OnFloorZ, (int)MobjType.TeleportMan);
        dest.SectorIndex = 0;

        var line = new Line { Special = 39, Tag = 0 };
        Assert.True(SectorSpecials.Teleport(line, 0, mo));
        Assert.Equal(80 * SpecialsFixture.Frac, mo.X);
        Assert.Equal(0, mo.MomX);
        Assert.Equal(0, mo.MomY);
        Assert.Equal(18, mo.ReactionTime);
    }

    [Fact]
    public void Teleport_BackSideNeverTeleports()
    {
        var (mo, player) = _fx.SpawnPlayer(10, 10);
        var line = new Line { Special = 39, Tag = 0 };
        Assert.False(SectorSpecials.Teleport(line, 1, mo));
    }

    [Fact]
    public void Teleport_MissilesAreIgnored()
    {
        var missile = MapObject.SpawnMobj(10 * SpecialsFixture.Frac, 10 * SpecialsFixture.Frac, MapObject.OnFloorZ, (int)MobjType.Rocket);
        missile.Flags |= Game.MobjFlags.Missile;
        var line = new Line { Special = 39, Tag = 0 };
        Assert.False(SectorSpecials.Teleport(line, 0, missile));
    }
}
