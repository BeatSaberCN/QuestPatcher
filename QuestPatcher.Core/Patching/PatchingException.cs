using System;

namespace QuestPatcher.Core.Patching
{
    public class PatchingException : Exception
    {
        public PatchingException(string message) : base(message) { }
        public PatchingException(string? message, Exception cause) : base(message, cause) { }
    }
    
    public class GameIsCrackedException : PatchingException
    {
        public GameIsCrackedException(string message) : base(message) { }
    }

    /// <summary>
    /// Thrown when installing left the game broken beyond repair, after the user has been told about it.
    /// </summary>
    public class GameBrokenException : PatchingException
    {
        public GameBrokenException(string message, Exception cause) : base(message, cause) { }
    }
}
