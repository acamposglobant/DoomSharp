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
//      Shared fixture for the DOOM-021b combat suites: same synthetic
//      level as GameplayTests plus the game-mode globals the combat
//      code reads.
//
//-----------------------------------------------------------------------------

using DoomSharp.Core;
using DoomSharp.Data;
using DoomSharp.Game;
using Xunit;

namespace DoomSharp.Tests.Unit;

/// <summary>
/// Shared fixture for the DOOM-021b combat suites: builds the synthetic
/// level (same builder as GameplayTests) and resets the game-layer
/// statics the combat code reads.
/// </summary>
public sealed class CombatFixture
{
    public LevelData Level { get; }
    public WadDirectory Wad { get; }

    public CombatFixture()
    {
        var tempDir = Path.Combine(Path.GetTempPath(), "doomsharp_combattests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        var wadPath = MapWadFixture.WriteMapWad(tempDir);
        var wad = new WadDirectory();
        wad.InitMultipleFiles([wadPath]);
        Wad = wad;
        Level = MapLoaders.LoadLevel(wad, wad.GetNumForName("MAP01"), new ZoneMemory());
        // The synthetic WAD BSP references a second subsector that does not
        // exist; collapse to the single-subsector special case (numnodes==0).
        Level.Nodes = [];

        // Build a real blockmap: org (-64,-64), 4x3 blocks of 128 fixed
        // units. Link line 1 (the single-sided wall at x=100) into the
        // blocks it crosses so P_TryMove/P_SlideMove see it.
        const int bmW = 4, bmH = 3;
        var cellLines = new int[bmW * bmH][];
        for (int i = 0; i < bmW * bmH; i++)
        {
            cellLines[i] = [];
        }
        cellLines[0 * bmW + 1] = [1];   // col1,row0
        cellLines[1 * bmW + 1] = [1];   // col1,row1

        var lump = new List<short> { -64, -64, bmW, bmH };
        for (int i = 0; i < bmW * bmH; i++)
        {
            lump.Add(0);
        }
        for (int i = 0; i < bmW * bmH; i++)
        {
            lump[i + 4] = (short)lump.Count;
            foreach (var lineNum in cellLines[i])
            {
                lump.Add((short)lineNum);
            }
            lump.Add((short)-1);
        }
        Level.BlockMap = new BlockMap
        {
            OrgX = -64 << 16,
            OrgY = -64 << 16,
            Width = bmW,
            Height = bmH,
            Lump = lump.ToArray(),
        };
        GameLevel.Init(Level);
        // The synthetic WAD's REJECT lump (0x01) would reject all sight
        // within the single sector; zero it so P_CheckSight works by
        // default (SightTests sets bits explicitly when testing REJECT).
        Level.Reject = new byte[(Level.Sectors.Length * Level.Sectors.Length + 7) / 8];
        MapObject.PRandom = static () => 0;
        MapObject.GameSkill = SkillKind.Medium;
        MapObject.NetGame = false;
        MapObject.Deathmatch = false;
        MapObject.NoMonsters = false;
        MapObject.ValidCount = 0;
        MapObject.LevelTime = 0;
        MapObject.TotalKills = 0;
        MapObject.TotalItems = 0;
        MapObject.IqueHead = MapObject.IqueTail = 0;
        MapObject.ThinkerCap = new ThinkerCapStub();
        var cap = MapObject.ThinkerCap; Thinker.InitThinkers(ref cap); MapObject.ThinkerCap = cap;
        GameContext.ResetForNewGame();
        LevelSpecials.Reset();
        GameContext.Sound = null;   // silent: StartSoundAt is a no-op
        GameContext.GameMode = GameMode.Shareware;
    }

    /// <summary>Spawns a player mobj + Player pair at (x, y).</summary>
    public (Mobj Mo, Player Player) SpawnPlayer(int x, int y)
    {
        var player = new Player { ViewHeight = Player.ViewHeightConst, Health = 100 };
        var mo = MapObject.SpawnMobj(x << 16, y << 16, MapObject.OnFloorZ, (int)MobjType.Player);
        mo.Player = player;
        player.Mo = mo;
        player.Mo.Health = 100;
        return (mo, player);
    }

    /// <summary>
    /// Clears every thinker and resets the shared game statics so a test
    /// starts from a clean world (the fixture instance is shared by all
    /// tests of a class).
    /// </summary>
    public void ResetWorld()
    {
        MapObject.ThinkerCap = new ThinkerCapStub();
        var cap = MapObject.ThinkerCap; Thinker.InitThinkers(ref cap); MapObject.ThinkerCap = cap;
        MapObject.ValidCount = 0;
        MapObject.LevelTime = 0;
        MapObject.TotalKills = 0;
        MapObject.TotalItems = 0;
        MapObject.IqueHead = MapObject.IqueTail = 0;
        MapObject.PRandom = static () => 0;
        GameContext.ResetForNewGame();
        GameContext.Sound = null;
        LineAttack.LineTarget = null;
        Level.Reject = new byte[(Level.Sectors.Length * Level.Sectors.Length + 7) / 8];
        // Drop stale block links: dropped thinkers are not unlinked.
        Array.Clear(GameLevel.BlockLinks);
        Array.Clear(GameLevel.SectorSoundTargets);
    }
}
