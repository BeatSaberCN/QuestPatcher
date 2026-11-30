using QuestPatcher.Utils;

namespace QuestPatcher.ViewModels
{
    public class AboutViewModel: ViewModelBase
    {
        public ProgressViewModel ProgressView { get; }

        // The tutorial is only for the Chinese community
        public bool ShowTutorialButton { get; } = Util.IsUiSimplifiedChinese;

        public AboutViewModel(ProgressViewModel progressView)
        {
            ProgressView = progressView;
        }

        public static void ShowTutorial()
        {
            Util.OpenWebpage("https://bs.wgzeyu.com/oq-guide-qp/");
        }

        public static void OpenSourcePage()
        {
            Util.OpenWebpage("https://github.com/BeatSaberCN/QuestPatcher");
        }

        public static void OpenOriginalSourcePage()
        {
            Util.OpenWebpage("https://github.com/Lauriethefish/QuestPatcher");
        }

        public static void OpenQePage()
        {
            Util.OpenWebpage("https://github.com/qe201020335");
        }
    }
}
