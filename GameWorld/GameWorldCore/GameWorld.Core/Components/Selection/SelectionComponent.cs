using GameWorld.Core.Commands;
using GameWorld.Core.Commands.Bone;
using GameWorld.Core.Commands.Face;
using GameWorld.Core.Commands.Object;
using GameWorld.Core.Commands.Vertex;
using GameWorld.Core.Components.Input;
using GameWorld.Core.Components.Navigation;
using GameWorld.Core.Components.Rendering;
using GameWorld.Core.Rendering;
using GameWorld.Core.SceneNodes;
using GameWorld.Core.Utility;
using GameWorld.Core.WpfWindow.Input;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;
using Shared.Core.Events;
using Shared.Core.Services;
using Keys = Microsoft.Xna.Framework.Input.Keys;
using MouseButton = GameWorld.Core.WpfWindow.Input.MouseButton;

namespace GameWorld.Core.Components.Selection
{
    public class SelectionComponent : BaseComponent, IDisposable
    {
        private static readonly ILogger s_logger = Logging.CreateStatic(typeof(SelectionComponent));
        //SpriteBatch _spriteBatch;
        Texture2D _textTexture;
        bool _isMouseDown = false;
        Vector2 _startDrag;
        Vector2 _currentMousePos;

        private readonly IKeyboardComponent _keyboardComponent;
        private readonly IMouseComponent _mouseComponent;
        private readonly ArcBallCamera _camera;
        private readonly SelectionManager _selectionManager;
        private readonly IUiCommandFactory _commandFactory;
        private readonly SceneManager _sceneManger;
        private readonly RenderEngineComponent _resourceLibrary;
        private readonly IGraphicsResourceCreator _graphicsResourceCreator;
        private readonly IStandardDialogs _standardDialogs;
        private readonly LocalizationManager _localizationManager;

        public SelectionComponent(
            IMouseComponent mouseComponent, IKeyboardComponent keyboardComponent,
            ArcBallCamera camera, SelectionManager selectionManager,
            IUiCommandFactory commandFactory,
            SceneManager sceneManager, RenderEngineComponent resourceLibrary, IGraphicsResourceCreator graphicsResourceCreator,
            IStandardDialogs standardDialogs,
            LocalizationManager localizationManager)
        {
            _standardDialogs = standardDialogs;
            _localizationManager = localizationManager;
            _mouseComponent = mouseComponent;
            _keyboardComponent = keyboardComponent;
            _camera = camera;
            _selectionManager = selectionManager;
            _commandFactory = commandFactory;
            _sceneManger = sceneManager;
            _resourceLibrary = resourceLibrary;
            _graphicsResourceCreator = graphicsResourceCreator;
        }

        public override void Initialize()
        {
            UpdateOrder = (int)ComponentUpdateOrderEnum.SelectionComponent;
            DrawOrder = (int)ComponentDrawOrderEnum.SelectionComponent;

            _textTexture = _graphicsResourceCreator.CreateTexture2D(1, 1);
            _textTexture.SetData(new Color[1 * 1] { Color.White });

            base.Initialize();
        }

        public override void Update(GameTime gameTime)
        {
            if (!_mouseComponent.IsMouseOwner(this))
                return;

            ChangeSelectionMode();

            _currentMousePos = _mouseComponent.Position();
            if (_isMouseDown && _mouseComponent.MouseOwner != this)
                _isMouseDown = false;

            if (_mouseComponent.IsMouseButtonPressed(MouseButton.Left))
            {
                _startDrag = (_mouseComponent as MouseComponent)?.ButtonPosition(MouseButton.Left, pressed: true)
                    ?? _mouseComponent.Position();
                _isMouseDown = true;

                if (_mouseComponent.MouseOwner != this)
                    _mouseComponent.MouseOwner = this;
            }

            if (_mouseComponent.IsMouseButtonReleased(MouseButton.Left))
            {
                var release = (_mouseComponent as MouseComponent)?.ButtonTransition(MouseButton.Left, pressed: false);
                _currentMousePos = release?.LogicalPosition ?? _mouseComponent.Position();
                var add = release?.Modifiers.HasFlag(ViewportModifiers.Shift) ?? _keyboardComponent.IsKeyDown(Keys.LeftShift);
                var remove = release?.Modifiers.HasFlag(ViewportModifiers.Control) ?? _keyboardComponent.IsKeyDown(Keys.LeftControl);
                if (_isMouseDown)
                {
                    var selectionRectangle = CreateSelectionRectangle(_startDrag, _currentMousePos);
                    var isSelectionRect = IsSelectionRectangle(selectionRectangle);
                    if (isSelectionRect)
                        SelectFromRectangle(selectionRectangle, add, remove);
                    else
                        SelectFromPoint(_currentMousePos, add, remove);
                }
                else
                    SelectFromPoint(_currentMousePos, add, remove);

                _isMouseDown = false;
            }

            if (!_isMouseDown)
            {
                if (_mouseComponent.MouseOwner == this)
                {
                    _mouseComponent.MouseOwner = null;
                    _mouseComponent.ClearStates();
                    return;
                }
            }
        }

