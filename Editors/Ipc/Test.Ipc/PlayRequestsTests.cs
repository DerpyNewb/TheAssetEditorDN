using System.Text.Json;
using Editors.Ipc;
using Editors.SuperView;
using Microsoft.Extensions.DependencyInjection;
using Shared.Core.Editors;
using Shared.GameFormats.AnimationPack;
using Test.TestingUtility.Shared;
using Test.TestingUtility.TestUtility;

namespace Test.Ipc
{
    // The play action: an animation set and a slot of it in SuperView, on Throt.
    public class PlayRequestsTests
    {
        const string Throt = @"variantmeshes\variantmeshdefinitions\skv_throt.variantmeshdefinition";
        const string Set = @"animations/database/battle/bin/hu17_dlc16_throt.bin";

        AssetEditorTestRunner _runner = null!;
        IIpcRequestHandler _handler = null!;
        SuperViewViewModel _superView = null!;

        [SetUp]
        public void Load()
        {
            _runner = new AssetEditorTestRunner([new IpcPlugin(), new SuperViewPlugin()], forceValidateServiceScopes: false);
            _runner.CreateCaContainer();
            _runner.LoadPackFile(PathHelper.GetDataFile("Throt.pack"), true);
            _handler = _runner.ServiceProvider.GetRequiredService<IIpcRequestHandler>();
            Assert.That(Send(new IpcRequest { Action = "open", Path = Throt, OpenWith = "SuperView" }).Ok, Is.True);
            _superView = (SuperViewViewModel)_runner.ServiceProvider.GetRequiredService<IEditorManager>().GetCurrentEditor()!;
        }

        [TearDown]
        public void DisposeRunner()
        {
            Assert.That(_runner.Dialogs.Invocations.Select(x => x.Method.Name), Is.All.EqualTo("ShowWaitCursor"));
            _runner.Dispose();
        }

        IpcResponse Send(IpcRequest request) => _handler.HandleAsync(request, CancellationToken.None).GetAwaiter().GetResult();

        JsonElement Play(Action<IpcRequest>? set = null)
        {
            var request = new IpcRequest { Action = "play" };
            set?.Invoke(request);
            var reply = Send(request);
            Assert.That(reply.Ok, Is.True, reply.Error);
            return JsonSerializer.SerializeToElement(reply.Data);
        }

        string? Error(Action<IpcRequest> set)
        {
            var request = new IpcRequest { Action = "play" };
            set(request);
            return Send(request).Error;
        }

        [Test]
        public void ASetAndASlot_ArePickedInOneCall_AndPlay()
        {
            var playing = Play(x => (x.Set, x.Slot) = (Set, "attack_5"));

            Assert.That(playing.GetProperty("set").GetString(), Is.EqualTo(Set.Replace('/', '\\')).Or.EqualTo(Set));
            Assert.That(playing.GetProperty("slot").GetProperty("Slot").GetString(), Is.EqualTo("ATTACK_5"));
            Assert.That(playing.GetProperty("frames").GetInt32(), Is.GreaterThan(10));
            Assert.That(playing.GetProperty("animation").GetString(), Does.Contain("attack_05"));
            var rat = _superView.SceneObjects[0];
            Assert.That(rat.FragAndSlotSelection.FragmentSlotList.SelectedItem?.SlotName, Is.EqualTo("ATTACK_5"));
            Assert.That(rat.FragAndSlotSelection.FragmentSlotList.SelectedItem,
                Is.SameAs(rat.FragAndSlotSelection.FragmentSlotList.PossibleValues.ElementAtOrDefault(playing.GetProperty("slot").GetProperty("Index").GetInt32())), "a row of the editor's own list");
            Assert.That(rat.Data.AnimationClip?.DynamicFrames, Has.Count.EqualTo(playing.GetProperty("frames").GetInt32()));
            Assert.That(_superView.MetaEditor.Tags, Is.Not.Empty, "the slot's meta came with it");

            Assert.That(Play(x => x.Slot = "STAND_IDLE_1").GetProperty("slot").GetProperty("Slot").GetString(), Is.EqualTo("STAND_IDLE_1"), "the set stays picked");
        }

        [Test]
        public void WithNothingToPick_ItListsTheSetsAndTheSlots()
        {
            Assert.That(Play().GetProperty("sets").EnumerateArray().Select(x => x.GetString()!.Replace('\\', '/')), Does.Contain(Set));
            Assert.That(Play().GetProperty("slots").GetArrayLength(), Is.Zero);

            Play(x => x.Set = "hu17_dlc16_throt");
            var slots = Play(x => x.Contains = "ATTACK_5").GetProperty("slots").EnumerateArray().ToList();

            Assert.That(slots.Select(x => x.GetProperty("Slot").GetString()), Is.Not.Empty.And.All.Contain("ATTACK_5"));
            Assert.That(Play(x => x.Limit = 3).GetProperty("slots").GetArrayLength(), Is.EqualTo(3));
            Assert.That(Send(new IpcRequest { Action = "play", Limit = 3 }).Truncated, Is.True);
        }

