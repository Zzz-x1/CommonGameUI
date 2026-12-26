using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.Emit;
using Mono.Cecil;
using Mono.Cecil.Cil;
using UIFramework.Mvvm;
using UIFramework.Mvvm.Weaver;
using Xunit;

namespace UIFramework.Mvvm.Tests;

public class WeaverTests
{
    private static ModuleDefinition Compile(string body, params string[] additionalReferences)
    {
        var references = ((string)AppContext.GetData("TRUSTED_PLATFORM_ASSEMBLIES")!).Split(Path.PathSeparator)
            .Append(typeof(ViewModelAttribute).Assembly.Location).Concat(additionalReferences).Distinct().Select(path => MetadataReference.CreateFromFile(path));
        var tree = CSharpSyntaxTree.ParseText("using System; using System.Threading.Tasks; using UIFramework.Mvvm; " + body, path: "Vm.cs", encoding: Encoding.UTF8);
        var compilation = CSharpCompilation.Create("VmFixture", new[] { tree }, references, new CSharpCompilationOptions(OutputKind.DynamicallyLinkedLibrary, optimizationLevel: OptimizationLevel.Debug));
        var pe = new MemoryStream(); var pdb = new MemoryStream(); var result = compilation.Emit(pe, pdb, options: new EmitOptions(debugInformationFormat: DebugInformationFormat.PortablePdb));
        Assert.True(result.Success, string.Join("\n", result.Diagnostics)); pe.Position = pdb.Position = 0;
        var resolver = new DefaultAssemblyResolver(); resolver.AddSearchDirectory(Path.GetDirectoryName(typeof(object).Assembly.Location)); resolver.AddSearchDirectory(Path.GetDirectoryName(typeof(ViewModelAttribute).Assembly.Location));
        return ModuleDefinition.ReadModule(pe, new ReaderParameters { AssemblyResolver = resolver, ReadSymbols = true, SymbolStream = pdb, SymbolReaderProvider = new PortablePdbReaderProvider() });
    }
    private static ViewModelWeaver Weaver(ModuleDefinition module, out ModuleDefinition runtime)
    { runtime = ModuleDefinition.ReadModule(typeof(ViewModelAttribute).Assembly.Location); return new(module, runtime); }
    [Fact]
    public void SnapshotArgumentsStayUnwovenEvenWhenUsedByAClassModel()
    {
        using var module = Compile("""
            [ViewModel] public struct Args
            {
                [FieldNotify] public int Id { get; set; }
                [Command] public void Ignore() { }
            }
            [ViewModel] public class Item
            {
                [FieldNotify] public Args Snapshot { get; set; }
            }
            """);
        var weaver = Weaver(module, out var runtime);
        using (runtime)
        {
            Assert.Equal(1, weaver.Process());
            Assert.Equal(0, weaver.Process());
            var snapshot = module.GetType("Args");
            Assert.Empty(snapshot.Interfaces);
            Assert.Empty(snapshot.Events);
            Assert.DoesNotContain(snapshot.CustomAttributes, a => a.AttributeType.Name == nameof(WovenViewModelAttribute));
            Assert.Contains(module.GetType("Item").Interfaces, i => i.InterfaceType.Name == nameof(IMvvmObject));
        }
    }

    [Fact]
    public void AStructCannotSupplyAnObservableDependencyPath()
    {
        using var module = Compile("""
            [ViewModel] public struct Args { [FieldNotify] public int Id { get; set; } }
            [ViewModel] public class Item
            {
                [FieldNotify] public Args Snapshot { get; set; }
                [FieldNotify("Snapshot.Id")] public int Selected => Snapshot.Id;
            }
            """);
        var weaver = Weaver(module, out var runtime);
        using (runtime)
        {
            var error = Assert.Throws<InvalidOperationException>(() => weaver.Process());
            Assert.Contains("Dependency requires a ViewModel", error.Message);
        }
    }

