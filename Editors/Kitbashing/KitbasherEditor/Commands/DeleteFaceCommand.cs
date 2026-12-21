using GameWorld.Core.Components.Selection;
using GameWorld.Core.Rendering.Geometry;
using GameWorld.Core.SceneNodes;
using Shared.Core.Events;

namespace Editors.KitbasherEditor.Commands
{
    public class DeleteFaceCommand : IAeUndoCommandCommand
    {
        FaceSelectionState _originalSelectionState;
        MeshObject _originalGeometry;

        List<int> _facesToDelete;
        MeshObject _geo;
        private readonly SelectionManager _selectionManager;


        public string HintText { get => "Delete Faces"; }
        public bool IsMutation => SceneNodeHelper.IsPartOfEditableModel(_originalSelectionState.RenderObject);

        public DeleteFaceCommand(SelectionManager selectionManager)
        {
            _selectionManager = selectionManager;
        }

        public void Configure(MeshObject geoObject, List<int> facesToDelete)
        {
            _facesToDelete = [.. facesToDelete]; // a copy: this is the selection's own list, which Execute clears
            _geo = geoObject;
        }

        public void Execute()
        {
            // Create undo state
            var selection = _selectionManager.GetState<FaceSelectionState>(); // null on a redo after a mesh was picked in the scene tree
            _originalSelectionState = selection?.Clone() as FaceSelectionState ?? _originalSelectionState;
            _originalGeometry = _geo.Clone();

            // Execute
            _geo.RemoveFaces(_facesToDelete);
            selection?.Clear();
        }

        public void Undo()
        {
            _originalSelectionState.RenderObject.Geometry = _originalGeometry;
            _geo = _originalGeometry; // a redo has to cut the mesh the node holds now
            _selectionManager.SetState(_originalSelectionState);
        }
    }
}
