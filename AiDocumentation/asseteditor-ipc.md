# AssetEditor IPC (Current Support)

This document describes the current IPC endpoint implemented by `AssetEditor`.

## Status
- Transport: Windows named pipe
- Pipe name: `TheAssetEditor.Ipc`
- Protocol: JSON line per request (`UTF-8`, newline-terminated)
- Supported actions: `open`, `find`, `load`, `ping`, `result`, `log`, the pack actions `packs`, `import`, `export`,
  `skeleton` and `savepack` (see Pack actions), and the editor actions `editors`, `scene`, `select`, `visible`,
  `transform`, `command`, `camera`, `render`, `play`, `undo`, `redo`, `save`, `close`, `keyframe` and `vm` (see Editor
  actions)

## Pipe Path (Windows)
- `\\.\pipe\TheAssetEditor.Ipc`

## Multiple AssetEditor Instances
- IPC starts automatically; the `Start_IPC` command-line argument is no longer required
- Every AssetEditor instance participates in ownership of the fixed pipe
- A per-session named mutex (`Local\TheAssetEditor.Ipc.Owner`) ensures only one instance hosts the pipe at a time
- Other instances wait without repeatedly trying to create the pipe
- When the owner exits, one waiting instance takes ownership and starts serving IPC requests

### Hidden instances
- `AssetEditor.exe --background` starts a hidden instance for a tool. It serves `TheAssetEditor.Ipc.Background`, so the
  user's own instance keeps its pipe
- `--background --instance=2` serves `TheAssetEditor.Ipc.Background.2`, so several hidden instances can run side by side,
  each with a pipe and an ownership mutex of its own
- Nobody can answer a dialog in a hidden instance. An `open` that would ask which editor to use is refused with the
  editors' names instead, and a file that is not found shows no message box

## Request Format
Send one JSON object followed by a newline.

### Supported action: `open`
```json
{"action":"open","path":"variantmeshes/wh_variantmodels/.../file.rigid_model_v2"}
```

### Other actions
```json
{"action":"ping"}
{"action":"load","packPathOnDisk":"k:/SteamLibrary/steamapps/common/Total War WARHAMMER III/data/ovn_araby.pack"}
{"action":"find","path":"arb_base_elephant","limit":50}
```
- `ping`: answers `{"ok":true}` when an AssetEditor is serving the pipe, and touches nothing
- `load`: loads `packPathOnDisk` as `open` would, and opens no file; fails when `packPathOnDisk` is missing
- `find`: every pack-internal path in the loaded packs that contains `path`, ignoring case, in path order, as
  `{"ok":true,"files":[...],"truncated":false}`. At most `limit` (default 200); `truncated` is `true` when there were more.
  With a `*` or a `?` in it, `path` is a pattern instead: it may start anywhere in a path and has to fit up to its end, so
  `vfx/*hellcannon*.xml` and `*.wsmodel` both work, and `*` goes through folders.
  Forward slashes are accepted. A `packPathOnDisk` is loaded first, so a mod pack's files can be found before they are opened

- `result`: the reply an action came to after it answered `pending`. `id` is that reply's `pendingId`, the last one when
  left out. It waits up to 30 seconds and answers `pending` again if the work still runs
- `log`: `{file, next, entries}`, this run's log file and the warnings and errors in it, stack traces included, the last
  `limit` (default 20) of them. Pass `next` back as `since` to get only what was written after it

### Request fields
- `action` (required): `"open"`, `"find"`, `"load"`, `"ping"`, or an editor action (fields under Editor actions)
- `path` (required for `open` and `find`): pack-internal file path to open, or the text to find
- `limit` (optional, `find` only, default `200`): the most paths to return
- `bringToFront` (optional, default `true`): bring AssetEditor window to front
- `packPathOnDisk` (optional): disk path to a `.pack` to load first if needed
- `openInExistingKitbashTab` (optional, default `false`): if `true`, and a Kitbash tab exists, import supported files into that tab instead of opening a new tab
- `openWith` (optional, `open` only): the editor to open the file in, by its `EditorEnums` name with or without the
  `_Editor` suffix, case ignored: `"SuperView"`, `"VariantMesh"`, `"XML_VariantMesh_Editor"`, `"Kitbash"`. An editor that
  cannot open the file is refused with the list of those that can, and an unknown name with every name. A hidden instance
  also refuses a file that several editors can open when `openWith` is left out. With
  `openWith`, `openInExistingKitbashTab` applies only when it names Kitbash

