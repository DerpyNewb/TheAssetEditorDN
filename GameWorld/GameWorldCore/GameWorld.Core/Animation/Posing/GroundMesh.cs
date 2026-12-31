using System;
using System.Collections.Generic;
using System.Linq;
using GameWorld.Core.Components;
using GameWorld.Core.SceneNodes;
using Microsoft.Xna.Framework;

namespace GameWorld.Core.Animation.Posing
{
    /// <summary>A shown mesh, posed on any frame of a clip, for how deep below y = 0 each bone's part of it goes.</summary>
    sealed class GroundMesh
    {
        readonly Vector4[] _positions;
        readonly (int Bone, float Weight)[][] _weights;
        // The bone each vertex is counted to; -1 for one that moves with none, which no clip can put below the ground
        readonly int[] _owner;
        readonly Func<Matrix, Matrix> _place;
        readonly int _attachedTo;

        public int VertexCount { get; }

        GroundMesh(Rmv2MeshNode node, ISceneNode model, GameSkeleton skeleton)
        {
            _attachedTo = node.AttachmentBoneResolver?.BoneIndex ?? -1;
            var parents = SceneManager.GetParentWorldMatrix(node, model.Parent);
            _place = bone => node.GetRenderLocalMatrix(bone) * parents;

            var geometry = node.Geometry;
            var weightCount = node.CanBeSkinned ? geometry.WeightCount : 0;
            _positions = new Vector4[geometry.VertexCount()];
            _weights = new (int, float)[_positions.Length][];
            _owner = new int[_positions.Length];
            for (var i = 0; i < _positions.Length; i++)
            {
                var vertex = geometry.GetVertexExtented(i);
                _positions[i] = new Vector4(vertex.Position.X, vertex.Position.Y, vertex.Position.Z, 1);
                ReadOnlySpan<float> bones = [vertex.BlendIndices.X, vertex.BlendIndices.Y, vertex.BlendIndices.Z, vertex.BlendIndices.W];
                ReadOnlySpan<float> weights = [vertex.BlendWeights.X, vertex.BlendWeights.Y, vertex.BlendWeights.Z, vertex.BlendWeights.W];
                var used = new List<(int Bone, float Weight)>();
                for (var k = 0; k < weightCount; k++)
                {
                    if (weights[k] > 0)
                        used.Add(((int)bones[k] < skeleton.BoneCount ? (int)bones[k] : -1, weights[k]));
                }
                _weights[i] = [.. used];
                _owner[i] = _attachedTo != -1 ? _attachedTo : used.Count > 0 ? used.MaxBy(x => x.Weight).Bone : -1;
            }
            VertexCount = _owner.Count(x => x != -1);
        }

        public static List<GroundMesh> Under(ISceneNode model, GameSkeleton skeleton)
        {
            var meshes = new List<GroundMesh>();
            Visit(model);
            return meshes;

            void Visit(ISceneNode node)
            {
                if (node.IsVisible == false)
                    return;
                if (node is Rmv2MeshNode mesh && new GroundMesh(mesh, model, skeleton) is { VertexCount: > 0 } posed)
                    meshes.Add(posed);
                foreach (var child in node.Children)
                    Visit(child);
            }
        }

        /// <summary>For each bone, how far below the ground its lowest vertex is; negative above it, and negative infinity for a bone with none.</summary>
        public static float[] Deepest(IReadOnlyList<GroundMesh> meshes, GameSkeleton skeleton, Matrix[] world)
        {
            var deepest = new float[skeleton.BoneCount];
            Array.Fill(deepest, float.NegativeInfinity);
            var skin = world.Select((x, i) => Matrix.Invert(skeleton.GetWorldTransform(i)) * x).ToArray();
            foreach (var mesh in meshes)
            {
                var place = mesh._place(mesh._attachedTo == -1 ? Matrix.Identity : world[mesh._attachedTo]);
                // Only the height is wanted, which is one column of each matrix
                var still = Up(place);
                var heights = skin.Select(x => Up(x * place)).ToArray();
                for (var i = 0; i < mesh._positions.Length; i++)
                {
                    if (mesh._owner[i] is var owner && owner == -1)
                        continue;
                    var (height, total) = (0f, 0f);
                    foreach (var (bone, weight) in mesh._weights[i])
                    {
                        height += weight * Vector4.Dot(mesh._positions[i], bone == -1 ? still : heights[bone]);
                        total += weight;
                    }
                    var depth = -(total > 0 ? height / total : Vector4.Dot(mesh._positions[i], still));
                    if (depth > deepest[owner])
                        deepest[owner] = depth;
                }
            }
            return deepest;

            static Vector4 Up(Matrix x) => new(x.M12, x.M22, x.M32, x.M42);
        }
    }
}
