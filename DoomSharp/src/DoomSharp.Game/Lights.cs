// Emacs style mode select   -*- C++ -*-
//-----------------------------------------------------------------------------
//
// Copyright (C) 1993-1996 by id Software, Inc.
//
// This source is available for distribution and/or modification
// only under the terms of the DOOM Source Code License as
// published by id Software. All rights reserved.
//
// DESCRIPTION:
//      Port of p_lights.c: fire flicker, broken light flashing, strobe
//      light flashing, glowing light.
//
//-----------------------------------------------------------------------------

using DoomSharp.Core;
using DoomSharp.Data;
using Serilog;
using Serilog.Events;

namespace DoomSharp.Game;

/// <summary>
/// fireflicker_t (p_spec.h:150-157) — the fire flicker thinker.
/// </summary>
public sealed class FireFlickerThinker : Thinker
{
    public int SectorIndex;
    public int Count;
    public int MaxLight;
    public int MinLight;

    /// <summary>T_FireFlicker (p_lights.c:46-61).</summary>
    public override void Think()
    {
        if (--Count != 0)
        {
            return;
        }

        int amount = (MapObject.PRandom() & 3) * 16;
        var sector = MapObject.Level!.Sectors[SectorIndex];

        if (sector.LightLevel - amount < MinLight)
        {
            sector.LightLevel = (short)MinLight;
        }
        else
        {
            sector.LightLevel = (short)(MaxLight - amount);
        }

        Count = 4;
    }
}

/// <summary>
/// lightflash_t (p_spec.h:132-141) — the broken light flash thinker.
/// </summary>
public sealed class LightFlashThinker : Thinker
{
    public int SectorIndex;
    public int Count;
    public int MaxLight;
    public int MinLight;
    public int MaxTime;
    public int MinTime;

    /// <summary>T_LightFlash (p_lights.c:98-114): do flashing lights.</summary>
    public override void Think()
    {
        if (--Count != 0)
        {
            return;
        }

        var sector = MapObject.Level!.Sectors[SectorIndex];
        if (sector.LightLevel == MaxLight)
        {
            sector.LightLevel = (short)MinLight;
            Count = (MapObject.PRandom() & MinTime) + 1;
        }
        else
        {
            sector.LightLevel = (short)MaxLight;
            Count = (MapObject.PRandom() & MaxTime) + 1;
        }
    }
}

/// <summary>
/// strobe_t (p_spec.h:180-188) — the strobe light thinker.
/// </summary>
public sealed class StrobeFlashThinker : Thinker
{
    public int SectorIndex;
    public int Count;
    public int MinLight;
    public int MaxLight;
    public int DarkTime;
    public int BrightTime;

    /// <summary>T_StrobeFlash (p_lights.c:155-171).</summary>
    public override void Think()
    {
        if (--Count != 0)
        {
            return;
        }

        var sector = MapObject.Level!.Sectors[SectorIndex];
        if (sector.LightLevel == MinLight)
        {
            sector.LightLevel = (short)MaxLight;
            Count = BrightTime;
        }
        else
        {
            sector.LightLevel = (short)MinLight;
            Count = DarkTime;
        }
    }
}

/// <summary>
/// glow_t (p_spec.h:196-202) — the glowing light thinker.
/// </summary>
public sealed class GlowThinker : Thinker
{
    public int SectorIndex;
    public int MinLight;
    public int MaxLight;
    public int Direction;

    /// <summary>T_Glow (p_lights.c:314-338).</summary>
    public override void Think()
    {
        var sector = MapObject.Level!.Sectors[SectorIndex];
        switch (Direction)
        {
            case -1:
                // DOWN
                sector.LightLevel -= SectorSpecials.GlowSpeed;
                if (sector.LightLevel <= MinLight)
                {
                    sector.LightLevel += SectorSpecials.GlowSpeed;
                    Direction = 1;
                }
                break;

            case 1:
                // UP
                sector.LightLevel += SectorSpecials.GlowSpeed;
                if (sector.LightLevel >= MaxLight)
                {
                    sector.LightLevel -= SectorSpecials.GlowSpeed;
                    Direction = -1;
                }
                break;
        }
    }
}

/// <summary>
/// Port of p_lights.c: fire flicker, broken light flashing, strobe light
/// flashing, glowing light, and the EV_* light events.
/// </summary>
public static class Lights
{
    private static ILogger Log => Serilog.Log.ForContext(typeof(Lights));

    /// <summary>T_FireFlicker spawner (p_lights.c:68-85).</summary>
    public static void SpawnFireFlicker(Sector sector)
    {
        int secnum = Array.IndexOf(MapObject.Level!.Sectors, sector);

        // Note that we are resetting sector attributes.
        // Nothing special about it during gameplay.
        sector.Special = 0;

        var flick = new FireFlickerThinker();
        Thinker.AddThinker(MapObject.ThinkerCap, flick);

        flick.SectorIndex = secnum;
        flick.MaxLight = sector.LightLevel;
        flick.MinLight = SectorSpecials.FindMinSurroundingLight(sector, sector.LightLevel) + 16;
        flick.Count = 4;
    }

