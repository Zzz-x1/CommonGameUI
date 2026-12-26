using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using UIFramework.Generators;
using Xunit;

namespace UIFramework.Tests;

public class GeneratorTests
{
    [Fact]
    public void WindowDefinitionsCompileAgainstCoreAloneAndPreserveResourceOptions()
    {
        var code = """
            using UIFramework;
            namespace Lobby
            {
                [Window("UI/Home")]
                public sealed class HomeView : WindowView { }
                public abstract class Detail<T> : WindowView<T> { }
                [Window("UI/Item", WindowMode = WindowInstanceMode.Multiple, CacheMode = NodeCacheMode.KeepAlive)]
                public sealed class ItemView : Detail<int> { }
                [Window("UI/Confirm")]
                public sealed class ConfirmView : Dialog<string, bool> { }
                [Window("UI/Retry")]
                public sealed class RetryView : Dialog<bool> { }

                public static class Calls
                {
                    public static void Compile(StackContainerNode pages, PanelContainerNode panels, ModalContainerNode dialogs)
                    {
                        UIOperation<WindowRef<HomeView>> home = pages.PushAsync(Views.Home);
                        UIOperation<WindowRef<ItemView>> item = panels.OpenAsync(Views.Item, 42);
                        UIOperation<bool> answer = dialogs.ShowDialogAsync(Views.Confirm, "Continue?");
                        UIOperation<bool> queued = dialogs.EnqueueDialogAsync(Views.Retry);
                    }

                    public static bool Verify()
                    {
                        return Views.Item.Resource == "UI/Item" && Views.Item.WindowMode == WindowInstanceMode.Multiple
                            && Views.Item.CacheMode == NodeCacheMode.KeepAlive && Views.Home.Resource == "UI/Home"
                            && Views.Confirm.Resource == "UI/Confirm" && Battle.Views.Home.Resource == "UI/Battle";
                    }
                }
            }
            namespace Battle
            {
                [Window("UI/Battle")]
                internal sealed class HomeView : WindowView { }
            }
            """;
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Where(path => Path.GetFileName(path) == "netstandard.dll" || Path.GetFileName(path).StartsWith("System.", StringComparison.Ordinal))
            .Select(path => MetadataReference.CreateFromFile(path)).Cast<MetadataReference>().ToList();
        references.Add(MetadataReference.CreateFromFile(typeof(UIContext).Assembly.Location));
        var compilation = CSharpCompilation.Create("WindowGame", new[] { CSharpSyntaxTree.ParseText(code) }, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new UIResourceGenerator().AsSourceGenerator());
        driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        Assert.Empty(diagnostics);
        using var stream = new MemoryStream();
        var result = output.Emit(stream);
        Assert.True(result.Success, string.Join(Environment.NewLine, result.Diagnostics));
        var calls = System.Reflection.Assembly.Load(stream.ToArray()).GetType("Lobby.Calls")!;
        Assert.True((bool)calls.GetMethod("Verify")!.Invoke(null, null)!);

        var invalid = output.AddSyntaxTrees(CSharpSyntaxTree.ParseText("""
            class Wrong
            {
                void Open(UIFramework.PanelContainerNode panels)
                {
                    panels.OpenAsync(Lobby.Views.Item, "wrong");
                    panels.OpenAsync(Lobby.Views.Item);
                }
            }
            """));
        Assert.Equal(2, invalid.GetDiagnostics().Count(d => d.Severity == DiagnosticSeverity.Error));
    }

