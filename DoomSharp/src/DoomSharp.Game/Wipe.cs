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
//      DOOM-040d: screen melt wipe (f_wipe.c). Headless: the melt
//      columns and timing live here; the renderer reads the column
//      offsets each frame.
//
//-----------------------------------------------------------------------------

namespace DoomSharp.Game;

/// <summary>
/// wipe_ (f_wipe.c) — the screen melt transition. Headless: the
/// per-column y offsets and the done flag live here; the renderer
/// reads the offsets each frame.
/// </summary>
public static class Wipe
{
    /// <summary>wipe_Melt (f_wipe.c:150) — the only wipe the game uses.</summary>
    public const int Melt = 1;

    /// <summary>WIDTH (f_wipe.c:44) — SCREENWIDTH.</summary>
    public const int Width = 320;

    /// <summary>HEIGHT (f_wipe.c:45).</summary>
    public const int Height = 200;

    /// <summary>wipe_y (f_wipe.c:47) — per-column melt offsets.</summary>
    public static readonly int[] Y = new int[Width];

    /// <summary>wipe_scr_start/wipe_scr_end (f_wipe.c:48-49).</summary>
    public static byte[]? ScreenStart;
    public static byte[]? ScreenEnd;

    /// <summary>go (f_wipe.c:50) — wipe in progress.</summary>
    private static bool _go;

    /// <summary>True when no wipe is running.</summary>
    public static bool Finished = true;

    /// <summary>wipe_initMelt (f_wipe.c:150-170).</summary>
    private static void InitMelt()
    {
        // initial column offsets: random negative start (f_wipe.c:157-170)
        for (var x = 0; x < Width; x++)
        {
            Y[x] = -(16 + (MapObject.PRandom() % 16));
        }
    }

    /// <summary>wipe_doMelt (f_wipe.c:170-230).</summary>
    private static bool DoMelt(int ticks)
    {
        var done = true;

        for (var x = 0; x < Width; x++)
        {
            if (Y[x] < 0)
            {
                Y[x]++;
                done = false;
            }
            else if (Y[x] < Height)
            {
                var dy = Y[x] < 16 ? Y[x] : 8;
                if (Y[x] + dy >= Height)
                {
                    dy = Height - Y[x];
                }

                Y[x] += dy;
                done = false;
            }
        }

        return done;
    }

    /// <summary>wipe_StartScreen (f_wipe.c:236-246).</summary>
    public static void StartScreen(byte[] screen)
    {
        ScreenStart = screen;
        Finished = false;
    }

    /// <summary>wipe_EndScreen (f_wipe.c:248-259).</summary>
    public static void EndScreen(byte[] screen)
    {
        ScreenEnd = screen;
    }

    /// <summary>wipe_ScreenWipe (f_wipe.c:261-300). Returns true when done.</summary>
    public static bool ScreenWipe(int wipeno, int ticks)
    {
        if (!_go)
        {
            _go = true;
            InitMelt();
        }

        var done = DoMelt(ticks);
        if (done)
        {
            _go = false;
            Finished = true;
        }

        return !_go;
    }
}
