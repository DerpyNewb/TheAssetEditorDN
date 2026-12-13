using Editors.KeyframeEditor.Commands;
using Editors.Shared.Core.Common.BaseControl;
using GameWorld.Core.Animation.Posing;
using GameWorld.Core.Services;
using Microsoft.Extensions.DependencyInjection;
using Shared.Core.Plugins;
using Shared.Core.ToolCreation;

[assembly: AssetEditorPlugin(typeof(Editors.KeyframeEditor.KeyframeEditorPlugin))]

namespace Editors.KeyframeEditor
{
    public class KeyframeEditorPlugin : AssetEditorPlugin
    {
        public static readonly EditorId KeyframeEditor = new("AnimationKeyFrame_Editor");

        public override PluginInfo Info => new("keyframe-editor", "Keyframe Editor");

        public override void ConfigureServices(IServiceCollection serviceCollection)
        {
            serviceCollection.AddScoped<AnimationKeyframeEditorViewModel>();
            serviceCollection.AddScoped(x => new JointLimitStore(x.GetRequiredService<ISkeletonAnimationLookUpHelper>(), JointLimitStore.DefaultFolder));

            serviceCollection.AddTransient<DeleteFrameBoneCommand>();
            serviceCollection.AddTransient<DuplicateFrameBoneCommand>();
            serviceCollection.AddTransient<InterpolateFramesBoneCommand>();
            serviceCollection.AddTransient<InterpolateAcrossFramesBoneCommand>();
            serviceCollection.AddTransient<InterpolateFramesSelectedBonesBoneCommand>();
            serviceCollection.AddTransient<PasteIntoSelectedBonesInRangeTransformFromClipboardBoneCommand>();
            serviceCollection.AddTransient<PasteIntoSelectedBonesTransformBoneCommand>();
            serviceCollection.AddTransient<PasteIntoSelectedBonesTransformFromClipboardBoneCommand>();
            serviceCollection.AddTransient<PasteWholeInRangeTransformFromClipboardBoneCommand>();
            serviceCollection.AddTransient<PasteWholeTransformBoneCommand>();
            serviceCollection.AddTransient<PasteWholeTransformFromClipboardBoneCommand>();
            serviceCollection.AddTransient<ResetTransformBoneCommand>();
        }

        public override void Register(IPluginRegistrar registrar)
        {
            registrar
                .AddEditor<AnimationKeyframeEditorViewModel, EditorHostView>(KeyframeEditor, "Keyframe Editor")
                .AddToToolsMenu(ToolsMenuSection.Animation);
        }
    }
}
