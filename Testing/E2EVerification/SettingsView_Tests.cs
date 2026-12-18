using E2EVerification;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml.Linq;
using System.Windows.Input;
using CommunityToolkit.Mvvm.ComponentModel;
using Editors.Shared.Core.Common.BaseControl;
using Shared.Core.Services;
using Shared.Core.Settings;
using Microsoft.Extensions.DependencyInjection;
using Shared.Ui.Common.MenuSystem;
using Test.TestingUtility.Shared;

namespace Test.E2EVerification
{
    // The Settings window as tabs with groups. WPF drops a binding to a missing property and LocalizationManager prints a
    // missing key as the key, both without a word, so the XAML is read here against the view model and the language files.
    internal class SettingsView_Tests
    {
        internal static readonly XNamespace Wpf = "http://schemas.microsoft.com/winfx/2006/xaml/presentation";
        static readonly Regex BindingPath = new(@"^\{Binding\s+(?:Path=)?([A-Za-z_]\w*)(?=[\s,.}])");
        static readonly Regex LocKey = new(@"\{loc:Loc ([^}\s]+)\}");

        internal static string Root()
        {
            var root = new DirectoryInfo(TestContext.CurrentContext.TestDirectory);
            while (root != null && !File.Exists(Path.Combine(root.FullName, "AssetEditor.sln")))
                root = root.Parent;
            Assert.That(root, Is.Not.Null, "no AssetEditor.sln above the test directory");
            return root!.FullName;
        }

        static string SettingsFile(string name) => Path.Combine(Root(), "AssetEditor", "Views", "Settings", name);
        static XDocument View() => XDocument.Load(SettingsFile("SettingsView.xaml"));
        static bool IsPluginTab(XElement tab) => ((string?)tab.Attribute("Header"))?.Contains("SettingsWindow.Plugin") == true;
        // Upstream's Plugins tab binds to its own view model and upstream's tests cover it; its Plugin settings tab holds pages the plugins supply
        static List<XElement> TopTabs(XDocument view) => view.Descendants(Wpf + "TabItem").Where(t => !t.Ancestors(Wpf + "TabItem").Any()).ToList();
        static List<XElement> SettingsTabs(XDocument view) => TopTabs(view).Where(t => !IsPluginTab(t)).ToList();
        static Type ViewModel(string name) => typeof(AssetEditor.ViewModels.MainViewModel).Assembly.GetType("AssetEditor.ViewModels." + name)!;

        internal static IEnumerable<(XElement Element, string Path)> Bindings(XContainer scope) =>
            scope.Descendants().SelectMany(e => e.Attributes().Select(a => (e, BindingPath.Match(a.Value))))
                .Where(x => x.Item2.Success).Select(x => (x.e, x.Item2.Groups[1].Value));

        internal static bool InTemplate(XElement e) => e.Ancestors(Wpf + "DataTemplate").Any();

        // A binding in a row template names a property of the row: the item type of the list whose template it is in.
        static Type ItemOf(XElement e)
        {
            var list = e.Ancestors(Wpf + "DataTemplate").First().Ancestors(Wpf + "ItemsControl").First();
            return BindingPath.Match((string)list.Attribute("ItemsSource")!).Groups[1].Value switch
            {
                "GameDirectores" => ViewModel("GamePathItem"),
                "HotkeyGroups" => typeof(HotkeyGroup),
                "Rows" => typeof(HotkeyRow),
                "StorageFolders" => ViewModel("StorageFolderViewModel"),
                var source => throw new InvalidOperationException($"a list of {source} the test does not know"),
            };
        }

        [Test]
        public void EveryBinding_NamesAPropertyItsItemHas()
        {
            var settings = ViewModel("SettingsViewModel");
            var bindings = SettingsTabs(View()).SelectMany(Bindings).ToList();

            var missing = bindings.Where(b => (InTemplate(b.Element) ? ItemOf(b.Element) : settings).GetProperty(b.Path) == null)
                .Select(b => b.Path).ToList();

            Assert.That(bindings.Count(b => InTemplate(b.Element)), Is.GreaterThan(0), "the game folder rows are bound to nothing");
            Assert.That(missing, Is.Empty);
        }

        [Test]
        public void TheView_IsSixTabs_AndEverySettingSitsInOneOfThem_UnderAGroupTitle()
        {
            var view = View();
            var tabs = SettingsTabs(view);
            Assert.That(TopTabs(view).Count(IsPluginTab), Is.EqualTo(2), "the Plugins and Plugin settings tabs");
            // A setting is a field CommunityToolkit makes a property of; the generated name drops the underscore and capitalises.
            // The plugin tabs' own state, such as the plugin settings page picked, is not one, and neither is the count that
            // enables the recent files' Clear button.
            var pluginTabState = TopTabs(view).Where(IsPluginTab).SelectMany(Bindings).Select(x => x.Path).Append("RecentPackFileCount").ToHashSet();
            var settings = ViewModel("SettingsViewModel").GetFields(BindingFlags.NonPublic | BindingFlags.Instance)
                .Where(f => f.GetCustomAttribute<ObservablePropertyAttribute>() != null)
                .Select(f => char.ToUpperInvariant(f.Name[1]) + f.Name[2..]).Where(x => !pluginTabState.Contains(x)).ToList();

            var placed = settings.ToDictionary(s => s, s => tabs.Count(t => Bindings(t).Any(b => b.Path == s)));

            Assert.That(tabs, Has.Count.EqualTo(6));
            Assert.That(settings, Has.Count.GreaterThan(5), "the view model's settings were not found");
            Assert.That(placed.Where(x => x.Value != 1).Select(x => x.Key), Is.Empty, "a setting in no tab, or in two");
            Assert.That(tabs.Where(t => t.Descendants(Wpf + "TextBlock").Any(b => (string?)b.Attribute("Style") == "{StaticResource GroupTitle}") == false), Is.Empty,
                "a tab with no group title");
        }

