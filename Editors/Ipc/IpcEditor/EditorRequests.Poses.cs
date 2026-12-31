using Editors.KeyframeEditor;
using GameWorld.Core.Animation;
using GameWorld.Core.Animation.Posing;
using GameWorld.Core.Commands.Bone;
using Microsoft.Xna.Framework;

namespace Editors.Ipc
{
    // Bones by value in the KeyFrame editor: read them, set them, and make one reach a point or stay on another bone. Each
    // request is one undo step. A request that cannot be done throws before it changes anything.
    public partial class EditorRequests
    {
        static IpcResponse ReadPose(AnimationKeyframeEditorViewModel editor, IpcRequest request)
        {
            var modelSpace = IsModelSpace(request.Space);
            var names = request.Bones ?? editor.Skeleton.BoneNames;
            var bones = names.Select(x => FindBone(editor, x)).ToList();
            var poses = FramesOf(editor, request.Frame, request.Frames).Select(frame => new IpcPose { Frame = frame, Bones = Read(frame) }).ToList();
            return request.Frames == null ? Data(poses[0].Bones!) : Data(poses);

            Dictionary<string, float[]> Read(int frame)
            {
                var pose = new Dictionary<string, float[]>();
                for (var i = 0; i < bones.Count; i++)
                {
                    var (p, r) = PoseEdit.Read(editor.Rider.AnimationClip!.DynamicFrames[frame], editor.Skeleton, bones[i], modelSpace);
                    pose[names[i]] = [p.X, p.Y, p.Z, r.X, r.Y, r.Z, r.W];
                }
                return pose;
            }
        }

        static IpcResponse SetPoses(AnimationKeyframeEditorViewModel editor, IpcRequest request)
        {
            if (request.Poses is not { Count: > 0 } poses || poses.Any(x => x.Bones is not { Count: > 0 }))
                throw new ArgumentException("set needs \"poses\": [{\"frame\": n or \"frames\": [first, last], \"bones\": {name: [x, y, z], [qx, qy, qz, qw] or all seven}}]");
            var modelSpace = IsModelSpace(request.Space);

            var skeleton = editor.Skeleton;
            var keys = new List<(int Frame, int Bone, (Vector3? Position, Quaternion? Rotation) Key)>();
            foreach (var pose in poses)
            {
                var values = pose.Bones!.Select(x => (Bone: FindBone(editor, x.Key), Key: Key(x.Value, x.Key))).ToList();
                foreach (var frame in FramesOf(editor, pose.Frame, pose.Frames))
                    keys.AddRange(values.Select(x => (frame, x.Bone, x.Key)));
            }

            var written = keys.GroupBy(x => x.Bone).ToDictionary(x => x.Key, x => new SortedSet<int>(x.Select(key => key.Frame)));
            // Parents first: a place in model space depends on them
            var ordered = keys.OrderBy(x => Depth(skeleton, x.Bone)).ToList();
            return Data(EditFrames(editor, written, request.Fade, "Set poses", clip =>
            {
                foreach (var (frame, bone, key) in ordered)
                    PoseEdit.Write(clip.DynamicFrames[frame], skeleton, bone, key.Position, key.Rotation, modelSpace);
            }));
        }

