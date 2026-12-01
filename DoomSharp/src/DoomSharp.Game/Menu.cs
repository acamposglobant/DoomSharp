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
//      DOOM-040d: menu system — M_Responder / M_Ticker (m_menu.c).
//      Headless: the state machine and navigation live here; drawing is
//      delegated to an optional host hook so tests drive menus without
//      a framebuffer.
//
//-----------------------------------------------------------------------------

using DoomSharp.Platform;
using Serilog;
using Serilog.Events;

namespace DoomSharp.Game;

/// <summary>menuitem_t (m_menu.c:206-216).</summary>
public sealed class MenuItem
{
    /// <summary>0 = skippable (skull skips), 1 = normal, 2 = "back" item.</summary>
    public int Status = 1;
    public string Name = "";
    public Action<int>? Routine;
}

/// <summary>menu_t (m_menu.c:246-258).</summary>
public sealed class MenuDef
{
    public MenuItem[] Items = [];
    public int LastOn;
    public MenuDef? PrevMenu;
    public int X;
    public int Y;
    public string Title = "";

    /// <summary>Number of items (the C uses menuitemcount()).</summary>
    public int ItemCount => Items.Length;
}

/// <summary>
/// M_ (m_menu.c) — the control panel: menu navigation, new game /
/// episode / skill, options (sensitivity, volume, messages, screen
/// size), read-this, end game, and quit. Headless.
/// </summary>
public static class Menu
{
    private static ILogger Log => Serilog.Log.ForContext(typeof(Menu));

    // ---- menu state (m_menu.c:126-178) -------------------------------------

    public static bool MenuActive;
    public static MenuDef CurrentMenu = null!;
    public static int ItemOn;
    public static int WhichSkull;
    public static int SkullAnimCounter;

    /// <summary>epi (m_menu.c:127) — selected episode (0-based).</summary>
    public static int Epi;

    // ---- settings (m_menu.c:76-90) -----------------------------------------

    /// <summary>mouseSensitivity (m_menu.c:76) — shared with GameInput.</summary>
    public static int MouseSensitivity
    {
        get => GameInput.MouseSensitivity;
        set => GameInput.MouseSensitivity = value;
    }

    public static int ShowMessages = 1;
    public static int DetailLevel;
    public static int ScreenSize = 8;
    public static int QuickSaveSlot = -1;
    public static int SfxVolume = 8;
    public static int MusicVolume = 8;

    // ---- save/load strings (m_menu.c:113-126) ------------------------------

    public static readonly string[] SaveGameStrings = new string[6];
    public static bool SaveStringEnter;
    public static int SaveSlot;
    public static int SaveCharIndex;
    public static string SaveOldString = string.Empty;
    public const string EmptyString = "EMPTYSTRING";

    // ---- message box (m_menu.c:93-105) -------------------------------------

    public static int MessageToPrint;
    public static string MessageString = string.Empty;
    public static Action<int>? MessageRoutine;
    public static bool MessageNeedsInput;

    // ---- menu definitions (m_menu.c:261-500) -------------------------------

    private static MenuItem Item(string name, Action<int> routine) => new() { Status = 1, Name = name, Routine = routine };

    public static readonly MenuDef MainDef = new()
    {
        Title = "M_DOOM",
        PrevMenu = null,
        Y = 64,
        LastOn = 0,
        Items =
        [
            new MenuItem { Name = "M_NGAME", Routine = NewGame },
            new MenuItem { Name = "M_OPTION", Routine = OptionsMenu },
            new MenuItem { Name = "M_LOADG", Routine = LoadGame },
            new MenuItem { Name = "M_SAVEG", Routine = SaveGame },
            new MenuItem { Name = "M_RDTHIS", Routine = ReadThisMenu },
            new MenuItem { Name = "M_QUITG", Routine = _ => StartMessage(QuitString, QuitResponse, true) },
        ],
    };

    public static readonly MenuDef EpiDef = new()
    {
        Title = "M_EPISOD",
        PrevMenu = null!,      // wired in a static ctor below (MainDef not yet assigned)
        Y = 64,
        LastOn = 0,
        Items =
        [
            new MenuItem { Name = "M_EPI1", Routine = _ => Episode(0) },
            new MenuItem { Name = "M_EPI2", Routine = _ => Episode(1) },
            new MenuItem { Name = "M_EPI3", Routine = _ => Episode(2) },
            new MenuItem { Name = "M_EPI4", Routine = _ => Episode(3) },
        ],
    };

