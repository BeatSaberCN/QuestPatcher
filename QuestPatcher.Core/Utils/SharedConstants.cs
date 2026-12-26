using SemanticVersioning;

namespace QuestPatcher.Core.Utils
{
    public static class SharedConstants
    {
        public const string BeatSaberPackageID = @"com.beatgames.beatsaber";
        public static readonly Version BeatSaberPreAssetsRefactorVersion = new Version(1, 34, 2);
        public static readonly Version BeatSaberLastQuestLoaderVersion = new Version(1, 28, 0);
        public static readonly Version BeatSaberNewScotland2Version = new(1, 47, 0);
        public const string LocalizationModId = "Loqolizer";
        public static readonly Version LoqolizerSupportVersion = new(1, 40, 8);
    }
}
