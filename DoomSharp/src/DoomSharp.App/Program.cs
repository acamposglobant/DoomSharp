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
//      DOOM-040d: D_DoomMain + D_DoomLoop (d_main.c) — the full game
//      loop: attract sequence (title pages + demo lumps), G_Ticker
//      state machine (level / intermission / finale / title), menu
//      system, status bar + HUD, and .lmp demo playback. The game core
//      (DoomSharp.Game) is headless; this host wires the WAD, renderer,
//      audio, and window to it.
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

// ---- argument parsing (D_DoomMain's M_CheckParm block, d_main.c:830-940) ---
var iwadPath = Environment.GetEnvironmentVariable("DOOMWADDIR") is { } dir
    ? Path.Combine(dir, "doom1.wad")
    : "doom1.wad";
var scale = 2;
var warpMap = 0;
var skill = SkillKind.Medium;
var playDemo = string.Empty;

var timeDemo = false;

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
    else if (cliArgs[i] is "-warp" && i + 1 < cliArgs.Count)
    {
        warpMap = int.Parse(cliArgs[i + 1]);
        i++;
    }
    else if (cliArgs[i] is "-skill" && i + 1 < cliArgs.Count)
    {
        skill = (SkillKind)(int.Parse(cliArgs[i + 1]) - 1);
        i++;
    }
    else if (cliArgs[i] is "-playdemo" && i + 1 < cliArgs.Count)
    {
        playDemo = cliArgs[i + 1];
        i++;
    }
    else if (cliArgs[i] is "-timedemo" && i + 1 < cliArgs.Count)
    {
        playDemo = cliArgs[i + 1];
        timeDemo = true;
        i++;
    }
    else if (cliArgs[i] is "--sensitivity" && i + 1 < cliArgs.Count)
    {
        GameInput.MouseSensitivity = Math.Clamp(int.Parse(cliArgs[i + 1]), 0, 9);
        i++;
    }
    else if (cliArgs[i] == "--novert")
    {
        GameInput.NoVert = true;
    }
    else if (cliArgs[i] is "-turbo" or "--turbo" && i + 1 < cliArgs.Count)
    {
        GameInput.Turbo = int.Parse(cliArgs[i + 1]);
        i++;
    }
    else if (cliArgs[i] == "-nomonsters")
    {
        GameContext.NoMonsters = true;
    }
    else if (cliArgs[i] == "-respawn")
    {
        GameContext.RespawnParm = true;
    }
    else if (cliArgs[i] == "-fast")
    {
        GameContext.FastParm = true;
    }
}

if (!File.Exists(iwadPath))
{
    Console.Error.WriteLine($"IWAD not found: {iwadPath}");
    Console.Error.WriteLine("Usage: dotnet run --project src/DoomSharp.App -- -iwad <path-to-doom1.wad> [-scale 1..4] [-warp M] [-skill 1-5] [-playdemo name] [-timedemo name]");
    Console.Error.WriteLine("       (or set DOOMWADDIR to the directory containing doom1.wad)");
    return 1;
}

// ---- WAD + renderer setup (DOOM-020/030) ----------------------------------
using var zone = new ZoneMemory();
using var wad = new WadDirectory();
wad.AddFile(iwadPath);
Log.Information("Loaded {Path} ({Lumps} lumps)", iwadPath, wad.NumLumps);

var textures = new TextureManager();
textures.InitTextures(wad, zone);
textures.InitFlats(wad, zone);
textures.InitSpriteLumps(wad, zone);
textures.InitColormaps(wad, zone);

Video.Init();
var view = new ViewSetup(textures);
view.Colormaps = textures.Colormaps;
ViewSetup.ColormapsGlobal = view.Colormaps;
view.SetViewSize(11, 0);            // full-screen 320x200 view
view.ExecuteSetViewSize();

SpriteDefs.InitSprites(view, wad, InfoTables.SpriteNames);
SkyRenderer.InitSkyMap();

// The scene is rebuilt per level load (P_SetupLevel rebuilds the BSP).
SceneRenderer scene = null!;

var playpal = wad.CacheLumpName("PLAYPAL");
var palette = PaletteConverter.GetPalette(playpal, 0);
var rgba = new byte[PaletteConverter.ScreenWidth * PaletteConverter.ScreenHeight * 4];
var queue = new EventQueue();

// ---- platform host (DOOM-040a) --------------------------------------------
using var host = new SilkWindowHost(scale);
host.Initialize();

// ---- audio (DOOM-040b) ------------------------------------------------------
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

// Pre-cache all SFX data (I_InitSound, i_sound.c:799-813).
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
GameContext.Sound = soundManager;

// ---- game context (DOOM-021a/b + DOOM-040d) --------------------------------
GameContext.ResetForNewGame();
GameContext.GameMode = DetectGameMode(wad);
GameContext.Wad = wad;
MapObject.PRandom = () => random.PRandom();

var player = new Player { Index = 0, PlayerState = PlayerState.Reborn };
GameContext.Players[0] = player;
GameContext.PlayerInGame[0] = true;

