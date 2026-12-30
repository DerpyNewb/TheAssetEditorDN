using GameWorld.Core.Rendering.Materials;
using GameWorld.Core.Rendering.Materials.Capabilities;
using GameWorld.Core.Rendering.Materials.Shaders;
using GameWorld.Core.Test.TestUtility;
using Shared.Core.Games;
using Microsoft.Xna.Framework;
using Game = Shared.Core.Games.Game;
using Shared.Core.Settings;
using Shared.GameFormats.RigidModel;
using Shared.GameFormats.RigidModel.Types;
using Shared.GameFormats.WsModel;

namespace GameWorld.Core.Test.Rendering.Materials
{
    internal class CapabilityMaterialFactoryTests
    {
        // A CA material's alpha follows its shader, not its name, which disagree on 291 of CA's 10,909 (2026-11-22). The
        // capability's UseAlpha is what a Kitbash save writes into the .rigid_model_v2 flag and the new material's shader.
        [TestCase("vmp_dieter_manticore_body_01_weighted4_alpha_off.xml", "shaders/weighted4_character_alpha.xml.shader", true)]
        [TestCase("some_body_01_weighted2_alpha_on.xml", "shaders/weighted2_character.xml.shader", false)]
        [TestCase("emp_griffon_body_01_weighted2_alpha_off.xml", "shaders/weighted2_character_alphatint.xml.shader", false)]
        [TestCase("some_body_01_weighted2_alpha_on.xml", "shaders/weighted2_character_emissive_ghost_alphatint.xml.shader", false)]
        [TestCase("some_wing_weighted4.xml", "shaders/weighted4_character_emissive_ghost_alpha.xml.shader", true)]
        [TestCase("some_body_01_weighted2_alpha_on.xml", null, true)]
        [TestCase("some_body_01_weighted2_alpha_off.xml", null, false)]
        public void Create_FromWsFile_AlphaFollowsTheShader(string name, string? shader, bool expectedAlpha)
        {
            var xml = $"<material><name>{name}</name>" + (shader == null ? "" : $"<shader>{shader}</shader>") + "</material>";
            var wsMaterial = new WsModelMaterialFile(xml);

            var material = new CapabilityMaterialFactory(new ApplicationSettingsService(Game.Warhammer3), null).Create(null, wsMaterial);

            Assert.That(material.GetCapability<MaterialBaseCapability>().UseAlpha, Is.EqualTo(expectedAlpha));
        }


        [Test]
        public void Create_FromRmv_Wh3_Default()
        {
            var rmvMaterial = RmvMaterialHelper
                .Create(ModelMaterialEnum.weighted)
                .SetAlpha(true)
                .AssignMaterials([TextureType.Normal, TextureType.MaterialMap]);

            var appSettings = new ApplicationSettingsService(Game.Warhammer3);
            var abstractMaterialFactory = new CapabilityMaterialFactory(appSettings, null);
            var material = abstractMaterialFactory.Create(rmvMaterial, null);

            Assert.That(material, Is.TypeOf<Core.Rendering.Materials.Shaders.MetalRough.MetalRough_DefaultMaterial>());

            var defaultCapabiliy = material.TryGetCapability<MetalRoughCapability>();
            Assert.That(defaultCapabiliy, Is.Not.Null);

            Assert.That(defaultCapabiliy.MaterialMap.TexturePath, Is.EqualTo($"texturePath/{TextureType.MaterialMap}.dds"));
            Assert.That(defaultCapabiliy.MaterialMap.UseTexture, Is.True);

            Assert.That(defaultCapabiliy.NormalMap.TexturePath, Is.EqualTo($"texturePath/{TextureType.Normal}.dds"));
            Assert.That(defaultCapabiliy.NormalMap.UseTexture, Is.True);

            Assert.That(defaultCapabiliy.BaseColour.TexturePath, Is.EqualTo(""));
            Assert.That(defaultCapabiliy.BaseColour.UseTexture, Is.False);

            Assert.That(defaultCapabiliy.UseAlpha, Is.True);
        }