        void SelectFromRectangle(Rectangle screenRect, bool isSelectionModification, bool removeSelection)
        {
            if (_selectionManager.GetState() is EdgeSelectionState)
                return;

            var unprojectedSelectionRect = _camera.UnprojectRectangle(screenRect, _camera.GetViewportMetrics());

            var currentState = _selectionManager.GetState();
            if (currentState.Mode == GeometrySelectionMode.Face && currentState is FaceSelectionState faceState)
            {
                if (IntersectionMath.IntersectFaces(unprojectedSelectionRect, faceState.RenderObject.Geometry, SceneManager.GetRenderWorldMatrix(faceState.RenderObject), out var faces))
                {
                    _commandFactory.CreateWithBuilder<FaceSelectionCommand>().Configure(x => x.Configure(faces, isSelectionModification, removeSelection)).BuildAndExecute();
                    return;
                }
            }
            else if (currentState.Mode == GeometrySelectionMode.Vertex && currentState is VertexSelectionState vertexState)
            {
                if (IntersectionMath.IntersectVertices(unprojectedSelectionRect, vertexState.RenderObject.Geometry, SceneManager.GetRenderWorldMatrix(vertexState.RenderObject), out var vertices))
                {
                    _commandFactory.CreateWithBuilder<VertexSelectionCommand>().Configure(x => x.Configure(vertices, isSelectionModification, removeSelection)).BuildAndExecute();
                    return;
                }
            }
            else if (currentState.Mode == GeometrySelectionMode.Bone && currentState is BoneSelectionState boneState)
            {
                if (boneState.RenderObject == null)
                {
                    _standardDialogs.ShowDialogBox(_localizationManager.Get("Viewport.BoneSelection.NoObject"), _localizationManager.Get("Dialog.ErrorTitle"));
                    return;
                }
                if (boneState.CurrentAnimation == null)
                {
                    _standardDialogs.ShowDialogBox(_localizationManager.Get("Viewport.BoneSelection.NoAnimation"), _localizationManager.Get("Dialog.ErrorTitle"));
                    return;
                }
                var vertexObject = boneState.RenderObject as Rmv2MeshNode;
                if (IntersectionMath.IntersectBones(unprojectedSelectionRect, vertexObject, boneState.Skeleton, SceneManager.GetRenderWorldMatrix(vertexObject), out var bones))
                {
                    foreach (var bone in bones)
                    {
                        s_logger.Here().Debug($"Selected bone id: {bone}");
                    }
                    _commandFactory.CreateWithBuilder<BoneSelectionCommand>().Configure(x => x.Configure(bones, isSelectionModification, removeSelection)).BuildAndExecute();
                    return;
                }

                // A box with no bone in it is read as a click where the button came up. A real click moves the mouse a little, and
                // 10 square pixels make a box, so a click beside a joint was one; it fell through to the meshes below and ended
                // bone mode.
                PickBone(boneState, _currentMousePos, isSelectionModification, removeSelection);
                return;
            }

            var selectedObjects = _sceneManger.SelectObjects(unprojectedSelectionRect);
            if (selectedObjects.Count() == 0 && isSelectionModification == false)
            {
                // Only clear selection if we are not in geometry mode and the selection count is not empty
                if (currentState.Mode != GeometrySelectionMode.Object || currentState.SelectionCount() != 0)
                    _commandFactory.CreateWithBuilder<ObjectSelectionCommand>().Configure(x => x.Configure(new List<ISelectable>(), false, false)).BuildAndExecute();
            }
            else if (selectedObjects != null)
            {
                _commandFactory.CreateWithBuilder<ObjectSelectionCommand>().Configure(x => x.Configure(selectedObjects, isSelectionModification, removeSelection)).BuildAndExecute();
            }
        }

