using DoomSharp.Core;
using DoomSharp.Platform;
using DoomSharp.Rendering;
using Serilog;
using Serilog.Events;

namespace DoomSharp.Game;

/// <summary>
/// Port of p_inter.c: P_GiveAmmo/Weapon/Body/Armor/Card/Power,
/// P_TouchSpecialThing, P_KillMobj, P_DamageMobj. Pickup messages are the
/// d_englsh.h strings (player->message).
/// </summary>
public static class DamageAndPickups
{
    private static ILogger Log => Serilog.Log.ForContext(typeof(DamageAndPickups));

    /// <summary>MAXHEALTH (doomdef.h).</summary>
    public const int MaxHealth = 100;

    /// <summary>BONUSADD (p_inter.c:52).</summary>
    public const int BonusAdd = 6;

    // SPR_* indices (info.h spritenum_t order; checked against InfoTables.SpriteNames in tests).
    internal const int SprArm1 = 55;
    internal const int SprArm2 = 56;
    internal const int SprBon1 = 60;
    internal const int SprBon2 = 61;
    internal const int SprBkey = 62;
    internal const int SprRkey = 63;
    internal const int SprYkey = 64;
    internal const int SprBsku = 65;
    internal const int SprRsku = 66;
    internal const int SprYsku = 67;
    internal const int SprStim = 68;
    internal const int SprMedi = 69;
    internal const int SprSoul = 70;
    internal const int SprPinv = 71;
    internal const int SprPstr = 72;
    internal const int SprPins = 73;
    internal const int SprMega = 74;
    internal const int SprSuit = 75;
    internal const int SprPmap = 76;
    internal const int SprPvis = 77;
    internal const int SprClip = 78;
    internal const int SprAmmo = 79;
    internal const int SprRock = 80;
    internal const int SprBrok = 81;
    internal const int SprCell = 82;
    internal const int SprCelp = 83;
    internal const int SprShel = 84;
    internal const int SprSbox = 85;
    internal const int SprBpak = 86;
    internal const int SprBfug = 87;
    internal const int SprMgun = 88;
    internal const int SprCsaw = 89;
    internal const int SprLaun = 90;
    internal const int SprPlas = 91;
    internal const int SprShot = 92;
    internal const int SprSgn2 = 93;

    private static bool IsConsolePlayer(Player player) =>
        ReferenceEquals(player, GameContext.Players[GameContext.ConsolePlayer]);

    // ------------------------------------------------------------------
    // P_GiveAmmo (p_inter.c:74-159)
    // ------------------------------------------------------------------

    /// <summary>
    /// Num is the number of clip loads, not the individual count (0 = 1/2
    /// clip). Returns false if the ammo can't be picked up at all.
    /// </summary>
    public static bool GiveAmmo(Player player, int ammo, int num)
    {
        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("GiveAmmo(ammo={Ammo}, num={Num})", ammo, num);
        }

        if (ammo == WeaponTables.AmNoAmmo)
        {
            return false;
        }

        if (ammo < 0 || ammo > WeaponTables.NumAmmo)
        {
            throw new DoomFatalException($"P_GiveAmmo: bad type {ammo}");
        }

        if (player.Ammo[ammo] == player.MaxAmmo[ammo])
        {
            return false;
        }

        if (num != 0)
        {
            num *= WeaponTables.ClipAmmo[ammo];
        }
        else
        {
            num = WeaponTables.ClipAmmo[ammo] / 2;
        }

        if (MapObject.GameSkill == SkillKind.Baby || MapObject.GameSkill == SkillKind.Nightmare)
        {
            // give double ammo in trainer mode, you'll need in nightmare
            num <<= 1;
        }

        int oldAmmo = player.Ammo[ammo];
        player.Ammo[ammo] += num;

        if (player.Ammo[ammo] > player.MaxAmmo[ammo])
        {
            player.Ammo[ammo] = player.MaxAmmo[ammo];
        }

        // If non zero ammo, don't change up weapons, player was lower on purpose.
        if (oldAmmo != 0)
        {
            return true;
        }

