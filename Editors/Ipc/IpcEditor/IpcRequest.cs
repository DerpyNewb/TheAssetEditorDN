namespace Editors.Ipc
{
    public class IpcRequest
    {
        public string Action { get; set; }
        public string Path { get; set; }
        public bool? BringToFront { get; set; }
        public bool? OpenInExistingKitbashTab { get; set; }
        // open: the editor to open the file in, by its editor id with or without "_Editor" ("SuperView",
        // "VariantMesh", "XML_VariantMesh_Editor"). Left out, a model opens in Kitbash and anything else as a double-click does.
        public string? OpenWith { get; set; }
        public string PackPathOnDisk { get; set; }
        public int? Limit { get; set; }

        // The editor actions (EditorRequests). Editor is a tab index from "editors"; the current tab when left out.
        public int? Editor { get; set; }
        public List<string>? Nodes { get; set; }
        public bool? Add { get; set; }
        public bool? Visible { get; set; }
        // close: drop the tab's unsaved changes instead of refusing.
        public bool? Discard { get; set; }
        public string? Name { get; set; }
        public float[]? Translate { get; set; }
        public float[]? Rotate { get; set; }
        public float[]? Scale { get; set; }
        public string? Pivot { get; set; }
        public float? Yaw { get; set; }
        public float? Pitch { get; set; }
        public float? Zoom { get; set; }
        public float[]? LookAt { get; set; }

        // keyframe: Name is the operation. Path and Animation are the mesh and clip "open" loads; Bones are bone names; Frame
        // is one frame; Rows and Frames are [first, last] of the Keyframes strip, both ends included.
        public string? Animation { get; set; }
        public List<string>? Bones { get; set; }
        public int? Frame { get; set; }
        public int[]? Rows { get; set; }
        public int[]? Frames { get; set; }
        // set and pose: Space is "local", the parent bone's (default), or "model". Fade is how many frames either side of the
        // written ones the change eases out over, and with Loop it carries on round the end of a clip that loops.
        public List<IpcPose>? Poses { get; set; }
        public string? Space { get; set; }
        public int? Fade { get; set; }
        public bool? Loop { get; set; }
        // reach: Bone goes to Target, a point in model space, or stays on the bone Onto, at Grip in that bone's space or as it is
        // on GripFrame. End is the last joint that turns.
        public string? Bone { get; set; }
        public string? End { get; set; }
        public float[]? Target { get; set; }
        public string? Onto { get; set; }
        public float[]? Grip { get; set; }
        public int? GripFrame { get; set; }

        // vm: Name is tree, get, set or invoke; Path the member path ("Tags[3].Variables[FieldName=StartTime].ValueAsString");
        // Value the text to set or the one argument to pass, "@path" for an object; Depth how many levels a tree opens.
        public string? Value { get; set; }
        public int? Depth { get; set; }

        public List<IpcView>? Views { get; set; }
        public int? Size { get; set; }
        public bool? Guides { get; set; }

        // packs, import and export
        public List<string>? Files { get; set; }
        public string? Folder { get; set; }
        public string? Pack { get; set; }
        public bool? Replace { get; set; }
        // Through a converter of the Export or Import window: Format is the extension to export as, Animations the clips to put
        // in it. Name picks between converters for the same files, and Values sets the converter's options.
        public string? Format { get; set; }
        public List<string>? Animations { get; set; }
        public bool? Convert { get; set; }

        // play: the part of the scene, the animation set and the slot in it. Animation plays any animation instead.
        public int? Object { get; set; }
        public string? Set { get; set; }
        public string? Slot { get; set; }

        // scene and vm tree: what to list. vm set: several members in one call.
        public string? Contains { get; set; }
        public int? Lod { get; set; }
        public Dictionary<string, string?>? Values { get; set; }

        // result: the pendingId of a pending reply. log: the "next" of an earlier one.
        public int? Id { get; set; }
        public long? Since { get; set; }
    }

    // Bones by name, each [x, y, z] (its position), [qx, qy, qz, qw] (its rotation) or both, all seven.
    public class IpcPose
    {
        public int? Frame { get; set; }
        public int[]? Frames { get; set; }
        public Dictionary<string, float[]>? Bones { get; set; }
    }

    public class IpcView
    {
        public int? Frame { get; set; }
        public int? Lod { get; set; }
        public float? Yaw { get; set; }
        public float? Pitch { get; set; }
        public float? Zoom { get; set; }
        public float[]? LookAt { get; set; }
    }
}