// ---- DOOM-040d: level loading hook (P_SetupLevel, p_setup.c) ---------------
void SetupLevel(int episode, int map)
{
    var mapName = GameContext.GameMode == GameMode.Commercial ? $"MAP{map:00}" : $"E{episode}M{map}";

    var lumpNum = wad.CheckNumForName(mapName);
    if (lumpNum < 0)
    {
        Log.Error("Level {Name} not found in WAD", mapName);
        return;
    }

    var level = MapLoaders.LoadLevel(wad, lumpNum, zone);
    Log.Information("Loaded {Name}: {Sectors} sectors, {Lines} lines",
        mapName, level.Sectors.Length, level.Lines.Length);

    GameLevel.Init(level);
    MapObject.SkyFlatNum = textures.FlatNumForName(wad, "F_SKY1");
    MapObject.TotalKills = MapObject.TotalItems = MapObject.TotalSecret = 0;
    MapObject.LevelTime = 0;

    Thinker.InitThinkers(ref MapObject.ThinkerCap);
    foreach (var thing in level.Things)
    {
        MapObject.SpawnMapThing(thing);
    }

    scene = new SceneRenderer(wad, level, textures, view);
    StatusBar.Start();
    Hud.Start();
}

GameLoop.LoadLevelHook = SetupLevel;
GameLoop.CacheLumpNameHook = name => wad.CacheLumpName(name);

// ---- start the game (D_DoomMain tail: warp/demo/title) ---------------------
if (timeDemo)
{
    GameLoop.TimeDemo(playDemo);
}
else if (playDemo.Length > 0)
{
    GameLoop.SingleDemo = true;
    GameLoop.DeferedPlayDemo(playDemo);
}
else if (warpMap > 0)
{
    GameLoop.DeferedInitNew(skill, 1, warpMap);
}
else
{
    GameLoop.StartTitle();
}

Log.Information("Starting D_DoomLoop — ESC = menu, F1 = read-this, arrows/WASD move, RCtrl/LMB fire");

// ---- input state (gamekeydown[], g_game.c:183-190) ------------------------
var gameKeyDown = new bool[256];

GameInput.ApplyTurbo();
host.SetPointerCapture(true);   // raw relative mouse during gameplay

// ---- main loop (D_DoomLoop, d_main.c:354-410) ------------------------------
while (!host.ShouldClose && !GameLoop.QuitRequested)
{
    host.PumpEvents();
    host.Poll(queue);

    // G_Responder chain (g_game.c:560-592): menu → cheats → game keys.
    while (queue.TryPop(out var ev))
    {
        if (Menu.Responder(ev))
        {
            continue;
        }

        if (StatusBar.Responder(ev))
        {
            continue;
        }

        switch (ev.Type)
        {
            case EventType.KeyDown:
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
                GameInput.RespondMouse(ev);
                break;

            case EventType.Joystick:
                GameInput.RespondJoystick(ev);
                break;
        }
    }

    // G_BuildTiccmd (g_game.c:240-437): keyboard + mouse + joystick.
    var cmdPlayer = GameContext.Players[GameContext.ConsolePlayer];
    if (cmdPlayer is not null)
    {
        var cmd = cmdPlayer.Cmd;
        cmd.ForwardMove = 0;
        cmd.SideMove = 0;
        cmd.AngleTurn = 0;
        cmd.Buttons = 0;

        // WASD aliases on top of the C's arrow-key bindings.
        gameKeyDown[DoomKeys.RightArrow] |= gameKeyDown['d'];
        gameKeyDown[DoomKeys.LeftArrow] |= gameKeyDown['a'];
        gameKeyDown[DoomKeys.UpArrow] |= gameKeyDown['w'];
        gameKeyDown[DoomKeys.DownArrow] |= gameKeyDown['s'];

        GameInput.BuildTiccmd(cmd, gameKeyDown, 1);
    }

    // G_Ticker (g_game.c:617-760): the full state machine.
    GameLoop.Ticker();

    // D_Display (d_main.c:193-350): draw by gamestate.
    var mo = player.Mo;
    if (GameLoop.GameState == GameState.Level && mo is not null)
    {
        scene.Sprites.ViewSector = mo.SectorIndex;
        scene.Sprites.Psprites.Clear();
        bool shadowWeapon = PlayerTic.IsWeaponShadowDrawn(player);
        foreach (var psp in player.Psprites)
        {
            scene.Sprites.Psprites.Add(new PspriteDraw(psp.StateIndex, psp.Sx, psp.Sy, shadowWeapon));
        }

        scene.RenderPlayerView(mo.X, mo.Y, player.ViewZ, mo.Angle, SpriteDefs.Sprites,
            player.FixedColormap, player.ExtraLight);
    }
    else
    {
        // Non-level states: the intermission/finale/title art screens are
        // drawn by the renderer in a later slice; clear to black for now.
        Array.Fill(Video.Screens[0], (byte)0);
    }

    // Audio: refresh listener, mix one 512-frame block, submit to device.
    if (mo is not null)
    {
        listener = new SoundOrigin(mo.X, mo.Y, mo.Angle);
        soundManager.Listener = listener;
        soundManager.UpdateSounds(listener);
    }

    mixer.UpdateSound(mixBuffer);
    audioOutput.Submit(mixBuffer);

    // Present: indexed -> RGBA with palette 0 + current gamma.
    PaletteConverter.Convert(Video.Screens[0], palette, Video.GammaTable[Video.UseGamma], rgba);
    host.Present(rgba);
}

return 0;

// ---- helpers ---------------------------------------------------------------

/// <summary>DetectGameMode (d_main.c:560-660): shareware/registered/
/// retail/commercial from the IWAD's lumps.</summary>
static GameMode DetectGameMode(WadDirectory wad)
{
    if (wad.CheckNumForName("map01") >= 0)
    {
        return GameMode.Commercial;     // DOOM II
    }

    if (wad.CheckNumForName("e4m1") >= 0)
    {
        return GameMode.Retail;
    }

    return wad.CheckNumForName("e3m1") >= 0 ? GameMode.Registered : GameMode.Shareware;
}
