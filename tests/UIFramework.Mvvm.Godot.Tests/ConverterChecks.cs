using Godot;
using UIFramework;
using UIFramework.Mvvm;
using UIFramework.Mvvm.Godot;
namespace NativeMvvm.Tests;
public partial class ConverterChecks : Node
{
    private Task? _run;
    public override void _Ready() => _run = Run();
    public override void _Process(double delta) { if (_run!.IsCompleted) { _run.GetAwaiter().GetResult(); GetTree().Quit(); } }
    private async Task Run()
    {
        var root = new Control { Name = "Window" }; AddChild(root);
        var label = new Label { Name = "Gold", Text = "before preview" }; root.AddChild(label); label.Owner = root;
        var view = new MvvmBindings { Name = "MvvmBindings" }; root.AddChild(view); view.Owner = root;
        using var template = new ConverterVm();
        Check(ResourceSaver.Save(template, "res://Player.tres") == Error.Ok, "VM asset save");
        await using (var context = UIFramework.Godot.UI.Create(root))
        {
            var control = new TargetPresentation();
            root.AddChild(control);
            var target = BindingTargetRegistry.Find(typeof(TargetPresentation), "Delay").CreateTarget(control);
            var rowNode = new UIFramework.UINode();
            await rowNode.AttachAsync(context.Root, "Offer");
            rowNode.Bind("Shop.Gold", target, new BindingOptions { Convert = Converters.Find("NativeMvvm.Tests.ShopConverters.Price") });
            Check(control.Delay == 20, "first binding resolves custom global, target and converter");
            await using var second = UIFramework.Godot.UI.Create(root);
            Check(!ReferenceEquals(context.GetMvvm().GetGlobalViewModel<ConverterVm>("Shop"),
                second.GetMvvm().GetGlobalViewModel<ConverterVm>("Shop")), "global clones belong to their own context");
        }
        view.ViewModels.Add(new ViewModelSourceResource { Name = "Player", Template = template });
        view.AddBinding(label, new ViewBindingResource { Member = "Text", Source = "Player.Gold", Converter = "FormatNumber", ConverterInput = ConverterInput.Constant, ConverterConstant = "125" });
        await using (var preview = new BindingPreview(view)) Check(label.Text == "125", "constant preview");
        Check(label.Text == "before preview" && template.Gold == 10, "preview restore / original asset");
        var group = new Control { Name = "Group" }; root.AddChild(group); group.Owner = root;
        label.Reparent(group); label.Name = "RenamedGold";
        Check(view.GetTarget(view.Bindings[0]) == label, "target reference after reparent and rename");
        var packed = new PackedScene(); Check(packed.Pack(root) == Error.Ok, "scene pack");
        Check(ResourceSaver.Save(packed, "res://Window.tscn") == Error.Ok, "scene save");
        using var savedWindow = ResourceLoader.Load<PackedScene>("res://Window.tscn", cacheMode: ResourceLoader.CacheMode.Ignore);
        var clone = savedWindow.Instantiate<Control>(); AddChild(clone);
        var saved = clone.GetNode<MvvmBindings>("MvvmBindings").Bindings[0];
        Check(saved.Converter == "FormatNumber" && saved.ConverterInput == ConverterInput.Constant && saved.ConverterConstant == "125", "converter scene reload");
        var clonedView = clone.GetNode<MvvmBindings>("MvvmBindings");
        Check(clonedView.GetTarget(saved) == clone.GetNode<Label>("Group/RenamedGold"), "target reference remapped to clone");
        Check(clonedView.GetTarget(saved) != label, "target reference points at original scene");
        clonedView.ViewModels[0].Creation = ViewModelCreation.Manual;
        await using (var preview = new BindingPreview(clonedView)) Check(clone.GetNode<Label>("Group/RenamedGold").Text == "125", "reloaded scene preview");
        Check(clone.GetNode<Label>("Group/RenamedGold").Text == "before preview", "reloaded scene restore");
        var presentation = new TargetPresentation { Name = "Presentation" }; root.AddChild(presentation); presentation.Owner = root;
        view.AddBinding(presentation, new ViewBindingResource { Member = "Delay", Source = "Player.Gold", Converter = "IntToFloat" });
        Check(BindingTargetRegistry.Members(presentation.GetType()).Any(d => d.Member == "Delay"), "custom member discovery");
        var buy = new Button { Name = "Buy" }; root.AddChild(buy); buy.Owner = root;
        view.AddBinding(buy, new ViewBindingResource { Kind = ViewBindingKind.Command, Source = "Player.Purchase", ParameterMode = CommandParameterMode.Constant, ParameterConstant = "2" });
        var items = new ListView { Name = "Items", Size = new Vector2(320, 960), CellSize = new Vector2(320, 32) };
        root.AddChild(items);
        items.Owner = root;
        var row = new Label { Name = "Row" };
        var rowPrice = new TargetPresentation { Name = "Price" };
        row.AddChild(rowPrice);
        rowPrice.Owner = row;
        var rowConfig = new MvvmBindings { Name = "MvvmBindings" };
        row.AddChild(rowConfig);
        rowConfig.Owner = row;
        rowConfig.AddBinding(row, new ViewBindingResource { Member = "Text", Source = "Item.Gold", Converter = "FormatNumber" });
        rowConfig.AddBinding(rowPrice, new ViewBindingResource { Member = "Delay", Source = "Player.Gold", Converter = "IntToFloat" });
        using var scene = new PackedScene();
        Check(scene.Pack(row) == Error.Ok, "list row pack");
        row.Free();
        items.RowTemplate = scene;
        template.Items.Add(template);
        var assets = new ViewModelAssets(); var isolated = (ConverterVm)assets.Clone(template);
        assets.Remap(template, isolated, source => ReferenceEquals(source, template) ? isolated : throw new InvalidOperationException("Unexpected nested asset"));
        Check(ReferenceEquals(isolated.Items[0], isolated), "cyclic container clone"); assets.Release(isolated);
        Check(isolated.Items.Count == 0 && template.Items.Count == 1, "owned container release / original asset preservation");
        var collection = new ViewBindingResource { Kind = ViewBindingKind.Collection, Source = "Player.Items" };
        Check(collection.ItemKey == "Id", "default item key");
        collection.ItemKey = "ProductId";
        view.AddBinding(items, collection);
        await using (var preview = new BindingPreview(view))
        {
            Check(presentation.Delay == 10, "custom target preview");
            Check(items.Content.GetChildCount() == 1 && items.Content.GetChild<Label>(0).Text == "10", "list item preview");
            buy.EmitSignal(BaseButton.SignalName.Pressed);
            Check(template.Gold == 10, "preview executed parameter command");
        }
        Check(presentation.Delay == 7 && items.Content.GetChildCount() == 0 && items.Content.CustomMinimumSize == Vector2.Zero,
            "custom target / list preview restore");
        while (template.Items.Count < 30)
            template.Items.Add(new ConverterVm { ProductId = template.Items.Count, Gold = 10 + template.Items.Count });
        var clock = System.Diagnostics.Stopwatch.StartNew();
        await using (var preview = new BindingPreview(view))
        {
            clock.Stop();
            Check(items.Content.GetChildCount() == 30, "30 preview rows created");
            for (int i = 0; i < template.Items.Count; i++)
            {
                Check(items.TryGetItemView(i, out var product), "row lookup by authored item key");
                var control = ((UIFramework.Godot.UIElement)product.Element!).Control;
                Check(((Label)control).Text == (10 + i).ToString(), "each row resolves its own item");
                Check(control.GetNode<TargetPresentation>("Price").Delay == 10, "each row inherits the parent source");
            }
        }
        Check(items.Content.GetChildCount() == 0 && !items.TryGetItemView(1, out _), "30 preview rows released");
        var invalid = view.Bindings.Single(b => b.Kind == ViewBindingKind.Command);
        invalid.ParameterConstant = "bad";
        try { await using (new BindingPreview(view)) { } throw new InvalidOperationException("invalid preview command accepted"); }
        catch (FormatException) { }
        Check(presentation.Delay == 7 && items.Content.GetChildCount() == 0, "invalid command preview did not restore the view");
        invalid.ParameterConstant = "2";
        using var extended = new PackedScene(); Check(extended.Pack(root) == Error.Ok, "extended scene pack"); Check(ResourceSaver.Save(extended, "res://Extended.tscn") == Error.Ok, "extended scene save");
        using var savedExtended = ResourceLoader.Load<PackedScene>("res://Extended.tscn", cacheMode: ResourceLoader.CacheMode.Ignore);
        var reopened = savedExtended.Instantiate<Control>();
        var reopenedBindings = reopened.GetNode<MvvmBindings>("MvvmBindings");
        var reloaded = reopenedBindings.Bindings.Last();
        Check(reloaded.ItemKey == "ProductId" && reopenedBindings.GetTarget(reloaded) == reopened.GetNode<ListView>("Items")
            && reopened.GetNode<ListView>("Items").RowTemplate != null, "ListView reference, row scene and item key reload");
        Check(reopenedBindings.Bindings.Single(b => b.Kind == ViewBindingKind.Command).ParameterConstant == "2", "command parameter scene reload");
        reopened.Free();
        template.Items.Clear();
        root.QueueFree(); clone.QueueFree(); await ToSignal(GetTree(), SceneTree.SignalName.ProcessFrame);
        File.WriteAllText("converter-checks.txt", $"30 preview rows created/released, first open {clock.Elapsed.TotalMilliseconds:F2} ms. Passed: asset save, constant preview, restoration, original asset, scene save/reload, cloned scene preview/restoration");
    }
    private static void Check(bool value, string message) { if (!value) throw new InvalidOperationException(message); }
}