        [Test]
        public void AVariantOfASlot_IsPickedByItsIndex()
        {
            // Throt's sets have one animation per slot, so one is added as a WH3 set lists a second
            Play(x => x.Set = Set);
            var lists = _superView.SceneObjects[0].FragAndSlotSelection;
            var rows = lists.FragmentSlotList.PossibleValues.ToList();
            var first = rows.First(x => x.SlotName == "ATTACK_5");
            var variant = new AnimationBinEntryGenericFormat { SlotName = first.SlotName, AnimationFile = first.AnimationFile, Index = 1 };
            lists.FragmentSlotList.UpdatePossibleValues([.. rows, variant]);
            var row = rows.Count;

            var playing = Play(x => x.Slot = row.ToString());

            Assert.That(lists.FragmentSlotList.SelectedItem, Is.SameAs(variant));
            Assert.That(playing.GetProperty("slot").GetProperty("Index").GetInt32(), Is.EqualTo(row));
            Assert.That(Play(x => x.Slot = variant.SlotName).GetProperty("slot").GetProperty("Index").GetInt32(), Is.LessThan(row), "by its name it is the first of them");
            Assert.That(Play(x => x.Slot = "[1] ATTACK_5").GetProperty("slot").GetProperty("Index").GetInt32(), Is.EqualTo(row));
            Assert.That(Error(x => x.Slot = "99999"), Does.Contain("has no slot 99999"));
        }

        [Test]
        public void AnotherSet_DropsTheSlotOfTheOneBefore_AndAWrongSlotChangesNothing()
        {
            var other = Play().GetProperty("sets").EnumerateArray().Select(x => x.GetString()!).First(x => x.Replace('\\', '/') != Set);
            var before = Play(x => (x.Set, x.Slot) = (Set, "ATTACK_5"));

            Assert.That(Error(x => (x.Set, x.Slot) = (other, "no_such_slot")), Does.Contain("no_such_slot"));
            Assert.That(Error(x => (x.Set, x.Slot) = (other, "99999")), Does.Contain("has no slot 99999"));
            Assert.That(Play().GetProperty("set").GetString(), Is.EqualTo(before.GetProperty("set").GetString()));
            Assert.That(Play().GetProperty("slot").GetProperty("Slot").GetString(), Is.EqualTo("ATTACK_5"));
            Assert.That(Play(x => x.Set = Set).GetProperty("slot").GetProperty("Slot").GetString(), Is.EqualTo("ATTACK_5"), "the same set keeps it");

            var playing = Play(x => x.Set = other);

            Assert.That(playing.GetProperty("set").GetString(), Is.EqualTo(other));
            Assert.That(playing.GetProperty("slot").ValueKind, Is.EqualTo(JsonValueKind.Null));
            Assert.That(playing.GetProperty("animation").ValueKind, Is.EqualTo(JsonValueKind.Null));
        }

        [Test]
        public void AnAnimation_PlaysWithNoSlot()
        {
            Play(x => (x.Set, x.Slot) = (Set, "ATTACK_5"));
            var idle = _superView.SceneObjects[0].FragAndSlotSelection.AnimationList.PossibleValues.First().AnimationFile;

            var playing = Play(x => x.Animation = idle.Replace('\\', '/'));

            Assert.That(playing.GetProperty("animation").GetString(), Does.Contain(Path.GetFileName(idle)));
            Assert.That(playing.GetProperty("slot").ValueKind, Is.EqualTo(JsonValueKind.Null));
        }

        [Test]
        public void WhatItCannotPick_IsNamed()
        {
            Assert.That(Error(x => x.Slot = "ATTACK_5"), Does.StartWith("No animation set is picked"));
            Assert.That(Error(x => x.Set = "no_such_set"), Does.Contain("humanoid17").And.Contain("no_such_set"));
            Play(x => x.Set = Set);
            Assert.That(Error(x => x.Slot = "ATTACK"), Does.Contain("that hold it").And.Contain("ATTACK_5"));
            Assert.That(Error(x => x.Animation = @"animations\no\such.anim"), Does.Contain(@"animations\no\such.anim"));
            Assert.That(Error(x => x.Object = 7), Does.StartWith("No part 7; there are 0 Root"));
            Assert.That(Error(x => (x.Slot, x.Animation) = ("ATTACK_5", "a.anim")), Does.Contain("not both"));
        }

        [Test]
        public void UnsavedChanges_AreNotDropped()
        {
            Play(x => (x.Set, x.Slot) = (Set, "ATTACK_5"));
            _superView.MetaEditor.Tags[0].Variables.Single(x => x.FieldName == "Start Time").ValueAsString = "0.5";

            Assert.That(Error(x => x.Slot = "STAND_IDLE_1"), Does.Contain("has unsaved changes"));

            Assert.That(_superView.SceneObjects[0].FragAndSlotSelection.FragmentSlotList.SelectedItem?.SlotName, Is.EqualTo("ATTACK_5"));
            Assert.That(Play().GetProperty("slot").GetProperty("Slot").GetString(), Is.EqualTo("ATTACK_5"), "asking what plays is allowed");
        }
    }
}