        internal void SelectFromPoint(Vector2 mousePosition, bool isSelectionModification, bool removeSelection)
        {
            if (ClickHandler?.Invoke(mousePosition) == true)
                return;

            var metrics = _camera.GetViewportMetrics();
            var ray = _camera.CreateCameraRay(mousePosition, metrics);
            var currentState = _selectionManager.GetState();
            if (currentState is EdgeSelectionState)
                return;

            if (currentState is FaceSelectionState faceState)
            {
                if (IntersectionMath.IntersectFace(ray, faceState.RenderObject.Geometry, SceneManager.GetRenderWorldMatrix(faceState.RenderObject), out var selectedFace) != null)
                {
                    _commandFactory.CreateWithBuilder<FaceSelectionCommand>().Configure(x => x.Configure(selectedFace.Value, isSelectionModification, removeSelection)).BuildAndExecute();
                    return;
                }
            }

            if (currentState is VertexSelectionState vertexState)
            {
                var viewProjection = _camera.ViewMatrix * _camera.ProjectionMatrix;
                if (IntersectionMath.IntersectVertex(mousePosition, vertexState.RenderObject.Geometry, SceneManager.GetRenderWorldMatrix(vertexState.RenderObject),
                    viewProjection, metrics.LogicalSize.X, metrics.LogicalSize.Y, out var selecteVert) != null)
                {
                    _commandFactory.CreateWithBuilder<VertexSelectionCommand>().Configure(x => x.Configure(new List<int>() { selecteVert }, isSelectionModification, removeSelection)).BuildAndExecute();
                    return;
                }
            }

            // A click picks the bone drawn nearest it, as a drag picks those inside its box, and Shift and Ctrl add and remove as
            // they do there. A click on no bone clears the bones and stays in bone mode: picking the mesh under it, as this used to,
            // ended bone mode, so in the KeyFrame editor a click on a bone selected the whole model.
            if (currentState is BoneSelectionState boneState)
            {
                PickBone(boneState, mousePosition, isSelectionModification, removeSelection);
                return;
            }

            // Pick object
            var selectedObject = _sceneManger.SelectObject(ray);
            if (selectedObject == null && isSelectionModification == false)
            {
                // Only clear selection if we are not in geometry mode and the selection count is not empty
                if (currentState.Mode != GeometrySelectionMode.Object || currentState.SelectionCount() != 0)
                    _commandFactory.CreateWithBuilder<ObjectSelectionCommand>().Configure(x => x.Configure(new List<ISelectable>(), false, false)).BuildAndExecute();
            }
            else if (selectedObject != null)
            {
                _commandFactory.CreateWithBuilder<ObjectSelectionCommand>().Configure(x => x.Configure(selectedObject, isSelectionModification, removeSelection)).BuildAndExecute();
            }
        }

        /// <summary>How far from a drawn bone, in pixels, a click still picks it; Kitbash's bone picker uses the same.</summary>
        public const float BonePickPixels = 15;

        void PickBone(BoneSelectionState state, Vector2 mousePosition, bool isSelectionModification, bool removeSelection)
        {
            var bone = NearestBone(state, mousePosition);
            if (bone >= 0)
                _commandFactory.CreateWithBuilder<BoneSelectionCommand>().Configure(x => x.Configure([bone], isSelectionModification, removeSelection)).BuildAndExecute();
            else if (!isSelectionModification && !removeSelection && state.SelectedBones.Count != 0)
                _commandFactory.CreateWithBuilder<BoneSelectionCommand>().Configure(x => x.Configure([], false, false)).BuildAndExecute();
        }

        /// <summary>The bone drawn nearest a point on screen, or -1: posed as the drag's box reads them, from the model's player.</summary>
        int NearestBone(BoneSelectionState state, Vector2 mousePosition)
        {
            if (state.RenderObject is not Rmv2MeshNode mesh || state.Skeleton == null || mesh.AnimationPlayer?.GetCurrentAnimationFrame() is not { } frame)
                return -1;
            var count = Math.Min(frame.BoneTransforms.Count, state.Skeleton.BoneCount);
            var world = SceneManager.GetRenderWorldMatrix(mesh);
            var joints = new Vector3[count];
            var parents = new int[count];
            for (var i = 0; i < count; i++)
            {
                joints[i] = Vector3.Transform(frame.GetSkeletonAnimatedWorld(state.Skeleton, i).Translation, world);
                parents[i] = state.Skeleton.GetParentBoneIndex(i);
            }
            var size = _camera.GetViewportMetrics().LogicalSize;
            return IntersectionMath.NearestBone(mousePosition, _camera.ViewMatrix * _camera.ProjectionMatrix, size.X, size.Y, joints, parents, BonePickPixels);
        }

        public bool SetObjectSelectionMode()
        {
            var selectionState = _selectionManager.GetState();
            if (_selectionManager.GetState().Mode != GeometrySelectionMode.Object)
            {
                _commandFactory.CreateWithBuilder<ObjectSelectionModeCommand>().Configure(x => x.Configure(selectionState.GetSingleSelectedObject(), GeometrySelectionMode.Object)).BuildAndExecute();
                return true;
            }
            return false;
        }

        public bool SetFaceSelectionMode()
        {
            var selectionState = _selectionManager.GetState();
            if (_selectionManager.GetState().Mode != GeometrySelectionMode.Face)
            {
                var selectedObject = selectionState.GetSingleSelectedObject();
                if (selectedObject != null)
                {
                    _commandFactory.CreateWithBuilder<ObjectSelectionModeCommand>().Configure(x => x.Configure(selectedObject, GeometrySelectionMode.Face)).BuildAndExecute();
                    return true;
                }

            }
            return false;
        }

