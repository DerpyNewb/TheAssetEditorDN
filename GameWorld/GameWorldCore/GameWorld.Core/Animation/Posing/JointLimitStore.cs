using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using GameWorld.Core.Services;
using Microsoft.Xna.Framework;
using Serilog;
using Shared.CoreLog;
using Shared.Core.Misc;
using Shared.Core.PackFiles.Models.Containers;
using Shared.Core.PackFiles.Utility;
using Shared.GameFormats.Animation;

namespace GameWorld.Core.Animation.Posing
{
    /// <summary>
    /// Joint limits measured from CA's clips, cached per skeleton. <c>&lt;skeleton&gt;.json</c> holds the measured limits and the
    /// stamp of the CA packs they came from, so a game patch makes them stale; <c>&lt;skeleton&gt;.overrides.json</c> holds the
    /// author's per-bone changes, which a re-measure never touches. Both are keyed by bone name, not index. A skeleton CA has no
    /// clips for borrows the limits of the CA skeletons it was made from, and has an overrides file at most.
    /// </summary>
    public sealed class JointLimitStore(ISkeletonAnimationLookUpHelper lookup, string folder)
    {
        public static string DefaultFolder => Path.Combine(DirectoryHelper.ApplicationDirectory, "Animation", "JointLimits");

        static readonly ILogger Logger = Logging.Create<JointLimitStore>();
        static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };

        // Reading CA's 471 skeletons to find them takes a second, and putting one bone's limit back asks again
        readonly ConditionalWeakTable<GameSkeleton, List<JointLimitDonors.Donor>> _donors = [];

        sealed class LimitDto
        {
            public float TwistCenter { get; set; }
            public float TwistHalfWidth { get; set; }
            public float[] SwingMin { get; set; } = [0, 0];
            public float[] SwingMax { get; set; } = [0, 0];
        }

        sealed class FileDto
        {
            public string? Stamp { get; set; }
            /// <summary>Bone name to limit. In an overrides file a null limit means the bone is free.</summary>
            public Dictionary<string, LimitDto?> Limits { get; set; } = [];
        }

        // The name comes out of the skeleton's own file, which can hold a whole path
        string MeasuredPath(GameSkeleton skeleton) => Path.Combine(folder, PathNormalization.DiskFileName(skeleton.SkeletonName) + ".json");
        string OverridesPath(GameSkeleton skeleton) => Path.Combine(folder, PathNormalization.DiskFileName(skeleton.SkeletonName) + ".overrides.json");

        /// <summary>The cached limits with the overrides applied; null when nothing was measured, the file is unreadable or the CA packs changed.</summary>
        public JointLimits? TryLoad(GameSkeleton skeleton) => TryLoadMeasured(skeleton) ?? Borrow(skeleton, TryLoadMeasured);

        JointLimits? TryLoadMeasured(GameSkeleton skeleton)
        {
            var measured = Read(MeasuredPath(skeleton));
            if (measured?.Stamp == null || measured.Stamp != Stamp(CaReferences(skeleton)))
                return null;
            return ApplyOverrides(skeleton, ToLimits(skeleton, measured));
        }

        /// <summary>
        /// Measures every CA clip for the skeleton and caches the result. With none, measures the CA skeletons it was made from, those
        /// not cached yet. Null, with nothing written, when there are none of those either.
        /// </summary>
        public Task<JointLimits?> MeasureAsync(GameSkeleton skeleton, IProgress<int>? progress, CancellationToken cancel) =>
            Task.Run(() => Measure(skeleton, progress, cancel) ?? Borrow(skeleton, x => TryLoadMeasured(x) ?? Measure(x, progress, cancel)), cancel);

        JointLimits? Measure(GameSkeleton skeleton, IProgress<int>? progress, CancellationToken cancel)
        {
            var references = CaReferences(skeleton);
            cancel.ThrowIfCancellationRequested();
            if (references.Count == 0)
                return null;

            var measured = JointLimitMeasurer.Measure(skeleton, LoadClips(skeleton, references, progress, cancel), cancel: cancel);
            cancel.ThrowIfCancellationRequested();

            var dto = new FileDto { Stamp = Stamp(references) };
            foreach (var (bone, limit) in measured.Limits)
                dto.Limits[skeleton.BoneNames[bone]] = ToDto(limit);
            try
            {
                Write(MeasuredPath(skeleton), dto);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                // The measure is still good; only the next session pays for it again.
                Logger.Warning("Joint limits for {Skeleton} measured but not cached: {Error}", skeleton.SkeletonName, e.Message);
            }
            return ApplyOverrides(skeleton, measured);
        }

        JointLimits? Borrow(GameSkeleton skeleton, Func<GameSkeleton, JointLimits?> limitsOf)
        {
            var donors = _donors.GetValue(skeleton, FindDonors);
            if (donors.Count == 0)
                return null;

            var borrowed = new Dictionary<int, BoneLimit>();
            foreach (var donor in donors)
            {
                if (limitsOf(donor.Skeleton) is not { } limits)
                    return null;
                foreach (var (bone, theirs) in donor.Bones)
                {
                    // Its bone may have another child first, and so another axis of its own
                    if (limits.TryGet(theirs, out var limit))
                        borrowed[bone] = limit with { Axis = SwingTwist.BoneAxis(donor.Skeleton, theirs) };
                }
            }
            var source = "borrowed from " + string.Join(" and ", donors.Select(x => x.Skeleton.SkeletonName).Distinct());
            return ApplyOverrides(skeleton, new JointLimits(skeleton.SkeletonName, borrowed, source));
        }