        // We were down to zero, so select a new weapon.
        // Preferences are not user selectable.
        switch (ammo)
        {
            case WeaponTables.AmClip:
                if (player.ReadyWeapon == WeaponTables.Fist)
                {
                    player.PendingWeapon = player.WeaponOwned[WeaponTables.ChainGun]
                        ? WeaponTables.ChainGun
                        : WeaponTables.Pistol;
                }
                break;

            case WeaponTables.AmShell:
                if (player.ReadyWeapon == WeaponTables.Fist || player.ReadyWeapon == WeaponTables.Pistol)
                {
                    if (player.WeaponOwned[WeaponTables.Shotgun])
                    {
                        player.PendingWeapon = WeaponTables.Shotgun;
                    }
                }
                break;

            case WeaponTables.AmCell:
                if (player.ReadyWeapon == WeaponTables.Fist || player.ReadyWeapon == WeaponTables.Pistol)
                {
                    if (player.WeaponOwned[WeaponTables.Plasma])
                    {
                        player.PendingWeapon = WeaponTables.Plasma;
                    }
                }
                break;

            case WeaponTables.AmMisl:
                if (player.ReadyWeapon == WeaponTables.Fist)
                {
                    if (player.WeaponOwned[WeaponTables.Missile])
                    {
                        player.PendingWeapon = WeaponTables.Missile;
                    }
                }
                break;
        }

