using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;

namespace UIFramework.Mvvm.Generators;

public sealed partial class ControlAdapterGenerator
{
    private static void RegisterBindingSources(IncrementalGeneratorInitializationContext context)
    {
        var declarations = context.SyntaxProvider.CreateSyntaxProvider(
            (node, _) => node is TypeDeclarationSyntax type && (type.AttributeLists.Count != 0 || type.BaseList != null),
            (syntax, token) => syntax.SemanticModel.GetDeclaredSymbol((TypeDeclarationSyntax)syntax.Node, token))
            .Where(type => type is { TypeKind: TypeKind.Class or TypeKind.Struct, IsGenericType: false, IsRefLikeType: false }
                && Accessible(type));

        context.RegisterSourceOutput(context.CompilationProvider.Combine(declarations.Collect()), (output, input) =>
        {
            if (input.Left.GetTypeByMetadataName(Api + "SourcePath`1") == null) return;
            var seen = new HashSet<INamedTypeSymbol>(SymbolEqualityComparer.Default);
            foreach (var type in input.Right)
            {
                if (type == null || !seen.Add(type)) continue;
                if (type.TypeKind == TypeKind.Struct)
                {
                    if (HasViewModelAttribute(type)) EmitSource(output, type);
                    continue;
                }
                if (IsClassModel(type)) EmitSource(output, type);
                if (type.ContainingType == null && !type.IsRecord && IsWindow(type) && type.GetMembers("Bind").Length == 0 &&
                    type.DeclaringSyntaxReferences.Any(r => ((TypeDeclarationSyntax)r.GetSyntax()).Modifiers.Any(SyntaxKind.PartialKeyword)))
                    EmitBinder(output, type);
            }
        });
    }

    private static bool IsWindow(INamedTypeSymbol type)
    {
        for (var current = type.BaseType; current != null; current = current.BaseType)
            if (current.Name == "WindowView" && Namespace(current) == "UIFramework")
                return true;
        return false;
    }

    private static bool Accessible(INamedTypeSymbol type)
    {
        for (var current = type; current != null; current = current.ContainingType)
        {
            if (current.DeclaredAccessibility is not (Accessibility.Public or Accessibility.Internal or Accessibility.ProtectedOrInternal))
                return false;
            // Unity's Roslyn predates IsFileLocal. Newer compilers report file types as internal.
            if (current.DeclaredAccessibility == Accessibility.Internal && current.DeclaringSyntaxReferences.Any(r =>
                ((TypeDeclarationSyntax)r.GetSyntax()).Modifiers.Any(m => m.Text == "file")))
                return false;
        }
        return true;
    }