        static IpcResponse ReachFor(AnimationKeyframeEditorViewModel editor, IpcRequest request)
        {
            var (skeleton, clip) = (editor.Skeleton, editor.Rider.AnimationClip!);
            var bone = FindBone(editor, request.Bone ?? throw new ArgumentException("reach needs \"bone\", the bone that goes there"));
            var frames = FramesOf(editor, request.Frame, request.Frames);
            var end = request.End == null ? Pin.Create(clip.DynamicFrames[frames[0]], skeleton, bone).EndBone : FindBone(editor, request.End);
            var chain = TransformBoneCommand.InverseKinematicsChain(skeleton, bone, end);
            if (chain.Count == 0 || chain.Contains(end) == false && request.End != null)
                throw new ArgumentException($"{(request.End == null ? "Nothing" : request.End + " is no joint")} above {request.Bone} that can turn");

            var goals = Goals(editor, request, bone, chain, frames);
            var limits = editor.ActiveJointLimits;
            var (farthest, farthestFrame) = (-1f, 0);
            var written = chain.Append(bone).ToDictionary(x => x, _ => new SortedSet<int>(frames));
            var edit = EditFrames(editor, written, request.Fade, "Reach", x =>
            {
                for (var i = 0; i < frames.Count; i++)
                {
                    var miss = PoseEdit.Reach(x.DynamicFrames[frames[i]], skeleton, new Pin(bone, end, goals[i].Position), goals[i].Rotation, limits);
                    if (miss > farthest)
                        (farthest, farthestFrame) = (miss, frames[i]);
                }
            });
            return Data(new ReachResult(edit.Written, edit.Faded, farthest, farthestFrame, chain.Select(x => skeleton.BoneNames[x]).ToList(), editor.JointLimitStatus.Value));
        }

        // Where the bone goes on each frame, in model space. No rotation keeps the one it has there.
        static List<(Vector3 Position, Quaternion? Rotation)> Goals(AnimationKeyframeEditorViewModel editor, IpcRequest request, int bone, List<int> chain, List<int> frames)
        {
            var (skeleton, clip) = (editor.Skeleton, editor.Rider.AnimationClip!);
            if ((request.Target == null) == (request.Onto == null))
                throw new ArgumentException("reach needs \"target\", [x, y, z] or [x, y, z, qx, qy, qz, qw] in model space, or \"onto\", a bone to stay on");
            if (request.Target != null)
            {
                var (position, rotation) = Key(request.Target, "target");
                var goal = (position ?? throw new ArgumentException("target needs a position"), rotation);
                return frames.Select(_ => goal).ToList();
            }

            var onto = FindBone(editor, request.Onto!);
            for (var x = onto; x != -1; x = skeleton.GetParentBoneIndex(x))
            {
                if (x == bone || chain.Contains(x))
                    throw new ArgumentException($"{request.Onto} hangs from {skeleton.BoneNames[x]}, which this turns, so {request.Bone} can never reach it");
            }

            if (request.Grip != null)
            {
                var (position, rotation) = Key(request.Grip, "grip");
                var held = (position ?? throw new ArgumentException("grip needs a position"), rotation);
                return frames.Select(x => On(clip.DynamicFrames[x], held)).ToList();
            }
            if (request.GripFrame is { } gripFrame)
            {
                var held = Hold(clip.DynamicFrames[FramesOf(editor, gripFrame, null)[0]]);
                return frames.Select(x => On(clip.DynamicFrames[x], held)).ToList();
            }

            var loaded = editor.LoadedClip;
            if (loaded.DynamicFrames.Count != clip.DynamicFrames.Count)
                throw new ArgumentException("Frames were added or removed since the clip was loaded, so its grip cannot be matched frame by frame; pass \"grip\" or \"gripFrame\"");
            return frames.Select(x => On(clip.DynamicFrames[x], Hold(loaded.DynamicFrames[x]))).ToList();

            (Vector3 Position, Quaternion? Rotation) Hold(AnimationClip.KeyFrame frame)
            {
                var (p, r) = PoseEdit.Read(frame, skeleton, bone, modelSpace: true);
                var world = TransformBoneCommand.WorldTransform(frame, skeleton, onto);
                return (Vector3.Transform(p, Matrix.Invert(world)), Quaternion.Concatenate(r, Quaternion.Inverse(PoseEdit.Read(frame, skeleton, onto, modelSpace: true).Rotation)));
            }

            (Vector3 Position, Quaternion? Rotation) On(AnimationClip.KeyFrame frame, (Vector3 Position, Quaternion? Rotation) held) =>
                (Vector3.Transform(held.Position, TransformBoneCommand.WorldTransform(frame, skeleton, onto)),
                    held.Rotation is { } r ? Quaternion.Concatenate(r, PoseEdit.Read(frame, skeleton, onto, modelSpace: true).Rotation) : null);
        }

