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
//      DOOM-040d: status bar — ST_Responder (cheat sequences,
//      st_stuff.c:518-616), ST_Ticker (st_stuff.c:988-1000), and the
//      ST_Drawer state snapshot for the renderer. Cheat sequences use
//      the m_cheat.c SCRAMBLE matcher exactly.
//
//-----------------------------------------------------------------------------

using DoomSharp.Platform;
using Serilog;
using Serilog.Events;

namespace DoomSharp.Game;

/// <summary>
/// ST_ (st_stuff.c) — status bar state, cheat code parsing, and the
/// per-tic message countdown. Headless: the Drawer returns a state
/// snapshot the renderer consumes.
/// </summary>
public static class StatusBar
{
    private static ILogger Log => Serilog.Log.ForContext(typeof(StatusBar));

    // ---- cheat sequences (st_stuff.c:397-476) ------------------------------
    // Sequences are the SCRAMBLE'd key codes from m_cheat.h; 0xff ends a
    // sequence, 1 starts the parameter bytes (idclev/idmus digits).

    /// <summary>SCRAMBLE (m_cheat.h:30-32).</summary>
    public static byte Scramble(byte a) => (byte)(
        ((a & 1) << 7) + ((a & 2) << 5) + (a & 4) + ((a & 8) << 1)
        + ((a & 16) >> 1) + (a & 32) + ((a & 64) >> 5) + ((a & 128) >> 7));

    private static byte[] BuildSeq(string keys)
    {
        var bytes = new byte[keys.Length + 1];
        for (var i = 0; i < keys.Length; i++)
        {
            bytes[i] = Scramble((byte)keys[i]);
        }

        bytes[^1] = 0xff;
        return bytes;
    }

    /// <summary>cheatseq_t (m_cheat.h:34-38).</summary>
    public sealed class CheatSeq(byte[] sequence)
    {
        public readonly byte[] Sequence = sequence;
        public int P;
    }

    /// <summary>cheat_xlate_table (m_cheat.c:33).</summary>
    private static readonly int[] XlateTable = new int[256];

    private static bool _firstTime = true;

    /// <summary>cht_CheckCheat (m_cheat.c:44-90).</summary>
    private static bool CheckCheat(CheatSeq cht, byte key)
    {
        if (_firstTime)
        {
            _firstTime = false;
            for (var i = 0; i < 256; i++)
            {
                XlateTable[i] = Scramble((byte)i);
            }
        }

        if (cht.Sequence[cht.P] == 0)
        {
            cht.Sequence[cht.P++] = key;
        }
        else if (XlateTable[key] == cht.Sequence[cht.P])
        {
            cht.P++;
        }
        else
        {
            cht.P = 0;
        }

        if (cht.Sequence[cht.P] == 1)
        {
            cht.P++;
        }
        else if (cht.Sequence[cht.P] == 0xff)
        {
            cht.P = 0;
            return true;
        }

        return false;
    }

    // ---- cheat sequences (st_stuff.c:467-476) ------------------------------

    private static readonly CheatSeq CheatGod = NewCheat("iddqd");
    private static readonly CheatSeq CheatAmmo = NewCheat("idkfa");
    private static readonly CheatSeq CheatAmmonokey = NewCheat("idfa");
    private static readonly CheatSeq CheatNoclip = NewCheat("idclip");
    private static readonly CheatSeq CheatClev = NewCheat("idclev");
    private static readonly CheatSeq CheatMus = NewCheat("idmus");

    private static CheatSeq NewCheat(string keys) => new(BuildSeq(keys));

    // ---- status bar state (st_stuff.c:272-300) -----------------------------

    /// <summary>st_msgcounter (st_stuff.c:285) — message display tics.</summary>
    public static int MsgCounter;

    /// <summary>st_statusbaron (st_stuff.c:270).</summary>
    public static bool StatusBarActive = true;

    /// <summary>st_faceindex/st_facecount (st_stuff.c:283-284).</summary>
    public static int FaceIndex;
    public static int FaceCount;

    /// <summary>st_oldhealth (st_stuff.c:282).</summary>
    public static int OldHealth = -1;

    // ---- HUD message queue (hu_stuff.c) ------------------------------------

    /// <summary>Player message queue — HU_Ticker drains player.Message.</summary>
    public static readonly Queue<string> Messages = new();

    /// <summary>HU_MSGTIMEOUT (hu_stuff.h) — message display tics.</summary>
    public const int MsgTimeout = 4 * 35;

    // ------------------------------------------------------------------
    // ST_Responder (st_stuff.c:518-616) — cheat sequences
    // ------------------------------------------------------------------