    [Fact]
    public void ViewModelOnlyAssemblyRegistersOneDirectConstructorAcrossReweaving()
    {
        using var module = Compile("""
            [ViewModel] public abstract class BaseVm { public BaseVm() { } }
            [ViewModel] public class Item : BaseVm { }
            namespace UnityEngine { public class ScriptableObject { } }
            [ViewModel] public class Asset : UnityEngine.ScriptableObject { }
            [ViewModel] public class PrivateCtor { private PrivateCtor() { } }
            [ViewModel] public class WithArgs { public WithArgs(int id) { } }
            [ViewModel] public struct Args { }
            """);
        var weaver = Weaver(module, out var runtime);
        using (runtime)
        {
            weaver.Process();
            weaver.Process();
            Assert.False(weaver.Changed);
            var register = Assert.IsType<MethodDefinition>(weaver.Registration);
            var factory = Assert.Single(register.Body.Instructions, i => i.OpCode == OpCodes.Ldftn);
            var body = ((MethodDefinition)factory.Operand).Body.Instructions;
            var creation = Assert.Single(body, i => i.OpCode == OpCodes.Newobj);
            Assert.Equal("Item", ((MethodReference)creation.Operand).DeclaringType.Name);
        }
    }

    [Fact]
    public void UnusedProviderAssemblyIsRegisteredExactlyOnceAfterReweaving()
    {
        using var library = ModuleDefinition.ReadModule(typeof(ProviderFixture.WalletVm).Assembly.Location);
        using var module = Compile("public class Shop { }");
        Assert.DoesNotContain(module.AssemblyReferences, a => a.Name == library.Assembly.Name.Name);
        var weaver = Weaver(module, out var runtime);
        using (runtime)
        {
            var registration = library.GetType(ViewModelWeaver.RegistrationType).Methods.Single(m => m.Name == "Register");
            var calls = new[] { module.ImportReference(registration) };
            weaver.Process(calls);
            weaver.Process(calls);
            Assert.False(weaver.Changed);
            Assert.Single(weaver.Registration!.Body.Instructions, i => i.Operand is MethodReference call &&
                call.DeclaringType.Scope.Name == library.Assembly.Name.Name && call.Name == "Register");
        }
    }

    [Fact]
    public void RepeatedWeavingDoesNotDuplicateCrossModelConnections()
    {
        using var module = Compile("""
            [ViewModel] public class Player { [FieldNotify] public int Gold {get;set;} }
            [ViewModel] public class Quote
            {
                [FieldNotify] public Player Player {get;set;}
                [FieldNotify("Player.Gold")] public int Balance => Player.Gold;
            }
            """);
        var weaver = Weaver(module, out var runtime);
        using (runtime)
        {
            Assert.Equal(2, weaver.Process());
            Assert.Equal(0, weaver.Process());
            Assert.False(weaver.Changed);
            var quote = module.Types.Single(t => t.Name == "Quote");
            Assert.Single(quote.Fields, field => field.Name.StartsWith("__mvvmPath"));
            Assert.Single(quote.Methods, method => method.Name == "__mvvmObserve");
        }
    }

    [Theory]
    [InlineData("[FieldNotify] public ReadOnlySpan<byte> Bytes => default;")]
    [InlineData("[Command] public void ReadBytes(Span<byte> bytes) { }")]
    [InlineData("[Converter] public static ReadOnlySpan<byte> GetBytes(int id) => default;")]
    [InlineData("[Converter] public static int CountBytes(ReadOnlySpan<byte> bytes) => bytes.Length;")]
    public void ExplicitStackOnlyBindingsFailWithTheOffendingMember(string member)
    {
        using var module = Compile($"[ViewModel] public class Data {{ {member} }}");
        var weaver = Weaver(module, out var runtime);
        using (runtime)
        {
            var error = Assert.Throws<InvalidOperationException>(() => weaver.Process());
            Assert.Contains("Data::", error.Message);
            Assert.Contains("Bytes", error.Message);
        }
    }

