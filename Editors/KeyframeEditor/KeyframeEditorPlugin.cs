using AnimationEditor.Common.BaseControl;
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
        }

        public override void Register(IPluginRegistrar registrar)
        {
            registrar
                .AddEditor<AnimationKeyframeEditorViewModel, EditorHostView>(KeyframeEditor, "Keyframe Editor")
                .AddToToolsMenu(ToolsMenuSection.Animation);
        }
    }
}