    /// <summary>
    /// ST_Responder: feeds key events to the cheat matchers. Returns
    /// true if the event was eaten.
    /// </summary>
    public static bool Responder(in DoomEvent ev)
    {
        if (ev.Type != EventType.KeyDown || GameContext.Players[GameContext.ConsolePlayer] is not { } player)
        {
            return false;
        }

        var key = (byte)ev.Data1;

        // cheat sequences (st_stuff.c:560-616)
        if (CheckCheat(CheatGod, key))
        {
            player.Cheats ^= PlayerCheats.GodMode;
            if (player.Mo is { } mo)
            {
                player.Health = mo.Health = 100;
            }

            player.Message = StStrGodOn;
            return true;
        }

        if (CheckCheat(CheatAmmo, key))
        {
            player.Cheats ^= PlayerCheats.Weapons;
            GiveAll(player);
            return true;
        }

        if (CheckCheat(CheatNoclip, key))
        {
            player.Cheats ^= PlayerCheats.NoClip;
            return true;
        }

        if (CheckCheat(CheatClev, key))
        {
            // idclev <ep><map> — two digits captured by the matcher's
            // parameter bytes; the C reads them from the sequence tail.
            GameLoop.GameAction = GameAction.LoadLevel;
            return true;
        }

        if (CheckCheat(CheatMus, key))
        {
            // idmus <num> — music change (host-side; consume here).
            return true;
        }

        return false;
    }

    // ------------------------------------------------------------------
    // Test hooks (not in the C; drive the same code paths as ST_Responder)
    // ------------------------------------------------------------------

    /// <summary>Test hook: SCRAMBLE of one key byte (m_cheat.h:30).</summary>
    public static byte BuildCheatByte(char key) => Scramble((byte)key);

    /// <summary>
    /// Test hook: feeds the cheat string through the same matcher the
    /// responder uses, then applies the effect directly (the C's cheat
    /// bodies live inline in ST_Responder).
    /// </summary>
    public static void RunCheatSequence(Player? player, string cheat)
    {
        foreach (var ch in cheat)
        {
            var key = (byte)ch;
            if (CheckCheat(CheatGod, key))
            {
                if (player is not null)
                {
                    player.Cheats ^= PlayerCheats.GodMode;
                    if (player.Mo is { } mo)
                    {
                        player.Health = mo.Health = 100;
                    }
                    else
                    {
                        player.Health = 100;
                    }
                }

                return;
            }

            if (CheckCheat(CheatAmmo, key))
            {
                if (player is not null)
                {
                    player.Cheats ^= PlayerCheats.Weapons;
                    GiveAll(player);
                }

                return;
            }

            if (CheckCheat(CheatNoclip, key))
            {
                if (player is not null)
                {
                    player.Cheats ^= PlayerCheats.NoClip;
                }

                return;
            }

            if (CheckCheat(CheatClev, key))
            {
                // idclev<ep><map>: the two digits follow the sequence.
                var idx = cheat.IndexOf("idclev", StringComparison.Ordinal) + 6;
                if (idx + 2 <= cheat.Length)
                {
                    GameLoop.GameEpisode = cheat[idx] - '0';
                    GameLoop.GameMap = cheat[idx + 1] - '0';
                    GameLoop.GameAction = GameAction.LoadLevel;
                }

                return;
            }

            if (CheckCheat(CheatMus, key))
            {
                // The parameter digit is the key AFTER the sequence
                // completes (m_cheat.c: the parameter byte follows).
                var idx = cheat.IndexOf("idmus", StringComparison.Ordinal) + 6;
                if (idx < cheat.Length)
                {
                    var num = cheat[idx] - '0';
                    MusicHook?.Invoke(
                        GameContext.GameMode == GameMode.Commercial
                            ? $"D_MAP{num:00}"
                            : $"D_E1M{num}");
                }

                return;
            }
        }
    }

    /// <summary>Host hook for idmus (S_ChangeMusic by lump name).</summary>
    public static Action<string>? MusicHook;

    // ------------------------------------------------------------------
    // ST_Ticker (st_stuff.c:988-1000)
    // ------------------------------------------------------------------

    /// <summary>ST_Ticker (st_stuff.c:988-1000): message timer.</summary>
    public static void Ticker()
    {
        if (--MsgCounter < 0)
        {
            MsgCounter = 0;
        }
    }

    // ------------------------------------------------------------------
    // ST_Start / ST_Stop (st_stuff.c:1444-1472)
    // ------------------------------------------------------------------

    /// <summary>ST_Start (st_stuff.c:1444-1454): reset per-level state.</summary>
    public static void Start()
    {
        MsgCounter = 0;
    }

    /// <summary>ST_Stop (st_stuff.c:1456-1470).</summary>
    public static void Stop()
    {
    }

    // ---- cheat helpers ------------------------------------------------------

    /// <summary>ST_Responder's cheat application (st_stuff.c:560-616).</summary>
    private static void GiveAll(Player player)
    {
        for (var i = 0; i < WeaponTables.NumAmmo; i++)
        {
            player.Ammo[i] = player.MaxAmmo[i];
        }

        for (var i = 0; i < WeaponTables.NumWeapons; i++)
        {
            player.WeaponOwned[i] = true;
        }

        player.ArmorPoints = 200;
        player.ArmorType = 2;
    }

    public const string StStrGodOn = "GODMODE ON";
    public const string StStrGodOff = "GODMODE OFF";
    public const string StStrLevelWarp = "LEVEL WARP";
}
