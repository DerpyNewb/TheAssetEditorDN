using System.Diagnostics;
using System.Runtime.InteropServices;
using Octokit;
using Shared.Core.Services;

namespace AssetEditorUpdater
{
    public class AssetEditorUpdater
    {
        private const uint MessageBoxIconError = 0x10;
        private const uint MessageBoxTopmost = 0x40000;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int MessageBox(nint owner, string text, string caption, uint type);

        public static async Task Main(string[] args)
        {
            if (args.Length == 4 && args[0] == UpdateInstaller.InstallArgument)
            {
                InstallDownloadedRelease(args[1], args[2], int.Parse(args[3]));
                return;
            }

            // The first time the updater is run it should be from the installation directory (with no args)
            // so we use the app's base directory to get the installation directory. When we rerun the updater
            // from the update directory we pass the installation directory as an arg and access it that way.
            var currentDirectory = AppContext.BaseDirectory;
            var userDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            var updateDirectory = Path.Combine(userDirectory, "AssetEditor", "Temp", "Update");

            var isInitialLaunch = args.Length == 0;
            var installationDirectory = isInitialLaunch ? currentDirectory : args[0];

            Console.WriteLine($"Running updater from {currentDirectory}.");

            if (isInitialLaunch)
                RelaunchFromUpdateDirectory(updateDirectory, installationDirectory);
            else
                await UpdateAsync(installationDirectory, updateDirectory);
        }

        private static void InstallDownloadedRelease(string installationDirectory, string releaseDirectory, int assetEditorProcessId)
        {
            try
            {
                using var assetEditor = Process.GetProcessById(assetEditorProcessId);
                assetEditor.WaitForExit(TimeSpan.FromMinutes(1));
            }
            catch (ArgumentException)
            {
            }

            try
            {
                UpdateInstaller.Install(installationDirectory, releaseDirectory);
            }
            catch (Exception exception)
            {
                MessageBox(0, $"AssetEditor couldn't be updated.\n\n{exception.Message}", "AssetEditor update", MessageBoxIconError | MessageBoxTopmost);
            }

            var assetEditorPath = Path.Combine(installationDirectory, UpdateInstaller.AssetEditorExe);
            if (File.Exists(assetEditorPath))
                LaunchAssetEditor(installationDirectory, assetEditorPath);
        }

        private static void RelaunchFromUpdateDirectory(string updateDirectory, string installationDirectory)
        {
            Console.WriteLine($"Copying updater to {updateDirectory} and relaunching...");

            if (!Directory.Exists(updateDirectory))
                Directory.CreateDirectory(updateDirectory);

            var currentUpdaterPath = Path.Combine(installationDirectory, UpdateInstaller.UpdaterExe);
            var newUpdaterPath = Path.Combine(updateDirectory, UpdateInstaller.UpdaterExe);
            File.Copy(currentUpdaterPath, newUpdaterPath, true);

            LaunchUpdater(newUpdaterPath, updateDirectory, installationDirectory);
        }

        private static void LaunchUpdater(string updaterPath, string workingDirectory, string installationDirectory)
        {
            var processStartInfo = new ProcessStartInfo
            {
                FileName = updaterPath,
                WorkingDirectory = workingDirectory,
                UseShellExecute = false,
                ArgumentList = { installationDirectory }
            };
            Process.Start(processStartInfo);
        }

        private static async Task UpdateAsync(string installationDirectory, string updateDirectory)
        {
            var latestRelease = await GetLatestReleaseAsync();
            if (latestRelease == null)
                return;

            // This updater was copied out of the installation it updates, so the DN version it was built with is the installed one.
            var installedVersion = ForkRelease.Current;
            var latestVersion = ForkRelease.Parse(latestRelease.TagName)!;
            if (installedVersion >= latestVersion)
            {
                Console.WriteLine("No update required.");
                return;
            }

            Console.WriteLine($"Updating AssetEditor from version {installedVersion} to {latestVersion}.");

            var asset = GetAsset(latestRelease);
            var assetPath = Path.Combine(updateDirectory, asset.Name);
            var downloadResult = await DownloadAssetAsync(asset.BrowserDownloadUrl, assetPath);
            if (downloadResult == false)
                return;

            try
            {
                Console.WriteLine($"Installing the update into {installationDirectory}...");
                var releaseDirectory = UpdateInstaller.Stage(assetPath, Path.Combine(updateDirectory, "Release"));
                UpdateInstaller.Install(installationDirectory, releaseDirectory);
                Console.WriteLine("Update complete.");
            }
            catch (Exception exception)
            {
                Console.WriteLine($"AssetEditor couldn't be updated. {exception.Message}");
            }

            var assetEditorPath = Path.Combine(installationDirectory, UpdateInstaller.AssetEditorExe);
            if (File.Exists(assetEditorPath))
                LaunchAssetEditor(installationDirectory, assetEditorPath);

            Console.WriteLine("Press any key to close.");
            Console.ReadKey();
        }

        private static async Task<Release?> GetLatestReleaseAsync()
        {
            try
            {
                var gitHubClient = new GitHubClient(new ProductHeaderValue("AssetEditor"));
                var releases = await gitHubClient.Repository.Release.GetAll(ForkRelease.Owner, ForkRelease.Repository);
                return ForkRelease.Newer(releases.Where(x => !x.Prerelease && !x.Draft), x => x.TagName, new Version()).FirstOrDefault();
            }
            catch (ApiException exception)
            {
                Console.WriteLine($"Unable to retrieve latest release from GitHub: {exception.Message}");
                return null;
            }
        }

        private static ReleaseAsset GetAsset(Release latestRelease)
        {
            var archives = latestRelease.Assets.Where(x => Path.GetExtension(x.Name) == ".zip").ToList();
            if (archives.Count != 1)
                throw new InvalidOperationException($"Expected 1 .zip asset, found {archives.Count}.");

            return archives[0];
        }

        private static async Task<bool> DownloadAssetAsync(string downloadUrl, string downloadPath)
        {
            Console.WriteLine("Downloading the latest release...");

            try
            {
                using var client = new HttpClient();
                client.DefaultRequestHeaders.UserAgent.ParseAdd("AssetEditor_instance");

                using var response = await client.GetAsync(downloadUrl, HttpCompletionOption.ResponseHeadersRead);
                response.EnsureSuccessStatusCode();

                await using var responseStream = await response.Content.ReadAsStreamAsync();
                await using var fileStream = new FileStream(downloadPath, System.IO.FileMode.Create, FileAccess.Write, FileShare.None);
                await responseStream.CopyToAsync(fileStream);

                return true;
            }
            catch
            {
                Console.WriteLine("Unable to download latest release from Github.");
                return false;
            }
        }

        private static void LaunchAssetEditor(string installationDirectory, string assetEditorPath)
        {
            Console.WriteLine("Relaunching AssetEditor...");

            // We launch using explorer.exe as that ensures admin priveliges aren't used as they
            // would otherwise automatically be used if the AssetEditorUpdater.exe required them.
            var processStartInfo = new ProcessStartInfo
            {
                FileName = "explorer.exe",
                WorkingDirectory = installationDirectory,
                UseShellExecute = true,
                Arguments = $"\"{assetEditorPath}\"".Trim()
            };
            Process.Start(processStartInfo);
        }
    }
}
