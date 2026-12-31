using System;
using System.Linq;
using System.Text.RegularExpressions;
using Microsoft.Xna.Framework;
using static GameWorld.Core.Animation.AnimationClip;

namespace GameWorld.Core.Animation.Posing
{
    /// <summary>
    /// A hand on its forearm. Angles are in degrees against the bind pose: the twist about the forearm, positive outward on both
    /// sides, and the bend away from it. In 995 clips of CA's seven main humanoid skeletons, deaths left out, 96 percent of the
    /// frames bend and 94 percent twist no further than the easy range; for the far one it is 99 and 98.
    /// </summary>
    public sealed partial class Wrist
    {
        public const float EasyBend = 60, FarBend = 80;
        public const float EasyTwistIn = -35, EasyTwistOut = 120, FarTwistIn = -55, FarTwistOut = 135;

        // Twist is counted half a turn either way from the middle of the range, so a hand past 180 outward is not far inward
        const float TwistMiddle = (FarTwistIn + FarTwistOut) / 2;
        // How much of a straight arm's length goes down in the bind pose. The steepest of CA's humanoids has 0.88, and fore legs 0.9 to 1
        const float ForeLeg = 0.9f;

        readonly GameSkeleton _skeleton;
        readonly Vector3 _axis;
        readonly float _side;

        public int Hand { get; }
        public int Roll { get; }

        Wrist(GameSkeleton skeleton, int hand, int roll, float side)
        {
            (_skeleton, Hand, Roll, _side) = (skeleton, hand, roll, side);
            _axis = Vector3.Normalize(skeleton.Translation[hand]);
        }

        /// <summary>
        /// The wrist of a humanoid hand; null for any other bone, a beast's fore leg with the same names included.
        /// <see cref="Roll"/> is -1 when the forearm has no roll bone.
        /// </summary>
        public static Wrist? Of(GameSkeleton skeleton, int hand)
        {
            var name = HandName().Match(skeleton.BoneNames[hand]);
            var forearm = skeleton.GetParentBoneIndex(hand);
            if (name.Success == false || forearm == -1 || skeleton.BoneNames[forearm].Contains("lowerarm") == false || skeleton.Translation[hand].LengthSquared() < 1e-12f)
                return null;
            var arm = skeleton.GetWorldTransform(hand).Translation - skeleton.GetWorldTransform(Math.Max(0, skeleton.GetParentBoneIndex(forearm))).Translation;
            if (-arm.Y >= ForeLeg * arm.Length())
                return null;
            var roll = skeleton.GetDirectChildBones(forearm).Where(x => skeleton.BoneNames[x].Contains("roll")).DefaultIfEmpty(-1).First();
            return new Wrist(skeleton, hand, roll, name.Groups["side"].Value == "left" ? 1 : -1);
        }

        [GeneratedRegex("(^|_)hand_(?<side>left|right)(_0)?$")]
        private static partial Regex HandName();

        public (float Twist, float Bend) Measure(KeyFrame frame)
        {
            var (twist, swing) = Split(frame, Hand);
            return (Outward(twist), MathHelper.ToDegrees(swing.Length()));
        }

        /// <summary>How far the roll bone is twisted about the forearm, as <see cref="Measure"/> has the hand's.</summary>
        public float RollTwist(KeyFrame frame) => Outward(Split(frame, Roll).Twist);

        float Outward(float twist)
        {
            var degrees = MathHelper.ToDegrees(twist) * _side;
            return degrees <= TwistMiddle - 180 ? degrees + 360 : degrees;
        }

        /// <summary>Turns the roll bone with the hand. CA's turn as far as the hand does: the median over the clips is 0.98.</summary>
        public void TurnRoll(KeyFrame frame, float degrees)
        {
            if (Roll != -1)
                frame.Rotation[Roll] = Quaternion.Normalize(Quaternion.CreateFromAxisAngle(_axis, SwingTwist.WrapAngle(MathHelper.ToRadians(degrees * _side))) * frame.Rotation[Roll]);
        }

        /// <summary>The easy range, widened to what the hand already did.</summary>
        public static Range Easy((float Twist, float Bend) was) =>
            new(Math.Min(EasyTwistIn, was.Twist), Math.Max(EasyTwistOut, was.Twist), Math.Max(EasyBend, was.Bend));

        public static Range Far => new(FarTwistIn, FarTwistOut, FarBend);

        /// <summary>Turns the hand back into the range.</summary>
        public void Hold(KeyFrame frame, Range range)
        {
            var (twist, swing) = Split(frame, Hand);
            var (turned, bend) = (Outward(twist), MathHelper.ToDegrees(swing.Length()));
            if (range.Over((turned, bend)) <= 0)
                return;
            twist = MathHelper.ToRadians(Math.Clamp(turned, range.TwistIn, range.TwistOut) * _side);
            if (bend > range.Bend)
                swing *= range.Bend / bend;
            frame.Rotation[Hand] = Quaternion.Normalize(SwingTwist.Compose(twist, swing, _axis) * _skeleton.Rotation[Hand]);
        }

        // Against the forearm rather than in the bone's own frame, so the hand and the roll bone turn about one axis.
        (float Twist, Vector2 Swing) Split(KeyFrame frame, int bone)
        {
            SwingTwist.Decompose(frame.Rotation[bone] * Quaternion.Inverse(_skeleton.Rotation[bone]), _axis, out var twist, out var swing);
            return (twist, swing);
        }

        public readonly record struct Range(float TwistIn, float TwistOut, float Bend)
        {
            /// <summary>How many degrees outside the range; 0 or less is inside.</summary>
            public float Over((float Twist, float Bend) wrist) =>
                Math.Max(wrist.Bend - Bend, Math.Max(wrist.Twist - TwistOut, TwistIn - wrist.Twist));
        }
    }
}
