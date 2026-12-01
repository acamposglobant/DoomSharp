using DoomSharp.Core;
using DoomSharp.Rendering;
using Serilog;
using Serilog.Events;

namespace DoomSharp.Game;

/// <summary>
/// Port of p_user.c: P_Thrust, P_CalcHeight, P_MovePlayer, P_DeathThink,
/// P_PlayerThink.
/// </summary>
public static class PlayerTic
{
    private static ILogger Log => Serilog.Log.ForContext(typeof(PlayerTic));

    /// <summary>MAXBOB — 16 pixels of bob (p_user.c:47).</summary>
    public const int MaxBob = 0x100000;

    /// <summary>INVERSECOLORMAP — index of the special effects (INVUL inverse) map (p_user.c:40).</summary>
    public const int InverseColormap = 32;

    /// <summary>ANG5 (p_user.c:197).</summary>
    private const uint Ang5 = AngleTables.Ang90 / 18;

    private static bool _onGround;

    /// <summary>P_Thrust (p_user.c:58-68): moves the given origin along a given angle.</summary>
    public static void Thrust(Player player, uint angle, int move)
    {
        angle >>= AngleTables.AngleToFineShift;

        player.Mo!.MomX += FixedPoint.FixedMul(move, AngleTables.FineCosine[angle]);
        player.Mo.MomY += FixedPoint.FixedMul(move, AngleTables.FineSine[angle]);
    }

    /// <summary>P_CalcHeight (p_user.c:76-142): calculate the walking / running height adjustment.</summary>
    public static void CalcHeight(Player player)
    {
        // Regular movement bobbing (needs to be calculated for gun swing
        // even if not on ground).
        player.Bob = FixedPoint.FixedMul(player.Mo!.MomX, player.Mo.MomX)
                     + FixedPoint.FixedMul(player.Mo.MomY, player.Mo.MomY);

        player.Bob >>= 2;

        if (player.Bob > MaxBob)
        {
            player.Bob = MaxBob;
        }

        if ((player.Cheats & PlayerCheats.NoMomentum) != 0 || !_onGround)
        {
            player.ViewZ = player.Mo.Z + Player.ViewHeightConst;

            if (player.ViewZ > player.Mo.CeilingZ - 4 * FixedPoint.FracUnit)
            {
                player.ViewZ = player.Mo.CeilingZ - 4 * FixedPoint.FracUnit;
            }

            player.ViewZ = player.Mo.Z + player.ViewHeight;
            return;
        }

        int angle = (AngleTables.FineAngles / 20 * MapObject.LevelTime) & AngleTables.FineMask;
        int bob = FixedPoint.FixedMul(player.Bob / 2, AngleTables.FineSine[angle]);

        // move viewheight
        if (player.PlayerState == PlayerState.Live)
        {
            player.ViewHeight += player.DeltaViewHeight;

            if (player.ViewHeight > Player.ViewHeightConst)
            {
                player.ViewHeight = Player.ViewHeightConst;
                player.DeltaViewHeight = 0;
            }

            if (player.ViewHeight < Player.ViewHeightConst / 2)
            {
                player.ViewHeight = Player.ViewHeightConst / 2;
                if (player.DeltaViewHeight <= 0)
                {
                    player.DeltaViewHeight = 1;
                }
            }

            if (player.DeltaViewHeight != 0)
            {
                player.DeltaViewHeight += FixedPoint.FracUnit / 4;
                if (player.DeltaViewHeight == 0)
                {
                    player.DeltaViewHeight = 1;
                }
            }
        }

        player.ViewZ = player.Mo.Z + player.ViewHeight + bob;

        if (player.ViewZ > player.Mo.CeilingZ - 4 * FixedPoint.FracUnit)
        {
            player.ViewZ = player.Mo.CeilingZ - 4 * FixedPoint.FracUnit;
        }
    }

    /// <summary>P_MovePlayer (p_user.c:149-172).</summary>
    public static void MovePlayer(Player player)
    {
        var cmd = player.Cmd;

        player.Mo!.Angle += (uint)(cmd.AngleTurn << 16);

        // Do not let the player control movement if not onground.
        _onGround = player.Mo.Z <= player.Mo.FloorZ;

        if (cmd.ForwardMove != 0 && _onGround)
        {
            Thrust(player, player.Mo.Angle, cmd.ForwardMove * 2048);
        }

        if (cmd.SideMove != 0 && _onGround)
        {
            Thrust(player, player.Mo.Angle - AngleTables.Ang90, cmd.SideMove * 2048);
        }

        if ((cmd.ForwardMove != 0 || cmd.SideMove != 0)
            && player.Mo.StateIndex == PlayerStates.Play)
        {
            MapObject.SetMobjState(player.Mo, PlayerStates.PlayRun1);
        }
    }

