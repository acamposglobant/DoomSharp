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
//      Interactive smoke test: loads doom1.wad (shareware), sets up E1M1
//      with the DOOM-021 gameplay simulation (things, monsters, weapons,
//      combat), renders it with the DOOM-030 software renderer and
//      presents the 320x200 indexed framebuffer through the PLAYPAL/gamma
//      RGBA converter. Input follows G_BuildTiccmd (g_game.c:240-350):
//      arrows/WASD move and turn, RShift runs, RCtrl or the left mouse
//      button fires (BT_ATTACK), SPACE uses (BT_USE), 1-7 change weapon
//      (BT_CHANGE), ESC quits.
//
//-----------------------------------------------------------------------------

using DoomSharp.App;
using DoomSharp.Core;
using DoomSharp.Data;
using DoomSharp.Game;
using DoomSharp.Platform;
using DoomSharp.Rendering;
using Serilog;

// ADR-004: Information+ on console; Verbose traces stay available via
// the minimum level for diagnostics.
Log.Logger = new LoggerConfiguration()
    .MinimumLevel.Verbose()
    .WriteTo.Console(restrictedToMinimumLevel: Serilog.Events.LogEventLevel.Information)
    .CreateLogger();

// ---- argument parsing -----------------------------------------------------
var iwadPath = Environment.GetEnvironmentVariable("DOOMWADDIR") is { } dir
    ? Path.Combine(dir, "doom1.wad")
    : "doom1.wad";
var scale = 2;

var cliArgs = args.ToList();
for (var i = 0; i < cliArgs.Count; i++)
{
    if (cliArgs[i] is "-iwad" or "--iwad" && i + 1 < cliArgs.Count)
    {
        iwadPath = cliArgs[i + 1];
        i++;
    }
    else if (cliArgs[i] is "-scale" && i + 1 < cliArgs.Count)
    {
        scale = int.Parse(cliArgs[i + 1]);
        i++;
    }
}

if (!File.Exists(iwadPath))
{
    Console.Error.WriteLine($"IWAD not found: {iwadPath}");
    Console.Error.WriteLine("Usage: dotnet run --project src/DoomSharp.App -- -iwad <path-to-doom1.wad> [-scale 1..4]");
    Console.Error.WriteLine("       (or set DOOMWADDIR to the directory containing doom1.wad)");
    return 1;
}

// ---- WAD + level load (DOOM-020 loaders) ----------------------------------
using var zone = new ZoneMemory();
using var wad = new WadDirectory();
wad.AddFile(iwadPath);
Log.Information("Loaded {Path} ({Lumps} lumps)", iwadPath, wad.NumLumps);

var textures = new TextureManager();
textures.InitTextures(wad, zone);
textures.InitFlats(wad, zone);
textures.InitSpriteLumps(wad, zone);
textures.InitColormaps(wad, zone);

var mapLump = wad.GetNumForName("E1M1");
var level = MapLoaders.LoadLevel(wad, mapLump, zone);
Log.Information("Loaded E1M1: {Sectors} sectors, {Lines} lines, {Segs} segs",
    level.Sectors.Length, level.Lines.Length, level.Segs.Length);

// ---- renderer setup (DOOM-030) --------------------------------------------
Video.Init();
var view = new ViewSetup(textures);
view.Colormaps = textures.Colormaps;
ViewSetup.ColormapsGlobal = view.Colormaps;
view.SetViewSize(11, 0);            // full-screen 320x200 view
view.ExecuteSetViewSize();

SpriteDefs.InitSprites(view, wad, InfoTables.SpriteNames);
SkyRenderer.InitSkyMap();

var scene = new SceneRenderer(wad, level, textures, view);

// ---- platform host (DOOM-040a) --------------------------------------------
using var host = new SilkWindowHost(scale);
host.Initialize();

var playpal = wad.CacheLumpName("PLAYPAL");
var palette = PaletteConverter.GetPalette(playpal, 0);
var rgba = new byte[PaletteConverter.ScreenWidth * PaletteConverter.ScreenHeight * 4];
var queue = new EventQueue();

// ---- audio (DOOM-040b) ------------------------------------------------------
// Live OpenAL output when a device exists; headless fallback otherwise.
IAudioOutput audioOutput = OpenAlAudioOutput.TryCreate();
if (!audioOutput.IsLive)
{
    audioOutput.Dispose();
    audioOutput = new HeadlessAudioOutput();
}

var mixer = new SoundMixer();
var random = new DoomRandom();
var soundManager = new SoundManager(
    mixer,
    pointToAngle2: RendererMath.PointToAngle2,
    fineSine: fineIndex => AngleTables.FineSine[fineIndex],
    random: () => random.MRandom(),
    lookupMusicLump: name => wad.CheckNumForName(name),
    numChannels: SoundManager.DefaultNumChannels,
    gameMap: 1);
