using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using AssetEditor.Services;
using System.Net.Http;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Octokit;
using Shared.Core.Misc;
using Shared.Core.Services;
using Shared.Core.Settings;
using Application = System.Windows.Application;

namespace AssetEditor.ViewModels
{
    public class ReleaseNoteItem(Release release)
    {
        public string ReleaseName { get; } = $"## [{release.Name}]({release.HtmlUrl})";
        public string PublishedAt { get; } = $"{release.PublishedAt!.Value:dd MMM yyyy}";
        public string ReleaseNotes { get; } = release.Body;
    }

    public partial class UpdaterViewModel(LocalizationManager localisationManager, ApplicationSettingsService settingsService) : ObservableObject
    {
        private readonly LocalizationManager _localisationManager = localisationManager;
        private readonly ApplicationSettingsService _settingsService = settingsService;

        private readonly ILogger _logger = Logging.Create<UpdaterViewModel>();
        private Action? _closeAction;
        private CancellationTokenSource? _download;

        private List<Release> _newerReleases = [];

        [ObservableProperty] private ObservableCollection<ReleaseNoteItem> _releaseNotesItems = [];
        [ObservableProperty] private string _updateInfo = string.Empty;
        [ObservableProperty] private string? _status;
        [ObservableProperty] private double _progress;
        [ObservableProperty] private bool _isDownloading;

        public string? DownloadedRelease { get; private set; }

        public void SetReleaseInfo(List<Release> newerReleases)
        {
            _newerReleases = newerReleases;

            var latestRelease = _newerReleases[0];
            UpdateInfo = string.Format(_localisationManager.Get("UpdaterWindow.UpdateInfo"), $"DN v{ForkRelease.Current}", $"DN v{ForkRelease.Parse(latestRelease.TagName)}");

            ReleaseNotesItems.Clear();
            foreach (var release in _newerReleases)
                ReleaseNotesItems.Add(new ReleaseNoteItem(release));
        }

        [RelayCommand] private async Task Update()
        {
            if (Debugger.IsAttached)
                return;

            var latestRelease = _newerReleases[0];
            _logger.Information($"Updating AssetEditor from DN v{ForkRelease.Current} to DN v{ForkRelease.Parse(latestRelease.TagName)}");

            _download = new CancellationTokenSource();
            IsDownloading = true;
            try
            {
                var asset = latestRelease.Assets.FirstOrDefault(x => Path.GetExtension(x.Name) == ".zip")
                    ?? throw new InvalidDataException($"{latestRelease.Name} has no .zip to download.");

                var updateDirectory = DirectoryHelper.UpdateDirectory;
                if (Directory.Exists(updateDirectory))
                    Directory.Delete(updateDirectory, true);
                Directory.CreateDirectory(updateDirectory);

                var zipPath = Path.Combine(updateDirectory, asset.Name);
                await DownloadAsync(asset, zipPath, _download.Token);

                Status = _localisationManager.Get("UpdaterWindow.Unpacking");
                DownloadedRelease = await Task.Run(() => UpdateInstaller.Stage(zipPath, Path.Combine(updateDirectory, "Release")));
                _closeAction?.Invoke();
            }
            catch (OperationCanceledException)
            {
            }
            catch (Exception exception)
            {
                _logger.Error($"The update failed: {exception}");
                Status = string.Format(_localisationManager.Get("UpdaterWindow.Failed"), exception.Message);
            }
            finally
            {
                IsDownloading = false;
            }
        }

        private async Task DownloadAsync(ReleaseAsset asset, string path, CancellationToken cancellationToken)
        {
            using var client = new HttpClient();
            client.DefaultRequestHeaders.UserAgent.ParseAdd("AssetEditor");

            using var response = await client.GetAsync(asset.BrowserDownloadUrl, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            response.EnsureSuccessStatusCode();

            await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
            await using var target = File.Create(path);

            var downloadingText = _localisationManager.Get("UpdaterWindow.Downloading");
            var buffer = new byte[1 << 20];
            long received = 0;
            int read;
            while ((read = await source.ReadAsync(buffer, cancellationToken)) > 0)
            {
                await target.WriteAsync(buffer.AsMemory(0, read), cancellationToken);
                received += read;
                Progress = 100.0 * received / asset.Size;
                Status = string.Format(downloadingText, received / 1048576.0, asset.Size / 1048576.0);
            }
        }

        public static void InstallOnExit(string releaseDirectory)
        {
            var mainWindow = Application.Current.MainWindow;
            var closed = false;
            mainWindow.Closed += (_, _) => closed = true;
            mainWindow.Close();
            if (!closed)
                return;

            foreach (var path in ApplicationFolderCleaner.ClearCache(DirectoryHelper.CacheDirectory))
                Logging.Create<UpdaterViewModel>().Information($"Left '{path}' in the cache, as it couldn't be deleted");

            var startInfo = new ProcessStartInfo(Path.Combine(releaseDirectory, UpdateInstaller.UpdaterExe))
            {
                WorkingDirectory = releaseDirectory,
                ArgumentList = { UpdateInstaller.InstallArgument, Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory), releaseDirectory, Environment.ProcessId.ToString() },
            };

            if (UpdaterRequiresAdministratorPrivileges())
            {
                startInfo.UseShellExecute = true;
                startInfo.Verb = "runas";
                startInfo.WindowStyle = ProcessWindowStyle.Hidden;
            }
            else
            {
                startInfo.CreateNoWindow = true;
            }

            try
            {
                Process.Start(startInfo);
            }
            catch (Win32Exception exception)
            {
                Logging.Create<UpdaterViewModel>().Warning($"The updater did not start: {exception.Message}");
            }
        }

        public static bool UpdaterRequiresAdministratorPrivileges()
        {
            try
            {
                var currentDirectory = AppContext.BaseDirectory;
                var testFilePath = Path.Combine(currentDirectory, $"updater_admin_privileges_test{Guid.NewGuid():N}.tmp");

                using (File.Create(testFilePath, 1, FileOptions.DeleteOnClose))
                {
                }

                return false;
            }
            catch (UnauthorizedAccessException)
            {
                return true;
            }
        }

        // Not offered again at startup until a newer release than this one comes out
        [RelayCommand] public void SkipVersion()
        {
            var latestVersion = ForkRelease.Parse(_newerReleases[0].TagName);
            _logger.Information($"Skipping the update to version {latestVersion}");
            _settingsService.CurrentSettings.SkippedUpdateVersion = latestVersion?.ToString();
            _settingsService.Save();
            CloseWindowAction();
        }

        [RelayCommand] public void CloseWindowAction()
        {
            _download?.Cancel();
            _closeAction?.Invoke();
        }

        public void SetCloseAction(Action closeAction) => _closeAction = closeAction;
    }
}