    [Theory]
    [InlineData("""[ViewModel] public class Vm { [FieldNotify] public Vm[] Players {get;set;} [FieldNotify] public int Gold {get;set;} [FieldNotify("Players.Gold")] public int X => 0; }""")]
    [InlineData("""[ViewModel] public class Vm { [FieldNotify] public Vm Next {get;set;} [FieldNotify("Next.Missing")] public int X => 1; }""")]
    [InlineData("""[ViewModel] public class Vm { [FieldNotify] public int Count {get;set;} [FieldNotify("Count.Value")] public int X => 1; }""")]
    [InlineData("""[ViewModel] public class A { [FieldNotify] public B Next {get;set;} [FieldNotify("Next.Y")] public int X => 0; } [ViewModel] public class B { [FieldNotify] public A Prev {get;set;} [FieldNotify("Prev.X")] public int Y => 0; }""")]
    [InlineData("[assembly: BindingTargetProvider(typeof(App))] public class App {}")]
    [InlineData("[ViewModel] public class Vm { [Command] public async void Execute() { await Task.Yield(); } }")]
    [InlineData("[ViewModel] public class Vm { [FieldNotify(nameof(B))] public int A {get;set;} [FieldNotify(nameof(A))] public int B {get;set;} }")]
    [InlineData("[ViewModel] public class Vm { [FieldNotify(\"Missing\")] public int A {get;set;} }")]
    [InlineData("[ViewModel] public class Vm { [Command] public void Buy() {} [Command] public void Buy(int id) {} }")]
    [InlineData("[ViewModel] public class Vm { [Command] public void Buy(ref int id) {} }")]
    public void UnsupportedContractsFailTheBuild(string source)
    { using var module = Compile(source); var weaver = Weaver(module, out var runtime); using (runtime) Assert.Throws<InvalidOperationException>(() => weaver.Process()); }
    [Fact]
    public void CommandRejectsAnUnobservableCondition()
    {
        using var module = Compile("""
            [ViewModel] public class Shop
            {
                [FieldNotify] public int Gold { get; set; }
                public bool CanBuy => Gold > 10;
                [Command(CanExecute = nameof(CanBuy))] public void Buy() { }
            }
            """);
        var weaver = Weaver(module, out var runtime);
        using (runtime)
        {
            var error = Assert.Throws<InvalidOperationException>(() => weaver.Process());
            Assert.Contains("FieldNotify", error.Message);
            Assert.Contains("CanBuy", error.Message);
            Assert.Contains("Shop::Buy", error.Message);
        }
    }

    [Theory]
    [InlineData("[FieldNotify] public override int Value { get => base.Value; set => base.Value = value; }")]
    [InlineData("public new int Value { get; set; }")]
    [InlineData("public override int Value { get => base.Value; set => base.Value = value; }")]
    [InlineData("[FieldNotify] public new int Value { get; set; }")]
    public void InheritedNotificationCannotBeRedirectedToAnotherProperty(string declaration)
    {
        using var module = Compile($$"""
            [ViewModel] public class BaseVm
            {
                [FieldNotify] public virtual int Value { get; set; }
            }
            [ViewModel] public class DerivedVm : BaseVm
            {
                [FieldNotify] public int Other { get; set; }
                {{declaration}}
            }
            """);
        var weaver = Weaver(module, out var runtime);
        using (runtime)
        {
            var error = Assert.Throws<InvalidOperationException>(() => weaver.Process());
            Assert.Contains("FieldNotify", error.Message);
            Assert.Contains("DerivedVm::Value", error.Message);
        }
    }