    private static bool HasViewModelAttribute(INamedTypeSymbol type)
    {
        return type.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == Api + "ViewModelAttribute");
    }

    private static bool IsClassModel(INamedTypeSymbol type)
    {
        if (type.TypeKind != TypeKind.Class) return false;
        if (HasViewModelAttribute(type)) return true;
        // GlobalViewModel subclasses are also woven without the attribute.
        for (var parent = type.BaseType; parent != null; parent = parent.BaseType)
            if (parent.Name == "GlobalViewModel" && Namespace(parent) == Api + "Unity") return true;
        return false;
    }

    private static string SourceName(INamedTypeSymbol type)
    {
        // A nested C# name cannot start with a digit, so _0 always denotes a literal underscore.
        var name = type.Name.Replace("_", "_0");
        for (var owner = type.ContainingType; owner != null; owner = owner.ContainingType)
            name = owner.Name.Replace("_", "_0") + "_" + name;
        return name + "Source";
    }

    private static void EmitBinder(SourceProductionContext output, INamedTypeSymbol type)
    {
        var body = new StringBuilder();
        if (Namespace(type) != "") body.AppendLine($"namespace {Namespace(type)} {{");
        body.AppendLine($"partial class @{type.Name}");
        body.AppendLine("{");
        body.AppendLine($"    private {Qualified}Binder Bind => {Qualified}BinderExtensions.GetBinder(this);");
        body.AppendLine("}");
        if (Namespace(type) != "") body.AppendLine("}");
        output.AddSource($"{type}.Binder.g.cs", body.ToString());
    }

    private static void EmitSource(SourceProductionContext output, INamedTypeSymbol type)
    {
        bool args = type.IsValueType;
        var name = SourceName(type);
        var model = Name(type);
        var window = $"global::UIFramework.WindowView<{model}>";
        var owner = args ? window : model;
        var path = $"{Qualified}SourcePath<{owner}>";
        var visibility = "public";
        for (var current = type; current != null; current = current.ContainingType)
            if (current.DeclaredAccessibility != Accessibility.Public) visibility = "internal";

        var body = new StringBuilder("#nullable enable\n");
        if (Namespace(type) != "") body.AppendLine($"namespace {Namespace(type)} {{");
        body.AppendLine($"{visibility} readonly struct {name}");
        body.AppendLine("{");
        body.AppendLine($"    private readonly {path} _path;");
        body.AppendLine($"    public {name}({path} path)");
        body.AppendLine("    {");
        body.AppendLine("        _path = path;");
        body.AppendLine("    }");
        var members = new HashSet<string>(StringComparer.Ordinal);
        for (var current = type; current != null && (Same(current, type) || IsClassModel(current)); current = current.BaseType)
        {
            foreach (var member in current.GetMembers())
            {
                if (member.IsStatic || members.Contains(member.Name)) continue;
                if (!args && member is IMethodSymbol && member.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == Api + "CommandAttribute"))
                {
                    members.Add(member.Name);
                    body.AppendLine($"    public {Qualified}CommandRef<{owner}> @{member.Name} => _path.Command({Literal(member.Name)});");
                    continue;
                }
                var value = member switch
                {
                    IPropertySymbol { IsIndexer: false, RefKind: RefKind.None, GetMethod.DeclaredAccessibility: Accessibility.Public } property => property.Type,
                    IFieldSymbol { DeclaredAccessibility: Accessibility.Public } field when args => field.Type,
                    _ => null
                };
                if (value == null || value.IsRefLikeType || value.TypeKind is TypeKind.Pointer or TypeKind.FunctionPointer) continue;
                members.Add(member.Name);
                var read = args
                    ? $"{Qualified}ArgumentSelector.Read(v, static a => a.@{member.Name})"
                    : $"v.@{member.Name}";
                var getter = $"{Literal(member.Name)}, static v => {read}";
                if (value is INamedTypeSymbol child && IsClassModel(child))
                {
                    var nested = InNamespace(Namespace(child), SourceName(child));
                    var source = args
                        ? $"{Qualified}ArgumentSelector.Child<{model}, {Name(child)}>(_path, {Literal(member.Name)}, static a => a.@{member.Name})"
                        : $"_path.Child<{Name(child)}>({getter})";
                    body.AppendLine($"    public {nested} @{member.Name} => new {nested}({source});");
                }
                else
                {
                    var leaf = value.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat.WithMiscellaneousOptions(
                        SymbolDisplayFormat.FullyQualifiedFormat.MiscellaneousOptions | SymbolDisplayMiscellaneousOptions.IncludeNullableReferenceTypeModifier));
                    if (!args && member is IPropertySymbol { SetMethod: { DeclaredAccessibility: Accessibility.Public, IsInitOnly: false } })
                        getter += $", static (v, value) => v.@{member.Name} = value";
                    var source = args
                        ? $"{Qualified}ArgumentSelector.Property<{model}, {leaf}>(_path, {getter}, static v => v.Parameters.@{member.Name})"
                        : $"_path.Property<{leaf}>({getter})";
                    body.AppendLine($"    public {Qualified}PropertyRef<{owner}, {leaf}> @{member.Name} => {source};");
                }
            }
        }
        body.AppendLine("}");
        body.AppendLine($"{visibility} static class {name}Extensions");
        body.AppendLine("{");
        void Extension(string method, string receiver, string factory)
        {
            body.AppendLine($"    public static {name} {method}(this {receiver} value)");
            body.AppendLine("    {");
            body.AppendLine($"        return new {name}({path}.{factory}(value));");
            body.AppendLine("    }");
        }
        if (!args)
        {
            Extension("AsSource", model, "Fixed");
            Extension("AsSource", $"{Qualified}BindingSource<{model}>", "Replaceable");
        }
        Extension("ArgsSource", window, args ? "Window" : "Arguments");
        body.AppendLine("}");
        if (Namespace(type) != "") body.AppendLine("}");
        output.AddSource($"{type}.Source.g.cs", body.ToString());
    }
}
