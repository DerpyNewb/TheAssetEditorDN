using System.IO;
using Editors.Shared.Core.ImportExport;
using Microsoft.Extensions.DependencyInjection;
using Shared.Core.ErrorHandling;
using Shared.Core.PackFiles.Models;
using Shared.Core.PackFiles.Models.FileSources;
using Shared.Core.PackFiles.Utility;

namespace Editors.Ipc
{
    // import and export through the converters of the Import and Export windows, such as glTF and Blender. They run off the UI
    // thread and can take a minute, so these answer as render does.
    public partial class EditorRequests
    {
        public static bool TakesLonger(IpcRequest request) =>
            Is(request, "render") || Is(request, "import") && request.Convert == true || Is(request, "export") && string.IsNullOrWhiteSpace(request.Format) == false;

        static bool Is(IpcRequest request, string action) => string.Equals(request.Action?.Trim(), action, StringComparison.OrdinalIgnoreCase);

        public async Task<IpcResponse> HandleLongerAsync(IpcRequest request)
        {
            try
            {
                return Is(request, "render") ? await RenderAsync(request) : Is(request, "import") ? await ImportConverted(request) : await ExportConverted(request);
            }
            catch (Exception e)
            {
                Logging.Create<EditorRequests>().Here().Error(e, $"IPC {request.Action} failed");
                return IpcResponse.Failure($"{request.Action} failed: {Messages(e)}");
            }
        }

        static string Messages(Exception e) => e.InnerException == null || e.Message.Contains(e.InnerException.Message) ? e.Message : $"{e.Message} {Messages(e.InnerException)}";

        async Task<IpcResponse> ExportConverted(IpcRequest request)
        {
            if (string.IsNullOrWhiteSpace(request.Path) || string.IsNullOrWhiteSpace(request.Folder))
                return IpcResponse.Failure("export needs \"path\", a file in the packs, and \"folder\", where to put it on disk");
            IPackFileContainer? pack = null;
            if (string.IsNullOrWhiteSpace(request.Pack) == false && (pack = FindPack(request.Pack)) == null)
                return NoPack(request.Pack);
            var path = PathNormalization.NormalizeFileName(request.Path);
            if (_packFileService.FindFile(path, pack) is not { } file)
                return IpcResponse.Failure($"No file {path} in {pack?.Name ?? "the loaded packs"}; with a \"format\", export takes one file");

            var extension = "." + request.Format!.Trim().TrimStart('.').ToLowerInvariant();
            var all = _services.GetServices<IExporterViewModel>().Select(x => (Converter: x, Support: x.CanExportFile(file))).Where(x => x.Support != ExportSupportEnum.NotSupported).ToList();
            var fitting = all.Where(x => Extensions(x.Converter).Contains(extension) && Named(x.Converter.DisplayName, request)).ToList();
            if (fitting.Count == 0)
                return IpcResponse.Failure(all.Count == 0 ? $"Nothing converts {file.Name}"
                    : $"Nothing converts {file.Name} to {extension}{(string.IsNullOrWhiteSpace(request.Name) ? "" : $" under the name \"{request.Name}\"")}; there are {string.Join(", ", all.Select(x => $"{x.Converter.DisplayName} ({string.Join(", ", Extensions(x.Converter))})"))}");
            // The Export window's own pick
            var converter = (fitting.LastOrDefault(x => x.Support == ExportSupportEnum.HighPriority) is { Converter: { } preferred } ? preferred : fitting[0].Converter);

            var folder = DiskPath(request.Folder);
            // A converter writes textures beside the model under names of its own, so what it would replace isn't known before
            if (request.Replace != true && Directory.Exists(folder) && Directory.EnumerateFileSystemEntries(folder).Any())
                return IpcResponse.Failure($"{folder} is not empty, and a conversion can write more than one file; give another folder, or \"replace\": true to let it replace files there");
            Directory.CreateDirectory(folder);
            var before = FilesIn(folder);
            var output = Path.Combine(folder, Path.GetFileNameWithoutExtension(PathNormalization.DiskFileName(file.Name)) + extension);
            var notes = await Task.Run(() =>
            {
                converter.Initialize(file);
                SetOptions(converter, request);
                return converter.ExecuteUnattended(file, output, request.Animations ?? []);
            });

            var written = FilesIn(folder).Where(x => before.TryGetValue(x.Key, out var time) == false || time != x.Value).Select(x => x.Key)
                .OrderByDescending(x => x.Equals(output, StringComparison.OrdinalIgnoreCase)).ToList();
            if (written.Count == 0 || written[0].Equals(output, StringComparison.OrdinalIgnoreCase) == false)
                return IpcResponse.Failure($"{converter.DisplayName} did not write {output}; the log says why");
            return new IpcResponse { Ok = true, Files = written, Data = new { converter = converter.DisplayName, notes } };

