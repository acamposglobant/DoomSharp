using Serilog;

namespace DoomSharp.Game;

/// <summary>
/// player_t (d_player.h:140-220) — movement, view, weapons/ammo/armor/
/// cards/powers, psprites, counters and the HUD-facing fields.
/// </summary>
public sealed class Player
{
    private static ILogger Log => Serilog.Log.ForContext(typeof(Player));

    public Mobj? Mo;

    /// <summary>playerstate_t (d_player.h:96-104).</summary>
    public PlayerState PlayerState;

    public TicCmd Cmd = new();

    // View info (p_user.c).
    public int ViewZ;               // focal origin above r->z
    public int ViewHeight;          // base height above floor
    public int DeltaViewHeight;     // bob speed or an amount to climb
    public int Bob;                 // bounded/scaled total momentum

    /// <summary>VIEWHEIGHT (p_local.h:34).</summary>
    public const int ViewHeightConst = 41 * 0x10000;

    /// <summary>This is only used between levels; mo->health is used during levels.</summary>
    public int Health;
    public int ArmorPoints;
    /// <summary>Armor type is 0-2.</summary>
    public int ArmorType;

    /// <summary>pw_* indexed. invinc and invis are tic counters.</summary>
    public int[] Powers = new int[WeaponTables.NumPowers];
    /// <summary>it_* indexed key cards.</summary>
    public bool[] Cards = new bool[WeaponTables.NumCards];
    public bool Backpack;

    /// <summary>Frags, kills of other players.</summary>
    public int[] Frags = new int[GameContext.MaxPlayers];

    /// <summary>weaponinfo[] index (wp_*).</summary>
    public int ReadyWeapon;
    /// <summary>Is wp_nochange (-1) if not changing.</summary>
    public int PendingWeapon = WeaponTables.NoChange;
    /// <summary>weaponowned[NUMWEAPONS].</summary>
    public bool[] WeaponOwned = new bool[WeaponTables.NumWeapons];
    /// <summary>ammo[NUMAMMO] (am_* indexed).</summary>
    public int[] Ammo = new int[WeaponTables.NumAmmo];
    public int[] MaxAmmo = new int[WeaponTables.NumAmmo];

    /// <summary>True if button down last tic.</summary>
    public bool AttackDown;
    public bool UseDown;

    /// <summary>Bit flags, for cheats and debug (CF_*).</summary>
    public int Cheats;

    /// <summary>Refired shots are less accurate.</summary>
    public int Refire;

    // For intermission stats.
    public int KillCount;
    public int ItemCount;
    public int SecretCount;

    /// <summary>Hint messages (player->message).</summary>
    public string? Message;

    // For screen flashing (red or bright).
    public int DamageCount;
    public int BonusCount;

    /// <summary>Who did damage (NULL for floors/ceilings).</summary>
    public Mobj? Attacker;

    /// <summary>So gun flashes light up areas.</summary>
    public int ExtraLight;

    /// <summary>Current PLAYPAL, can be set to REDCOLORMAP for pain, etc.</summary>
    public int FixedColormap;

    /// <summary>Player skin colorshift, 0-3 for which color to draw player.</summary>
    public int Colormap;

    /// <summary>Overlay view sprites (gun, etc) — ps_weapon, ps_flash.</summary>
    public PspDef[] Psprites = [new(), new()];

    /// <summary>True if secret level has been done.</summary>
    public bool DidSecret;

    /// <summary>
    /// Index into players[] (the C computes <c>player - players</c> for
    /// frags bookkeeping).
    /// </summary>
    public int Index;

    public bool InGame = true;

    /// <summary>
    /// G_PlayerReborn (g_game.c:800-833): almost everything is cleared
    /// and initialized; frags and the intermission counters survive.
    /// </summary>
    public void Reborn()
    {
        Log.Verbose("Player.Reborn(index={Index})", Index);

        var frags = (int[])Frags.Clone();
        int killCount = KillCount;
        int itemCount = ItemCount;
        int secretCount = SecretCount;
        int index = Index;

        // memset (p, 0, sizeof(*p))
        Mo = null;
        PlayerState = PlayerState.Live;
        Cmd = new TicCmd();
        ViewZ = ViewHeight = DeltaViewHeight = Bob = 0;
        Health = ArmorPoints = ArmorType = 0;
        Array.Clear(Powers);
        Array.Clear(Cards);
        Backpack = false;
        ReadyWeapon = 0;
        PendingWeapon = 0;
        Array.Clear(WeaponOwned);
        Array.Clear(Ammo);
        Array.Clear(MaxAmmo);
        AttackDown = UseDown = false;
        Cheats = 0;
        Refire = 0;
        Message = null;
        DamageCount = BonusCount = 0;
        Attacker = null;
        ExtraLight = 0;
        FixedColormap = 0;
        Colormap = 0;
        Psprites = [new(), new()];
        DidSecret = false;

        Frags = frags;
        KillCount = killCount;
        ItemCount = itemCount;
        SecretCount = secretCount;
        Index = index;

        UseDown = AttackDown = true;    // don't do anything immediately
        PlayerState = PlayerState.Live;
        Health = DamageAndPickups.MaxHealth;
        ReadyWeapon = PendingWeapon = WeaponTables.Pistol;
        WeaponOwned[WeaponTables.Fist] = true;
        WeaponOwned[WeaponTables.Pistol] = true;
        Ammo[WeaponTables.AmClip] = 50;

        for (int i = 0; i < WeaponTables.NumAmmo; i++)
        {
            MaxAmmo[i] = WeaponTables.MaxAmmo[i];
        }
    }
}

/// <summary>
/// pspdef_t (p_pspr.h:68-75): one overlay psprite. A null state (C
/// <c>state_t* NULL</c>) is StateIndex -1.
/// </summary>
public sealed class PspDef
{
    /// <summary>states[] index, -1 = no state (not active).</summary>
    public int StateIndex = -1;
    public int Tics;
    public int Sx;
    public int Sy;
}

/// <summary>playerstate_t (d_player.h:96-104).</summary>
public enum PlayerState
{
    Live,
    Dead,
    Reborn,
}

/// <summary>cheat_t flags (d_player.h:110-120).</summary>
public static class PlayerCheats
{
    /// <summary>CF_NOCLIP — no clipping, walk through barriers.</summary>
    public const int NoClip = 1;

    /// <summary>CF_GODMODE — no damage, no health loss.</summary>
    public const int GodMode = 2;

    /// <summary>CF_NOMOMENTUM — not really a cheat, just a debug aid.</summary>
    public const int NoMomentum = 4;

    /// <summary>CF_WEAPONS — idkfa/idfa: weapons + ammo + armor.</summary>
    public const int Weapons = 8;
}
