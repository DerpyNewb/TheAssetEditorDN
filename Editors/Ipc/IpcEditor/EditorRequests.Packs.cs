using Shared.Core.Games;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Models;
using Shared.Core.PackFiles.Utility;

namespace Editors.Ipc
{
    // The loaded packs, and files in and out of them, without the dialogs of the File menu and the File Explorer. A file
    // already there, in a pack or on disk, is replaced only when the request says so.
    public partial class EditorRequests
    {
        public const int ExportLimit = 1000;

        public record PackInfo(string Name, string? Path, bool Active, bool ReadOnly, bool Unsaved, int Files);

        IpcResponse Packs(IpcRequest request)
        {
            var action = request.Name?.Trim().ToLowerInvariant();
            if (action is null or "" or "list")
                return Data(_packFileService.GetAllPackfileContainers().Select(Describe).ToList());
            if (action is not ("create" or "open" or "activate" or "close"))
                return IpcResponse.Failure($"packs has no \"{request.Name}\"; one of list, create, open, activate, close");
            if (string.IsNullOrWhiteSpace(request.Path))
                return IpcResponse.Failure($"packs {action} needs \"path\": {(action is "create" or "open" ? "the .pack file on disk" : "the pack's name or its file")}");
            if (action == "create")
                return CreatePack(DiskPath(request.Path));
            if (action == "open")
                return OpenPack(DiskPath(request.Path));

            var pack = FindPack(request.Path);
            if (pack == null)
                return NoPack(request.Path);
            if (action == "close")
                return ClosePack(pack, request.Discard == true);
            if (pack.IsReadOnly)
                return IpcResponse.Failure($"{pack.Name} is loaded read-only; to edit it, close it and use packs open");
            _packFileService.SetActiveContainer(pack);
            return Data(Describe(pack));
        }

        PackInfo Describe(IPackFileContainer pack) => new(pack.Name, pack.SystemFilePath, pack == _packFileService.GetActiveContainer(), pack.IsReadOnly,
            pack.IsReadOnly == false && _packFileService.HasUnsavedChanges(pack), pack.GetFileCount());

        IPackFileContainer? FindPack(string key)
        {
            var packs = _packFileService.GetAllPackfileContainers();
            return packs.FirstOrDefault(x => string.Equals(x.SystemFilePath, key.Replace('/', '\\'), StringComparison.OrdinalIgnoreCase))
                ?? packs.FirstOrDefault(x => string.Equals(WithoutExtension(x.Name), WithoutExtension(key), StringComparison.OrdinalIgnoreCase));

            static string WithoutExtension(string name) => name.EndsWith(".pack", StringComparison.OrdinalIgnoreCase) ? name[..^".pack".Length] : name;
        }

        IpcResponse NoPack(string key) =>
            IpcResponse.Failure($"No loaded pack \"{key}\"; there are {string.Join(", ", _packFileService.GetAllPackfileContainers().Select(x => x.Name))}");

        static string DiskPath(string path) =>
            Path.IsPathFullyQualified(path) ? Path.GetFullPath(path) : throw new ArgumentException($"{path} is not a full path on disk");

        IpcResponse CreatePack(string path)
        {
            path = path.EndsWith(".pack", StringComparison.OrdinalIgnoreCase) ? path : path + ".pack";
            if (File.Exists(path) || _packFileService.IsPackFileLoaded(path))
                return IpcResponse.Failure($"{path} already exists; packs open opens it for editing");

            var pack = _packFileService.CreateNewPackFileContainer(Path.GetFileName(path), PackFileType.MOD);
            try
            {
                _packFileService.SavePackContainer(pack, path);
            }
            catch
            {
                _packFileService.UnloadPackContainer(pack);
                throw;
            }
            _packFileService.SetActiveContainer(pack);
            return Data(Describe(pack));
        }

        IpcResponse OpenPack(string path)
        {
            if (File.Exists(path) == false)
                return IpcResponse.Failure($"Not on disk: {path}");
            if (_packFileService.IsPackFileLoaded(path))
                return IpcResponse.Failure($"{path} is already loaded; use packs activate, or close it first if it is read-only");
            if (_packLoader.IsCaPack(path))
                return IpcResponse.Failure($"{path} is one of the game's own packs, which are never edited; load reads it");

            var pack = _packLoader.CreateFromPackFile(PackFileContainerType.Normal, path, false);
            if (_packFileService.AddContainer(pack, pack.IsReadOnly == false, addToRecent: false) == null)
                return IpcResponse.Failure($"{path} was not added; the log says why");
            return Data(Describe(pack));
        }

        IpcResponse ClosePack(IPackFileContainer pack, bool discard)
        {
            if (discard == false && Describe(pack).Unsaved)
                return IpcResponse.Failure($"{pack.Name} has unsaved changes; use savepack, or close with \"discard\": true");
            // The app would ask about these in a box, which the pipe cannot answer
            var open = _editorManager.EditorsWithFilesOf(pack);
            if (discard == false && open.Count != 0)
                return IpcResponse.Failure($"{pack.Name} has files open in {string.Join(", ", open.Select(x => x.DisplayName))}; close those tabs, or close the pack with \"discard\": true to close them with it");
            foreach (var editor in open)
                _editorManager.CloseEditorWithoutAsking(editor);
            _packFileService.UnloadPackContainer(pack);
            return _packFileService.GetAllPackfileContainers().Contains(pack) ? IpcResponse.Failure($"{pack.Name} did not close") : IpcResponse.Success();
        }

        // Files keep their names and a folder keeps its own, as the File Explorer's two Import commands do it: one undo step.
        IpcResponse Import(IpcRequest request)
        {
            if (_packFileService.GetActiveContainer() is not { } pack)
                return IpcResponse.Failure(NoActivePack);

            var folder = PathNormalization.NormalizeDirectoryPath(request.Path);
            var found = new List<(string Disk, string Folder)>();
            foreach (var path in (request.Files ?? []).Select(DiskPath).Select(Path.TrimEndingDirectorySeparator))
            {
                if (File.Exists(path))
                    found.Add((path, folder));
                else if (Directory.Exists(path))
                    found.AddRange(Directory.EnumerateFiles(path, "*", SearchOption.AllDirectories)
                        .Select(x => (x, Path.Combine(folder, Path.GetDirectoryName(Path.GetRelativePath(Path.GetDirectoryName(path) ?? path, x))!))));
                else
                    return IpcResponse.Failure($"Not on disk: {path}");
            }
            if (found.Count == 0)
                return IpcResponse.Failure("import needs \"files\": full paths of files or folders on disk");

            var paths = found.Select(x => PathNormalization.NormalizeFileName(Path.Combine(x.Folder, Path.GetFileName(x.Disk)))).ToList();
            var twice = paths.GroupBy(x => x).Where(x => x.Count() > 1).Select(x => x.Key).ToList();
            if (twice.Count != 0)
                return IpcResponse.Failure($"More than one of the files would be:\n{PackExportService.ListPaths(twice)}");
            var taken = paths.Where(pack.ContainsFile).ToList();
            if (taken.Count != 0 && request.Replace != true)
                return IpcResponse.Failure($"{pack.Name} already has these; pass \"replace\": true to replace them:\n{PackExportService.ListPaths(taken)}");

            var files = found.Select(x => new NewPackFileEntry(x.Folder, PackFile.CreateFromBytes(Path.GetFileName(x.Disk), File.ReadAllBytes(x.Disk)))).ToList();
            using (_history.Record($"Import {files.Count} file(s)", folder))
                _packFileService.AddFilesToPack(pack, files);
            return new IpcResponse { Ok = true, Files = paths, Data = Describe(pack) };
        }

        // Without a pack, each file is the copy the game would use: a mod's before the game's own.
        IpcResponse Export(IpcRequest request)
        {
            var path = PathNormalization.NormalizeDirectoryPath(request.Path).ToLowerInvariant();
            if (path.Length == 0 || string.IsNullOrWhiteSpace(request.Folder))
                return IpcResponse.Failure("export needs \"path\", a file or folder in the packs, and \"folder\", where to put it on disk");
            var folder = DiskPath(request.Folder);

            IPackFileContainer? pack = null;
            if (string.IsNullOrWhiteSpace(request.Pack) == false && (pack = FindPack(request.Pack)) == null)
                return NoPack(request.Pack);

            var parent = path.LastIndexOf('\\') + 1;
            var paths = (pack != null ? [pack] : _packFileService.GetAllPackfileContainers())
                .SelectMany(x => x.SearchPaths(path))
                .Where(x => x.Equals(path, StringComparison.OrdinalIgnoreCase) || x.StartsWith(path + "\\", StringComparison.OrdinalIgnoreCase))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            var limit = request.Limit is > 0 ? request.Limit.Value : ExportLimit;
            if (paths.Count > limit)
                return IpcResponse.Failure($"{path} holds {paths.Count} files; pass a \"limit\" of that many to export them all");
            var files = paths.Select(x => (Path: x[parent..], File: _packFileService.FindFile(x, pack))).Where(x => x.File != null).ToDictionary(x => x.Path, x => x.File!);
            if (files.Count == 0)
                return IpcResponse.Failure($"No file or folder {path} in {pack?.Name ?? "the loaded packs"}");

            var leftOut = PackExportService.FindPathsFolderCantHold(folder, files.Keys);
            leftOut.ForEach(x => files.Remove(x));
            var written = files.Keys.Select(x => Path.Combine(folder, x)).ToList();
            var taken = written.Where(File.Exists).ToList();
            if (taken.Count != 0 && request.Replace != true)
                return IpcResponse.Failure($"Already on disk; pass \"replace\": true to replace them:\n{PackExportService.ListPaths(taken)}");

            _packExport.Unpack(files, folder);
            return new IpcResponse { Ok = true, Files = written, Data = leftOut.Count == 0 ? null : new { leftOut } };
        }
    }
}
