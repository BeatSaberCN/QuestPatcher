namespace QuestPatcher.Core.Models
{
    public enum ExternalModSource
    {
        /// <summary>
        ///     given by the UI language: BSQModsCN if the language is Simplified Chinese, BSQMods otherwise
        /// </summary>
        Default,

        /// <summary>
        ///     https://github.com/QuestPackageManager/bsqmods
        /// </summary>
        BSQMods,

        /// <summary>
        ///     https://github.com/BeatSaberCN/bsqmods-cn
        /// </summary>
        BSQModsCN
    }
}