            static Dictionary<string, DateTime> FilesIn(string folder) => new DirectoryInfo(folder)
                .EnumerateFiles("*", new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true })
                .ToDictionary(x => x.FullName, x => x.LastWriteTimeUtc, StringComparer.OrdinalIgnoreCase);

            // ".gltf" and ".glb" of "glTF (*.gltf)|*.gltf|Binary glTF (*.glb)|*.glb"
            static IEnumerable<string> Extensions(IExporterViewModel converter) =>
                converter.OutputFilter.Split('|').Where((_, i) => i % 2 == 1).SelectMany(x => x.Split(';')).Select(x => x.Trim().TrimStart('*').ToLowerInvariant());
        }

        static bool Named(string converter, IpcRequest request) =>
            string.IsNullOrWhiteSpace(request.Name) || converter.Contains(request.Name.Trim(), StringComparison.OrdinalIgnoreCase);

        static void SetOptions(object converter, IpcRequest request)
        {
            foreach (var (name, value) in request.Values ?? [])
                ViewModelPaths.Set(converter, name, value);
        }

        // One undo step per file, as the Import window makes it. Nothing goes in when a file has no converter or an option is
        // wrong; after that the first file that fails stops the rest.
        async Task<IpcResponse> ImportConverted(IpcRequest request)
        {
            if (_packFileService.GetActiveContainer() is not { } pack)
                return IpcResponse.Failure(NoActivePack);
            var paths = (request.Files ?? []).Select(DiskPath).ToList();
            if (paths.Count == 0)
                return IpcResponse.Failure("import needs \"files\": full paths of files on disk");
            if (paths.FirstOrDefault(x => File.Exists(x) == false) is { } missing)
                return IpcResponse.Failure($"Not a file on disk: {missing}");

            var folder = PathNormalization.NormalizeDirectoryPath(request.Path ?? "");
            var (imported, reports) = (new List<string>(), new List<object>());
            var ready = new List<(string Path, PackFile Source, IImporterViewModel Converter)>();
            foreach (var path in paths)
            {
                var source = new PackFile(path, new FileSystemSource(path));
                var all = _services.GetServices<IImporterViewModel>().ToList();
                var fitting = all.Select(x => (Converter: x, Support: x.CanImportFile(source))).Where(x => x.Support != ImportSupportEnum.NotSupported && Named(x.Converter.DisplayName, request)).ToList();
                if (fitting.Count == 0)
                    return Failed(path, $"nothing converts it; the converters take {string.Join(", ", all.SelectMany(x => x.InputExtensions).Distinct())}");
                var converter = fitting.LastOrDefault(x => x.Support == ImportSupportEnum.HighPriority) is { Converter: { } preferred } ? preferred : fitting[0].Converter;
                try
                {
                    await Task.Run(() => converter.Initialize(source));
                    SetOptions(converter, request);
                }
                catch (Exception e)
                {
                    return Failed(path, Messages(e));
                }
                ready.Add((path, source, converter));
            }

            foreach (var (path, source, converter) in ready)
            {
                ImportResult result;
                try
                {
                    result = await Task.Run(() =>
                    {
                        // Again, as a plugin's converter can be one object for every file
                        converter.Initialize(source);
                        SetOptions(converter, request);
                        PackFileDispatcherWriter.UndoStep.Value = () => _history.Record($"Import {Path.GetFileName(path)}", folder);
                        return converter.ExecuteUnattended(source, folder, pack, _settings.CurrentSettings.ActiveGame, request.Replace == true, CancellationToken.None);
                    });
                }
                catch (Exception e)
                {
                    Logging.Create<EditorRequests>().Here().Error(e, $"IPC import of {path} failed");
                    return Failed(path, Messages(e));
                }
                if (_packFileService.GetAllPackfileContainers().Contains(pack) == false)
                    return IpcResponse.Failure($"{pack.Name} was closed while {Path.GetFileName(path)} was converted, and nothing of this import is in the packs");
                if (result.Succeeded == false)
                    return Failed(path, string.Join("\n", result.Errors) + (result.Exception?.InnerException is { } inner ? $" {Messages(inner)}" : ""));
                imported.AddRange(result.OutputPaths);
                reports.Add(new { file = path, converter = converter.DisplayName, result.Warnings, details = result.Details.Select(x => $"{x.Heading} {string.Join("; ", x.Items)}") });
            }
            return new IpcResponse { Ok = true, Files = imported, Data = new { pack = Describe(pack), converted = reports } };

            IpcResponse Failed(string path, string why) => new()
            {
                Error = $"{Path.GetFileName(path)} was not imported: {why}{(imported.Count == 0 ? "" : $"\nImported before it:\n{PackExportService.ListPaths(imported)}")}",
                Files = imported.Count == 0 ? null! : imported,
            };
        }
    }
}