        return true;
    }

    // ------------------------------------------------------------------
    // P_GiveWeapon (p_inter.c:167-224)
    // ------------------------------------------------------------------

    /// <summary>The weapon name may have a MF_DROPPED flag ored in.</summary>
    public static bool GiveWeapon(Player player, int weapon, bool dropped)
    {
        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("GiveWeapon(weapon={Weapon}, dropped={Dropped})", weapon, dropped);
        }

        if (MapObject.NetGame && GameContext.DeathmatchMode != 2 && !dropped)
        {
            // leave placed weapons forever on net games
            if (player.WeaponOwned[weapon])
            {
                return false;
            }

            player.BonusCount += BonusAdd;
            player.WeaponOwned[weapon] = true;

            if (GameContext.DeathmatchMode != 0)
            {
                GiveAmmo(player, WeaponTables.Info[weapon].Ammo, 5);
            }
            else
            {
                GiveAmmo(player, WeaponTables.Info[weapon].Ammo, 2);
            }
            player.PendingWeapon = weapon;

            if (IsConsolePlayer(player))
            {
                GameContext.StartSoundAt(null, SfxId.Wpnup);
            }
            return false;
        }

        bool gaveAmmo;
        if (WeaponTables.Info[weapon].Ammo != WeaponTables.AmNoAmmo)
        {
            // give one clip with a dropped weapon, two clips with a found weapon
            gaveAmmo = GiveAmmo(player, WeaponTables.Info[weapon].Ammo, dropped ? 1 : 2);
        }
        else
        {
            gaveAmmo = false;
        }

        bool gaveWeapon;
        if (player.WeaponOwned[weapon])
        {
            gaveWeapon = false;
        }
        else
        {
            gaveWeapon = true;
            player.WeaponOwned[weapon] = true;
            player.PendingWeapon = weapon;
        }

        return gaveWeapon || gaveAmmo;
    }

    // ------------------------------------------------------------------
    // P_GiveBody (p_inter.c:232-246)
    // ------------------------------------------------------------------

    /// <summary>Returns false if the body isn't needed at all.</summary>
    public static bool GiveBody(Player player, int num)
    {
        if (player.Health >= MaxHealth)
        {
            return false;
        }

        player.Health += num;
        if (player.Health > MaxHealth)
        {
            player.Health = MaxHealth;
        }
        player.Mo!.Health = player.Health;

        return true;
    }

    // ------------------------------------------------------------------
    // P_GiveArmor (p_inter.c:254-269)
    // ------------------------------------------------------------------

    /// <summary>Returns false if the armor is worse than the current armor.</summary>
    public static bool GiveArmor(Player player, int armorType)
    {
        int hits = armorType * 100;
        if (player.ArmorPoints >= hits)
        {
            return false;   // don't pick up
        }

        player.ArmorType = armorType;
        player.ArmorPoints = hits;

        return true;
    }

    // ------------------------------------------------------------------
    // P_GiveCard (p_inter.c:276-287)
    // ------------------------------------------------------------------

    public static void GiveCard(Player player, int card)
    {
        if (player.Cards[card])
        {
            return;
        }

        player.BonusCount = BonusAdd;
        player.Cards[card] = true;
    }

    // ------------------------------------------------------------------
    // P_GivePower (p_inter.c:293-336)
    // ------------------------------------------------------------------

    public static bool GivePower(Player player, int power)
    {
        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("GivePower(power={Power})", power);
        }

        if (power == WeaponTables.PwInvulnerability)
        {
            player.Powers[power] = WeaponTables.InvulnTics;
            return true;
        }

        if (power == WeaponTables.PwInvisibility)
        {
            player.Powers[power] = WeaponTables.InvisTics;
            player.Mo!.Flags |= MobjFlags.Shadow;
            return true;
        }

        if (power == WeaponTables.PwInfrared)
        {
            player.Powers[power] = WeaponTables.InfraTics;
            return true;
        }

        if (power == WeaponTables.PwIronFeet)
        {
            player.Powers[power] = WeaponTables.IronTics;
            return true;
        }

        if (power == WeaponTables.PwStrength)
        {
            GiveBody(player, 100);
            player.Powers[power] = 1;
            return true;
        }

        if (player.Powers[power] != 0)
        {
            return false;   // already got it
        }

        player.Powers[power] = 1;
        return true;
    }

    // ------------------------------------------------------------------
    // P_TouchSpecialThing (p_inter.c:343-661)
    // ------------------------------------------------------------------

    public static void TouchSpecialThing(Mobj special, Mobj toucher)
    {
        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("TouchSpecialThing(sprite={Sprite}, type={Type})", special.Sprite, special.Type);
        }

        int delta = special.Z - toucher.Z;

        if (delta > toucher.Height || delta < -8 * FixedPoint.FracUnit)
        {
            // out of reach
            return;
        }

        int sound = SfxId.Itemup;

        // Only MF_PICKUP things (players) reach this point; the C
        // dereferences toucher->player unconditionally.
        var player = toucher.Player
            ?? throw new DoomFatalException("P_TouchSpecialThing: toucher is not a player");

        // Dead thing touching. Can happen with a sliding player corpse.
        if (toucher.Health <= 0)
        {
            return;
        }

        // Identify by sprite.
        switch (special.Sprite)
        {
            // armor
            case SprArm1:
                if (!GiveArmor(player, 1)) return;
                player.Message = PickupMessages.GotArmor;
                break;

            case SprArm2:
                if (!GiveArmor(player, 2)) return;
                player.Message = PickupMessages.GotMega;
                break;

            // bonus items
            case SprBon1:
                player.Health++;            // can go over 100%
                if (player.Health > 200) player.Health = 200;
                player.Mo!.Health = player.Health;
                player.Message = PickupMessages.GotHthBonus;
                break;

            case SprBon2:
                player.ArmorPoints++;       // can go over 100%
                if (player.ArmorPoints > 200) player.ArmorPoints = 200;
                if (player.ArmorType == 0) player.ArmorType = 1;
                player.Message = PickupMessages.GotArmBonus;
                break;

            case SprSoul:
                player.Health += 100;
                if (player.Health > 200) player.Health = 200;
                player.Mo!.Health = player.Health;
                player.Message = PickupMessages.GotSuper;
                sound = SfxId.Getpow;
                break;

            case SprMega:
                if (!MapObject.Commercial) return;
                player.Health = 200;
                player.Mo!.Health = player.Health;
                GiveArmor(player, 2);
                player.Message = PickupMessages.GotMSphere;
                sound = SfxId.Getpow;
                break;

            // cards — leave cards for everyone
            case SprBkey:
                if (!player.Cards[WeaponTables.ItBlueCard]) player.Message = PickupMessages.GotBlueCard;
                GiveCard(player, WeaponTables.ItBlueCard);
                if (!MapObject.NetGame) break;
                return;

            case SprYkey:
                if (!player.Cards[WeaponTables.ItYellowCard]) player.Message = PickupMessages.GotYelwCard;
                GiveCard(player, WeaponTables.ItYellowCard);
                if (!MapObject.NetGame) break;
                return;

            case SprRkey:
                if (!player.Cards[WeaponTables.ItRedCard]) player.Message = PickupMessages.GotRedCard;
                GiveCard(player, WeaponTables.ItRedCard);
                if (!MapObject.NetGame) break;
                return;

            case SprBsku:
                if (!player.Cards[WeaponTables.ItBlueSkull]) player.Message = PickupMessages.GotBlueSkul;
                GiveCard(player, WeaponTables.ItBlueSkull);
                if (!MapObject.NetGame) break;
                return;

            case SprYsku:
                if (!player.Cards[WeaponTables.ItYellowSkull]) player.Message = PickupMessages.GotYelwSkul;
                GiveCard(player, WeaponTables.ItYellowSkull);
                if (!MapObject.NetGame) break;
                return;

            case SprRsku:
                if (!player.Cards[WeaponTables.ItRedSkull]) player.Message = PickupMessages.GotRedSkull;
                GiveCard(player, WeaponTables.ItRedSkull);
                if (!MapObject.NetGame) break;
                return;

            // medikits, heals
            case SprStim:
                if (!GiveBody(player, 10)) return;
                player.Message = PickupMessages.GotStim;
                break;

            case SprMedi:
                if (!GiveBody(player, 25)) return;
                player.Message = player.Health < 25 ? PickupMessages.GotMediNeed : PickupMessages.GotMedikit;
                break;

            // power ups
            case SprPinv:
                if (!GivePower(player, WeaponTables.PwInvulnerability)) return;
                player.Message = PickupMessages.GotInvul;
                sound = SfxId.Getpow;
                break;

            case SprPstr:
                if (!GivePower(player, WeaponTables.PwStrength)) return;
                player.Message = PickupMessages.GotBerserk;
                if (player.ReadyWeapon != WeaponTables.Fist)
                {
                    player.PendingWeapon = WeaponTables.Fist;
                }
                sound = SfxId.Getpow;
                break;

            case SprPins:
                if (!GivePower(player, WeaponTables.PwInvisibility)) return;
                player.Message = PickupMessages.GotInvis;
                sound = SfxId.Getpow;
                break;

            case SprSuit:
                if (!GivePower(player, WeaponTables.PwIronFeet)) return;
                player.Message = PickupMessages.GotSuit;
                sound = SfxId.Getpow;
                break;

            case SprPmap:
                if (!GivePower(player, WeaponTables.PwAllMap)) return;
                player.Message = PickupMessages.GotMap;
                sound = SfxId.Getpow;
                break;

            case SprPvis:
                if (!GivePower(player, WeaponTables.PwInfrared)) return;
                player.Message = PickupMessages.GotVisor;
                sound = SfxId.Getpow;
                break;

            // ammo
            case SprClip:
                if ((special.Flags & MobjFlags.Dropped) != 0)
                {
                    if (!GiveAmmo(player, WeaponTables.AmClip, 0)) return;
                }
                else
                {
                    if (!GiveAmmo(player, WeaponTables.AmClip, 1)) return;
                }
                player.Message = PickupMessages.GotClip;
                break;

            case SprAmmo:
                if (!GiveAmmo(player, WeaponTables.AmClip, 5)) return;
                player.Message = PickupMessages.GotClipBox;
                break;

            case SprRock:
                if (!GiveAmmo(player, WeaponTables.AmMisl, 1)) return;
                player.Message = PickupMessages.GotRocket;
                break;

            case SprBrok:
                if (!GiveAmmo(player, WeaponTables.AmMisl, 5)) return;
                player.Message = PickupMessages.GotRockBox;
                break;

            case SprCell:
                if (!GiveAmmo(player, WeaponTables.AmCell, 1)) return;
                player.Message = PickupMessages.GotCell;
                break;

            case SprCelp:
                if (!GiveAmmo(player, WeaponTables.AmCell, 5)) return;
                player.Message = PickupMessages.GotCellBox;
                break;

            case SprShel:
                if (!GiveAmmo(player, WeaponTables.AmShell, 1)) return;
                player.Message = PickupMessages.GotShells;
                break;

            case SprSbox:
                if (!GiveAmmo(player, WeaponTables.AmShell, 5)) return;
                player.Message = PickupMessages.GotShellBox;
                break;

            case SprBpak:
                if (!player.Backpack)
                {
                    for (int i = 0; i < WeaponTables.NumAmmo; i++)
                    {
                        player.MaxAmmo[i] *= 2;
                    }
                    player.Backpack = true;
                }
                for (int i = 0; i < WeaponTables.NumAmmo; i++)
                {
                    GiveAmmo(player, i, 1);
                }
                player.Message = PickupMessages.GotBackpack;
                break;

            // weapons
            case SprBfug:
                if (!GiveWeapon(player, WeaponTables.Bfg, false)) return;
                player.Message = PickupMessages.GotBfg9000;
                sound = SfxId.Wpnup;
                break;

            case SprMgun:
                if (!GiveWeapon(player, WeaponTables.ChainGun, (special.Flags & MobjFlags.Dropped) != 0)) return;
                player.Message = PickupMessages.GotChaingun;
                sound = SfxId.Wpnup;
                break;

            case SprCsaw:
                if (!GiveWeapon(player, WeaponTables.ChainSaw, false)) return;
                player.Message = PickupMessages.GotChainsaw;
                sound = SfxId.Wpnup;
                break;

            case SprLaun:
                if (!GiveWeapon(player, WeaponTables.Missile, false)) return;
                player.Message = PickupMessages.GotLauncher;
                sound = SfxId.Wpnup;
                break;

            case SprPlas:
                if (!GiveWeapon(player, WeaponTables.Plasma, false)) return;
                player.Message = PickupMessages.GotPlasma;
                sound = SfxId.Wpnup;
                break;

            case SprShot:
                if (!GiveWeapon(player, WeaponTables.Shotgun, (special.Flags & MobjFlags.Dropped) != 0)) return;
                player.Message = PickupMessages.GotShotgun;
                sound = SfxId.Wpnup;
                break;

            case SprSgn2:
                if (!GiveWeapon(player, WeaponTables.SuperShotgun, (special.Flags & MobjFlags.Dropped) != 0)) return;
                player.Message = PickupMessages.GotShotgun2;
                sound = SfxId.Wpnup;
                break;

            default:
                throw new DoomFatalException("P_SpecialThing: Unknown gettable thing");
        }

        if ((special.Flags & MobjFlags.CountItem) != 0)
        {
            player.ItemCount++;
        }
        MapObject.RemoveMobj(special);
        player.BonusCount += BonusAdd;
        if (IsConsolePlayer(player))
        {
            GameContext.StartSoundAt(null, sound);
        }
    }

    // ------------------------------------------------------------------
    // P_KillMobj (p_inter.c:667-760)
    // ------------------------------------------------------------------

    public static void KillMobj(Mobj? source, Mobj target)
    {
        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("KillMobj(source={Source}, target={Target})", source?.Type, target.Type);
        }

        target.Flags &= ~(MobjFlags.Shootable | MobjFlags.Float | MobjFlags.SkullFly);

        if (target.Type != MobjType.Skull)
        {
            target.Flags &= ~MobjFlags.NoGravity;
        }

        target.Flags |= MobjFlags.Corpse | MobjFlags.DropOff;
        target.Height >>= 2;

        if (source is not null && source.Player is not null)
        {
            // count for intermission
            if ((target.Flags & MobjFlags.CountKill) != 0)
            {
                source.Player.KillCount++;
            }

            if (target.Player is not null)
            {
                source.Player.Frags[target.Player.Index]++;
            }
        }
        else if (!MapObject.NetGame && (target.Flags & MobjFlags.CountKill) != 0)
        {
            // count all monster deaths, even those caused by other monsters
            if (MapObject.Players[0] is { } p0)
            {
                p0.KillCount++;
            }
        }

        if (target.Player is not null)
        {
            // count environment kills against you
            if (source is null)
            {
                target.Player.Frags[target.Player.Index]++;
            }

            target.Flags &= ~MobjFlags.Solid;
            target.Player.PlayerState = PlayerState.Dead;
            PlayerWeapon.DropWeapon(target.Player);

            // AM_Stop() for the console player (automap) is out of scope
            // for the gameplay slice (the automap is not ported yet).
        }

        if (target.Health < -target.Info.SpawnHealth && target.Info.XDeathState != 0)
        {
            MapObject.SetMobjState(target, target.Info.XDeathState);
        }
        else
        {
            MapObject.SetMobjState(target, target.Info.DeathState);
        }
        target.Tics -= MapObject.PRandom() & 3;

        if (target.Tics < 1)
        {
            target.Tics = 1;
        }

        // Drop stuff. This determines the kind of object spawned
        // during the death frame of a thing.
        int item;
        switch (target.Type)
        {
            case MobjType.WolfSS:
            case MobjType.Posessed:
                item = MobjType.Clip;
                break;

            case MobjType.ShotGuy:
                item = MobjType.Shotgun;
                break;

            case MobjType.ChainGuy:
                item = MobjType.Chaingun;
                break;

            default:
                return;
        }

        var mo = MapObject.SpawnMobj(target.X, target.Y, MapObject.OnFloorZ, item);
        mo.Flags |= MobjFlags.Dropped;  // special versions of items
    }

    // ------------------------------------------------------------------
    // P_DamageMobj (p_inter.c:775-918)
    // ------------------------------------------------------------------

    /// <summary>
    /// Damages both enemies and players. "inflictor" is the thing that
    /// caused the damage (creature or missile, can be NULL for slime,
    /// etc). "source" is the thing to target after taking damage
    /// (creature or NULL). Source and inflictor are the same for melee
    /// attacks. Source can be NULL for slime, barrel explosions and other
    /// environmental stuff.
    /// </summary>
    public static void DamageMobj(Mobj target, Mobj? inflictor, Mobj? source, int damage)
    {
        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("DamageMobj(target={Target}, inflictor={Inflictor}, source={Source}, damage={Damage})",
                target.Type, inflictor?.Type, source?.Type, damage);
        }

        if ((target.Flags & MobjFlags.Shootable) == 0)
        {
            return;     // shouldn't happen...
        }

        if (target.Health <= 0)
        {
            return;
        }

        if ((target.Flags & MobjFlags.SkullFly) != 0)
        {
            target.MomX = target.MomY = target.MomZ = 0;
        }

        var player = target.Player;
        if (player is not null && MapObject.GameSkill == SkillKind.Baby)
        {
            damage >>= 1;   // take half damage in trainer mode
        }

        // Some close combat weapons should not inflict thrust and push
        // the victim out of reach, thus kick away unless using the chainsaw.
        if (inflictor is not null
            && (target.Flags & MobjFlags.NoClip) == 0
            && (source is null
                || source.Player is null
                || source.Player.ReadyWeapon != WeaponTables.ChainSaw))
        {
            uint ang = RendererMath.PointToAngle2(inflictor.X, inflictor.Y, target.X, target.Y);

            int thrust = damage * (FixedPoint.FracUnit >> 3) * 100 / target.Info.Mass;

            // make fall forwards sometimes
            if (damage < 40
                && damage > target.Health
                && target.Z - inflictor.Z > 64 * FixedPoint.FracUnit
                && (MapObject.PRandom() & 1) != 0)
            {
                ang += AngleTables.Ang180;
                thrust *= 4;
            }

            ang >>= AngleTables.AngleToFineShift;
            target.MomX += FixedPoint.FixedMul(thrust, AngleTables.FineCosine[ang]);
            target.MomY += FixedPoint.FixedMul(thrust, AngleTables.FineSine[ang]);
        }

        // player specific
        if (player is not null)
        {
            // end of game hell hack
            if (MapObject.Level!.Sectors[target.SectorIndex].Special == 11
                && damage >= target.Health)
            {
                damage = target.Health - 1;
            }

            // Below certain threshold, ignore damage in GOD mode, or with INVUL power.
            if (damage < 1000
                && ((player.Cheats & PlayerCheats.GodMode) != 0
                    || player.Powers[WeaponTables.PwInvulnerability] != 0))
            {
                return;
            }

            if (player.ArmorType != 0)
            {
                int saved = player.ArmorType == 1 ? damage / 3 : damage / 2;

                if (player.ArmorPoints <= saved)
                {
                    // armor is used up
                    saved = player.ArmorPoints;
                    player.ArmorType = 0;
                }
                player.ArmorPoints -= saved;
                damage -= saved;
            }
            player.Health -= damage;    // mirror mobj health here for Dave
            if (player.Health < 0)
            {
                player.Health = 0;
            }

            player.Attacker = source;
            player.DamageCount += damage;   // add damage after armor / invuln

            if (player.DamageCount > 100)
            {
                player.DamageCount = 100;   // teleport stomp does 10k points...
            }

            // I_Tactile(40, 10, 40 + temp*2) is a no-op on the Linux build.
        }

        // do the damage
        target.Health -= damage;
        if (target.Health <= 0)
        {
            KillMobj(source, target);
            return;
        }

        if (MapObject.PRandom() < target.Info.PainChance
            && (target.Flags & MobjFlags.SkullFly) == 0)
        {
            target.Flags |= MobjFlags.JustHit;  // fight back!

            MapObject.SetMobjState(target, target.Info.PainState);
        }

        target.ReactionTime = 0;    // we're awake now...

        if ((target.Threshold == 0 || target.Type == MobjType.Vile)
            && source is not null && source != target
            && source.Type != MobjType.Vile)
        {
            // if not intent on another player, chase after this one
            target.Target = source;
            target.Threshold = EnemyAI.BaseThreshold;
            if (target.StateIndex == target.Info.SpawnState
                && target.Info.SeeState != PlayerStates.Null)
            {
                MapObject.SetMobjState(target, target.Info.SeeState);
            }
        }
    }
}