## Open Behavior by File Type
With no `openWith`:
- `.rigid_model_v2`: normal open flow (or import into existing Kitbash tab if `openInExistingKitbashTab=true`)
- `.wsmodel`: forced to open in Kitbash Editor
- `.variantmeshdefinition`: forced to open in Kitbash Editor and imported as a reference on open

## Path Handling
- Forward slashes and backslashes are accepted
- Repeated backslashes are collapsed
- Absolute paths are accepted if they contain a known pack root such as `variantmeshes\`; AssetEditor extracts the pack-relative suffix

## Pack Loading Behavior
- If `packPathOnDisk` is supplied, AssetEditor attempts to ensure that pack is available before opening `path`
- If the pack is already loaded as a standalone pack, it is not loaded again
- If the pack is already represented inside the merged `All Game Packs` container, it is not loaded again

## Editor actions
These reach into an open editor tab. `editor` (optional) is a tab index from `editors`; without it, the current tab. All
but `editors` and `command` work in Kitbash and in every editor built on `EditorHostBase` (SuperView, Unit Simulator,
Skeleton and the other 3D editors); any other tab answers `"... has no 3D scene"`. `camera` and `render` also work in the
other tabs with a 3D view, such as the VFX editor, and `save`, `close` and `vm` in any tab. Every change goes through the
editor's own commands, so its Undo takes it back. Replies carry their result in `data`.
An action that throws answers `ok: false` with the exception's message.

```json
{"action":"editors"}
{"action":"scene"}
{"action":"select","nodes":["Root/Editable Model/Lod 0/emp_karl_franz_body_01"]}
{"action":"visible","nodes":["3f2c..."],"visible":false}
{"action":"transform","translate":[0,0.1,0],"rotate":[0,90,0],"scale":[2,2,2],"pivot":"origin"}
{"action":"command","name":"DeleteObjectCommand"}
{"action":"undo"}
{"action":"camera","yaw":45,"pitch":20,"zoom":6,"lookAt":[0,1,0]}
{"action":"render","size":1000,"views":[{"yaw":0,"pitch":-10},{"yaw":180,"pitch":-10}]}
{"action":"play","set":"hu17_dlc16_throt","slot":"ATTACK_5"}
```
- `editors`: `[{index, title, type, current}]`
- `scene`: every node, or only those of one `lod` (0 is the first) or with the text `contains` in their path, depth first: `[{id, path, depth, type, visible, editable, selected, vertices, faces}]`; a node
  with no mesh has no `vertices` or `faces`
- `select`: `nodes` takes ids, paths from `Root`, or names. A name used by more than one node (every LOD repeats its
  meshes' names) is refused with the ids it matches. `add: true` adds to the selection; no `nodes` clears it. Meshes only.
  A mesh the viewport will not pick is refused too: every reference mesh, and a part locked in the scene tree
- `visible`: shows or hides `nodes`, as one undo step that gives each node back what it had. (The scene tree's check box
  is still not an undo step)
- `transform`: moves the current selection, as the Kitbash transform box does: scale, then rotate (degrees, X then Y
  then Z), then translate, each its own undo step. `pivot` is `"object"` (default) or `"origin"`. A scale with a 0 in it
  is refused, since its undo cannot invert it, and so is a selection holding a part locked after it was selected
- `command`: runs a Kitbash toolbar or menu command by its class name (case ignored) as its button runs it: `SaveCommand`,
  `UndoCommand`, `RedoCommand`, `DeleteObjectCommand`, `DuplicateObjectCommand`, `FocusCameraCommand` and the rest. No
  `name` lists them. Kitbash only
- `camera`: sets whichever of `yaw`, `pitch` (degrees), `zoom` and `lookAt` are given, and returns all four. Yaw 0 is the
  front and 180 the back; a pitch above 0 looks up from below, and one under 0 down from above
- `render`: draws the tab's 3D view once per entry of `views` (each with the fields `camera` takes, those left out as the
  camera has them; no `views` is one picture as it is) and answers `[{file, yaw, pitch, zoom, lookAt}]`, each `file` a PNG
  with a transparent background that the caller deletes. Each picture is a frame drawn after the camera was set, and the
  camera is put back at the end. `size` is the longest side in pixels, 64 to 4096 (the view's own size without it), and
  `guides: true` draws the grid, axis widget, labels and selection too. The tab is made the current one. A view may also
  have a `frame` of the clip the tab plays, so several poses come back from one request; a view without one then shows the
  frame the tab was on. The clip goes back to that frame at the end, and plays on if it was playing. Each reply has the
  `frame` it shows. A tab with no clip loaded, or with its animation player off, refuses a `frame`. A view may also have a
  `lod`: every model then shows that LOD, or its last one when it has fewer. The LODs shown before come back at the end,
  and nothing is added to the undo history
- `play`: what plays on a part of SuperView, or of another editor with animation sets. `set` picks an animation set by its
  path or name, `slot` one of its slots by name or by `index`, its row in the set (variants of a slot share its name), and `animation` plays
  any animation of the part's skeleton with no slot. Another `set` without a `slot` plays nothing. A `set` or `slot` that isn't
  there changes nothing. Part of a name is enough when only one holds it. `object` is the part,
  0 when left out. It answers `{part, skeleton, set, slot, animation, frames}`; with nothing to pick, also with the `sets`
  and the picked set's `slots`, those with the text `contains` and at most `limit` (200). A tab with unsaved changes
  refuses to change what plays, since that could drop them
- `save`: the tab's own Save, as Ctrl+S runs it, into the active pack in memory. With `path`, its Save as, to that path in
  the pack with no save window, and the tab carries on with the new file. The path is put in lower case and gets the
  editor's extension, and the reply gives it back. A file already there is replaced only when `replace` is `true`. Kitbash
  has a save window of its own and is refused; the Campaign Animation Set editor opens its own
- `undo`, `redo`: one step in any editor that has undo, as `{step, canUndo, canRedo}`. Refused when there is nothing to
  undo, and so is `command` with `UndoCommand`, which answered `ok` before
- `close`: closes the tab. One with unsaved changes is refused unless `discard` is `true`
- `keyframe`: the KeyFrame editor's Keyframes strip. `name` is `open`, `state`, `bones`, `frame`, `select`, `copy`, `paste`,
  `paste_flipped`, `undo`, `pose`, `set`, `reach` or `check`. See Posing

The work runs on the UI thread. A command that opens a modal dialog holds that thread until the dialog closes, so after
5 seconds the reply is `{"ok":true,"pending":true}` and the work carries on. `open`, `load`, `render` and the
conversions of `import` and `export` get 30 seconds. A pending reply has a `pendingId`, which `result` takes to give the reply the work came to. The dialog's own message loop keeps serving the pipe, so the next
request is answered while it is open.

### Posing
`keyframe` reads and writes bones by value in the KeyFrame editor. `open` gives it a mesh and a clip first.

```json
{"action":"keyframe","name":"open","path":"variantmeshes/.../unit.variantmeshdefinition","animation":"animations/battle/.../reload_01.anim"}
{"action":"keyframe","name":"pose","frames":[40,44],"bones":["hand_left"],"space":"model"}
{"action":"keyframe","name":"set","fade":6,"poses":[{"frames":[40,60],"bones":{"spine_1":[0,0,0.13,0.99]}},{"frame":70,"bones":{"head":[0,0.1,0]}}]}
{"action":"keyframe","name":"reach","bone":"hand_left","onto":"be_prop_3","frames":[40,60],"fade":6}
{"action":"keyframe","name":"reach","bone":"foot_left","target":[0.2,0.08,0.1],"frame":12}
{"action":"keyframe","name":"check"}
{"action":"render","views":[{"frame":40,"yaw":30},{"frame":50,"yaw":30},{"frame":60,"yaw":30}]}
{"action":"save","path":"animations/battle/my_unit/reload_01.anim"}
```
- A bone's value is `[x, y, z, qx, qy, qz, qw]`: its position in metres, then its rotation. `space` is `"local"`, relative
  to the parent bone as the clip stores it (default), or `"model"`
- Frames are one `frame`, or `frames`, `[first, last]` with both ends included, or with neither the current frame
- `pose`: the values of `bones`, or of every bone. One frame answers `{bone: value}`, and `frames` answers the list of
  poses that `set` takes
- `set`: writes `poses`, each a frame or a range and the bones to set there. A value may also be the position alone (three
  numbers) or the rotation alone (four), and the other keeps its key. It answers how many frames were `written` and
  `faded`
- `reach`: turns the joints above `bone`, up to `end` (default the one two above it, so the upper arm for a hand), until the
  bone is where it should be. `target` is a point in model space, with a rotation if all seven numbers are given.
  `onto` keeps it on another bone instead: at `grip`, a value in that bone's space; as it is on `gripFrame`, on
  every frame; or, with neither, as it was on each frame of the clip when it was loaded. That last one puts a hand back on a
  weapon that `set` has moved, and with `onto` `animroot` it puts a foot back on the ground. Give it the frames `set`
  faded over as well, as the weapon has moved there too. Without a rotation the bone faces
  the way it did. The editor's joint limits hold for the joints that turn, not for the bone itself. The reply's `missedBy`
  is how far off the worst frame ended, in metres, and `jointLimits` says which limits were used. They come from CA's clips
  for the skeleton or, for a skeleton of your own, for the CA skeletons it was made from: bones that rest alike and have the
  same names, whatever prefix stands before yours (`fr_upperarm_left`). They load after `open`, which takes a second or two for a
  skeleton of your own and longer when CA's clips have to be measured first. While `jointLimits` says `Loading` or `Measuring`,
  `reach` works without them
- A humanoid hand (`hand_left` or `hand_right` on a `lowerarm`, whatever stands before the name) that `reach` moves gets
  a natural wrist. The forearm's roll bone turns as far as the hand does, as in CA's clips, so the sleeve does not wring. Where
  the wrist would bend more than 60 degrees, or twist past 35 inward or 120 outward, the elbow swings up to 45 degrees either
  way, smoothly from frame to frame, and a hand given no rotation turns back to those angles. The elbow may start to swing a
  few frames early, so give `reach` the whole range in one request rather than frame by frame. A hand that was further already
  may stay so. A rotation you asked for, or a grip, is always kept. The reply's `wrist` has the `bend` and `twist` of the worst
  `frame`, `unusual` when CA's clips hardly ever go that far, and `elbowTurned`. With the editor's joint limits off only the
  roll bone follows. The fore legs of horses, wolves, dragons and the like have the same names and no such wrist. `set` turns
  nothing but the bones it is given
- `fade` eases the change out over that many frames on either side, added to the motion that is there. Between two written
  frames closer together than that, one change hands over to the other. It stops at the ends of the clip, unless `loop` is
  `true`: then it carries on round the end, and a change to the first frame is the last one's too. `loop` is refused for a clip
  that does not end on the pose it starts with, the root's travel and the prop bones aside. Over half of CA's walks and runs
  are refused, mostly because their last frame comes just before that pose. Half of CA's attacks end on it and do not loop
- `check`: looks through the whole clip and changes nothing. `findings` has at most `limit` (default 50) of the `found`, those the
  loaded clip did not have first. Each has the `check`, the `bone`, its first and last `frames`, the `worst` value with its `frame`,
  `limit` and `unit`, and `loaded`, the worst the loaded clip has on the same frames. It is null when frames were added or
  removed since, or when the loaded wrist is bent too far there to read its twist. CA's own clips pass these limits too,
  attacks most of all, so compare `worst` with `loaded`. `checked` and `skipped` say what was looked at and what could not be.
  A prop the game hides with its weapon flags or a `WEAPON_ON` tag is still shown here, and so is measured. It does not see
  arms or weapons passing through bodies

  | `check` | Found when |
  |---|---|
  | `wrist bend` | over 80 degrees away from the forearm |
  | `wrist twist` | over 135 degrees outward or 55 inward about the forearm, read while the bend is under 60. Inward is negative, down to -140, and past that it counts as outward, up to 220 |
  | `sleeve twist` | the hand and the forearm's roll bone are over 90 degrees apart |
  | `knee flip` | the thigh turns over 60 degrees about itself in 1/20 s. `bone` is the shin, which shows it |
  | `foot slide` | a foot flat on the ground is over 5 cm from where it was set down |
  | `feet off the ground` | the lower of both feet is over 5 cm up. A jump, a fall or a run has this too |
  | `below the ground` | the lowest vertex of a bone's part of the shown meshes, weapons included, is over 5 cm under the ground |
- Each request is one undo step, and may be up to 1 MB long. One that cannot be done says why and changes nothing. Pins set in the editor's panel do
  not hold anything here

### `vm`: any editor's view model
Reads and drives any open tab through its view model, the way the tab's own controls do, so it reaches the editors with
no 3D scene too: the meta, audio, VFX, texture, animation pack, BMD, CSC, music and text editors among them. `name` is
the operation, `path` a member path, and `value` the text to set or the one argument to pass.

```json
{"action":"vm","name":"tree","depth":2}
{"action":"vm","name":"get","path":"Tags[0].DisplayName"}
{"action":"vm","name":"set","path":"Tags[IsDecodedCorrectly=true].Variables[FieldName=Start Time].ValueAsString","value":"0.5"}
{"action":"vm","name":"set","path":"SelectedTag","value":"@Tags[1]"}
{"action":"vm","name":"invoke","path":"DeleteActionCommand"}
```
- A path is property names joined by `.`, with `[3]` for a list item, `[Name=x]` for the first item whose `Name` reads
  `x` (case ignored), and `[key]` for a dictionary entry. A `NotifyAttr<T>` reads and sets as its value.
- `tree`: the members under `path` (the editor itself when it is left out), `depth` levels down (default 1), at most
  `limit` (default 400, then `truncated`). Each is `{path, kind, type, value, writable, count, canExecute}`, and `kind` is
  `value`, `null`, `object`, `list`, `command`, `method` or `error` (a getter that threw). A list shows its `count` and
  opens up to 100 items a level further down. `contains` lists only the members with that text in their path or value. Only the app's own objects are opened, so a WPF control or a
  `GraphicsDevice` shows as its type.
- `get`: one member, in the same shape.
- `set`: writes a property with a public setter, or a list item, as a two-way binding writes it, so the editor reacts
  as it does to its own control, and lands it on its undo stack only where typing in that control would. `value` is
  converted to the property's type: numbers in invariant culture, enums by name, vectors as `"x,y,z"`, `"null"`, and
  `"@path"` for an object the path reaches. `"@@"` starts a literal `@`. `values`, an object of paths and values, sets several in order
  and stops at the first that fails, saying how many were set.
- `invoke`: runs a command, refused while its `CanExecute` is false, or a public method taking nothing, or one value
  when `value` is given. A command's `value` goes in as text, or as an object with `"@path"`. A method returning a
  `Task` answers `"started"` without waiting for it.
- A wrong name is answered with the closest ones. A bad path, a value that will not convert, or anything the editor throws comes back as `ok: false` with the reason.
- Paths are the editor's internal names, so they move when the code does. Find them with `tree`.

Checked in the Release exe on 2026-11-19: `tree` read every editor the shipped exe can open, 24 of the 26, each in under
half a second. The Twui editor is registered only while a debugger is attached, and the Mount Tool's menu entry is
disabled, so neither can be opened there.

## Pack actions
```json
{"action":"packs"}
{"action":"packs","name":"create","path":"D:/mods/my_mod.pack"}
{"action":"packs","name":"open","path":"D:/mods/my_mod.pack"}
{"action":"packs","name":"activate","path":"my_mod"}
{"action":"import","path":"ui/portraits","files":["D:/art/icon.png","D:/art/shields"]}
{"action":"savepack"}
{"action":"export","path":"variantmeshes/wh_variantmodels/hu1/emp/emp_karl_franz","folder":"D:/out"}
{"action":"export","path":"variantmeshes/.../emp_karl_franz.rigid_model_v2","folder":"D:/out","format":"glb","animations":["animations/battle/.../hu1_2hh_stand_idle_01.anim"]}
{"action":"import","path":"animations/my_mod","files":["D:/out/emp_karl_franz.glb"],"convert":true,"values":{"ImportMeshes":"false","ImportMaterials":"false"}}
{"action":"skeleton","path":"humanoid01","contains":"hand"}
```
- `packs`: the loaded packs, `[{name, path, active, readOnly, unsaved, files}]`. `create` writes a new, empty `.pack` where
  `path` says and `open` loads one for editing; both make it the active pack, the one editors save into. `activate` and
  `close` take a pack's name or its file. An existing file is never created over, one of the game's own packs is not opened
  for editing, a pack that `load` brought in is read-only and has to be closed before `open` takes it, and `close`
  refuses a pack with unsaved changes, or with files open in a tab, unless `discard` is `true`, which closes those tabs
  with it. None of them adds to File > Open Recent
- `import`: puts `files` (full paths of files or folders on disk; a folder keeps its name) under the folder `path` of the
  active pack, in memory, as one File Explorer undo step, and answers with the `files` it added
- `export`: writes a file or a folder of the packs into `folder` under its own name and answers with the `files` it wrote.
  Without `pack`, each file is the copy the game would use, a mod's before the game's. More than 1,000 files are refused
  unless `limit` allows them
- `import` and `export` list the files that are already there and change nothing, unless `replace` is `true`
- `export` with a `format` converts one file with a converter of the Export window: a model to `gltf`, `glb`, `blend` or
  `obj`, a texture to `png`. `animations` are clips of the model's skeleton to put in the file (glTF only; none without it).
  A conversion can write textures beside the model under names of its own, so a `folder` that holds anything is refused
  unless `replace` is `true`. The reply names every file it wrote, and its `data` the `converter` and its `notes`
- `import` with `convert: true` converts `files` with the converters of the Import window: `.gltf`, `.glb`, `.blend` and `.obj` to
  models, with their skeletons and clips from glTF, and pictures to `.dds`. Nothing goes in when one of the files has no
  converter, or not the options of `values`. Each file is its own undo step, and the first that fails after that stops the
  rest; the failure's `files` are those that went in before it. An import whose pack is closed meanwhile fails. `data` has
  each file's `warnings` and `details`. A clip comes back at the rate of its keys, so set Blender's scene to the clip's own
  rate, 20 for most, before it imports the glTF; at its default of 24 it makes a clip of 24
- For both, `values` sets options of the converter by the names its window binds to (`ExportTextures`, `ImportAnimations`,
  `AutoScaleHumanoid`, `SkeletonName`, `TextureType`; a wrong one is answered with the closest), and `name` picks a converter by
  part of its name where several take the file, such as `"static"`. Nothing is asked: a model from a `.blend` goes into `path`, not
  back over its original. The Blender formats need Blender and ChaosRobie's io_scene_rmv2 add-on
- `skeleton`: reads a skeleton, by path or by its name in `animations/skeletons`, or the bones a clip carries, and opens nothing:
  `{path, name, boneCount, problems, matrices, bones}`. Each bone has its `index`, `name`, `parent` (an index, -1 for none) and
  `position` at rest in model space. A clip that leaves some bones' places to the skeleton, as most do, gives no positions; ask
  for its skeleton, which `name` is. `contains` lists only the bones with that text. `problems` are the rules every
  skeleton of the game keeps that this one breaks: names missing or repeated, over 256 bones, more than one root, another
  name inside than the file's, a parent after its child, and a `.bone_inv_trans_mats` that is missing or was made for other
  positions. Empty is a skeleton with none of these
- `savepack`: File > Save Pack, the active pack to its file on disk

## Response Format
AssetEditor returns one JSON response line and closes the connection.

### Success
```json
{"ok":true}
```

### Failure
```json
{"ok":false,"error":"File not found","normalizedPath":"variantmeshes\\..."}
```
AssetEditor also shows an "External open failed" box for a file it cannot find, for whoever is at the screen. The reply
does not wait for that box to close.

## Examples
Open from already-loaded packs:
```json
{"action":"open","path":"variantmeshes/wh_variantmodels/bi1/cth/cth_great_moon_bird/cth_great_moon_bird_body_01.rigid_model_v2"}
```

Open from a mod pack on disk (auto-load if needed):
```json
{"action":"open","path":"variantmeshes/wh_variantmodels/el1/arb/arb_new_elephants/arb_base_elephant/arb_base_elephant.rigid_model_v2","packPathOnDisk":"k:/SteamLibrary/steamapps/common/Total War WARHAMMER III/data/ovn_araby.pack"}
```

Reuse an existing Kitbash tab:
```json
{"action":"open","path":"variantmeshes/wh_variantmodels/el1/arb/ane/abe/arb_base_elephant_1.wsmodel","packPathOnDisk":"k:/SteamLibrary/steamapps/common/Total War WARHAMMER III/data/ovn_araby.pack","openInExistingKitbashTab":true}
```
