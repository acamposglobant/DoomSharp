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
//      Shared fixture for the DOOM-022 line/sector-special suites: builds
//      a synthetic LevelData in memory (no WAD) with a door sector, a
//      tagged lift sector, and a player start, and resets the game-layer
//      statics. All suites join the SpecialsSerial collection because the
//      game layer keeps process-global statics.
//
//-----------------------------------------------------------------------------

using DoomSharp.Core;
using DoomSharp.Data;
using DoomSharp.Game;
using Xunit;

namespace DoomSharp.Tests.Unit;

[CollectionDefinition("SpecialsSerial")]
public sealed class SpecialsSerialCollection
{
}

/// <summary>
/// In-memory synthetic level for DOOM-022 tests. Layout:
/// sector 0: main room (floor 0, ceil 128, tag 0)
/// sector 1: door sector (floor 0, ceil 96, tag 7) behind line 1
/// sector 2: lift/plat sector (floor 0, ceil 128, tag 9) behind line 2
/// sector 3: nukage pool (floor -16, ceil 128, special 5, tag 0)
/// Lines: 0 = two-sided open (sector0|sector1), 1 = door line (special 1, tag 7),
/// 2 = lift line (special 10, tag 9), 3 = teleporter (special 39, tag 3),
/// 4 = exit switch line (special 11, tag 0), 5 = walkover line (special 2, tag 0).
/// </summary>
public sealed class SpecialsFixture
{
    public const int Frac = 1 << 16;

    public LevelData Level { get; } = new();

    public SpecialsFixture()
    {
        Level.Sectors =
        [
            new Sector { FloorHeight = 0, CeilingHeight = 128 * Frac, LightLevel = 160, FloorFlat = 0, CeilingFlat = 0 },
            new Sector { FloorHeight = 0, CeilingHeight = 96 * Frac, LightLevel = 160, FloorFlat = 0, CeilingFlat = 0, Tag = 7 },
            new Sector { FloorHeight = 0, CeilingHeight = 128 * Frac, LightLevel = 160, FloorFlat = 0, CeilingFlat = 0, Tag = 9 },
            new Sector { FloorHeight = -16 * Frac, CeilingHeight = 128 * Frac, LightLevel = 160, Special = 5, FloorFlat = 0, CeilingFlat = 0 },
        ];

        Level.Sides =
        [
            new Side { TextureOffset = 0, RowOffset = 0, Sector = 0 },
            new Side { TextureOffset = 0, RowOffset = 0, Sector = 1 },
            new Side { TextureOffset = 0, RowOffset = 0, Sector = 0 },
            new Side { TextureOffset = 0, RowOffset = 0, Sector = 2 },
            new Side { TextureOffset = 0, RowOffset = 0, Sector = 0 },
            new Side { TextureOffset = 0, RowOffset = 0, Sector = 0 },
        ];

        Level.Vertexes =
        [
            new Vertex { X = 0, Y = 0 },
            new Vertex { X = 100 * Frac, Y = 0 },
            new Vertex { X = 100 * Frac, Y = 50 * Frac },
            new Vertex { X = 0, Y = 50 * Frac },
        ];

        Level.Lines =
        [
            new Line { Flags = (short)LineDefFlags.TwoSided, V1 = 0, V2 = 1, Sidenum = [0, 1], FrontSector = 0, BackSector = 1, BBox = [0, 100 * Frac, 50 * Frac, 0] },
            new Line { Flags = (short)(LineDefFlags.TwoSided | LineDefFlags.Blocking), Special = 1, Tag = 7, V1 = 1, V2 = 2, Sidenum = [0, 1], FrontSector = 0, BackSector = 1, BBox = [0, 100 * Frac, 50 * Frac, 0] },
            new Line { Flags = (short)(LineDefFlags.TwoSided | LineDefFlags.Blocking), Special = 10, Tag = 9, V1 = 2, V2 = 3, Sidenum = [2, 3], FrontSector = 0, BackSector = 2, BBox = [0, 100 * Frac, 50 * Frac, 0] },
            new Line { Flags = 0, Special = 39, Tag = 3, V1 = 3, V2 = 0, Sidenum = [4, -1], FrontSector = 0, BBox = [0, 100 * Frac, 50 * Frac, 0] },
            new Line { Flags = 0, Special = 11, V1 = 0, V2 = 3, Sidenum = [5, -1], FrontSector = 0, BBox = [0, 100 * Frac, 50 * Frac, 0] },
            new Line { Flags = (short)LineDefFlags.TwoSided, Special = 2, V1 = 0, V2 = 1, Sidenum = [0, 1], FrontSector = 0, BackSector = 1, BBox = [0, 100 * Frac, 50 * Frac, 0] },
        ];

        Level.Subsectors = [new Subsector { NumSegs = 1, FirstSeg = 0 }];
        Level.Segs =
        [
            // One seg on line 0 (front side, sector 0) so SubsectorSector
            // resolves the subsector's sector for SpawnMobj.
            new Seg { V1 = 0, V2 = 1, Angle = 0, LineDef = 0, Side = 0, FrontSector = 0 },
        ];
        Level.Nodes = [];
        Level.Things = [];
        Level.Reject = [];

        // 4x3 blockmap over the room so P_ChangeSector can find things.
        // Lump layout: header (org + dims), per-cell offsets, then empty
        // line lists (0xFFFF terminators) — no lines linked, matching the
        // open test room.
        var bmLump = new List<short> { -64, -64, 4, 3 };
        for (int i = 0; i < 4 * 3; i++)
        {
            bmLump.Add(0);
        }
        for (int i = 0; i < 4 * 3; i++)
        {
            bmLump[i + 4] = (short)bmLump.Count;
            bmLump.Add((short)-1);
        }
        Level.BlockMap = new BlockMap
        {
            OrgX = -64 * Frac,
            OrgY = -64 * Frac,
            Width = 4,
            Height = 3,
            Lump = bmLump.ToArray(),
        };

        GameLevel.Init(Level);
        MapObject.PRandom = static () => 0;
        MapObject.GameSkill = SkillKind.Medium;
        MapObject.NetGame = false;
        MapObject.Deathmatch = false;
        MapObject.NoMonsters = false;
        MapObject.ValidCount = 0;
        MapObject.LevelTime = 0;
        MapObject.ThinkerCap = new ThinkerCapStub();
        var cap = MapObject.ThinkerCap;
        Thinker.InitThinkers(ref cap);
        MapObject.ThinkerCap = cap;
        GameContext.ResetForNewGame();
        LevelSpecials.Reset();
        GameContext.Sound = null;   // silent: StartSoundAt is a no-op
        GameContext.GameMode = GameMode.Shareware;
        SectorSpecials.Reset();
        Switches.ResetButtons();
    }

    /// <summary>Spawns a player mobj + Player pair at (x, y).</summary>
    public (Mobj Mo, Player Player) SpawnPlayer(int x, int y)
    {
        var player = new Player { ViewHeight = Player.ViewHeightConst, Health = 100 };
        var mo = MapObject.SpawnMobj(x * Frac, y * Frac, MapObject.OnFloorZ, (int)MobjType.Player);
        mo.Player = player;
        player.Mo = mo;
        player.Mo.Health = 100;
        return (mo, player);
    }
}
