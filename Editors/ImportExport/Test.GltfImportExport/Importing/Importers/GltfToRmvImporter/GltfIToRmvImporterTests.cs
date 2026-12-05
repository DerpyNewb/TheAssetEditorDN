using Editors.TextureImportExport.Exporting.Exporters.DdsToMaterialPng;
using Editors.TextureImportExport.Exporting.Exporters.DdsToNormalPng;
using Editors.GltfImportExport.Exporting.Exporters.RmvToGltf.Helpers;
using Editors.GltfImportExport.Importing.Importers.GltfToRmv;
using Editors.GltfImportExport.Importing.Importers.GltfToRmv.Helper;
using GameWorld.Core.Services;
using Moq;
using Shared.Core.ErrorHandling;
using Shared.Core.Events;
using Shared.Core.PackFiles;
using Shared.Core.PackFiles.Models;
using Shared.Core.PackFiles.Models.Containers;
using Shared.Core.Services;
using Shared.GameFormats.RigidModel;
using Shared.TestUtility;
using Test.GltfImportExport.Exporting.Exporters.RmvToGlft;
using Test.TestingUtility.TestUtility;

namespace Test.GltfImportExport.Importing.Importers.GltfImporterTest
{
    class TestData
    {
        public static readonly string InputGtlfFile = PathHelper.GetDataFile(@"Karl_Gltf_Resaved_From_Blender\karl_franz_imported_and_saved_to_blendfile_and_exported_to_gltf_from_blender.gltf");
        public static readonly string InputPack = PathHelper.GetDataFolder("Data\\Karl_and_celestialgeneral_Pack");

        public static class GltfExpected
        {
            public const int logicalMaterials = 4;
            public const int nodes = 78;
            public const int skinCount = 1;
            public const int textureCount = 12;
            public const int logicalMeshes = 4;
            public const int primtivesMesh0 = 1;
            public const int primtivesMesh0IndexCount = 25539;
        }

        public static class Rmv2Expected
        {
            public const string skeletonName = "humanoid01";            
            public const int lodCount = 1;
            public const int lod0MeshCount = 4;
            public const int Lod0Mesh0IndexCount = 25539;
            public const int Lod0Mesh0VertexCount = 6397;
            public const int Lod0Mesh0TextureCount = 4;
        }
    }

