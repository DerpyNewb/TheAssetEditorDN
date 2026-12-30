using Editors.AnimationFragmentEditor;
using Editors.SuperView;
using Editors.AnimationMeta;
using Editors.SuperView.Visualisation;
using Editors.SuperView.Visualisation.Rules;
using GameWorld.Core.Animation;
using GameWorld.Core.SceneNodes;
using Microsoft.Xna.Framework;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Models;
using Shared.GameFormats.Animation;
using Shared.GameFormats.AnimationMeta.Definitions;
using Shared.GameFormats.AnimationMeta.Parsing;
using Shared.GameFormats.AnimationPack;
using Shared.GameFormats.RigidModel.Transforms;
using Test.TestingUtility.Shared;

namespace Test.AnimationMeta
{
    // DOCK_EQPT_* tags in SuperView: the prop is posed against the hand by the set's DOCK_EQUIPMENT_* animation. And TRANSFORM,
    // which turns a bone over its own times and on top of a dock.
    public class DockEquipmentTests
    {
        record Provider(GameSkeleton Skeleton) : ISkeletonProvider;

        class Fragment(List<AnimationBinEntryGenericFormat> entries) : IAnimationBinGenericFormat
        {
            public AnimationPackFileDatabase? PackFileReference => null;
            public string Name => "test";
            public string FullPath => "test";
            public string SkeletonName => "test_skeleton";
            public string MountBin => "";
            public List<AnimationBinEntryGenericFormat> Entries => entries;
        }

        static readonly Vector3 LeftGrip = new(-0.5f, 1, 0.1f);
        static readonly Vector3 RightGrip = new(0.5f, 1, 0.1f);
        static readonly Vector3 RightGrip2 = new(0.5f, 1, 0.3f);
        const int Prop = 3;

        GameSkeleton _skeleton = null!;
        AnimationClip _main = null!;
        AnimationPlayer _player = null!;
        MetaDataBuilder _builder = null!;
        Fragment _fragment = null!;

        [TearDown]
        public void TearDown() => _builder.Dispose();

        [SetUp]
        public void Setup()
        {
            var runner = new AssetEditorTestRunner([new MetaEditorPlugin(), new SuperViewPlugin(), new AnimationFragmentEditorPlugin()], forceValidateServiceScopes: false);
            runner.CreateCaContainer();
            _player = new AnimationPlayer();
            _skeleton = Skeleton(_player);
            _main = Clip(Vector3.Zero);
            _player.SetAnimation(_main, _skeleton);

            // Each hand's dock animation holds be_prop_0 10 cm in front of that hand.
            var pack = runner.CreateOutputPack();
            runner.PackFileService.AddFilesToPack(pack,
            [
                new NewPackFileEntry("animations/test", PackFile.CreateFromBytes("dock_left.anim", AnimationFile.ConvertToBytes(Clip(LeftGrip).ConvertToFileFormat(_skeleton)))),
                new NewPackFileEntry("animations/test", PackFile.CreateFromBytes("dock_right.anim", AnimationFile.ConvertToBytes(Clip(RightGrip).ConvertToFileFormat(_skeleton)))),
                new NewPackFileEntry("animations/test", PackFile.CreateFromBytes("dock_right_2.anim", AnimationFile.ConvertToBytes(Clip(RightGrip2).ConvertToFileFormat(_skeleton)))),
            ]);
            // The right hand has a second position and the left hand does not.
            _fragment = new Fragment(
            [
                new() { SlotName = "DOCK_EQUIPMENT_LEFT_HAND", AnimationFile = "animations/test/dock_left.anim" },
                new() { SlotName = "DOCK_EQUIPMENT_RIGHT_HAND", AnimationFile = "animations/test/dock_right.anim" },
                new() { SlotName = "DOCK_EQUIPMENT_RIGHT_HAND_2", AnimationFile = "animations/test/dock_right_2.anim" },
            ]);
            // The dock path uses only the pack file service.
            _builder = new MetaDataBuilder(null!, null!, null!, null!, null!, runner.PackFileService, null!);
        }

        Vector3 PropAt(float time, params ParsedMetadataAttribute[] tags) => PropWorld(time, tags).Translation;

        Matrix PropWorld(float time, params ParsedMetadataAttribute[] tags) => BoneWorld(Prop, time, tags);

        Matrix BoneWorld(int bone, float time, params ParsedMetadataAttribute[] tags)
        {
            _builder.Create(null, new ParsedMetadataFile { Version = 2, Attributes = [.. tags] }, null, new GroupNode("root"), new Provider(_skeleton), _player, _fragment);
            var frame = AnimationSampler.Sample(0, 0, _skeleton, _main, _player.AnimationRules, timeInSec: time);
            return frame.GetSkeletonAnimatedWorld(_skeleton, bone);
        }