    /// <summary>P_SpawnLightFlash (p_lights.c:124-143).</summary>
    public static void SpawnLightFlash(Sector sector)
    {
        int secnum = Array.IndexOf(MapObject.Level!.Sectors, sector);

        // nothing special about it during gameplay
        sector.Special = 0;

        var flash = new LightFlashThinker();
        Thinker.AddThinker(MapObject.ThinkerCap, flash);

        flash.SectorIndex = secnum;
        flash.MaxLight = sector.LightLevel;
        flash.MinLight = SectorSpecials.FindMinSurroundingLight(sector, sector.LightLevel);
        flash.MaxTime = 64;
        flash.MinTime = 7;
        flash.Count = (MapObject.PRandom() & flash.MaxTime) + 1;
    }

    /// <summary>P_SpawnStrobeFlash (p_lights.c:180-209).</summary>
    public static void SpawnStrobeFlash(Sector sector, int fastOrSlow, bool inSync)
    {
        int secnum = Array.IndexOf(MapObject.Level!.Sectors, sector);
        var flash = new StrobeFlashThinker();

        Thinker.AddThinker(MapObject.ThinkerCap, flash);

        flash.SectorIndex = secnum;
        flash.DarkTime = fastOrSlow;
        flash.BrightTime = SectorSpecials.StrobeBright;
        flash.MaxLight = sector.LightLevel;
        flash.MinLight = SectorSpecials.FindMinSurroundingLight(sector, sector.LightLevel);

        if (flash.MinLight == flash.MaxLight)
        {
            flash.MinLight = 0;
        }

        // nothing special about it during gameplay
        sector.Special = 0;

        flash.Count = inSync ? 1 : (MapObject.PRandom() & 7) + 1;
    }

    /// <summary>EV_StartLightStrobing (p_lights.c:215-229): start strobing lights (usually from a trigger).</summary>
    public static int StartLightStrobing(Line line)
    {
        int secnum = -1;
        int rtn = 0;
        while ((secnum = SectorSpecials.FindSectorFromLineTag(line, secnum)) >= 0)
        {
            var sec = MapObject.Level!.Sectors[secnum];
            if (GameLevel.SectorSpecialData[secnum] is not null)
            {
                continue;
            }

            SpawnStrobeFlash(sec, SectorSpecials.SlowDark, false);
        }

        return rtn;
    }

    /// <summary>EV_TurnTagLightsOff (p_lights.c:236-264): turn line's tag lights off.</summary>
    public static void TurnTagLightsOff(Line line)
    {
        for (int j = 0; j < MapObject.Level!.Sectors.Length; j++)
        {
            var sector = MapObject.Level.Sectors[j];
            if (sector.Tag == line.Tag)
            {
                int min = sector.LightLevel;
                for (int i = 0; i < GameLevel.SectorLines[j].Length; i++)
                {
                    var templine = MapObject.Level.Lines[GameLevel.SectorLines[j][i]];
                    var tsec = SectorSpecials.GetNextSector(templine, sector);
                    if (tsec is null)
                    {
                        continue;
                    }

                    if (tsec.LightLevel < min)
                    {
                        min = tsec.LightLevel;
                    }
                }
                sector.LightLevel = (short)min;
            }
        }
    }

    /// <summary>EV_LightTurnOn (p_lights.c:270-307): turn line's tag lights on.</summary>
    public static void LightTurnOn(Line line, int bright)
    {
        for (int i = 0; i < MapObject.Level!.Sectors.Length; i++)
        {
            var sector = MapObject.Level.Sectors[i];
            if (sector.Tag != line.Tag)
            {
                continue;
            }

            // bright = 0 means to search for highest light level
            // surrounding sector
            if (bright == 0)
            {
                for (int j = 0; j < GameLevel.SectorLines[i].Length; j++)
                {
                    var templine = MapObject.Level.Lines[GameLevel.SectorLines[i][j]];
                    var temp = SectorSpecials.GetNextSector(templine, sector);

                    if (temp is null)
                    {
                        continue;
                    }

                    if (temp.LightLevel > bright)
                    {
                        bright = temp.LightLevel;
                    }
                }
            }
            sector.LightLevel = (short)bright;
        }
    }

    /// <summary>P_SpawnGlowingLight (p_lights.c:341-358).</summary>
    public static void SpawnGlowingLight(Sector sector)
    {
        int secnum = Array.IndexOf(MapObject.Level!.Sectors, sector);

        // nothing special about it during gameplay
        sector.Special = 0;

        var glow = new GlowThinker();
        Thinker.AddThinker(MapObject.ThinkerCap, glow);

        glow.SectorIndex = secnum;
        glow.MinLight = SectorSpecials.FindMinSurroundingLight(sector, sector.LightLevel);
        glow.MaxLight = sector.LightLevel;
        glow.Direction = -1;
    }
}