        static EditResult EditFrames(AnimationKeyframeEditorViewModel editor, Dictionary<int, SortedSet<int>> written, int? fadeFrames, string hint, Action<AnimationClip> edit)
        {
            var clip = editor.Rider.AnimationClip!;
            var fade = fadeFrames ?? 0;
            if (fade < 0 || fade > clip.DynamicFrames.Count)
                throw new ArgumentException($"fade is 0 to {clip.DynamicFrames.Count} frames");

            var frames = written.Values.SelectMany(x => x).ToHashSet();
            var touched = Enumerable.Range(0, clip.DynamicFrames.Count).Where(x => frames.Any(frame => Math.Abs(frame - x) <= fade)).ToList();
            var before = touched.ToDictionary(x => x, x => clip.DynamicFrames[x].Clone());
            editor.Pause();
            editor.ExecuteFrameEdit(clip, touched, x =>
            {
                edit(x);
                PoseEdit.Fade(x, before, written, fade);
            }, hint);
            return new EditResult(frames.Count, touched.Count - frames.Count);
        }

        static bool IsModelSpace(string? space) => space?.ToLowerInvariant() switch
        {
            null or "local" => false,
            "model" => true,
            _ => throw new ArgumentException("space is \"local\", the parent bone's (default), or \"model\""),
        };

        static int FindBone(AnimationKeyframeEditorViewModel editor, string name)
        {
            var bone = editor.Skeleton.GetBoneIndexByName(name);
            return bone >= 0 ? bone : throw new ArgumentException($"{editor.Skeleton.SkeletonName} has no {name}");
        }

        // One frame, or every frame from the first to the last, or the current one.
        static List<int> FramesOf(AnimationKeyframeEditorViewModel editor, int? frame, int[]? range)
        {
            var last = editor.Rider.AnimationClip!.DynamicFrames.Count - 1;
            if (range is not (null or [_, _]))
                throw new ArgumentException("frames is [first, last]");
            var (from, to) = range is [var a, var b] ? (a, b) : (frame ?? editor.Sheet.CurrentFrame, frame ?? editor.Sheet.CurrentFrame);
            if (from < 0 || to > last || from > to)
                throw new ArgumentException(from == to ? $"frame {from} is outside the clip, 0 to {last}" : $"frames [{from}, {to}] is no range of the clip's, 0 to {last}");
            return Enumerable.Range(from, to - from + 1).ToList();
        }

        static (Vector3? Position, Quaternion? Rotation) Key(float[] values, string name)
        {
            if (values.Length is not (3 or 4 or 7))
                throw new ArgumentException($"{name} must be [x, y, z], [qx, qy, qz, qw] or [x, y, z, qx, qy, qz, qw]");
            Quaternion? rotation = null;
            if (values is [.., var x, var y, var z, var w])
            {
                var turn = new Quaternion(x, y, z, w);
                rotation = turn.LengthSquared() > 0.5f ? Quaternion.Normalize(turn) : throw new ArgumentException($"{name} has no rotation in [{x}, {y}, {z}, {w}]");
            }
            return (values.Length == 4 ? null : new Vector3(values[0], values[1], values[2]), rotation);
        }

        static int Depth(GameSkeleton skeleton, int bone)
        {
            var depth = 0;
            while ((bone = skeleton.GetParentBoneIndex(bone)) != -1)
                depth++;
            return depth;
        }

        /// <summary>How many frames were set, and how many more the change was eased out over.</summary>
        public record EditResult(int Written, int Faded);

        /// <param name="MissedBy">How far from its goal the bone ended, in metres, on the worst frame.</param>
        public record ReachResult(int Written, int Faded, float MissedBy, int MissedMostOnFrame, List<string> Turned, string JointLimits);
    }
}