        static Transform_v10 Turn(float degreesAboutY, Vector3 move = default, float start = 0, float end = 0, float blendIn = 0, float blendOut = 0, int bone = Prop, float length = 1) =>
            new() { TargetNode = bone, SourceNode = bone, Orientation = (Quaternion.CreateFromAxisAngle(Vector3.UnitY, MathHelper.ToRadians(degreesAboutY)) * length).ToVector4(), Position = move, StartTime = start, EndTime = end, BlendInTime = blendIn, BlendOutTime = blendOut };

        static float DegreesAboutY(Matrix world)
        {
            world.Decompose(out _, out var rotation, out _);
            var forward = Vector3.Transform(Vector3.UnitX, rotation);
            return MathHelper.ToDegrees(MathF.Atan2(-forward.Z, forward.X));
        }

        // Full strength from start to end, fading in before start and out after end. 0 to 0 with no blends is the whole clip,
        // and a tag that starts and ends at one moment with blends is a pulse, as vanilla's 2,255 and 225 of those need.
        [TestCase(0, 0, 0, 0, 0.7f, 1)]
        [TestCase(0.5f, 0.8f, 0.2f, 0.4f, 0.2f, 0)]
        [TestCase(0.5f, 0.8f, 0.2f, 0.4f, 0.35f, 0.25f)]
        [TestCase(0.5f, 0.8f, 0.2f, 0.4f, 0.4f, 0.5f)]
        [TestCase(0.5f, 0.8f, 0.2f, 0.4f, 0.45f, 0.75f)]
        [TestCase(0.5f, 0.8f, 0.2f, 0.4f, 0.65f, 1)]
        [TestCase(0.5f, 0.8f, 0.2f, 0.4f, 0.9f, 0.75f)]
        [TestCase(0.5f, 0.8f, 0.2f, 0.4f, 1.0f, 0.5f)]
        [TestCase(0.5f, 0.8f, 0.2f, 0.4f, 1.1f, 0.25f)]
        [TestCase(0.5f, 0.8f, 0.2f, 0.4f, 1.3f, 0)]
        [TestCase(1.3f, 1.3f, 0.3f, 0.3f, 1.15f, 0.5f)]
        [TestCase(1.3f, 1.3f, 0.3f, 0.3f, 1.3f, 1)]
        [TestCase(1.3f, 1.3f, 0.3f, 0.3f, 1.45f, 0.5f)]
        [TestCase(0, 0, 0, 0.3f, 0.15f, 0.5f)]
        [TestCase(0, 0, 0, 0.3f, 0.5f, 0)]
        [TestCase(0.4f, 0.6f, 0, 0, 0.3f, 0)]
        public void TransformStrength_FollowsTheTagsTimes(float start, float end, float blendIn, float blendOut, float time, float expected) =>
            Assert.That(TagWindow.Strength(start, end, blendIn, blendOut, time), Is.EqualTo(expected).Within(1e-4));

        [Test]
        public void ATimedTransform_TurnsTheBoneOnlyInsideItsWindow()
        {
            Assert.That(DegreesAboutY(PropWorld(0.2f, Turn(90, start: 0.4f, end: 0.6f))), Is.EqualTo(0).Within(0.01));
            TearDown();
            Setup();
            Assert.That(DegreesAboutY(PropWorld(0.5f, Turn(90, start: 0.4f, end: 0.6f))), Is.EqualTo(90).Within(0.01));
        }

        [Test]
        public void HalfwayThroughItsBlend_ATransformTurnsTheBoneHalfway()
        {
            var world = PropWorld(0.3f, Turn(90, new Vector3(0, 0, 0.2f), start: 0.4f, end: 0.6f, blendIn: 0.2f));
            Assert.That(DegreesAboutY(world), Is.EqualTo(45).Within(0.01));
            Assert.That(world.Translation.Z, Is.EqualTo(0.1f).Within(1e-4));
        }

        // A dock replaces the prop's whole transform, so the turn has to go on top of it. Vanilla turns docked props: the horse
        // archers' bows from 0.32 s while docked from 0, and the riders' weapons in their deaths.
        [Test]
        public void ADockedProp_TurnsAndMovesInTheHand()
        {
            var world = PropWorld(0.5f, Right(), Turn(90, new Vector3(0, 0, 0.2f)));
            Assert.That(DegreesAboutY(world), Is.EqualTo(90).Within(0.01));
            Assert.That(Vector3.Distance(world.Translation, RightGrip + new Vector3(0, 0, 0.2f)), Is.LessThan(1e-4), $"prop at {world.Translation}");
        }

