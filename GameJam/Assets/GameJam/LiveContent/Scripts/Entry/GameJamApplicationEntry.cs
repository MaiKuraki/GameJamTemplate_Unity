using GameJam.Runtime;

namespace GameJam.HotUpdate.Entry
{
    /// <summary>
    /// Default entry point activated by AOT via IHotUpdateAssemblyLoader. Kept as a thin derived class so projects
    /// can subclass GameApplication and change hotUpdateEntryTypeName without renaming the default class.
    /// </summary>
    public sealed class GameJamApplicationEntry : GameApplication
    {
    }
}
