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
//      DOOM-021b tests: R_DrawPlayerSprites / R_DrawPSprite — psprite
//      projection, ExtraLight gun flash, and the game→renderer bridge.
//
//-----------------------------------------------------------------------------

using DoomSharp.Core;
using DoomSharp.Data;
using DoomSharp.Game;
using DoomSharp.Rendering;
using Xunit;

namespace DoomSharp.Tests.Unit;

[Collection("RendererSerial")]
public class PSpriteRenderTests
{
    private static (WadDirectory Wad, TextureManager Textures, ViewSetup View, SceneRenderer Scene) CreateScene(LevelData level)
    {
        // DrawColumn writes into Video.Screens[0]; other renderer suites
        // get this from VideoTests running earlier in the full suite, but
        // these tests must also pass in isolation.
        Video.Init();

        var textures = SceneFixture.Textures;
        var view = new ViewSetup(textures);
        var colormaps = new byte[ViewSetup.NumColormaps * 256];
        view.Colormaps = colormaps;
        ViewSetup.ColormapsGlobal = colormaps;
        view.SetViewSize(11, 0);
        view.ExecuteSetViewSize();

        var wad = SceneFixture.Wad;
        SpriteDefs.InitSprites(view, wad, ["SPR1"]);
        var scene = new SceneRenderer(wad, level, textures, view);
        return (wad, textures, view, scene);
    }

    private static readonly SpriteDef[] SpriteDefs1 = CreateSpriteDefs();

    private static SpriteDef[] CreateSpriteDefs()
    {
        var frame = new SpriteFrame { Rotate = false };
        frame.Lump[0] = 0;
        return [new SpriteDef { NumFrames = 1, Frames = [frame] }];
    }

    [Fact]
    public void DrawPlayerSprites_without_view_sector_draws_nothing()
    {
        var level = BspRendererTests.BuildLevel();
        var (_, _, _, scene) = CreateScene(level);

        scene.Sprites.ViewSector = -1;
        scene.Sprites.Psprites.Add(new PspriteDraw(0, 0, 0, false));
        scene.RenderPlayerView(0, 0, 48 << 16, AngleTables.Ang90, SpriteDefs1);

        Assert.Equal(0, scene.Sprites.VisSpriteP);      // nothing projected
    }

    [Fact]
    public void DrawPlayerSprites_extra_light_brightens()
    {
        var level = BspRendererTests.BuildLevel();
        var (_, _, _, scene) = CreateScene(level);

        scene.Sprites.ViewSector = 0;
        scene.Sprites.Psprites.Add(new PspriteDraw(0, 0, 0, false));

        // extraLight=2 must select a brighter scalelight row than 0.
        scene.RenderPlayerView(0, 0, 48 << 16, AngleTables.Ang90, SpriteDefs1, fixedColormap: 0, extraLight: 0);
        var darkLights = scene.Sprites.SpriteLights;

        scene.RenderPlayerView(0, 0, 48 << 16, AngleTables.Ang90, SpriteDefs1, fixedColormap: 0, extraLight: 2);
        var brightLights = scene.Sprites.SpriteLights;

        Assert.NotSame(darkLights, brightLights);
    }

    [Fact]
    public void DrawPlayerSprites_projects_active_psprite()
    {
        var level = BspRendererTests.BuildLevel();
        var (_, _, _, scene) = CreateScene(level);

        scene.Sprites.ViewSector = 0;
        scene.Sprites.Psprites.Add(new PspriteDraw(0, 0, 0, false));
        scene.RenderPlayerView(0, 0, 48 << 16, AngleTables.Ang90, SpriteDefs1);

        // The weapon psprite is drawn directly (no vissprite allocation);
        // the reused psprite vissprite carries the projection.
        Assert.Equal(0, scene.Sprites.PspriteVis.Patch);
    }

    [Fact]
    public void DrawPlayerSprites_skips_inactive_psprite()
    {
        var level = BspRendererTests.BuildLevel();
        var (_, _, _, scene) = CreateScene(level);

        scene.Sprites.ViewSector = 0;
        scene.Sprites.Psprites.Add(new PspriteDraw(-1, 0, 0, false));
        scene.RenderPlayerView(0, 0, 48 << 16, AngleTables.Ang90, SpriteDefs1);

        Assert.Equal(0, scene.Sprites.VisSpriteP);
    }

    [Fact]
    public void DrawPSprite_shadow_draw_uses_fuzz()
    {
        var level = BspRendererTests.BuildLevel();
        var (_, _, _, scene) = CreateScene(level);

        scene.Sprites.ViewSector = 0;
        scene.Sprites.Psprites.Add(new PspriteDraw(0, 0, 0, true));
        scene.RenderPlayerView(0, 0, 48 << 16, AngleTables.Ang90, SpriteDefs1);

        // Fuzz (partial invisibility) path ran: colormap null on the
        // reused psprite vissprite.
        Assert.Null(scene.Sprites.PspriteVis.Colormap);
    }
}