        [Test]
        public void ADockedProp_IgnoresATransformOnAnotherBone()
        {
            var world = PropWorld(0.5f, Right(), Turn(90, bone: 1));
            Assert.That(DegreesAboutY(world), Is.EqualTo(0).Within(0.01));
            Assert.That(Vector3.Distance(world.Translation, RightGrip), Is.LessThan(1e-4), $"prop at {world.Translation}");
            TearDown();
            Setup();
            Assert.That(DegreesAboutY(BoneWorld(1, 0.5f, Right(), Turn(90, bone: 1))), Is.EqualTo(90).Within(0.01), "the other bone turns once");
        }

        // 298 vanilla orientations are not unit length; the bone turns, and is not scaled by it.
        [Test]
        public void AnOrientationThatIsNotUnitLength_TurnsWithoutScaling()
        {
            var world = PropWorld(0.5f, Turn(60, length: 1.2f));
            world.Decompose(out var scale, out _, out _);
            Assert.That(DegreesAboutY(world), Is.EqualTo(60).Within(0.01));
            Assert.That(scale.X, Is.EqualTo(1).Within(1e-4));
        }

        static DockEquipment Right(float start = 0, int prop = 1) => new DockEquipmentRHand_v11 { PropBoneId = prop, StartTime = start };
        static DockEquipment Left(float start = 0) => new DockEquipmentLHand_v11 { PropBoneId = 1, StartTime = start };

        // Docked to both hands from the same moment, the prop goes to the right hand in either order. Vanilla does this
        // 165 times, nearly all from 0 to 0; in all nine where the animation's own keys hold the prop rigid to one hand,
        // that hand is the right one (Tamurkhan's and the Maneater's hammers: RHAND, then LHAND). Drawn last-wins, the
        // Chaos Dwarf gunner's gatling stood up in his left hand's grip while the game held it in his right.
        [TestCase(true)]
        [TestCase(false)]
        public void DockedToBothHandsAtOnce_TheRightHandHoldsIt(bool rightFirst)
        {
            var at = rightFirst ? PropAt(0.5f, Right(), Left()) : PropAt(0.5f, Left(), Right());
            Assert.That(Vector3.Distance(at, RightGrip), Is.LessThan(1e-4), $"prop at {at}");
        }

        [Test]
        public void DockedToTheLeftHandAlone_TheLeftHandHoldsIt()
        {
            var at = PropAt(0.5f, Left());
            Assert.That(Vector3.Distance(at, LeftGrip), Is.LessThan(1e-4), $"prop at {at}");
        }

        // Another prop going to the right hand at the same moment leaves this one in the left.
        [Test]
        public void AnotherPropToTheRightHand_LeavesThisOneInTheLeft()
        {
            var at = PropAt(0.5f, Left(), Right(prop: 2));
            Assert.That(Vector3.Distance(at, LeftGrip), Is.LessThan(1e-4), $"prop at {at}");
        }

        // A left-hand dock that starts later is a hand-over, not a tie: it still takes the prop when it starts.
        [Test]
        public void HandedToTheLeftHandLater_TheLeftHandTakesItThen()
        {
            var at = PropAt(0.6f, Right(), Left(start: 0.5f));
            Assert.That(Vector3.Distance(at, LeftGrip), Is.LessThan(1e-4), $"prop at {at}");
        }

        // DOCK_EQPT_RHAND_2 (171 vanilla tags) holds the prop in the set's second right-hand position. SuperView drew it in the first.
        [Test]
        public void ASecondPositionDock_UsesTheSetsSecondPosition()
        {
            var at = PropAt(0.5f, new DockEquipmentRHand2_v11 { PropBoneId = 1 });
            Assert.That(Vector3.Distance(at, RightGrip2), Is.LessThan(1e-4), $"prop at {at}");
            TearDown();
            Setup();
            at = PropAt(0.5f, Right());
            Assert.That(Vector3.Distance(at, RightGrip), Is.LessThan(1e-4), $"the first position's tag, prop at {at}");
        }

        // A set with no second position draws the first instead, as a first-position tag already falls back to the second.
        [Test]
        public void ASecondPositionDock_InASetWithoutOne_UsesTheFirst()
        {
            var at = PropAt(0.5f, new DockEquipmentLHand2_v11 { PropBoneId = 1 });
            Assert.That(Vector3.Distance(at, LeftGrip), Is.LessThan(1e-4), $"prop at {at}");
        }

        // A second-position tag is still a hand, so the right hand wins a tie with it as it does between first positions.
        [TestCase(true)]
        [TestCase(false)]
        public void ASecondPositionLeftDock_TiedWithARightDock_TheRightHandHoldsIt(bool rightFirst)
        {
            var left = new DockEquipmentLHand2_v11 { PropBoneId = 1 };
            var at = rightFirst ? PropAt(0.5f, Right(), left) : PropAt(0.5f, left, Right());
            Assert.That(Vector3.Distance(at, RightGrip), Is.LessThan(1e-4), $"prop at {at}");
        }

