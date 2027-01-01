using System.IO;
using Editors.Shared.Core.Common.BaseControl;
using Shared.Core.Editors;
using Shared.Core.PackFiles.Utility;
using Shared.GameFormats.AnimationPack;

namespace Editors.Ipc
{
    // What plays on a part of SuperView and the other animation editors: an animation set and one of its slots, or any animation
    // of the part's skeleton. Each is picked in the part's own lists, as a click there does it.
    public partial class EditorRequests
    {
        public const int SlotLimit = 200;

        /// <param name="Index">Its row in the set, which tells the variants of a slot apart.</param>
        public record SlotInfo(int Index, string Slot, string Animation, string Meta, string Sound);

        IpcResponse Play(IEditor editor, IpcRequest request)
        {
            if (editor is not EditorHostBase host || host.SceneObjects.Count == 0)
                return IpcResponse.Failure($"{editor.DisplayName} ({editor.GetType().Name}) has no animation sets; SuperView does");
            var index = request.Object ?? 0;
            if (index < 0 || index >= host.SceneObjects.Count)
                return IpcResponse.Failure($"No part {index}; there are {string.Join(", ", host.SceneObjects.Select((x, i) => $"{i} {x.HeaderName}"))}");
            var part = host.SceneObjects[index];
            var lists = part.FragAndSlotSelection;
            if (part.Data.Skeleton == null)
                return IpcResponse.Failure($"{part.HeaderName} has no model or skeleton, so it has no animations");

            var changes = request.Set != null || request.Slot != null || request.Animation != null;
            // The editor would ask about these in a box
            if (changes && editor is ISaveEditor { HasUnsavedChanges: true })
                return IpcResponse.Failure($"{editor.DisplayName} has unsaved changes, which another animation could drop; save it first");
            if (request.Animation != null && (request.Set != null || request.Slot != null))
                return IpcResponse.Failure("play takes \"animation\", or \"set\" and \"slot\", not both");

            // Both are found before either is picked, so a wrong one changes nothing
            var set = lists.FragmentList.SelectedItem;
            if (request.Set != null)
            {
                (set, var error) = Pick(lists.FragmentList.PossibleValues, request.Set, x => [x.FullPath, x.Name, Path.GetFileNameWithoutExtension(x.FullPath)], "animation set", part.Data.Skeleton.SkeletonName);
                if (set == null)
                    return IpcResponse.Failure(error);
            }
            var anotherSet = ReferenceEquals(set, lists.FragmentList.SelectedItem) == false;
            int? slotRow = null;
            if (request.Slot != null)
            {
                if (set == null)
                    return IpcResponse.Failure("No animation set is picked; give \"set\" too");
                var slotsOfSet = (anotherSet ? set.Entries : lists.FragmentSlotList.PossibleValues).ToList();
                var (slot, error) = int.TryParse(request.Slot, out var row)
                    ? (slotsOfSet.ElementAtOrDefault(row), $"{set.Name} has no slot {row}; it has {slotsOfSet.Count}")
                    : Pick(slotsOfSet, request.Slot, x => [x.DisplayName, x.SlotName], "slot", set.Name);
                if (slot == null)
                    return IpcResponse.Failure(error);
                slotRow = slotsOfSet.IndexOf(slot);
            }
            if (anotherSet)
                lists.FragmentList.SelectedItem = set;
            // A slot of the set before this one doesn't play on. The slot comes out of the list the editor made, as a set makes
            // its entries anew each time they are read.
            if (anotherSet || slotRow != null)
                lists.FragmentSlotList.SelectedItem = slotRow is { } at ? lists.FragmentSlotList.PossibleValues.ElementAt(at) : null;
            if (request.Animation != null)
            {
                var path = PathNormalization.NormalizeFileName(request.Animation);
                if (lists.AnimationList.PossibleValues.FirstOrDefault(x => x.AnimationFile.Equals(path, StringComparison.OrdinalIgnoreCase)) is not { } animation)
                    return IpcResponse.Failure($"{path} is no animation of {part.Data.Skeleton.SkeletonName} in the loaded packs");
                lists.AnimationList.SelectedItem = animation;
            }

            var limit = request.Limit is > 0 ? request.Limit.Value : SlotLimit;
            var setList = lists.FragmentList.PossibleValues.Select(x => x.FullPath).Where(Wanted).ToList();
            var rows = lists.FragmentSlotList.PossibleValues.ToList();
            var slots = rows.Where(x => Wanted(x.SlotName) || Wanted(x.AnimationFile ?? "")).ToList();
            return new IpcResponse
            {
                Ok = true,
                Truncated = !changes && (setList.Count > limit || slots.Count > limit),
                Data = new
                {
                    part = part.HeaderName,
                    skeleton = part.Data.Skeleton.SkeletonName,
                    set = lists.FragmentList.SelectedItem?.FullPath,
                    slot = lists.PlayingSlot && lists.FragmentSlotList.SelectedItem is { } playing ? Describe(playing) : null,
                    animation = part.Data.AnimationClip == null ? null : part.Data.AnimationName.Value?.ToString(),
                    frames = part.Data.AnimationClip?.DynamicFrames.Count,
                    // The lists only when nothing is picked: a set can have hundreds of slots
                    sets = changes ? null : setList.Take(limit),
                    slots = changes ? null : slots.Take(limit).Select(Describe),
                },
            };

            bool Wanted(string text) => request.Contains == null || text.Contains(request.Contains, StringComparison.OrdinalIgnoreCase);
            SlotInfo Describe(AnimationBinEntryGenericFormat x) => new(rows.IndexOf(x), x.SlotName, x.AnimationFile ?? "", x.MetaFile ?? "", x.SoundFile ?? "");
        }

        // The first with that name; the exact ones before those that only hold it, when just one does
        static (T? Item, string Error) Pick<T>(IEnumerable<T> list, string wanted, Func<T, string[]> names, string kind, string owner) where T : class
        {
            // A pack can name a set with either slash
            static string Plain(string name) => name.Trim().Replace('/', '\\');
            var items = list.ToList();
            if (items.FirstOrDefault(x => names(x).Any(n => Plain(n).Equals(Plain(wanted), StringComparison.OrdinalIgnoreCase))) is { } exact)
                return (exact, "");
            var near = items.Where(x => names(x).Any(n => Plain(n).Contains(Plain(wanted), StringComparison.OrdinalIgnoreCase))).ToList();
            return near.Count == 1 ? (near[0], "")
                : (null, $"{owner} has no {kind} \"{wanted}\"" + (near.Count == 0 ? "; send play without one for the list" : $", but {near.Count} that hold it: {string.Join(", ", near.Take(10).Select(x => names(x)[^1]))}"));
        }
    }
}