    [Fact] public void RepeatedWeavingPreservesPortableSymbolsAndAbstractBase()
    {
        using var module = Compile("[ViewModel] public abstract class Base { [FieldNotify] public int Gold { get; set; } } [ViewModel] public class Vm : Base { [FieldNotify(nameof(Gold))] public bool Rich => Gold > 10; }");
        var weaver = Weaver(module, out var runtime); using (runtime)
        {
            Assert.Equal(2, weaver.Process()); Assert.Equal(0, weaver.Process());
            var setter = module.GetType("Base").Properties.Single(p => p.Name == "Gold").SetMethod;
            Assert.DoesNotContain(setter.Body.Instructions, instruction =>
                instruction.Operand is MethodReference { Name: "NotifyChanged" });
            var original = module.Types.Single(t => t.Name == "Base").Methods.Single(m => m.Name == "__mvvmOriginal_set_Gold"); Assert.NotEmpty(original.DebugInformation.SequencePoints);
            using var pe = new MemoryStream(); using var pdb = new MemoryStream(); module.Write(pe, new WriterParameters { WriteSymbols = true, SymbolStream = pdb, SymbolWriterProvider = new PortablePdbWriterProvider() }); pe.Position = pdb.Position = 0;
            using var reread = ModuleDefinition.ReadModule(pe, new ReaderParameters { ReadSymbols = true, SymbolStream = pdb, SymbolReaderProvider = new PortablePdbReaderProvider() });
            Assert.NotEmpty(reread.Types.Single(t => t.Name == "Base").Methods.Single(m => m.Name == "__mvvmOriginal_set_Gold").DebugInformation.SequencePoints);
        }
    }
    [Fact] public void GlobalViewModelInheritanceIsWovenWithoutAttributes()
    {
        using var module = Compile("namespace UIFramework.Mvvm.Unity { public abstract class GlobalViewModel { } } public abstract class Base : UIFramework.Mvvm.Unity.GlobalViewModel { [FieldNotify] public int Gold { get; set; } } public class Vm : Base { [FieldNotify(nameof(Gold))] public bool Rich => Gold > 10; }");
        var weaver = Weaver(module, out var runtime); using (runtime)
        {
            Assert.Equal(2, weaver.Process()); Assert.Equal(0, weaver.Process());
            Assert.Null(weaver.Registration);
            Assert.Empty(module.Types.Single(type => type.FullName == "UIFramework.Mvvm.Unity.GlobalViewModel").Interfaces);
            Assert.Contains(module.Types.Single(type => type.Name == "Base").Interfaces, item => item.InterfaceType.FullName == typeof(IMvvmObject).FullName);
            Assert.NotEmpty(module.Types.Single(type => type.Name == "Base").Methods.Single(method => method.Name == "__mvvmOriginal_set_Gold").DebugInformation.SequencePoints);
            Assert.Contains(module.Types.Single(type => type.Name == "Vm").Methods, method => method.Name == "Describe");
        }
    }
    [Fact]
    public void ManualAndAutomaticNotificationDispatchToDerivedVmInAnotherAssembly()
    {
        using var module = Compile("""
            [ViewModel] public sealed class ShopPlayer : UIFramework.Mvvm.Tests.PlayerVm
            {
                [FieldNotify(nameof(Gold))] public int Credits => Gold;
            }
            """, typeof(PlayerVm).Assembly.Location);
        var weaver = Weaver(module, out var runtime);
        using (runtime) Assert.Equal(1, weaver.Process());
        using var assembly = new MemoryStream();
        module.Write(assembly);
        var type = System.Reflection.Assembly.Load(assembly.ToArray()).GetType("ShopPlayer", true)!;
        var vm = (PlayerVm)Activator.CreateInstance(type)!;
        var changes = new List<string>();
        ((System.ComponentModel.INotifyPropertyChanged)(object)vm).PropertyChanged += (_, e) => changes.Add(e.PropertyName!);
        vm.NotifyChanged(nameof(PlayerVm.Gold));
        Assert.Equal(new[] { "Gold", "Credits", "CanBuy" }, changes);
        changes.Clear();
        vm.Gold = 50;
        Assert.Equal(new[] { "Gold", "Credits", "CanBuy" }, changes);
    }
    [Fact] public void StartupIsInstalledEvenWithoutVmDeclarationsAndDoesNotDuplicate()
    {
        using var module = Compile("public class App { }"); var weaver = Weaver(module, out var runtime);
        using (runtime)
        {
            Assert.Equal(0, weaver.Process()); Assert.True(weaver.Changed);
            Assert.Equal(0, weaver.Process()); Assert.False(weaver.Changed);
            var startup = module.Types.Single(t => t.Name == "<Module>").Methods.Single(m => m.Name == ".cctor");
            Assert.Single(startup.Body.Instructions, i => i.Operand is MethodReference m && m.DeclaringType.FullName == "UIFramework.Mvvm.MvvmModule" && m.Name == "Install");
        }
    }

    [Fact] public void ConverterOnlyLibraryGeneratesOneStartupCallAcrossReweaving()
    {
        using var module = Compile("public static class Prices { [Converter] public static string Text(int n) => n.ToString(); }");
        var weaver = Weaver(module, out var runtime);
        using (runtime)
        {
            weaver.Process();
            var register = Assert.IsType<MethodDefinition>(weaver.Registration);
            Assert.Contains(register.Body.Instructions, i => i.OpCode == OpCodes.Newobj);
            weaver.Process();
            Assert.False(weaver.Changed);
            var startup = module.Types.Single(t => t.Name == "<Module>").Methods.Single(m => m.Name == ".cctor");
            Assert.Single(startup.Body.Instructions, i => i.Operand == register);
        }
    }

}
