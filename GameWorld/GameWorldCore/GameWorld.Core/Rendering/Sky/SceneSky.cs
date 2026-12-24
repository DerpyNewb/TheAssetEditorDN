using GameWorld.Core.Components.Rendering;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace GameWorld.Core.Rendering.Sky
{
    public sealed class SceneSky
    {
        // CAMetalRoughnessHelper.hlsli's, so a mirror shows the sky as bright as it is behind it
        const float CubeBrightness = 0.261f;

        readonly QuadRenderer _quad;
        readonly Texture2D _picture;
        readonly float _exposure;
        readonly int _verticalScale;

        public SkySource Source { get; }
        public TextureCube Diffuse { get; }
        public TextureCube Reflections { get; }

        public SceneSky(SkySource source, Panorama panorama, GraphicsDevice device, IGraphicsResourceCreator creator)
        {
            Source = source;
            _quad = new QuadRenderer(device);
            _exposure = SkyLighting.Exposure(panorama);
            _verticalScale = panorama.VerticalScale;
            var diffuse = SkyLighting.Diffuse(panorama, _exposure);
            var reflections = SkyLighting.Reflections(panorama, _exposure);

            try
            {
                _picture = creator.CreateTexture2D(panorama.Width, panorama.Height, false, SurfaceFormat.HalfVector4);
                _picture.SetData(panorama.Pixels);
                Diffuse = creator.Track(new TextureCube(device, SkyLighting.DiffuseSize, false, SurfaceFormat.HalfVector4));
                Fill(Diffuse, [diffuse]);
                Reflections = creator.Track(new TextureCube(device, SkyLighting.ReflectionSize, true, SurfaceFormat.HalfVector4));
                Fill(Reflections, reflections);
            }
            catch
            {
                Dispose(creator);
                throw;
            }
        }

        static void Fill(TextureCube cube, HalfColour[][][] mips)
        {
            for (var mip = 0; mip < mips.Length; mip++)
            {
                for (var face = 0; face < 6; face++)
                    cube.SetData((CubeMapFace)face, mip, null, mips[mip][face], 0, mips[mip][face].Length);
            }
        }

        public void Draw(GraphicsDevice device, Effect effect, CommonShaderParameters parameters)
        {
            // An orthographic view looks one way at every pixel, which would fill it with one colour
            var view = parameters.View;
            view.Translation = Vector3.Zero;
            var projection = parameters.Projection.M44 == 0 ? parameters.Projection : ArcBallCamera.PerspectiveProjection(device.Viewport.AspectRatio);
            effect.Parameters["ScreenToWorld"].SetValue(Matrix.Invert(view * projection));
            effect.Parameters["EnvMapTransform"].SetValue(Matrix.CreateRotationY(parameters.EnvLightRotationsRadians_Y));
            effect.Parameters["Light"].SetValue(parameters.LightColour * (CubeBrightness * _exposure * parameters.LightIntensityMult * parameters.EnvironmentIntensity));
            effect.Parameters["VerticalScale"].SetValue((float)_verticalScale);
            effect.Parameters["Panorama"].SetValue(_picture);

            (device.BlendState, device.DepthStencilState, device.RasterizerState) = (BlendState.Opaque, DepthStencilState.None, RasterizerState.CullNone);
            // The pass leaves its own sampler on the device, and the models take whatever it holds
            var sampler = device.SamplerStates[0];
            effect.CurrentTechnique.Passes[0].Apply();
            _quad.RenderQuad(device, -Vector2.One, Vector2.One);
            device.SamplerStates[0] = sampler;
        }

        public void Dispose(IGraphicsResourceCreator creator)
        {
            creator.DisposeTracked(_picture);
            creator.DisposeTracked(Diffuse);
            creator.DisposeTracked(Reflections);
        }
    }
}
