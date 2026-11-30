using DoomSharp.Core;
using DoomSharp.Data;
using DoomSharp.Platform;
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
    /// sector_t.specialdata — the active door/plat/floor/ceiling thinker
    /// occupying each sector (null when free). DOOM-022.
    /// </summary>
    public static Thinker?[] SectorSpecialData = [];

    /// <summary>
    /// sector_t.blockbox — per-sector blockmap cell bounds
    /// [BOXLEFT, BOXRIGHT, BOXTOP, BOXBOTTOM] (p_setup.c:545-551).
    /// DOOM-022: used by P_ChangeSector.
    /// </summary>
    public static int[][] SectorBlockBoxes = [];

    /// <summary>
    /// sector_t.soundorg — the sector sound origin, the blockmap center
    /// (p_setup.c:556-557). Angle is unused for sector sounds.
    /// </summary>
    public static SoundOrigin[] SectorSoundOrigins = [];

    /// <summary>totalsecret (g_game.c) — secret sectors found at map load.</summary>
    public static int TotalSecret;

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

        // P_GroupLines (p_setup.c:545-557): sector blockbox in blockmap
        // cells and the sound origin at the blockbox center.
        SectorSpecialData = new Thinker?[level.Sectors.Length];
        SectorBlockBoxes = new int[level.Sectors.Length][];
        SectorSoundOrigins = new SoundOrigin[level.Sectors.Length];
        for (int i = 0; i < level.Sectors.Length; i++)
        {
            int blockLeft = int.MaxValue, blockRight = int.MinValue;
            int blockTop = int.MinValue, blockBottom = int.MaxValue;

            foreach (int lineIndex in SectorLines[i])
            {
                var ld = level.Lines[lineIndex];
                if (ld.BBox[BBox.Left] < blockLeft) blockLeft = ld.BBox[BBox.Left];
                if (ld.BBox[BBox.Right] > blockRight) blockRight = ld.BBox[BBox.Right];
                if (ld.BBox[BBox.Top] > blockTop) blockTop = ld.BBox[BBox.Top];
                if (ld.BBox[BBox.Bottom] > blockBottom) blockBottom = ld.BBox[BBox.Bottom];
            }

            // The C stores blockbox in blockmap cell coordinates
            // ((coord - bmaporgx) >> MAPBLOCKSHIFT); with no blockmap the
            // sector has no cells and P_ChangeSector iterates nothing.
            if (BlockMapWidth > 0 && blockLeft != int.MaxValue)
            {
                SectorBlockBoxes[i] =
                [
                    (blockLeft - BlockMapOrgX) >> MapBlockShift,
                    (blockRight - BlockMapOrgX) >> MapBlockShift,
                    (blockTop - BlockMapOrgY) >> MapBlockShift,
                    (blockBottom - BlockMapOrgY) >> MapBlockShift,
                ];
            }
            else
            {
                SectorBlockBoxes[i] = [0, -1, 0, -1];
            }

            int soundX = (blockRight + blockLeft) / 2;
            int soundY = (blockTop + blockBottom) / 2;
            SectorSoundOrigins[i] = new SoundOrigin(soundX, soundY, 0u);
        }
    }
}