        [Test]
        public void EveryTextTheSettingsWindowShows_IsInEveryLanguage()
        {
            var keys = LocKeys(SettingsFile("SettingsView.xaml"), SettingsFile("SettingsWindow.xaml"));

            Assert.That(keys, Has.Count.GreaterThan(10), "the walk found too few keys to mean anything");
            Assert.That(MissingInALanguage(keys), Is.Empty);
        }

        // A key pressed in a box changes nothing until Save.
        [Test]
        public void ACapturedKey_TakesEffectOnceSaved()
        {
            var runner = new AppTestRunner(forceValidateServiceScopes: false);
            var loc = runner.ServiceProvider.GetRequiredService<LocalizationManager>();
            loc.LoadLanguage("en");
            var hotkeys = runner.ServiceProvider.GetRequiredService<HotkeyService>();
            var settings = ActivatorUtilities.CreateInstance(runner.ServiceProvider, ViewModel("SettingsViewModel"));
            var groups = (List<HotkeyGroup>)settings.GetType().GetProperty("HotkeyGroups")!.GetValue(settings)!;
            var play = groups.SelectMany(x => x.Rows).Single(x => x.Definition.Id == EditorHostBase.PlayPauseHotkey);
            Assert.That(play.Name, Is.EqualTo("Play or pause the animation"));

            play.Capture(Key.P, ModifierKeys.Control);
            Assert.That(hotkeys.Get(EditorHostBase.PlayPauseHotkey), Is.EqualTo(new Hotkey(Key.Space, ModifierKeys.None)), "before Save");
            ((ICommand)settings.GetType().GetProperty("SaveCommand")!.GetValue(settings)!).Execute(null);
            Assert.That(hotkeys.Get(EditorHostBase.PlayPauseHotkey), Is.EqualTo(new Hotkey(Key.P, ModifierKeys.Control)), "after");
        }

        // The Hotkeys tab's names come from the editors' registrations, not the XAML.
        [Test]
        public void EveryHotkeyTheWindowLists_IsNamedInEveryLanguage()
        {
            var keys = new AppTestRunner(forceValidateServiceScopes: false).ServiceProvider.GetRequiredService<HotkeyService>().Definitions
                .SelectMany(x => new[] { x.Group, x.Name }).Append("SettingsWindow.HotkeyClash").Distinct().ToList();

            Assert.That(keys, Has.Count.EqualTo(27), "19 for Kitbash, three for the animation editors, Save, their three groups and the warning");
            Assert.That(MissingInALanguage(keys), Is.Empty);
        }

        // ThemesController loads Themes/ColourDictionaries/<ThemeType>.xaml by name, and a missing key draws as nothing.
        [Test]
        public void EveryTheme_HasItsColourFile_WithEveryKeyTheDarkOneHas()
        {
            static List<string> Keys(string theme) => XDocument.Load(Path.Combine(Root(), "AssetEditor", "Themes", "ColourDictionaries", theme + ".xaml"))
                .Root!.Elements().Select(e => (string)e.Attribute(XName.Get("Key", "http://schemas.microsoft.com/winfx/2006/xaml"))!).ToList();

            var dark = Keys(nameof(Shared.Core.Settings.ThemeType.DarkTheme));
            Assert.That(dark, Has.Count.GreaterThan(100));
            foreach (var theme in Enum.GetValues<Shared.Core.Settings.ThemeType>())
                Assert.That(Keys(theme.ToString()), Is.EqualTo(dark), theme.ToString());
        }

        [Test]
        public void EveryRenderBackground_HasANameAndAColour()
        {
            foreach (var colour in Enum.GetValues<Shared.Core.Settings.BackgroundColour>())
            {
                Assert.That(Shared.Core.Settings.ApplicationSettingsHelper.GetEnumAsString(colour), Is.Not.Empty);
                Assert.That(() => Shared.Core.Settings.ApplicationSettingsHelper.GetEnumAsColour(colour), Throws.Nothing, colour.ToString());
            }
        }

        internal static List<string> LocKeys(params string[] files) =>
            files.SelectMany(f => LocKey.Matches(File.ReadAllText(f)).Select(m => m.Groups[1].Value)).Distinct().ToList();

        // The host's strings and every plugin's, which sit beside each plugin's csproj. French holds only what has been
        // translated since 0.81 and LocalizationManager falls back to English for the rest, so it is not required here.
        internal static List<string> MissingInALanguage(List<string> keys) => new[] { "En", "Cn" }.SelectMany(lang =>
        {
            var files = new[] { Path.Combine(Root(), "AssetEditor", $"Language_{lang}.json") }
                .Concat(Directory.EnumerateFiles(Path.Combine(Root(), "Editors"), $"Language_{lang}.json", SearchOption.AllDirectories)
                    .Where(f => !f.Contains($"{Path.DirectorySeparatorChar}bin{Path.DirectorySeparatorChar}") && !f.Contains($"{Path.DirectorySeparatorChar}obj{Path.DirectorySeparatorChar}")));
            var defined = new HashSet<string>();
            foreach (var file in files)
            {
                using var json = JsonDocument.Parse(File.ReadAllText(file));
                foreach (var property in json.RootElement.EnumerateObject())
                    defined.Add(property.Name);
            }
            return keys.Where(k => !defined.Contains(k)).Select(k => $"{lang}: {k}").ToList();
        }).ToList();
    }
}