    [Fact]
    public Task GeneratorRegistersWithoutRuntimeReflectionAndProducesTypedCalls() => FrameTest.Run(async () =>
    {
        var code = """
            using UIFramework;
            using UIFramework.Generated;
            namespace Game;
            [UIResource("res://example.tscn", WindowMode = WindowInstanceMode.Multiple, CacheMode = NodeCacheMode.KeepAlive)]
            public class ExampleView : UINode<string> { }
            [UIResource("res://dashboard.tscn")]
            public class DashboardView : UINode { }
            [UIResource("res://shop.tscn")]
            public class ShopView : UINode<bool> { }
            [UIResource("res://confirm.tscn")]
            public class ConfirmView : DialogNode<bool> { }
            [UIResource("res://purchase.tscn")]
            public class PurchaseView : DialogNode<bool>, IParameterizedNode<int>
            {
                public int Parameters { get; private set; }
                protected override void OnSetParameters(object args) => Parameters = (int)args;
            }
            public static class Calls
            {
                public static async System.Threading.Tasks.Task Run(PanelContainerNode windows)
                {
                    await windows.OpenExampleViewAsync("creation");
                    await windows.OpenShopViewAsync(false);
                    await windows.OpenDashboardViewAsync();
                }
                public static async System.Threading.Tasks.Task Verify(UIContext ui,
                    PanelContainerNode windows, StackContainerNode pages, ModalContainerNode dialogs,
                    System.Threading.CancellationToken token)
                {
                    ui.RegisterGeneratedUI();
                    await windows.OpenDashboardViewAsync(playAnimation: false, cancellationToken: token);
                    var shop = await windows.OpenShopViewAsync(true, playAnimation: false);
                    var reopened = await windows.OpenAsync<ShopView>(playAnimation: false);
                    if (!shop.Parameters || !ReferenceEquals(shop, reopened)) throw new System.Exception("Boolean argument lost");
                    var item = await windows.OpenExampleViewAsync("typed creation", false, token);
                    if (item.Parameters != "typed creation") throw new System.Exception("Creation argument lost");
                    var page = await pages.PushExampleViewAsync("typed page", false, token);
                    if (page.Parameters != "typed page") throw new System.Exception("Stack argument lost");
                    var popup = await dialogs.OpenExampleViewAsync("typed modal", false, token);
                    if (popup.Parameters != "typed modal") throw new System.Exception("Modal argument lost");
                    await popup.CloseAsync(false, token).AsTask();
                    var result = dialogs.ShowConfirmViewAsync(false, token);
                    await System.Threading.Tasks.Task.Yield();
                    ((ConfirmView)dialogs.Current).Complete(true);
                    if (!await result) throw new System.Exception("Dialog result lost");
                    var purchase = dialogs.ShowPurchaseViewAsync(42, false, token);
                    await System.Threading.Tasks.Task.Yield();
                    var dialog = (PurchaseView)dialogs.Current;
                    dialog.Complete(dialog.Parameters == 42);
                    if (!await purchase) throw new System.Exception("Dialog argument lost");
                }
                public static System.Threading.Tasks.Task Cancel(PanelContainerNode windows,
                    System.Threading.CancellationToken token) => windows.OpenExampleViewAsync("cancel", false, token);
            }
            """;
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path)).Cast<MetadataReference>().ToList();
        references.Add(MetadataReference.CreateFromFile(typeof(UIContext).Assembly.Location));
        var compilation = CSharpCompilation.Create("GeneratedGame", new[] { CSharpSyntaxTree.ParseText(code) }, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new UIResourceGenerator().AsSourceGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        Assert.Empty(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Empty(output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        var generated = driver.GetRunResult().Results.Single().GeneratedSources.Single().SourceText.ToString();
        Assert.Contains("Register<global::Game.ExampleView>", generated);
        Assert.Contains("PushExampleViewAsync", generated);
        Assert.Contains("string args", generated);
        Assert.Contains("WindowInstanceMode)1", generated);
        Assert.Contains("NodeCacheMode)1", generated);
        Assert.Contains("NodeCacheMode)0", generated);
        Assert.Contains("WindowInstanceMode)0", generated);
        Assert.Contains("OpenAsync<global::Game.DashboardView>(null, playAnimation, cancellationToken)", generated);
        Assert.DoesNotContain("OpenAsync<global::Game.ExampleView>(null, playAnimation, cancellationToken)", generated);
        Assert.DoesNotContain("OpenAsync<global::Game.ShopView>(null, playAnimation, cancellationToken)", generated);
        Assert.DoesNotContain("System.Reflection", generated);
        Assert.DoesNotContain("TabContainerNode", generated);
        using var stream = new MemoryStream();
        Assert.True(output.Emit(stream).Success);
        var calls = System.Reflection.Assembly.Load(stream.ToArray()).GetType("Game.Calls")!;
        var host = new TestHost(); await using var ui = new UIContext(host, host, host);
        ui.DefaultTransition = Transitions.Select(_ => throw new Exception("Animation flag was not forwarded"));
        var windows = new PanelContainerNode(); await windows.AttachAsync(ui.Root, "Windows", new MemoryElement());
        var pages = new StackContainerNode(); await pages.AttachAsync(ui.Root, "Pages", new MemoryElement());
        var dialogs = new ModalContainerNode(); await dialogs.AttachAsync(ui.Root, "Dialogs", new MemoryElement());
        await (Task)calls.GetMethod("Verify")!.Invoke(null, new object[] { ui, windows, pages, dialogs, CancellationToken.None })!;
        Assert.Empty(host.Errors);
        using var canceled = new CancellationTokenSource(); canceled.Cancel();
        var task = (Task)calls.GetMethod("Cancel")!.Invoke(null, new object[] { windows, canceled.Token })!;
        var failure = await Assert.ThrowsAnyAsync<OperationCanceledException>(() => task);
        Assert.Equal(canceled.Token, failure.CancellationToken);
    });
    [Fact] public Task SameNamedNodesGenerateCallsInTheirBusinessNamespaces() => FrameTest.Run(async () =>
    {
        var code = """
            using UIFramework;
            using UIFramework.Generated;
            [UIResource("global")] public class GlobalView : UINode { }
            namespace Game.Lobby
            {
                [UIResource("lobby")] public class SettingsView : UINode { }
                public static class Calls
                {
                    public static System.Threading.Tasks.Task<SettingsView> Open(PanelContainerNode windows) => windows.OpenSettingsViewAsync();
                }
            }
            namespace Game.Battle
            {
                [UIResource("battle")] public class SettingsView : UINode { }
                public static class Calls
                {
                    public static System.Threading.Tasks.Task<SettingsView> Open(PanelContainerNode windows) => windows.OpenSettingsViewAsync();
                }
            }
            public static class Entry
            {
                public static async System.Threading.Tasks.Task Run(UIContext ui, PanelContainerNode windows)
                {
                    ui.RegisterGeneratedUI();
                    var lobby = await Game.Lobby.Calls.Open(windows);
                    var battle = await Game.Battle.Calls.Open(windows);
                    var global = await windows.OpenGlobalViewAsync();
                    if (lobby.GetType() != typeof(Game.Lobby.SettingsView) || battle.GetType() != typeof(Game.Battle.SettingsView)
                        || global.GetType() != typeof(GlobalView)) throw new System.Exception("Wrong generated node type.");
                }
            }
            """;
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Select(path => MetadataReference.CreateFromFile(path)).Cast<MetadataReference>().ToList();
        references.Add(MetadataReference.CreateFromFile(typeof(UIContext).Assembly.Location));
        var compilation = CSharpCompilation.Create("NamespaceCalls", new[] { CSharpSyntaxTree.ParseText(code) }, references,
            new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary));
        GeneratorDriver driver = CSharpGeneratorDriver.Create(new UIResourceGenerator().AsSourceGenerator());
        driver = driver.RunGeneratorsAndUpdateCompilation(compilation, out var output, out var diagnostics);
        Assert.Empty(diagnostics.Where(d => d.Severity == DiagnosticSeverity.Error));
        Assert.Empty(output.GetDiagnostics().Where(d => d.Severity == DiagnosticSeverity.Error));
        using var stream = new MemoryStream();
        Assert.True(output.Emit(stream).Success);
        var entry = System.Reflection.Assembly.Load(stream.ToArray()).GetType("Entry")!;
        var host = new TestHost();
        await using var ui = new UIContext(host, host, host);
        var windows = new PanelContainerNode();
        await windows.AttachAsync(ui.Root, "Windows", new MemoryElement());
        await (Task)entry.GetMethod("Run")!.Invoke(null, new object[] { ui, windows })!;
        Assert.Equal(3, windows.Children.Count);
        Assert.Equal(3, host.Resources.Count);
        Assert.Empty(host.Errors);
    });

}
