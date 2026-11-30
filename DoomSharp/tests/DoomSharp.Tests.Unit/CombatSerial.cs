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
//      Serialization for the DOOM-021b combat suites: the game layer
//      keeps process-global statics (GameLevel, MapObject, GameContext,
//      LineAttack), so combat tests must not run in parallel.
//
//-----------------------------------------------------------------------------

using Xunit;

namespace DoomSharp.Tests.Unit;

/// <summary>
/// All DOOM-021b combat suites mutate process-global game statics
/// (GameLevel.Init, MapObject.*, GameContext.*); xUnit runs collections
/// sequentially, so every combat test class joins this collection.
/// </summary>
[CollectionDefinition("CombatSerial")]
public sealed class CombatSerialCollection
{
}
