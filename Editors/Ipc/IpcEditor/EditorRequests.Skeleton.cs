using System.IO;
using GameWorld.Core.Animation;
using Shared.ByteParsing;
using Shared.Core.PackFiles.Utility;
using Shared.GameFormats.Animation;

namespace Editors.Ipc
{
    public partial class EditorRequests
    {
        const string SkeletonFolder = @"animations\skeletons\";

        /// <param name="Position">Where the bone rests, in model space. Null for a clip that leaves some bones to the skeleton.</param>
        public record BoneInfo(int Index, string Name, int Parent, float[]? Position);

        /// <param name="Matrices">The .bone_inv_trans_mats beside the skeleton; null when there is none.</param>
        public record SkeletonInfo(string Path, string Name, int BoneCount, List<string> Problems, string? Matrices, List<BoneInfo> Bones);

        // A skeleton, or the one a clip carries, read from the packs: nothing opens. Its problems are those the Skeleton editor
        // asks about before a save, and those of the file that the editor can't make.
        IpcResponse Skeleton(IpcRequest request)
        {
            var path = PathNormalization.NormalizeFileName(request.Path ?? "");
            if (path.Length != 0 && path.Contains('\\') == false)
                path = SkeletonFolder + path;
            if (path.Length != 0 && path.EndsWith(".anim", StringComparison.OrdinalIgnoreCase) == false)
                path += ".anim";
            if (path.Length == 0 || _packFileService.FindFile(path) is not { } file)
                return IpcResponse.Failure(path.Length == 0 ? "skeleton needs \"path\", an .anim in the packs or the name of one in animations/skeletons" : $"No file {path} in the loaded packs");

            var animation = AnimationFile.Create(file);
            var misplaced = animation.Bones.Where((x, i) => x.ParentId >= i || x.ParentId < -1).Select(x => x.Name).ToList();
            if (misplaced.Count != 0)
                return Data(new SkeletonInfo(path, animation.Header.SkeletonName, animation.Bones.Length,
                    [$"A bone's parent must come before it, and doesn't for: {string.Join(", ", misplaced.Take(10))}{(misplaced.Count > 10 ? $" (+{misplaced.Count - 10})" : "")}"], null, []));

            var skeleton = GameSkeleton.CreateFromAnimationFile(animation, null);
            var isGameSkeleton = path.StartsWith(SkeletonFolder, StringComparison.OrdinalIgnoreCase);
            var problems = SkeletonCheck.Find(skeleton, isGameSkeleton, skeleton.SkeletonName, Path.GetFileNameWithoutExtension(path)).Select(x => x.Describe(_localization)).ToList();
            var matricesPath = Path.ChangeExtension(path, ".bone_inv_trans_mats");
            var matrices = _packFileService.FindFile(matricesPath);
            if (isGameSkeleton && MatrixProblem(skeleton, matrices?.DataSource.ReadDataAsChunk(), matricesPath) is { } problem)
                problems.Add(problem);

            var hasPositions = isGameSkeleton || animation.AnimationParts.FirstOrDefault()?.TranslationMappings.All(x => x.HasValue) == true;
            var bones = Enumerable.Range(0, skeleton.BoneCount)
                .Where(x => request.Contains == null || skeleton.BoneNames[x].Contains(request.Contains, StringComparison.OrdinalIgnoreCase))
                .Select(x => new BoneInfo(x, skeleton.BoneNames[x], skeleton.GetParentBoneIndex(x), hasPositions ? ToArray(skeleton.GetWorldTransform(x).Translation) : null))
                .ToList();
            return Data(new SkeletonInfo(path, skeleton.SkeletonName, skeleton.BoneCount, problems, matrices == null ? null : matricesPath, bones));

            static float[] ToArray(Microsoft.Xna.Framework.Vector3 v) => [v.X, v.Y, v.Z];
        }

        // The game skins with these, so a model moves wrongly when they aren't the skeleton's.
        static string? MatrixProblem(GameSkeleton skeleton, ByteChunk? file, string path)
        {
            if (file == null)
                return $"{path} is missing; saving the skeleton in the Skeleton editor makes it";
            var stored = AnimInvMatrixFile.Create(file).MatrixList;
            if (stored.Length != skeleton.BoneCount)
                return $"{path} has {stored.Length} bones, not {skeleton.BoneCount}; saving the skeleton in the Skeleton editor makes it again";

            var made = skeleton.CreateInvMatrixFile().MatrixList;
            var differ = Enumerable.Range(0, made.Length).Where(x => Distance(stored[x], made[x]) > MatrixTolerance).Select(x => skeleton.BoneNames[x]).ToList();
            return differ.Count == 0 ? null
                : $"{path} was made for other positions of: {string.Join(", ", differ.Take(10))}{(differ.Count > 10 ? $" (+{differ.Count - 10})" : "")}; saving the skeleton in the Skeleton editor makes it again";
        }

        internal const float MatrixTolerance = 0.01f;

        // The most that any one number of the 3x4 differs by
        static float Distance(Microsoft.Xna.Framework.Matrix a, Microsoft.Xna.Framework.Matrix b) =>
            Enumerable.Range(0, 12).Max(i => Math.Abs(a[i] - b[i]));
    }
}
