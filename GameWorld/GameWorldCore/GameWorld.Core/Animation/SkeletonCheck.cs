using Shared.Core.Services;

namespace GameWorld.Core.Animation
{
    /// <summary>Where a skeleton breaks a rule that every skeleton of the game keeps.</summary>
    public static class SkeletonCheck
    {
        public const int MaxBones = 256;   // the most in a skeleton of the game; a model's vertices name a bone by one byte

        /// <param name="Kind">Its text is "SkeletonEditor.SaveCheck." and this in the language files.</param>
        public record Problem(string Kind, params object[] Values)
        {
            public string Describe(LocalizationManager texts) => string.Format(texts.Get("SkeletonEditor.SaveCheck." + Kind), Values);
        }

        /// <param name="isGameSkeleton">Whether it is in animations\skeletons. CA's skeletons outside this folder, those of
        /// chariots and engines, do have other names inside and a second root.</param>
        /// <param name="headerName">The name inside the file.</param>
        public static List<Problem> Find(GameSkeleton skeleton, bool isGameSkeleton, string headerName, string fileName)
        {
            var problems = new List<Problem>();
            var named = skeleton.BoneNames.Where(x => string.IsNullOrWhiteSpace(x) == false).ToList();
            if (named.Count != skeleton.BoneCount)
                problems.Add(new("NoName", skeleton.BoneCount - named.Count));
            var repeated = named.GroupBy(x => x, StringComparer.OrdinalIgnoreCase).Where(x => x.Count() > 1).Select(x => x.Key).ToList();
            if (repeated.Count != 0)
                problems.Add(new("RepeatedName", List(repeated)));
            if (skeleton.BoneCount > MaxBones)
                problems.Add(new("TooManyBones", skeleton.BoneCount, MaxBones));
            if (isGameSkeleton == false)
                return problems;

            var roots = skeleton.BoneNames.Where((_, i) => skeleton.GetParentBoneIndex(i) == -1).ToList();
            if (roots.Count > 1)
                problems.Add(new("ManyRoots", List(roots)));
            if (string.Equals(headerName, fileName, StringComparison.OrdinalIgnoreCase) == false)
                problems.Add(new("HeaderName", headerName, fileName));
            return problems;

            static string List(List<string> bones) => string.Join(", ", bones.Take(10)) + (bones.Count > 10 ? $" (+{bones.Count - 10})" : "");
        }
    }
}