    /// <summary>
    /// P_DeathThink (p_user.c:181-233): fall on your face when dying,
    /// decrease POV height to floor height, look at the killer.
    /// </summary>
    public static void DeathThink(Player player)
    {
        Log.Verbose("DeathThink()");

        PlayerWeapon.MovePsprites(player);

        // fall to the ground
        if (player.ViewHeight > 6 * FixedPoint.FracUnit)
        {
            player.ViewHeight -= FixedPoint.FracUnit;
        }

        if (player.ViewHeight < 6 * FixedPoint.FracUnit)
        {
            player.ViewHeight = 6 * FixedPoint.FracUnit;
        }

        player.DeltaViewHeight = 0;
        _onGround = player.Mo!.Z <= player.Mo.FloorZ;
        CalcHeight(player);

        if (player.Attacker is not null && player.Attacker != player.Mo)
        {
            uint angle = RendererMath.PointToAngle2(
                player.Mo.X, player.Mo.Y, player.Attacker.X, player.Attacker.Y);

            uint delta = angle - player.Mo.Angle;

            if (delta < Ang5 || delta > unchecked(0u - Ang5))
            {
                // Looking at killer, so fade damage flash down.
                player.Mo.Angle = angle;

                if (player.DamageCount != 0)
                {
                    player.DamageCount--;
                }
            }
            else if (delta < AngleTables.Ang180)
            {
                player.Mo.Angle += Ang5;
            }
            else
            {
                player.Mo.Angle -= Ang5;
            }
        }
        else if (player.DamageCount != 0)
        {
            player.DamageCount--;
        }

        if ((player.Cmd.Buttons & TicCmdButtons.Use) != 0)
        {
            player.PlayerState = PlayerState.Reborn;
        }
    }