        [Test]
        public void Create_FromWs_Wh3_Default()
        {
            var wsMaterial = new WsModelMaterialFile()
            {
                Alpha = false,
                Name = "cth_celestial_general_body_01_weighted4_alpha_off.xml",
                ShaderPath = "shaders/weighted4_character.xml.shader",
                Textures = new()
                {
                    {TextureType.Normal, $"texturePath/wsmodel/{TextureType.Normal}.dds"},
                    {TextureType.MaterialMap, $"texturePath/wsmodel/{TextureType.MaterialMap}.dds"}
                }
            };

            var appSettings = new ApplicationSettingsService(Game.Warhammer3);
            var abstractMaterialFactory = new CapabilityMaterialFactory(appSettings, null);
            var material = abstractMaterialFactory.Create(null, wsMaterial);

            Assert.That(material, Is.TypeOf<Core.Rendering.Materials.Shaders.MetalRough.MetalRough_DefaultMaterial>());

            var defaultCapabiliy = material.TryGetCapability<MetalRoughCapability>();
            Assert.That(defaultCapabiliy, Is.Not.Null);

            Assert.That(defaultCapabiliy.MaterialMap.TexturePath, Is.EqualTo($"texturePath/wsmodel/{TextureType.MaterialMap}.dds"));
            Assert.That(defaultCapabiliy.MaterialMap.UseTexture, Is.True);

            Assert.That(defaultCapabiliy.NormalMap.TexturePath, Is.EqualTo($"texturePath/wsmodel/{TextureType.Normal}.dds"));
            Assert.That(defaultCapabiliy.NormalMap.UseTexture, Is.True);

            Assert.That(defaultCapabiliy.BaseColour.TexturePath, Is.EqualTo(""));
            Assert.That(defaultCapabiliy.BaseColour.UseTexture, Is.False);

            Assert.That(defaultCapabiliy.UseAlpha, Is.False);
        }

        [Test]
        public void Create_FromWs_Wh3_Emissive()
        {
            var rmvMaterial = RmvMaterialHelper
                .Create(ModelMaterialEnum.weighted);

            var wsMaterial = new WsModelMaterialFile()
            {
                Name = "cth_celestial_general_body_01_weighted4_alpha_off.xml",
                ShaderPath = "shaders/weighted4_character_emissive.xml.shader",
            };

            var appSettings = new ApplicationSettingsService(Game.Warhammer3);
            var abstractMaterialFactory = new CapabilityMaterialFactory(appSettings, null);
            var material = abstractMaterialFactory.Create(rmvMaterial, wsMaterial);

            Assert.That(material, Is.TypeOf<Core.Rendering.Materials.Shaders.MetalRough.MetalRough_EmissiveMaterial>());

            var emissiveCapability = material.TryGetCapability<EmissiveCapability>();
            Assert.That(emissiveCapability, Is.Not.Null);
        }

        // Preview capability draws a mesh's tint and faction colours. It is off unless Settings turns it on, and a change of material
        // keeps the mesh's own choice.
        [TestCase(false)]
        [TestCase(true)]
        public void Create_Wh3_TintPreview_FollowsTheSetting_AndAChangeOfMaterialKeepsIt(bool setting)
        {
            var appSettings = new ApplicationSettingsService(Game.Warhammer3);
            appSettings.CurrentSettings.PreviewTintCapability = setting;
            var factory = new CapabilityMaterialFactory(appSettings, null);

            var material = factory.Create(RmvMaterialHelper.Create(ModelMaterialEnum.weighted), null);
            Assert.That(material.GetCapability<TintCapability>().ApplyCapability, Is.EqualTo(setting));

            var tint = material.GetCapability<TintCapability>();
            tint.ApplyCapability = !setting;
            tint.UseTinting = true;
            tint.TintColours[1] = Vector3.One;
            var changed = factory.ChangeMaterial(material, CapabilityMaterialsEnum.MetalRoughPbr_Emissive).GetCapability<TintCapability>();
            Assert.That(changed.ApplyCapability, Is.EqualTo(!setting));
            Assert.That(changed.UseTinting, Is.True);
            Assert.That(changed.TintColours[1], Is.EqualTo(Vector3.One));
            Assert.That(changed.TintColours, Is.Not.SameAs(tint.TintColours), "the clone shares the source's colour array");
        }

        // ION uses the same metal rough materials as WH3
        [Test]
        public void Create_FromRmv_Ion_Default()
        {
            var rmvMaterial = RmvMaterialHelper
                .Create(ModelMaterialEnum.weighted)
                .AssignMaterials([TextureType.Normal, TextureType.MaterialMap]);

            var appSettings = new ApplicationSettingsService(Game.FruitOfTheDragon);
            var abstractMaterialFactory = new CapabilityMaterialFactory(appSettings, null);
            var material = abstractMaterialFactory.Create(rmvMaterial, null);

            Assert.That(material, Is.TypeOf<Core.Rendering.Materials.Shaders.MetalRough.MetalRough_DefaultMaterial>());
        }