    public static readonly MenuDef NewDef = new()
    {
        Title = "M_NEWG",
        PrevMenu = null!,      // wired below
        Y = 64,
        LastOn = 0,
        Items =
        [
            new MenuItem { Name = "M_JKILL", Routine = _ => ChooseSkill(0) },
            new MenuItem { Name = "M_JROUGH", Routine = _ => ChooseSkill(1) },
            new MenuItem { Name = "M_HURT", Routine = _ => ChooseSkill(2) },
            new MenuItem { Name = "M_ULTRA", Routine = _ => ChooseSkill(3) },
            new MenuItem { Name = "M_NMARE", Routine = _ => ChooseSkill(4) },
        ],
    };

    public static readonly MenuDef OptionsDef = new()
    {
        Title = "M_OPTTTL",
        PrevMenu = null!,
        Y = 60,
        LastOn = 0,
        Items =
        [
            new MenuItem { Name = "M_ENDGAM", Routine = _ => EndGame(0) },
            new MenuItem { Name = "M_MESSG", Routine = _ => ChangeMessages(0) },
            new MenuItem { Name = "M_MSENS", Routine = ChangeSensitivity },
            new MenuItem { Name = "M_SVOL", Routine = SoundMenu },
            new MenuItem { Name = "M_SCRNSZ", Routine = SizeDisplay },
        ],
    };

    public static readonly MenuDef SoundDef = new()
    {
        Title = "M_SVOL",
        PrevMenu = null!,      // wired below
        Y = 64,
        LastOn = 0,
        Items =
        [
            new MenuItem { Name = "M_SFXVOL", Routine = SfxVol },
            new MenuItem { Name = "M_MUSVOL", Routine = MusicVol },
        ],
    };

    public static readonly MenuDef ReadDef1 = new()
    {
        Title = "M_HELP1",
        PrevMenu = null!,
        Y = 34,
        LastOn = 0,
        Items = [new MenuItem { Name = "M_RDTHIS", Routine = ReadThis2 }],
    };

    public static readonly MenuDef ReadDef2 = new()
    {
        Title = "M_HELP2",
        PrevMenu = null!,
        Y = 33,
        LastOn = 0,
        Items = [new MenuItem { Name = "M_RDTHIS", Routine = _ => SetupNextMenu(MainDef) }],
    };

    public static readonly MenuDef LoadDef = new()
    {
        Title = "M_LOADG",
        PrevMenu = null!,
        Y = 72,
        LastOn = 0,
        Items = LoadSaveItems(LoadSelect),
    };

    public static readonly MenuDef SaveDef = new()
    {
        Title = "M_SAVEG",
        PrevMenu = null!,
        Y = 72,
        LastOn = 0,
        Items = LoadSaveItems(SaveSelect),
    };

    static Menu()
    {
        // Wire the prev-menu chain now that all defs exist.
        EpiDef.PrevMenu = MainDef;
        NewDef.PrevMenu = EpiDef;
        OptionsDef.PrevMenu = MainDef;
        SoundDef.PrevMenu = OptionsDef;
        ReadDef1.PrevMenu = MainDef;
        ReadDef2.PrevMenu = ReadDef1;
        LoadDef.PrevMenu = MainDef;
        SaveDef.PrevMenu = MainDef;
    }

    private static MenuItem[] LoadSaveItems(Action<int> select)
    {
        var items = new MenuItem[6];
        for (var i = 0; i < 6; i++)
        {
            var slot = i;
            items[i] = new MenuItem { Name = EmptyString, Routine = _ => { } };
        }

        return items;
    }

    // ---- message strings (m_menu.c:25-74) ----------------------------------

    public const string EndGameString = "END GAME?\nPRESS Y OR N.";
    public const string NightmareString = "ARE YOU SURE? THIS SKILL LEVEL\nISN'T EVEN REMOTELY FAIR.\nPRESS Y OR N.";
    public const string NetEndString = "you can't end a netgame here!";
    public const string LoadNetString = "you can't load in a netgame!";
    public const string SaveDeadString = "you can't save if you aren't playing!";
    public const string QuitString = "ARE YOU SURE YOU WANT TO QUIT?\nPRESS Y OR N.";
    public const string SharewareString = "\n\n\nshareware!";
    public const string MessagesOn = "Messages ON";
    public const string MessagesOff = "Messages OFF";

