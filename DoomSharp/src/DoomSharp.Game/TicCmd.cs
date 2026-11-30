namespace DoomSharp.Game;

/// <summary>
/// The data sampled per tick (single player) and transmitted to other peers
/// (multiplayer) — d_ticcmd.h:36-44.
/// </summary>
public sealed class TicCmd
{
    /// <summary>*2048 for move.</summary>
    public sbyte ForwardMove;

    /// <summary>*2048 for move.</summary>
    public sbyte SideMove;

    /// <summary>&lt;&lt;16 for angle delta.</summary>
    public short AngleTurn;

    /// <summary>Checks for net game.</summary>
    public short Consistancy;

    public byte ChatChar;

    public byte Buttons;
}

/// <summary>
/// buttoncode_t (d_event.h:72-99).
/// </summary>
public static class TicCmdButtons
{
    /// <summary>BT_ATTACK — press "Fire".</summary>
    public const byte Attack = 1;

    /// <summary>BT_USE — use button, to open doors, activate switches.</summary>
    public const byte Use = 2;

    /// <summary>BT_SPECIAL — flag: game events, not really buttons.</summary>
    public const byte Special = 128;
    public const byte SpecialMask = 3;

    /// <summary>BT_CHANGE — flag, weapon change pending; if true, the next 3 bits hold the weapon number.</summary>
    public const byte Change = 4;

    /// <summary>BT_WEAPONMASK — the 3-bit weapon mask and shift.</summary>
    public const byte WeaponMask = 8 + 16 + 32;
    public const int WeaponShift = 3;

    /// <summary>BTS_PAUSE / BTS_SAVEGAME — special events.</summary>
    public const byte BtsPause = 1;
    public const byte BtsSaveGame = 2;
    public const byte BtsSaveMask = 4 + 8 + 16;
    public const int BtsSaveShift = 2;
}