soundManager.Init(sfxVolume: 15, musicVolume: 15);

// Pre-cache all SFX data (I_InitSound, i_sound.c:799-813): load each DS*
// lump, parse the DMX header, pad, and share linked sounds' data.
for (int i = 1; i < SfxId.NumSfx; i++)
{
    var sfx = SoundTables.Sfx[i];
    if (sfx.Link is not null)
    {
        continue; // resolved after the loop, like the C's second pass
    }
    var lumpName = "ds" + sfx.Name;
    var lumpNum = wad.CheckNumForName(lumpName);
    if (lumpNum < 0)
    {
        lumpNum = wad.GetNumForName("dspistol"); // missing-lump fallback
    }
    var dmx = DmxSound.Parse(wad.CacheLumpNum(lumpNum));
    sfx.Data = dmx.Samples;
    sfx.Length = dmx.Samples.Length;
}

// Resolve aliases after loading (i_sound.c:807-812).
for (int i = 1; i < SfxId.NumSfx; i++)
{
    var sfx = SoundTables.Sfx[i];
    if (sfx.Link is { } link && sfx.Data is null)
    {
        sfx.Data = link.Data;
        sfx.Length = link.Length;
    }
}

var mixBuffer = new short[SoundMixer.BufferSize];
var listener = new SoundOrigin(0, 0, 0u);
soundManager.Listener = listener;

// The gameplay layer plays through S_StartSound (DOOM-021b).
GameContext.Sound = soundManager;

// ---- game simulation (DOOM-021a/b) ----------------------------------------
// G_InitNew / P_SetupLevel-era init: game-mode globals, the player slot
// (PST_REBORN so P_SpawnPlayer runs G_PlayerReborn), game-side level
// state, then spawn all map things (P_SpawnMapThing) including the player
// (P_SpawnPlayer wires the mobj and sets up the gun psprite).
if (level.Things.Length == 0)
{
    Console.Error.WriteLine("No things found in E1M1");
    return 1;
}

GameContext.ResetForNewGame();
GameContext.GameMode = GameMode.Shareware;
GameContext.GameEpisode = 1;
GameContext.GameMap = 1;
MapObject.GameSkill = SkillKind.Medium;
MapObject.PRandom = () => random.PRandom();
MapObject.LevelTime = 0;

var player = new Player { Index = 0, PlayerState = PlayerState.Reborn };
GameContext.Players[0] = player;
GameContext.PlayerInGame[0] = true;

GameLevel.Init(level);

// Resolve skyflatnum the way R_InitSkyMap does (r_sky.c:62-66).
MapObject.SkyFlatNum = textures.FlatNumForName(wad, "F_SKY1");

Thinker.InitThinkers(ref MapObject.ThinkerCap);
foreach (var thing in level.Things)
{
    MapObject.SpawnMapThing(thing);
}

// ---- DOOM-022: line & sector specials --------------------------------------
// P_InitPicAnims (p_spec.c:150-190) and P_InitSwitchList (p_switch.c:60-100)
// run once at engine init; P_SpawnSpecials (p_spec.c:1239-1362) runs at
// P_SetupLevel after all things are spawned.
SectorSpecials.Textures = textures;
SectorSpecials.Wad = wad;
SectorSpecials.InitPicAnims();
Switches.InitSwitchList();
LevelSpecials.InstallDefaults();
SectorSpecials.SpawnSpecials();

if (player.Mo is null)
{
    Console.Error.WriteLine("No player 1 start in E1M1");
    return 1;
}

Log.Information("Starting game loop — arrows/WASD move, RShift run, RCtrl/LMB fire, SPACE use, 1-7 weapons, ESC quit");

// ---- input state (gamekeydown[] / mousebuttons[], g_game.c:183-190) -------
var gameKeyDown = new bool[256];
int mouseButtons = 0;
int turnHeld = 0;                           // for accelerative turning

// forwardmove[2] / sidemove[2] / angleturn[3] (g_game.c:161-163)
int[] forwardMove = [0x19, 0x32];
int[] sideMove = [0x18, 0x28];
int[] angleTurn = [640, 1280, 320];
const int SlowTurnTics = 6;

