using Serilog;

namespace DoomSharp.Game;

/// <summary>
/// d_items.c <c>weaponinfo[]</c> plus the wp_*/am_*/pw_*/it_* enums and
/// power durations (doomdef.h:180-236) and <c>maxammo[]</c>/<c>clipammo[]</c>
/// (p_inter.c:59-61). State numbers are the info.h <c>statenum_t</c>
/// values (S_NULL = 0), verified against the generated InfoTables.
/// </summary>
public static class WeaponTables
{
    private static ILogger Log => Serilog.Log.ForContext(typeof(WeaponTables));

    // weapontype_t (doomdef.h:182-196)
    public const int Fist = 0;
    public const int Pistol = 1;
    public const int Shotgun = 2;
    public const int ChainGun = 3;
    public const int Missile = 4;
    public const int Plasma = 5;
    public const int Bfg = 6;
    public const int ChainSaw = 7;
    public const int SuperShotgun = 8;
    public const int NumWeapons = 9;

    /// <summary>wp_nochange — no pending weapon change.</summary>
    public const int NoChange = -1;

    // ammotype_t (doomdef.h:200-208); am_noammo = NUMAMMO (unlimited)
    public const int AmClip = 0;
    public const int AmShell = 1;
    public const int AmCell = 2;
    public const int AmMisl = 3;
    public const int NumAmmo = 4;
    public const int AmNoAmmo = 4;

    // powertype_t (doomdef.h:212-222)
    public const int PwInvulnerability = 0;
    public const int PwStrength = 1;
    public const int PwInvisibility = 2;
    public const int PwIronFeet = 3;
    public const int PwAllMap = 4;
    public const int PwInfrared = 5;
    public const int NumPowers = 6;

    // card_t (doomdef.h:162-173)
    public const int ItBlueCard = 0;
    public const int ItYellowCard = 1;
    public const int ItRedCard = 2;
    public const int ItBlueSkull = 3;
    public const int ItYellowSkull = 4;
    public const int ItRedSkull = 5;
    public const int NumCards = 6;

    // powerduration_t (doomdef.h:231-236), TICRATE = 35
    public const int InvulnTics = 30 * 35;
    public const int InvisTics = 60 * 35;
    public const int InfraTics = 120 * 35;
    public const int IronTics = 60 * 35;

    /// <summary>maxammo[NUMAMMO] (p_inter.c:60).</summary>
    public static readonly int[] MaxAmmo = [200, 50, 300, 50];

    /// <summary>clipammo[NUMAMMO] (p_inter.c:61).</summary>
    public static readonly int[] ClipAmmo = [10, 4, 20, 1];

    /// <summary>weaponinfo_t (d_items.h:41-52).</summary>
    public sealed record WeaponInfo(int Ammo, int UpState, int DownState, int ReadyState, int AttackState, int FlashState);

    /// <summary>
    /// weaponinfo[NUMWEAPONS] (d_items.c:47-130). Order and S_* values
    /// follow the C table exactly: fist, pistol, shotgun, chaingun,
    /// missile launcher, plasma rifle, BFG 9000, chainsaw, super shotgun.
    /// </summary>
    public static readonly WeaponInfo[] Info =
    [
        new(AmNoAmmo, PlayerStates.PunchUp,   PlayerStates.PunchDown,   PlayerStates.Punch,   PlayerStates.Punch1,   PlayerStates.Null),          // fist
        new(AmClip,   PlayerStates.PistolUp,  PlayerStates.PistolDown,  PlayerStates.Pistol,  PlayerStates.Pistol1,  PlayerStates.PistolFlash),   // pistol
        new(AmShell,  PlayerStates.SgunUp,    PlayerStates.SgunDown,    PlayerStates.Sgun,    PlayerStates.Sgun1,    PlayerStates.SgunFlash1),    // shotgun
        new(AmClip,   PlayerStates.ChainUp,   PlayerStates.ChainDown,   PlayerStates.Chain,   PlayerStates.Chain1,   PlayerStates.ChainFlash1),   // chaingun
        new(AmMisl,   PlayerStates.MissileUp, PlayerStates.MissileDown, PlayerStates.Missile, PlayerStates.Missile1, PlayerStates.MissileFlash1), // missile launcher
        new(AmCell,   PlayerStates.PlasmaUp,  PlayerStates.PlasmaDown,  PlayerStates.Plasma,  PlayerStates.Plasma1,  PlayerStates.PlasmaFlash1),  // plasma rifle
        new(AmCell,   PlayerStates.BfgUp,     PlayerStates.BfgDown,     PlayerStates.Bfg,     PlayerStates.Bfg1,     PlayerStates.BfgFlash1),     // bfg 9000
        new(AmNoAmmo, PlayerStates.SawUp,     PlayerStates.SawDown,     PlayerStates.Saw,     PlayerStates.Saw1,     PlayerStates.Null),          // chainsaw
        new(AmShell,  PlayerStates.DsgunUp,   PlayerStates.DsgunDown,   PlayerStates.Dsgun,   PlayerStates.Dsgun1,   PlayerStates.DsgunFlash1),   // super shotgun
    ];