    // ------------------------------------------------------------------
    // M_Responder (m_menu.c:1349-1560)
    // ------------------------------------------------------------------

    /// <summary>
    /// M_Responder: menu navigation. Returns true if the event was eaten.
    /// </summary>
    public static bool Responder(in DoomEvent ev)
    {
        var ch = -1;

        if (ev.Type == EventType.KeyDown)
        {
            ch = ev.Data1;
        }
        else if (ev.Type == EventType.Mouse && ev.Data1 != 0)
        {
            // any mouse click pops up the menu in demos; in menus, click = select
            if (!MenuActive)
            {
                return false;
            }

            ch = DoomKeys.Enter;
        }
        else
        {
            return false;
        }

        // Save Game string input (m_menu.c:1385-1450)
        if (SaveStringEnter)
        {
            switch (ch)
            {
                case DoomKeys.Backspace:
                    if (SaveCharIndex > 0)
                    {
                        SaveCharIndex--;
                        SaveGameStrings[SaveSlot] = SaveGameStrings[SaveSlot][..^1];
                    }

                    break;

                case DoomKeys.Escape:
                    SaveStringEnter = false;
                    SaveGameStrings[SaveSlot] = SaveOldString;
                    break;

                case DoomKeys.Enter:
                    SaveStringEnter = false;
                    if (SaveGameStrings[SaveSlot].Length > 0)
                    {
                        DoSave(SaveSlot);
                    }

                    break;

                default:
                    if (ch is >= 32 and <= 127 && SaveCharIndex < 24)
                    {
                        SaveGameStrings[SaveSlot] += (char)ch;
                        SaveCharIndex++;
                    }

                    break;
            }

            return true;
        }

        // Take care of any messages that need input (m_menu.c:1452-1470)
        if (MessageToPrint != 0)
        {
            if (MessageNeedsInput
                && !(ch == ' ' || ch == 'n' || ch == 'y' || (ch == DoomKeys.Enter)))
            {
                return true;
            }

            MessageToPrint = 0;
            MessageRoutine?.Invoke(ch);
            MenuActive = false;
            return true;
        }

        // F-Keys (m_menu.c:1556-1600)
        if (!MenuActive)
        {
            switch (ch)
            {
                case DoomKeys.F1:
                    StartControlPanel();
                    SetupNextMenu(ReadDef1);
                    return true;

                case DoomKeys.F4:
                    StartControlPanel();
                    CurrentMenu = SoundDef;
                    ItemOn = 0;
                    return true;

                case DoomKeys.F6:
                    QuickSave();
                    return true;

                case DoomKeys.F9:
                    QuickLoad();
                    return true;

                case DoomKeys.F10:
                    StartMessage(QuitString, QuitResponse, true);
                    return true;
            }
        }

        // Pop-up menu?
        if (!MenuActive)
        {
            if (ch == DoomKeys.Escape)
            {
                StartControlPanel();
                return true;
            }

            return false;
        }

        // Keys usable within menu
        switch (ch)
        {
            case DoomKeys.DownArrow:
                do
                {
                    if (ItemOn + 1 > CurrentMenu.ItemCount - 1)
                    {
                        ItemOn = 0;
                    }
                    else
                    {
                        ItemOn++;
                    }
                }
                while (CurrentMenu.Items[ItemOn].Status == -1);

                break;

            case DoomKeys.UpArrow:
                do
                {
                    if (ItemOn == 0)
                    {
                        ItemOn = CurrentMenu.ItemCount - 1;
                    }
                    else
                    {
                        ItemOn--;
                    }
                }
                while (CurrentMenu.Items[ItemOn].Status == -1);

                break;

            case DoomKeys.LeftArrow:
                CurrentMenu.Items[ItemOn].Routine?.Invoke(0);
                break;

            case DoomKeys.RightArrow:
                CurrentMenu.Items[ItemOn].Routine?.Invoke(1);
                break;

            case DoomKeys.Enter:
                CurrentMenu.LastOn = ItemOn;
                if (CurrentMenu.Items[ItemOn].Status == 2)
                {
                    // previous menu
                    SetupNextMenu(CurrentMenu.PrevMenu!);
                }
                else
                {
                    CurrentMenu.Items[ItemOn].Routine?.Invoke(ItemOn);
                }

                break;

            case DoomKeys.Escape:
                CurrentMenu.LastOn = ItemOn;
                ClearMenus();
                break;

            case DoomKeys.Backspace:
                if (CurrentMenu.PrevMenu is { } prev)
                {
                    CurrentMenu.LastOn = ItemOn;
                    SetupNextMenu(prev);
                }

                break;
        }

        return true;
    }