// ---- main loop ------------------------------------------------------------
while (!host.ShouldClose)
{
    host.PumpEvents();
    host.Poll(queue);

    // G_Responder (g_game.c:560-575): track key state and mouse buttons.
    while (queue.TryPop(out var ev))
    {
        switch (ev.Type)
        {
            case EventType.KeyDown:
                if (ev.Data1 == DoomKeys.Escape)
                {
                    host.Dispose();
                    return 0;
                }
                if (ev.Data1 < 256)
                {
                    gameKeyDown[ev.Data1] = true;
                }
                break;

            case EventType.KeyUp:
                if (ev.Data1 < 256)
                {
                    gameKeyDown[ev.Data1] = false;
                }
                break;

            case EventType.Mouse:
                mouseButtons = ev.Data1;
                break;
        }
    }

    // G_BuildTiccmd (g_game.c:240-350), keyboard + mouse-button subset.
    var cmd = player.Cmd;
    cmd.ForwardMove = 0;
    cmd.SideMove = 0;
    cmd.AngleTurn = 0;
    cmd.Buttons = 0;

    bool keyRight = gameKeyDown[DoomKeys.RightArrow] || gameKeyDown['d'];
    bool keyLeft = gameKeyDown[DoomKeys.LeftArrow] || gameKeyDown['a'];
    bool keyUp = gameKeyDown[DoomKeys.UpArrow] || gameKeyDown['w'];
    bool keyDown = gameKeyDown[DoomKeys.DownArrow] || gameKeyDown['s'];
    int speed = gameKeyDown[DoomKeys.RShift] ? 1 : 0;

    // use two stage accelerative turning on the keyboard
    if (keyRight || keyLeft)
    {
        turnHeld++;
    }
    else
    {
        turnHeld = 0;
    }
    int tspeed = turnHeld < SlowTurnTics ? 2 : speed;

    int forward = 0;
    int turn = 0;

    if (keyRight)
    {
        turn -= angleTurn[tspeed];
    }
    if (keyLeft)
    {
        turn += angleTurn[tspeed];
    }
    if (keyUp)
    {
        forward += forwardMove[speed];
    }
    if (keyDown)
    {
        forward -= forwardMove[speed];
    }

    // buttons
    if (gameKeyDown[DoomKeys.RCtrl] || (mouseButtons & 1) != 0)
    {
        cmd.Buttons |= TicCmdButtons.Attack;
    }

    if (gameKeyDown[' '])
    {
        cmd.Buttons |= TicCmdButtons.Use;
    }

    // chainsaw overrides: '1'..'7' select weapons 0..6 (wp_fist..wp_bfg)
    for (int i = 0; i < WeaponTables.NumWeapons - 1; i++)
    {
        if (gameKeyDown['1' + i])
        {
            cmd.Buttons |= TicCmdButtons.Change;
            cmd.Buttons |= (byte)(i << TicCmdButtons.WeaponShift);
            break;
        }
    }

    // sidemove is unused by this keyboard subset (no strafe keys bound);
    // kept at the C's MAXPLMOVE clamp semantics for forward.
    int maxPlMove = forwardMove[1];
    forward = Math.Clamp(forward, -maxPlMove, maxPlMove);
    _ = sideMove;

    cmd.ForwardMove = (sbyte)forward;
    cmd.AngleTurn = (short)turn;

    // P_Ticker: player think + thinkers + leveltime/gametic.
    GameTicker.Ticker();

    // DOOM-022: level exit signaling (G_ExitLevel / G_SecretExitLevel are
    // DOOM-023 game-flow; the smoke-test host just logs and quits).
    if (LevelSpecials.ExitLevelRequested || LevelSpecials.SecretExitRequested)
    {
        Log.Information(
            "Level exit requested ({Kind}) — E1M1 traversal complete",
            LevelSpecials.SecretExitRequested ? "secret exit" : "normal exit");
        host.Dispose();
        return 0;
    }

    // Render (DOOM-030 pipeline) from the live player mobj, with the
    // player's fixed colormap / gun-flash extralight and the weapon
    // psprites (R_DrawPlayerSprites).
    var mo = player.Mo!;
    scene.Sprites.ViewSector = mo.SectorIndex;
    scene.Sprites.Psprites.Clear();
    bool shadowWeapon = PlayerTic.IsWeaponShadowDrawn(player);
    foreach (var psp in player.Psprites)
    {
        scene.Sprites.Psprites.Add(new PspriteDraw(psp.StateIndex, psp.Sx, psp.Sy, shadowWeapon));
    }

    scene.RenderPlayerView(mo.X, mo.Y, player.ViewZ, mo.Angle, SpriteDefs.Sprites,
        player.FixedColormap, player.ExtraLight);

    // Audio: refresh listener, mix one 512-frame block, submit to device.
    listener = new SoundOrigin(mo.X, mo.Y, mo.Angle);
    soundManager.Listener = listener;
    soundManager.UpdateSounds(listener);
    mixer.UpdateSound(mixBuffer);
    audioOutput.Submit(mixBuffer);

    // Present: indexed -> RGBA with palette 0 + current gamma.
    PaletteConverter.Convert(Video.Screens[0], palette, Video.GammaTable[Video.UseGamma], rgba);
    host.Present(rgba);
}

return 0;
