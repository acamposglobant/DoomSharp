using DoomSharp.Core;
using DoomSharp.Data;
using DoomSharp.Rendering;
using Serilog;

namespace DoomSharp.Game;

/// <summary>
/// Game-side per-level state: the sector thing lists (sector_t.thinglist),
/// blockmap link heads, the blockmap geometry constants that the C keeps
/// as p_local globals (bmaporgx/y, bmapwidth/height, MAPBLOCKSHIFT), and
/// the sector_t fields the game writes at runtime (soundtarget,
/// soundtraversed, validcount, lines[]).
/// </summary>
public static class GameLevel
{
    private static ILogger Log => Serilog.Log.ForContext(typeof(GameLevel));

    public const int MapBlockShift = FixedPoint.FracBits + 7;   // MAPBLOCKSHIFT (p_local.h:40)
    public const int MapBlockSize = 128 * FixedPoint.FracUnit;  // MAPBLOCKSIZE
    public const int MapBlockMask = MapBlockSize - 1;

    public static int BlockMapOrgX;     // fixed
    public static int BlockMapOrgY;     // fixed
    public static int BlockMapWidth;
    public static int BlockMapHeight;

    /// <summary>sector_t.thinglist heads, one per sector.</summary>
    public static Mobj?[] SectorThingLists = [];

    /// <summary>blocklinks — one head per blockmap cell.</summary>
    public static Mobj?[] BlockLinks = [];

    /// <summary>sector_t.soundtarget — thing that made a sound (or null).</summary>
    public static Mobj?[] SectorSoundTargets = [];

    /// <summary>sector_t.soundtraversed — 0 = untraversed, 1,2 = sndlines -1.</summary>
    public static int[] SectorSoundTraversed = [];

    /// <summary>sector_t.validcount — game-side flood-fill marker (P_RecursiveSound).</summary>
    public static int[] SectorValidCount = [];

    /// <summary>
    /// sector_t.lines / linecount — per-sector line lists built like
    /// P_GroupLines (p_setup.c:520-551): a line is listed once per
    /// sector it touches; a line whose back sector equals its front
    /// sector is counted once.
    /// </summary>
    public static int[][] SectorLines = [];

    /// <summary>
    /// Initializes the game-side level state (P_SetupLevel-era globals).
    /// </summary>
    public static void Init(LevelData level)
    {
        Log.Verbose("GameLevel.Init({Sectors} sectors, {Lines} lines)", level.Sectors.Length, level.Lines.Length);

        MapObject.Level = level;
        SectorThingLists = new Mobj?[level.Sectors.Length];
        SectorSoundTargets = new Mobj?[level.Sectors.Length];
        SectorSoundTraversed = new int[level.Sectors.Length];
        SectorValidCount = new int[level.Sectors.Length];
        MapObject.Things = new SectorThings(level);

        // P_GroupLines (p_setup.c:520-551): build line tables for each sector.
        var lists = new List<int>[level.Sectors.Length];
        for (int i = 0; i < lists.Length; i++)
        {
            lists[i] = new List<int>();
        }

        for (int i = 0; i < level.Lines.Length; i++)
        {
            var ld = level.Lines[i];
            if (ld.FrontSector >= 0)
            {
                lists[ld.FrontSector].Add(i);
            }

            if (ld.BackSector >= 0 && ld.BackSector != ld.FrontSector)
            {
                lists[ld.BackSector].Add(i);
            }
        }

        SectorLines = new int[lists.Length][];
        for (int i = 0; i < lists.Length; i++)
        {
            SectorLines[i] = [.. lists[i]];
        }

        var bm = level.BlockMap;
        if (bm is not null)
        {
            BlockMapOrgX = bm.OrgX;
            BlockMapOrgY = bm.OrgY;
            BlockMapWidth = bm.Width;
            BlockMapHeight = bm.Height;
            BlockLinks = new Mobj?[bm.Width * bm.Height];
        }
        else
        {
            BlockMapOrgX = BlockMapOrgY = BlockMapWidth = BlockMapHeight = 0;
            BlockLinks = [];
        }
    }
}