/// <summary>Pickup hint messages (d_englsh.h:80-120).</summary>
public static class PickupMessages
{
    public const string GotArmor = "Picked up the armor.";
    public const string GotMega = "Picked up the MegaArmor!";
    public const string GotHthBonus = "Picked up a health bonus.";
    public const string GotArmBonus = "Picked up an armor bonus.";
    public const string GotStim = "Picked up a stimpack.";
    public const string GotMediNeed = "Picked up a medikit that you REALLY need!";
    public const string GotMedikit = "Picked up a medikit.";
    public const string GotSuper = "Supercharge!";

    public const string GotBlueCard = "Picked up a blue keycard.";
    public const string GotYelwCard = "Picked up a yellow keycard.";
    public const string GotRedCard = "Picked up a red keycard.";
    public const string GotBlueSkul = "Picked up a blue skull key.";
    public const string GotYelwSkul = "Picked up a yellow skull key.";
    public const string GotRedSkull = "Picked up a red skull key.";

    public const string GotInvul = "Invulnerability!";
    public const string GotBerserk = "Berserk!";
    public const string GotInvis = "Partial Invisibility";
    public const string GotSuit = "Radiation Shielding Suit";
    public const string GotMap = "Computer Area Map";
    public const string GotVisor = "Light Amplification Visor";
    public const string GotMSphere = "MegaSphere!";

    public const string GotClip = "Picked up a clip.";
    public const string GotClipBox = "Picked up a box of bullets.";
    public const string GotRocket = "Picked up a rocket.";
    public const string GotRockBox = "Picked up a box of rockets.";
    public const string GotCell = "Picked up an energy cell.";
    public const string GotCellBox = "Picked up an energy cell pack.";
    public const string GotShells = "Picked up 4 shotgun shells.";
    public const string GotShellBox = "Picked up a box of shotgun shells.";
    public const string GotBackpack = "Picked up a backpack full of ammo!";

    public const string GotBfg9000 = "You got the BFG9000!  Oh, yes.";
    public const string GotChaingun = "You got the chaingun!";
    public const string GotChainsaw = "A chainsaw!  Find some meat!";
    public const string GotLauncher = "You got the rocket launcher!";
    public const string GotPlasma = "You got the plasma gun!";
    public const string GotShotgun = "You got the shotgun!";
    public const string GotShotgun2 = "You got the super shotgun!";
}