    // Tests Full Import (Importer.Import())
    class GltfToRmv2ImporterTest
    {
        [Test]
        public void Test()
        {
            // Arrange 
            var pfs = PackFileSerivceTestHelper.Create(TestData.InputPack);

            var meshBuilder = new GltfMeshBuilder();
            var eventHub = new Mock<IGlobalEventHub>();
            var skeletontonLookupHelper = new SkeletonAnimationLookUpHelper(pfs, eventHub.Object);
            var skeletontonBuilder = new GltfSkeletonBuilder(pfs);
            var animationBuilder = new GltfAnimationBuilder(pfs);
            var sceneSaver = new TestGltfSceneSaver();
            var standardDialog = new Mock<IStandardDialogs>();
            var sceneLoader = new GltfSceneLoader(standardDialog.Object);
            var materialBuilder = new RmvMaterialBuilder();
            var importer = new GltfImporter(pfs, skeletontonLookupHelper, materialBuilder);
            var packFileContainer = PackFileContainer.CreatePackFile("new");
            var settings = new GltfImporterSettings(TestData.InputGtlfFile, "skeletons", packFileContainer, Shared.Core.Settings.GameTypeEnum.Warhammer3, true, true, true, true, true, 20.0f);

            // Act
            importer.Import(settings);
            var rmv2FileName = @$"{settings.DestinationPackPath}\{Path.GetFileNameWithoutExtension(settings.InputGltfFile)}.rigid_model_v2".ToLower();
            var isPackFileAddedToContainer = packFileContainer.FileList.TryGetValue(rmv2FileName, out var packFile);
                         
            //  Assert                        
            Assert.That(isPackFileAddedToContainer, Is.EqualTo(true));            
            var rmv2File = ModelFactory.Create().Load(packFile!.DataSource!.ReadData());
            Assert.That(rmv2File, Is.Not.Null);
            Assert.That(rmv2File!.LodHeaders.Length, Is.EqualTo(TestData.Rmv2Expected.lodCount));            
            Assert.That(rmv2File!.LodHeaders[0].MeshCount, Is.EqualTo(TestData.Rmv2Expected.lod0MeshCount));
            
            Assert.That(rmv2File!.ModelList.Length, Is.EqualTo(TestData.Rmv2Expected.lodCount));
            Assert.That(rmv2File!.ModelList[0].Length, Is.EqualTo(TestData.Rmv2Expected.lod0MeshCount));
            
            Assert.That(rmv2File!.ModelList[0][0]!.Material!.GetAllTextures().Count(), Is.EqualTo(TestData.Rmv2Expected.Lod0Mesh0TextureCount));
            Assert.That(rmv2File!.ModelList[0][0]!.Mesh.IndexList.Length, Is.EqualTo(TestData.Rmv2Expected.Lod0Mesh0IndexCount));
            Assert.That(rmv2File!.ModelList[0][0]!.Mesh.VertexList.Length, Is.EqualTo(TestData.Rmv2Expected.Lod0Mesh0VertexCount));
            Assert.That(
                packFileContainer.FileList.Keys.Any(path => Path.GetFileName(path).Contains(" _")),
                Is.False);

            // The .wsmodel beside it names the model and a material for every part, and each texture a material names is in the pack.
            var wsModelFile = packFileContainer.FindFile(Path.ChangeExtension(rmv2FileName, ".wsmodel"));
            Assert.That(wsModelFile, Is.Not.Null, "no .wsmodel beside the imported model");
            var wsModel = new Shared.GameFormats.WsModel.WsModelFile(wsModelFile!);
            Assert.That(wsModel.GeometryPath, Is.EqualTo(rmv2FileName.Replace('\\', '/')));
            Assert.That(wsModel.MaterialList, Has.Count.EqualTo(rmv2File.ModelList.Sum(lod => lod.Length)));
            foreach (var entry in wsModel.MaterialList)
            {
                var material = new Shared.GameFormats.WsModel.WsModelMaterialFile(packFileContainer.FindFile(entry.MaterialPath)!);
                // CA's common textures, which an empty slot names (commontextures/default_black.dds and the like), live in the game's packs, not this one.
                Assert.That(material.Textures.Values, Has.All.Matches<string>(t => t == t.ToLowerInvariant() && !t.Contains(' ')), entry.MaterialPath);
                var imported = material.Textures.Values.Where(t => t.StartsWith(settings.DestinationPackPath + "/")).ToList();
                Assert.That(imported, Is.Not.Empty, $"{entry.MaterialPath} names none of the imported textures");
                Assert.That(imported, Has.All.Matches<string>(t => packFileContainer.FindFile(t) != null), entry.MaterialPath);
            }
        }

        [Test]
        public void InvalidGltf_ReturnsReadableFailure()
        {
            var packFileService = new Mock<IPackFileService>();
            var materialBuilder = new RmvMaterialBuilder();
            var importer = new GltfImporter(
                packFileService.Object,
                Mock.Of<ISkeletonAnimationLookUpHelper>(),
                materialBuilder);
            var settings = new GltfImporterSettings(
                Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.gltf"),
                "models",
                PackFileContainer.CreatePackFile("new"),
                Shared.Core.Settings.GameTypeEnum.Warhammer3,
                false,
                false,
                false,
                false,
                false,
                20.0f);

            var result = importer.Import(settings);

            Assert.Multiple(() =>
            {
                Assert.That(result.Succeeded, Is.False);
                Assert.That(result.Errors, Has.Some.Contains("Can't read the glTF/GLB file"));
                Assert.That(result.Exception, Is.TypeOf<InvalidDataException>());
            });
        }
    }