    // ------------------------------------------------------------------
    // Menu state (m_menu.c:1723-1850)
    // ------------------------------------------------------------------

    /// <summary>M_StartControlPanel (m_menu.c:1723-1738).</summary>
    public static void StartControlPanel()
    {
        if (MenuActive)
        {
            return;
        }

        MenuActive = true;
        CurrentMenu = MainDef;
        ItemOn = CurrentMenu.LastOn;
    }

    /// <summary>M_ClearMenus (m_menu.c:1811-1822).</summary>
    public static void ClearMenus()
    {
        MenuActive = false;
    }

    /// <summary>M_SetupNextMenu (m_menu.c:1824-1832).</summary>
    public static void SetupNextMenu(MenuDef menudef)
    {
        CurrentMenu = menudef;
        ItemOn = CurrentMenu.LastOn;
    }

    /// <summary>Test hook: resets all menu statics between tests.</summary>
    public static void ResetMenuState()
    {
        MenuActive = false;
        CurrentMenu = MainDef;
        ItemOn = 0;
        WhichSkull = 0;
        SkullAnimCounter = 0;
        MessageToPrint = 0;
        MessageRoutine = null;
        SaveStringEnter = false;
        EpiDef.LastOn = 0;
        NewDef.LastOn = 0;
        MainDef.LastOn = 0;
        LoadDef.LastOn = 0;
        SaveDef.LastOn = 0;
        OptionsDef.LastOn = 0;
        SoundDef.LastOn = 0;
        ReadDef1.LastOn = 0;
        ReadDef2.LastOn = 0;
    }

    /// <summary>M_Ticker (m_menu.c:1834-1850).</summary>
    public static void Ticker()
    {
        if (--SkullAnimCounter < 0)
        {
            WhichSkull ^= 1;
            SkullAnimCounter = 8;
        }
    }

    // ---- message box (m_menu.c:93-105) -------------------------------------

    /// <summary>M_StartMessage (m_menu.c:1600-1620).</summary>
    public static void StartMessage(string message, Action<int>? routine, bool input)
    {
        MessageString = message;
        MessageRoutine = routine;
        MessageNeedsInput = input;
        MessageToPrint = 1;
    }

    /// <summary>M_StopMessage (m_menu.c).</summary>
    public static void StopMessage()
    {
        MessageToPrint = 0;
        MessageRoutine = null;
    }

    // ---- menu actions (m_menu.c:540-1100) ----------------------------------

    private static void NewGame(int choice)
    {
        if (GameContext.NetGame)
        {
            StartMessage(NetEndString, null, false);
            return;
        }

        if (GameContext.GameMode != GameMode.Commercial)
        {
            SetupNextMenu(EpiDef);
        }
        else
        {
            SetupNextMenu(NewDef);
        }
    }

    private static void Episode(int choice)
    {
        if (GameContext.GameMode == GameMode.Shareware && choice != 0)
        {
            StartMessage(SharewareString, null, false);
            SetupNextMenu(ReadDef1);
            return;
        }

        // Yet another hack...
        if (GameContext.GameMode == GameMode.Registered && choice > 2)
        {
            choice = 0;
        }

        Epi = choice;
        SetupNextMenu(NewDef);
    }

    private static void ChooseSkill(int choice)
    {
        if (choice == 4)    // nightmare
        {
            StartMessage(NightmareString, VerifyNightmare, true);
            return;
        }

        GameLoop.DeferedInitNew((SkillKind)choice, Epi + 1, 1);
        ClearMenus();
    }

    private static void VerifyNightmare(int ch)
    {
        if (ch != 'y')
        {
            return;
        }

        GameLoop.DeferedInitNew(SkillKind.Nightmare, Epi + 1, 1);
        ClearMenus();
    }

    private static void ChangeMessages(int choice)
    {
        ShowMessages = 1 - ShowMessages;
        if (GameContext.Players[GameContext.ConsolePlayer] is { } p)
        {
            p.Message = ShowMessages != 0 ? MessagesOn : MessagesOff;
        }
    }