        List<JointLimitDonors.Donor> FindDonors(GameSkeleton skeleton)
        {
            var clips = lookup.CountCaAnimationsBySkeleton();
            if (clips.ContainsKey(skeleton.SkeletonName))
                return [];
            var candidates = clips.OrderBy(x => x.Key).Select(x => (Name: x.Key, File: lookup.GetSkeletonFileFromName(x.Key), Clips: x.Value))
                .Where(x => x.File != null).Select(x => (new GameSkeleton(x.File!, null!) { SkeletonName = x.Name }, x.Clips));
            return JointLimitDonors.Find(skeleton, candidates);
        }

        /// <summary>Overrides one bone's limit; a null limit makes the bone free.</summary>
        public void SaveOverride(GameSkeleton skeleton, int bone, BoneLimit? limit)
        {
            var overrides = Read(OverridesPath(skeleton)) ?? new FileDto();
            overrides.Limits[skeleton.BoneNames[bone]] = limit == null ? null : ToDto(limit);
            Write(OverridesPath(skeleton), overrides);
        }

        /// <summary>Removes one bone's override, so its measured limit applies again.</summary>
        public void ClearOverride(GameSkeleton skeleton, int bone)
        {
            var overrides = Read(OverridesPath(skeleton));
            if (overrides != null && overrides.Limits.Remove(skeleton.BoneNames[bone]))
                Write(OverridesPath(skeleton), overrides);
        }

        // A copy taken under the lookup's lock: a pack refresh changes the list on another thread.
        List<AnimationReference> CaReferences(GameSkeleton skeleton) =>
            lookup.CopyAnimationsForSkeleton(skeleton.SkeletonName).Where(x => x.Container?.IsCaPackFile == true).ToList();

        static IEnumerable<AnimationClip> LoadClips(GameSkeleton skeleton, List<AnimationReference> references, IProgress<int>? progress, CancellationToken cancel)
        {
            var loaded = 0;
            foreach (var reference in references)
            {
                cancel.ThrowIfCancellationRequested();
                AnimationClip? clip = null;
                try
                {
                    var file = reference.Container.FindFile(reference.AnimationFile);
                    if (file != null)
                        clip = new AnimationClip(AnimationFile.Create(file), skeleton);
                }
                catch (Exception)
                {
                    // ponytail: a clip that does not parse is skipped silently; log it if limits ever look too narrow.
                }
                progress?.Report(++loaded);
                if (clip != null)
                    yield return clip;
            }
        }

        // Raise it with every change to what the measurer makes of the same clips, so files from the old one are measured again
        const int MeasurerVersion = 2;

        /// <summary>The newest write time among the CA packs the clips come from; it changes with a game patch.</summary>
        static string Stamp(List<AnimationReference> references)
        {
            var newest = references.Select(x => x.Container).Distinct().SelectMany(x => x.PathsOnDisk()).Distinct()
                .Where(File.Exists).Select(File.GetLastWriteTimeUtc)
                .DefaultIfEmpty(DateTime.MinValue).Max();
            return newest.ToString("o", CultureInfo.InvariantCulture) + "/" + references.Count + "/v" + MeasurerVersion;
        }

        JointLimits ApplyOverrides(GameSkeleton skeleton, JointLimits limits)
        {
            var overrides = Read(OverridesPath(skeleton));
            if (overrides == null)
                return limits;
            foreach (var (name, limit) in overrides.Limits)
            {
                var bone = skeleton.GetBoneIndexByName(name);
                if (bone >= 0)
                    limits = limits.WithOverride(bone, limit == null ? null : FromDto(limit));
            }
            return limits;
        }

        static JointLimits ToLimits(GameSkeleton skeleton, FileDto dto)
        {
            var limits = new Dictionary<int, BoneLimit>();
            foreach (var (name, limit) in dto.Limits)
            {
                var bone = skeleton.GetBoneIndexByName(name);
                if (bone >= 0 && limit != null)
                    limits[bone] = FromDto(limit);
            }
            return new JointLimits(skeleton.SkeletonName, limits);
        }

        static LimitDto ToDto(BoneLimit limit) => new()
        {
            TwistCenter = limit.TwistCenter,
            TwistHalfWidth = limit.TwistHalfWidth,
            SwingMin = [limit.SwingMin.X, limit.SwingMin.Y],
            SwingMax = [limit.SwingMax.X, limit.SwingMax.Y],
        };

        static BoneLimit FromDto(LimitDto dto) =>
            new(dto.TwistCenter, dto.TwistHalfWidth, new Vector2(dto.SwingMin[0], dto.SwingMin[1]), new Vector2(dto.SwingMax[0], dto.SwingMax[1]));

        static FileDto? Read(string path)
        {
            try
            {
                return File.Exists(path) ? JsonSerializer.Deserialize<FileDto>(File.ReadAllText(path), JsonOptions) : null;
            }
            catch (Exception e) when (e is JsonException or IOException)
            {
                return null;
            }
        }

        /// <summary>Written beside the target and moved over it, so a crash or a cancel never leaves half a file.</summary>
        static void Write(string path, FileDto dto)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            var temp = path + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(dto, JsonOptions));
            File.Move(temp, path, true);
        }
    }
}
