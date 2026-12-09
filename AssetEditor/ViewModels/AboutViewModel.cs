using System.IO;
using AssetEditor.UiCommands;
using CommunityToolkit.Mvvm.Input;
using Shared.Core.Events;
using Shared.Core.Services;

namespace AssetEditor.ViewModels
{
    /// <summary>Help > About AssetEditor: the version, the copyright and license, and links to the license files, which
    /// are beside the exe.</summary>
    public partial class AboutViewModel(IUiCommandFactory uiCommandFactory, LocalizationManager localizationManager)
    {
        public const string RepositoryUrl = $"https://github.com/{ForkRelease.Owner}/{ForkRelease.Repository}";

        public static string LicensePath => Path.Combine(AppContext.BaseDirectory, "LICENSE.txt");
        public static string ThirdPartyNoticesPath => Path.Combine(AppContext.BaseDirectory, "THIRD-PARTY-NOTICES.txt");

        public string Version { get; } = string.Format(localizationManager.Get("AboutWindow.Version"), $"{VersionChecker.GetCurrentVersion()} - DN v{ForkRelease.Current}");

        // The same lines as in LICENSE, so they aren't translated
        public string[] CopyrightLines { get; } =
        [
            "Copyright (c) 2021 Ole Kristian Homelien and the AssetEditor contributors",
            "Copyright (c) 2026 DerpyNewb, for the changes in TheAssetEditorDN",
        ];
        public string Copyright => string.Join(Environment.NewLine, CopyrightLines);

        [RelayCommand] private void OpenRepository() => Open(RepositoryUrl);
        [RelayCommand] private void OpenLicense() => Open(LicensePath);
        [RelayCommand] private void OpenThirdPartyNotices() => Open(ThirdPartyNoticesPath);

        private void Open(string target) => uiCommandFactory.Create<OpenWebpageCommand>(x => x.Configure(target)).Execute();
    }
}