    private static void ChangeSensitivity(int choice)
    {
        MouseSensitivity += choice;
        if (MouseSensitivity < 0)
        {
            MouseSensitivity = 0;
        }
        else if (MouseSensitivity > 9)
        {
            MouseSensitivity = 9;
        }
    }

    private static void SfxVol(int choice)
    {
        switch (choice)
        {
            case 0:
                if (SfxVolume > 0)
                {
                    SfxVolume--;
                }

                break;
            case 1:
                if (SfxVolume < 15)
                {
                    SfxVolume++;
                }

                break;
        }

        GameContext.Sound?.SetSfxVolume(SfxVolume * 8);
    }

    private static void MusicVol(int choice)
    {
        switch (choice)
        {
            case 0:
                if (MusicVolume < 15)
                {
                    MusicVolume++;
                }

                break;
            case 1:
                if (MusicVolume > 0)
                {
                    MusicVolume--;
                }

                break;
        }

        GameContext.Sound?.SetMusicVolume(MusicVolume * 8);
    }

    private static void SizeDisplay(int choice)
    {
        ScreenSize += choice;
        if (ScreenSize < 0)
        {
            ScreenSize = 0;
        }

        if (ScreenSize > 8)
        {
            ScreenSize = 8;
        }
    }

    private static void EndGame(int choice)
    {
        if (!GameLoop.UserGame)
        {
            return;
        }

        if (GameContext.NetGame)
        {
            StartMessage(NetEndString, null, false);
            return;
        }

        StartMessage(EndGameString, EndGameResponse, true);
    }

    private static void EndGameResponse(int ch)
    {
        if (ch != 'y')
        {
            return;
        }

        CurrentMenu.LastOn = ItemOn;
        ClearMenus();
        GameLoop.StartTitle();
    }

    private static void LoadGame(int choice)
    {
        if (GameContext.NetGame)
        {
            StartMessage(LoadNetString, null, false);
            return;
        }

        SetupNextMenu(LoadDef);
    }

    private static void SaveGame(int choice)
    {
        if (!GameLoop.UserGame)
        {
            StartMessage(SaveDeadString, null, false);
            return;
        }

        if (GameLoop.GameState != GameState.Level)
        {
            return;
        }

        SetupNextMenu(SaveDef);
    }

    private static void LoadSelect(int slot)
    {
        // G_LoadGame — save/load needs a serialization layer (out of
        // scope for DOOM-040d); consume the request.
        ClearMenus();
    }

    private static void SaveSelect(int slot)
    {
        SaveStringEnter = true;
        SaveSlot = slot;
        SaveOldString = SaveGameStrings[slot];
        if (SaveGameStrings[slot] == EmptyString)
        {
            SaveGameStrings[slot] = string.Empty;
        }

        SaveCharIndex = SaveGameStrings[slot].Length;
    }

    private static void DoSave(int slot)
    {
        // G_SaveGame — serialization is out of scope for DOOM-040d.
        ClearMenus();

        if (QuickSaveSlot == -2)
        {
            QuickSaveSlot = slot;
        }
    }

    private static void QuickSave()
    {
        if (!GameLoop.UserGame)
        {
            return;
        }

        if (GameLoop.GameState != GameState.Level)
        {
            return;
        }

        if (QuickSaveSlot < 0)
        {
            StartMessage(QSaveMessage, null, false);
            return;
        }

        DoSave(QuickSaveSlot);
    }

    private static void QuickLoad()
    {
        if (QuickSaveSlot < 0)
        {
            StartMessage(QLoadMessage, null, false);
            return;
        }

        LoadSelect(QuickSaveSlot);
    }

    private const string QSaveMessage = "QUICKSAVE";
    private const string QLoadMessage = "QLOADNET";

    private static void OptionsMenu(int choice) => SetupNextMenu(OptionsDef);

    private static void ReadThisMenu(int choice) => SetupNextMenu(ReadDef1);

    private static void SoundMenu(int choice) => SetupNextMenu(SoundDef);

    private static void ReadThis2(int choice) => SetupNextMenu(ReadDef2);

    private static void QuitResponse(int ch)
    {
        if (ch != 'y')
        {
            return;
        }

        GameLoop.QuitRequested = true;
    }
}