    /// <summary>P_PlayerThink (p_user.c:240-386).</summary>
    public static void PlayerThink(Player player)
    {
        if (player.Mo is null)
        {
            return;
        }

        if (Log.IsEnabled(LogEventLevel.Verbose))
        {
            Log.Verbose("PlayerThink(state={State}, buttons={Buttons})", player.PlayerState, player.Cmd.Buttons);
        }

        // fixme: do this in the cheat code
        if ((player.Cheats & PlayerCheats.NoClip) != 0)
        {
            player.Mo.Flags |= MobjFlags.NoClip;
        }
        else
        {
            player.Mo.Flags &= ~MobjFlags.NoClip;
        }

        // chain saw run forward
        var cmd = player.Cmd;
        if ((player.Mo.Flags & MobjFlags.JustAttacked) != 0)
        {
            cmd.AngleTurn = 0;
            cmd.ForwardMove = 0xc800 / 512;
            cmd.SideMove = 0;
            player.Mo.Flags &= ~MobjFlags.JustAttacked;
        }

        if (player.PlayerState == PlayerState.Dead)
        {
            DeathThink(player);
            return;
        }

        // Move around. Reactiontime is used to prevent movement for a
        // bit after a teleport.
        if (player.Mo.ReactionTime != 0)
        {
            player.Mo.ReactionTime--;
        }
        else
        {
            MovePlayer(player);
        }

        CalcHeight(player);

        if (MapObject.Level!.Sectors[player.Mo.SectorIndex].Special != 0)
        {
            LevelSpecials.CallPlayerInSpecialSector(player);
        }

        // Check for weapon change.

        // A special event has no other buttons.
        if ((cmd.Buttons & TicCmdButtons.Special) != 0)
        {
            cmd.Buttons = 0;
        }

        if ((cmd.Buttons & TicCmdButtons.Change) != 0)
        {
            // The actual changing of the weapon is done when the weapon
            // psprite can do it (read: not in the middle of an attack).
            int newWeapon = (cmd.Buttons & TicCmdButtons.WeaponMask) >> TicCmdButtons.WeaponShift;

            if (newWeapon == WeaponTables.Fist
                && player.WeaponOwned[WeaponTables.ChainSaw]
                && !(player.ReadyWeapon == WeaponTables.ChainSaw
                     && player.Powers[WeaponTables.PwStrength] != 0))
            {
                newWeapon = WeaponTables.ChainSaw;
            }

            if (MapObject.Commercial
                && newWeapon == WeaponTables.Shotgun
                && player.WeaponOwned[WeaponTables.SuperShotgun]
                && player.ReadyWeapon != WeaponTables.SuperShotgun)
            {
                newWeapon = WeaponTables.SuperShotgun;
            }

            if (player.WeaponOwned[newWeapon]
                && newWeapon != player.ReadyWeapon)
            {
                // Do not go to plasma or BFG in shareware, even if cheated.
                if ((newWeapon != WeaponTables.Plasma
                     && newWeapon != WeaponTables.Bfg)
                    || !MapObject.Shareware)
                {
                    player.PendingWeapon = newWeapon;
                }
            }
        }

        // check for use
        if ((cmd.Buttons & TicCmdButtons.Use) != 0)
        {
            if (!player.UseDown)
            {
                LineAttack.UseLines(player);
                player.UseDown = true;
            }
        }
        else
        {
            player.UseDown = false;
        }

        // cycle psprites
        PlayerWeapon.MovePsprites(player);

        // Counters, time dependend power ups.

        // Strength counts up to diminish fade.
        if (player.Powers[WeaponTables.PwStrength] != 0)
        {
            player.Powers[WeaponTables.PwStrength]++;
        }

        if (player.Powers[WeaponTables.PwInvulnerability] != 0)
        {
            player.Powers[WeaponTables.PwInvulnerability]--;
        }

        if (player.Powers[WeaponTables.PwInvisibility] != 0)
        {
            if (--player.Powers[WeaponTables.PwInvisibility] == 0)
            {
                player.Mo.Flags &= ~MobjFlags.Shadow;
            }
        }

        if (player.Powers[WeaponTables.PwInfrared] != 0)
        {
            player.Powers[WeaponTables.PwInfrared]--;
        }

        if (player.Powers[WeaponTables.PwIronFeet] != 0)
        {
            player.Powers[WeaponTables.PwIronFeet]--;
        }

        if (player.DamageCount != 0)
        {
            player.DamageCount--;
        }

        if (player.BonusCount != 0)
        {
            player.BonusCount--;
        }

        // Handling colormaps.
        if (player.Powers[WeaponTables.PwInvulnerability] != 0)
        {
            if (player.Powers[WeaponTables.PwInvulnerability] > 4 * 32
                || (player.Powers[WeaponTables.PwInvulnerability] & 8) != 0)
            {
                player.FixedColormap = InverseColormap;
            }
            else
            {
                player.FixedColormap = 0;
            }
        }
        else if (player.Powers[WeaponTables.PwInfrared] != 0)
        {
            if (player.Powers[WeaponTables.PwInfrared] > 4 * 32
                || (player.Powers[WeaponTables.PwInfrared] & 8) != 0)
            {
                // almost full bright
                player.FixedColormap = 1;
            }
            else
            {
                player.FixedColormap = 0;
            }
        }
        else
        {
            player.FixedColormap = 0;
        }
    }

    /// <summary>
    /// R_DrawPSprite's shadow-draw test (r_things.c:713-714): the weapon
    /// is drawn fuzzy while partial invisibility is active (and flickers
    /// during the last 4*32 tics).
    /// </summary>
    public static bool IsWeaponShadowDrawn(Player player)
    {
        int inv = player.Powers[WeaponTables.PwInvisibility];
        return inv > 4 * 32 || (inv & 8) != 0;
    }

    /// <summary>
    /// G_PlayerFinishLevel (g_game.c:776-792): called when a player
    /// completes a level — clears powers/cards and visual effects.
    /// </summary>
    public static void FinishLevel(Player player)
    {
        Array.Clear(player.Powers);
        Array.Clear(player.Cards);
        if (player.Mo is { } mo)
        {
            mo.Flags &= ~(uint)MobjFlags.Shadow;    // cancel invisibility
        }

        player.ExtraLight = 0;                      // cancel gun flashes
        player.FixedColormap = 0;                   // cancel ir goggles
        player.DamageCount = 0;                     // no palette changes
        player.BonusCount = 0;
    }
}