    /// <summary>weaponinfo[weapon] with the C's unchecked index made explicit.</summary>
    public static WeaponInfo For(int weapon)
    {
        Log.Verbose("WeaponTables.For({Weapon})", weapon);
        return Info[weapon];
    }
}

/// <summary>
/// statenum_t values (info.h) used by the weapon, player and combat
/// code. Indices verified against the info.h enum order (S_NULL = 0).
/// </summary>
public static class PlayerStates
{
    public const int Null = 0;
    public const int LightDone = 1;

    // demon (S_SARG_RUN1..S_SARG_PAIN2, info.h:653-665) — the nightmare
    // speedup range in G_InitNew (g_game.c:1423).
    public const int SargRun1 = 476;
    public const int SargPain2 = 488;

    // fist
    public const int Punch = 2;
    public const int PunchDown = 3;
    public const int PunchUp = 4;
    public const int Punch1 = 5;

    // pistol
    public const int Pistol = 10;
    public const int PistolDown = 11;
    public const int PistolUp = 12;
    public const int Pistol1 = 13;
    public const int PistolFlash = 17;

    // shotgun
    public const int Sgun = 18;
    public const int SgunDown = 19;
    public const int SgunUp = 20;
    public const int Sgun1 = 21;
    public const int SgunFlash1 = 30;

    // super shotgun
    public const int Dsgun = 32;
    public const int DsgunDown = 33;
    public const int DsgunUp = 34;
    public const int Dsgun1 = 35;
    public const int DsgunFlash1 = 47;

    // chaingun
    public const int Chain = 49;
    public const int ChainDown = 50;
    public const int ChainUp = 51;
    public const int Chain1 = 52;
    public const int ChainFlash1 = 55;

    // missile launcher
    public const int Missile = 57;
    public const int MissileDown = 58;
    public const int MissileUp = 59;
    public const int Missile1 = 60;
    public const int MissileFlash1 = 63;

    // chainsaw
    public const int Saw = 67;
    public const int SawDown = 69;
    public const int SawUp = 70;
    public const int Saw1 = 71;

    // plasma rifle
    public const int Plasma = 74;
    public const int PlasmaDown = 75;
    public const int PlasmaUp = 76;
    public const int Plasma1 = 77;
    public const int PlasmaFlash1 = 79;

    // bfg 9000
    public const int Bfg = 81;
    public const int BfgDown = 82;
    public const int BfgUp = 83;
    public const int Bfg1 = 84;
    public const int BfgFlash1 = 88;

    // blood / puff
    public const int Blood1 = 90;
    public const int Blood2 = 91;
    public const int Blood3 = 92;
    public const int Puff1 = 93;
    public const int Puff3 = 95;

    // player mobj
    public const int Play = 149;
    public const int PlayRun1 = 150;
    public const int PlayRun4 = 153;
    public const int PlayAtk1 = 154;
    public const int PlayAtk2 = 155;
    public const int PlayPain = 156;
    public const int PlayDie1 = 158;
    public const int PlayXDie1 = 165;

    // monsters / boss brain
    public const int VileHeal1 = 266;
    public const int BrainExplode1 = 799;
    public const int Gibs = 895;
}