    // A glTF mesh with two materials is one mesh with two primitives. Only the first primitive used to be read, so the second
    // material's half of the mesh was silently left behind. Each primitive is now its own part with its own textures.
    class GltfMultiPrimitiveImportTest
    {
        [Test]
        public void EveryPrimitiveOfAMeshBecomesAPartWithItsOwnTextures()
        {
            var glb = Path.Combine(Path.GetTempPath(), $"karl_two_primitives_{Guid.NewGuid():N}.glb");
            var model = SharpGLTF.Schema2.ModelRoot.Load(TestData.InputGtlfFile);
            // The body gets the head's primitive and material: Karl's two bodies share their images, and identical textures
            // are written once, so a second body primitive would name the same files.
            var first = model.LogicalMeshes[0].Primitives[0];
            var second = model.LogicalMeshes[2].Primitives[0];
            var added = model.LogicalMeshes[0].CreatePrimitive();
            foreach (var accessor in second.VertexAccessors)
                added.SetVertexAccessor(accessor.Key, accessor.Value);
            added.SetIndexAccessor(second.IndexAccessor);
            added.Material = second.Material;
            model.SaveGLB(glb);
            try
            {
                var pfs = PackFileSerivceTestHelper.Create(TestData.InputPack);
                var importer = new GltfImporter(pfs, new SkeletonAnimationLookUpHelper(pfs, new Mock<IGlobalEventHub>().Object), new RmvMaterialBuilder());
                var container = PackFileContainer.CreatePackFile("new");
                var settings = new GltfImporterSettings(glb, "skeletons", container, Shared.Core.Settings.GameTypeEnum.Warhammer3, true, true, true, true, false, 20.0f);

                var result = importer.Import(settings);

                Assert.That(result.Succeeded, Is.True, string.Join(Environment.NewLine, result.Errors));
                var rmvPath = $@"{settings.DestinationPackPath}\{Path.GetFileNameWithoutExtension(glb)}.rigid_model_v2".ToLower();
                var parts = ModelFactory.Create().Load(container.FindFile(rmvPath)!.DataSource!.ReadData()).ModelList[0];
                Assert.That(parts, Has.Length.EqualTo(TestData.Rmv2Expected.lod0MeshCount + 1), "mesh 0's second primitive is a part of its own");
                Assert.That(parts[0].Mesh.IndexList, Has.Length.EqualTo(first.GetIndices().Count));
                Assert.That(parts[1].Mesh.IndexList, Has.Length.EqualTo(second.GetIndices().Count));
                Assert.That(parts.Select(p => p.Material.ModelName).Distinct().Count(), Is.EqualTo(parts.Length), "part names are unique");
                // The neutral mask the import adds for a material without one is a single shared file, so it is left out here.
                static List<string> FromGltf(RmvModel part) => part.Material.GetAllTextures()
                    .Where(t => t.TexureType != Shared.GameFormats.RigidModel.Types.TextureType.Mask).Select(t => t.Path).ToList();
                var firstTextures = FromGltf(parts[0]);
                var secondTextures = FromGltf(parts[1]);
                Assert.That(firstTextures.Intersect(secondTextures), Is.Empty, "each primitive's material has its own files");
                Assert.That(firstTextures.Concat(secondTextures), Has.All.Matches<string>(t => container.FindFile(t) != null));
            }
            finally
            {
                File.Delete(glb);
            }
        }
    }

    // Tests some Components of Importer pipeline
    class GltfToRmv2ImporterComponentTest
    {
        [Test]
        public void TestGltfApiLoad()
        {
            // Arrange 
            var pfs = PackFileSerivceTestHelper.Create(TestData.InputPack);

            var meshBuilder = new GltfMeshBuilder();
            var eventHub = new Mock<IGlobalEventHub>();
            var standardDialog = new Mock<IStandardDialogs>();
            var skeletontonLookupHelper = new SkeletonAnimationLookUpHelper(pfs, eventHub.Object);
            var skeletontonBuilder = new GltfSkeletonBuilder(pfs);
            var animationBuilder = new GltfAnimationBuilder(pfs);
            var materialBuilder = new RmvMaterialBuilder();
            var sceneLoader = new GltfSceneLoader(standardDialog.Object);
            var skeletonFile = skeletontonLookupHelper.GetSkeletonFileFromName(TestData.Rmv2Expected.skeletonName);
            var packFileContainer = PackFileContainer.CreatePackFile("new");
            var settings = new GltfImporterSettings(TestData.InputGtlfFile, "skeletons", packFileContainer, Shared.Core.Settings.GameTypeEnum.Warhammer3, true, true, true, true, true, 20.0f);

            // Act....          
            var modelRoot = sceneLoader.Load(settings);

            // Assert            
            // Assert API correct load
            Assert.That(modelRoot, Is.Not.Null);
            Assert.That(modelRoot.LogicalMaterials!.Count(), Is.EqualTo(TestData.GltfExpected.logicalMaterials));
            Assert.That(modelRoot.LogicalNodes!.Count(), Is.EqualTo(TestData.GltfExpected.nodes));
            Assert.That(modelRoot.LogicalSkins!.Count(), Is.EqualTo(TestData.GltfExpected.skinCount));
            Assert.That(modelRoot.LogicalTextures!.Count(), Is.EqualTo(TestData.GltfExpected.textureCount));
            Assert.That(modelRoot.LogicalMeshes!.Count(), Is.EqualTo(TestData.GltfExpected.logicalMeshes));
            Assert.That(modelRoot.LogicalMeshes[0].Primitives!.Count(), Is.EqualTo(TestData.GltfExpected.primtivesMesh0));
            Assert.That(modelRoot.LogicalMeshes[0].Primitives[0].GetIndices().Count(), Is.EqualTo(TestData.GltfExpected.primtivesMesh0IndexCount));

        }

