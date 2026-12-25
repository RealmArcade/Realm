using System.Runtime.InteropServices;
using Realm.Ecs.Common;

namespace Realm.Ecs.Components.Tags;

/// <summary>
///     Tag indicating the entity hides the standard command buttons on the command card while orders stay available.
/// </summary>
[TagDefinition("StandardCommandsHidden", "Standard Commands Hidden", "Marks the entity as hiding stop, hold, attack and patrol on the command card while move and its orders still work.")]
[StructLayout(LayoutKind.Sequential, Pack = 4)]
public readonly record struct StandardCommandsHidden;