        [Test]
        public void Create_FromWs_Ion_Emissive()
        {
            var rmvMaterial = RmvMaterialHelper
                .Create(ModelMaterialEnum.weighted);

            var wsMaterial = new WsModelMaterialFile()
            {
                Name = "ion_body_01_weighted4_alpha_off.xml",
                ShaderPath = "shaders/weighted4_character_emissive.xml.shader",
            };

            var appSettings = new ApplicationSettingsService(Game.FruitOfTheDragon);
            var abstractMaterialFactory = new CapabilityMaterialFactory(appSettings, null);
            var material = abstractMaterialFactory.Create(rmvMaterial, wsMaterial);

            Assert.That(material, Is.TypeOf<Core.Rendering.Materials.Shaders.MetalRough.MetalRough_EmissiveMaterial>());
        }

        [Test]
        public void Create_FromRmv_Rome_Default()
        {
            var rmvMaterial = RmvMaterialHelper
                .Create(ModelMaterialEnum.weighted)
                .SetAlpha(true)
                .AssignMaterials([TextureType.Normal, TextureType.Gloss]);

            var appSettings = new ApplicationSettingsService(Game.Rome2);
            var abstractMaterialFactory = new CapabilityMaterialFactory(appSettings, null);
            var material = abstractMaterialFactory.Create(rmvMaterial, null);

            Assert.That(material, Is.TypeOf<Core.Rendering.Materials.Shaders.SpecGloss.SpecGloss_DefaultMaterial>());

            var defaultCapabiliy = material.TryGetCapability<SpecGlossCapability>();
            Assert.That(defaultCapabiliy, Is.Not.Null);

            Assert.That(defaultCapabiliy.GlossMap.TexturePath, Is.EqualTo($"texturePath/{TextureType.Gloss}.dds"));
            Assert.That(defaultCapabiliy.GlossMap.UseTexture, Is.True);

            Assert.That(defaultCapabiliy.NormalMap.TexturePath, Is.EqualTo($"texturePath/{TextureType.Normal}.dds"));
            Assert.That(defaultCapabiliy.NormalMap.UseTexture, Is.True);

            Assert.That(defaultCapabiliy.DiffuseMap.TexturePath, Is.EqualTo(""));
            Assert.That(defaultCapabiliy.DiffuseMap.UseTexture, Is.False);

            Assert.That(defaultCapabiliy.UseAlpha, Is.True);
        }

        [Test]
        public void Create_FromRmv_Rome_DirtAndDecal()
        {
            var rmvMaterial = RmvMaterialHelper
                .Create(ModelMaterialEnum.weighted_decal_dirtmap)
                .SetAlpha(true)
                .SetDecalAndDirt(true, true)
                .AssignMaterials([TextureType.Diffuse, TextureType.Decal_dirtmap, TextureType.Decal_mask, TextureType.Decal_dirtmask]);
            
            var appSettings = new ApplicationSettingsService(Game.Rome2);
            var abstractMaterialFactory = new CapabilityMaterialFactory(appSettings, null);
            var material = abstractMaterialFactory.Create(rmvMaterial, null);
            
            Assert.That(material, Is.TypeOf<Core.Rendering.Materials.Shaders.SpecGloss.SpecGloss_AdvancedRmvMaterial>());
            
            var specGlossCap = material.TryGetCapability<SpecGlossCapability>();
            Assert.That(specGlossCap, Is.Not.Null);
            
            var dirtCap = material.TryGetCapability<AdvancedMaterialCapability>();
            Assert.That(dirtCap, Is.Not.Null);
            Assert.That(dirtCap!.UseDirt, Is.True);
            Assert.That(dirtCap.UseDecal, Is.True);
            Assert.That(dirtCap.UvScale, Is.EqualTo(new Microsoft.Xna.Framework.Vector2(2, 3)));
            Assert.That(dirtCap.TextureTransform, Is.EqualTo(new Microsoft.Xna.Framework.Vector4(1, 2, 3, 4)));
            Assert.That(dirtCap.DirtMap.TexturePath, Is.EqualTo($"texturePath/{TextureType.Decal_dirtmap}.dds"));
            Assert.That(dirtCap.DirtMask.TexturePath, Is.EqualTo($"texturePath/{TextureType.Decal_dirtmask}.dds"));
            Assert.That(dirtCap.DecalMask.TexturePath, Is.EqualTo($"texturePath/{TextureType.Decal_mask}.dds"));
        }
    }
}