        [Test]
        public void TestRmvMesgBuilder()
        {
            //  Arrange *
            var pfs = PackFileSerivceTestHelper.Create(TestData.InputPack);

            var meshBuilder = new GltfMeshBuilder();
            var eventHub = new Mock<IGlobalEventHub>();
            var standardDialog = new Mock<IStandardDialogs>();
            var skeletontonLookupHelper = new SkeletonAnimationLookUpHelper(pfs, eventHub.Object);
            var skeletontonBuilder = new GltfSkeletonBuilder(pfs);
            var animationBuilder = new GltfAnimationBuilder(pfs);
            var materialBuilder = new RmvMaterialBuilder();
            var sceneLoader = new GltfSceneLoader(standardDialog.Object);
            var skeletonFile = skeletontonLookupHelper.GetSkeletonFileFromName(TestData.Rmv2Expected.skeletonName);
            var packFileContainer = PackFileContainer.CreatePackFile("new");
            var settings = new GltfImporterSettings(TestData.InputGtlfFile, "skeletons", packFileContainer, Shared.Core.Settings.GameTypeEnum.Warhammer3, true, true, true, true, true, 20.0f);

            //  Act 
            var modelRoot = sceneLoader.Load(settings);
            var rmv2Mesh = RmvMeshBuilder.Build(settings, modelRoot, skeletonFile, TestData.Rmv2Expected.skeletonName.ToLower());

            // Assert             
            Assert.That(skeletonFile, Is.Not.Null);
            Assert.That(rmv2Mesh, Is.Not.Null);
            Assert.That(rmv2Mesh.Header.SkeletonName, Is.EqualTo(TestData.Rmv2Expected.skeletonName));
            Assert.That(rmv2Mesh.ModelList, Is.Not.Null);
            Assert.That(rmv2Mesh.ModelList.Length, Is.EqualTo(TestData.Rmv2Expected.lodCount));
            Assert.That(rmv2Mesh.ModelList[0].Length, Is.EqualTo(TestData.Rmv2Expected.lod0MeshCount));
            Assert.That(rmv2Mesh.ModelList[0][0].Mesh, Is.Not.Null);
            Assert.That(rmv2Mesh.ModelList[0][0].Material, Is.Not.Null);
            Assert.That(rmv2Mesh.ModelList[0][0].Material.MaterialId, Is.EqualTo(ModelMaterialEnum.weighted));
            Assert.That(rmv2Mesh.ModelList[0][0].Material.BinaryVertexFormat, Is.EqualTo(VertexFormat.Cinematic));
            Assert.That(rmv2Mesh.ModelList[0][0].Mesh.IndexList, Is.Not.Null);
            Assert.That(rmv2Mesh.ModelList[0][0].Mesh.IndexList.Length, Is.EqualTo(TestData.Rmv2Expected.Lod0Mesh0IndexCount));
            Assert.That(rmv2Mesh.ModelList[0][0].Mesh.VertexList.Length, Is.EqualTo(TestData.Rmv2Expected.Lod0Mesh0VertexCount));
        }
    }
}