        public bool SetVertexSelectionMode()
        {
            var selectionState = _selectionManager.GetState();
            
            // No object selected - we cant switch state
            if (selectionState == null)
                return false;

            // Already in vertex mode, nothing to do
            if (selectionState.Mode == GeometrySelectionMode.Vertex)
                return false;

            // Get the selected object, if there is one
            var selectedObject = selectionState.GetSingleSelectedObject();
            if (selectedObject != null)
            {
                _commandFactory.CreateWithBuilder<ObjectSelectionModeCommand>().Configure(x => x.Configure(selectedObject, GeometrySelectionMode.Vertex)).BuildAndExecute();
                return true;
            }
            
            return false;
        }

        // Bone mode is for editors that pose bones (the keyframe editor fills the animation it needs). One that does not can
        // turn it off, so F9 does nothing there.
        public bool AllowBoneSelection { get; set; } = true;

        // Asked first about a click that is not a drag, with where it landed: true when the editor used the click itself, so it
        // selects nothing. Kitbash picks bones with it while its pick mode is on. A drag still selects with a rectangle.
        public Func<Vector2, bool>? ClickHandler { get; set; }

        public bool SetBoneSelectionMode()
        {
            if (!AllowBoneSelection)
                return false;

            var selectionState = _selectionManager.GetState();
            if (_selectionManager.GetState().Mode != GeometrySelectionMode.Bone)
            {
                var selectedObject = selectionState.GetSingleSelectedObject();
                if (selectedObject != null)
                {
                    _commandFactory.CreateWithBuilder<ObjectSelectionModeCommand>().Configure(x => x.Configure(selectedObject, GeometrySelectionMode.Bone)).BuildAndExecute();
                    return true;
                }
            }
            return false;
        }


        bool ChangeSelectionMode()
        {
            if (_keyboardComponent.IsKeyReleased(Keys.F1))
            {
                if (SetObjectSelectionMode())
                    return true;
            }

            else if (_keyboardComponent.IsKeyReleased(Keys.F2))
            {
                if (SetFaceSelectionMode())
                    return true;
            }

            else if (_keyboardComponent.IsKeyReleased(Keys.F3))
            {
                if (SetVertexSelectionMode())
                    return true;
            }

            else if (_keyboardComponent.IsKeyReleased(Keys.F9))
            {
                if (SetBoneSelectionMode())
                    return true;
            }

            return false;
        }

        public override void Draw(GameTime gameTime)
        {
            if (_isMouseDown)
            {
                var metrics = _camera.GetViewportMetrics();
                var destination = metrics.ToRenderPixels(CreateSelectionRectangle(_startDrag, _currentMousePos));
                destination.Offset(-metrics.RenderViewport.X, -metrics.RenderViewport.Y);
                var lineWidth = 2;
                var top = new Rectangle(destination.X, destination.Y, destination.Width, lineWidth);
                var bottom = new Rectangle(destination.X, destination.Y + destination.Height, destination.Width + 2, lineWidth);
                var left = new Rectangle(destination.X, destination.Y, lineWidth, destination.Height);
                var right = new Rectangle(destination.X + destination.Width, destination.Y, lineWidth, destination.Height);

                _resourceLibrary.CommonSpriteBatch.Begin(SpriteSortMode.Deferred, BlendState.AlphaBlend);
                _resourceLibrary.CommonSpriteBatch.Draw(_textTexture, destination, Color.White * 0.5f);
                _resourceLibrary.CommonSpriteBatch.Draw(_textTexture, top, Color.Red * 0.75f);
                _resourceLibrary.CommonSpriteBatch.Draw(_textTexture, bottom, Color.Red * 0.75f);
                _resourceLibrary.CommonSpriteBatch.Draw(_textTexture, left, Color.Red * 0.75f);
                _resourceLibrary.CommonSpriteBatch.Draw(_textTexture, right, Color.Red * 0.75f);
                _resourceLibrary.CommonSpriteBatch.End();
            }
        }

        Rectangle CreateSelectionRectangle(Vector2 start, Vector2 stop)
        {
            var width = Math.Abs((int)(stop.X - start.X));
            var height = Math.Abs((int)(stop.Y - start.Y));

            var x = (int)Math.Min(start.X, stop.X);
            var y = (int)Math.Min(start.Y, stop.Y);

            return new Rectangle(x, y, width, height);
        }

        bool IsSelectionRectangle(Rectangle rect)
        {
            var area = rect.Width * rect.Height;
            if (area < 10)
                return false;

            return true;
        }

        public void Dispose()
        {
            _textTexture = _graphicsResourceCreator.DisposeTracked(_textTexture);
        }
    }
}