        // Troy's right-hand, waist, back and WEAPON_* classes inherited the left hand's, so SuperView would have docked a Troy
        // file's right-hand prop in the left hand. Every dock class now poses with its own tag's slot and bone.
        [Test]
        public void EveryDockClass_PosesWithItsOwnTagsSlot()
        {
            var expected = new Dictionary<string, (string Slot, string Bone)>
            {
                ["DOCK_EQPT_RHAND"] = ("DOCK_EQUIPMENT_RIGHT_HAND", "hand_right"),
                ["DOCK_EQPT_RHAND_2"] = ("DOCK_EQUIPMENT_RIGHT_HAND_2", "hand_right"),
                ["DOCK_EQPT_LHAND"] = ("DOCK_EQUIPMENT_LEFT_HAND", "hand_left"),
                ["DOCK_EQPT_LHAND_2"] = ("DOCK_EQUIPMENT_LEFT_HAND_2", "hand_left"),
                ["DOCK_EQPT_RWAIST"] = ("DOCK_EQUIPMENT_RIGHT_WAIST", "root"),
                ["DOCK_EQPT_LWAIST"] = ("DOCK_EQUIPMENT_LEFT_WAIST", "root"),
                ["DOCK_EQPT_BACK"] = ("DOCK_EQUIPMENT_BACK", "spine_2"),
                ["WEAPON_HIP"] = ("", ""),
                ["WEAPON_RHAND"] = ("", ""),
                ["WEAPON_LHAND"] = ("", ""),
                ["WEAPON_ON"] = ("", ""),
            };
            var classes = typeof(DockEquipment).Assembly.GetTypes()
                .Where(x => typeof(DockEquipment).IsAssignableFrom(x) && !x.IsAbstract)
                .SelectMany(x => x.GetCustomAttributes(typeof(MetaDataAttribute), false).Cast<MetaDataAttribute>().Select(a => (Type: x, Tag: a.Name)))
                .ToList();
            var wrong = classes
                .Select(x => (x.Type, Want: expected[x.Tag], Dock: (DockEquipment)Activator.CreateInstance(x.Type)!))
                .Where(x => x.Dock.AnimationSlotName != x.Want.Slot || x.Dock.SkeletonNameAlternatives.Single() != x.Want.Bone)
                .Select(x => $"{x.Type.Name}: {x.Dock.AnimationSlotName} on {string.Join(",", x.Dock.SkeletonNameAlternatives)}");

            Assert.That(classes, Has.Count.EqualTo(34), "dock classes checked");
            Assert.That(wrong, Is.Empty);
        }

        // animroot, the two hands, and be_prop_0 at the origin.
        static GameSkeleton Skeleton(AnimationPlayer player)
        {
            var bones = new (string Name, int Parent, Vector3 At)[]
            {
                ("animroot", -1, Vector3.Zero), ("hand_left", 0, new Vector3(-0.5f, 1, 0)), ("hand_right", 0, new Vector3(0.5f, 1, 0)), ("be_prop_0", 0, Vector3.Zero),
            };
            var file = new AnimationFile();
            file.Header.SkeletonName = "test_skeleton";
            file.Bones = bones.Select((b, i) => new AnimationFile.BoneInfo { Id = i, Name = b.Name, ParentId = b.Parent }).ToArray();
            var frame = new AnimationFile.Frame();
            foreach (var b in bones)
            {
                frame.Transforms.Add(new RmvVector3(b.At.X, b.At.Y, b.At.Z));
                frame.Quaternion.Add(new RmvVector4(0, 0, 0, 1));
            }
            var part = new AnimationFile.AnimationPart();
            part.DynamicFrames.Add(frame);
            file.AnimationParts.Add(part);
            return new GameSkeleton(file, player);
        }

        // The skeleton's pose with be_prop_0 at `prop`, two frames over a second.
        static AnimationClip Clip(Vector3 prop)
        {
            var clip = new AnimationClip();
            for (var i = 0; i < 2; i++)
                clip.DynamicFrames.Add(new AnimationClip.KeyFrame
                {
                    Position = [Vector3.Zero, new Vector3(-0.5f, 1, 0), new Vector3(0.5f, 1, 0), prop],
                    Rotation = [Quaternion.Identity, Quaternion.Identity, Quaternion.Identity, Quaternion.Identity],
                    Scale = [Vector3.One, Vector3.One, Vector3.One, Vector3.One],
                });
            clip.PlayTimeInSec = 1;
            return clip;
        }
    }
}
