using Mono.Cecil;
using Mono.Cecil.Cil;

namespace UIFramework.Mvvm.Weaver;

public sealed partial class ViewModelWeaver
{
    private static void ValidateDependencies(List<PropertyDefinition> properties)
    {
        var done = new HashSet<PropertyDefinition>();
        var visiting = new HashSet<PropertyDefinition>();
        foreach (var property in properties)
            Visit(property, properties);

        void Visit(PropertyDefinition property, List<PropertyDefinition> available)
        {
            if (done.Contains(property)) return;
            if (!visiting.Add(property)) throw new InvalidOperationException("FieldNotify dependency cycle: " + property.FullName);
            foreach (var path in DeclaredDependencies(property))
            {
                var scope = available;
                var parts = path.Split('.');
                for (int i = 0; i < parts.Length; i++)
                {
                    var segment = scope.FirstOrDefault(p => p.Name == parts[i]);
                    if (segment == null || !Attribute(segment, "FieldNotifyAttribute"))
                        throw new InvalidOperationException("Unknown/non-notifying dependency: " + property.FullName + " -> " + path);
                    Visit(segment, scope);
                    if (i == parts.Length - 1) break;
                    var model = segment.PropertyType.IsArray ? null : segment.PropertyType.Resolve();
                    if (model == null || !IsViewModel(model))
                        throw new InvalidOperationException("Dependency requires a ViewModel: " + segment.FullName);
                    scope = new List<PropertyDefinition>();
                    for (var current = model; current != null && IsViewModel(current); current = current.BaseType?.Resolve())
                        scope.AddRange(BindingProperties(current));
                }
            }
            visiting.Remove(property);
            done.Add(property);
        }
    }

    private Dictionary<string, List<Action<ILProcessor>>> WeaveDependencies(TypeDefinition type, List<PropertyDefinition> properties,
        FieldReference listeners)
    {
        var paths = properties.SelectMany(p => DeclaredDependencies(p).Distinct()
            .Where(path => path.Contains('.')).Select(path => (Target: p.Name, Path: path))).ToArray();
        var updates = new Dictionary<string, List<Action<ILProcessor>>>();
        // An override may remove the final nested path. Replace the inherited observer even then.
        if (paths.Length == 0 && !type.BaseType.Resolve().Interfaces.Any(
            item => item.InterfaceType.FullName == Prefix + "IMvvmDependencies"))
            return updates;
        type.Interfaces.Add(new InterfaceImplementation(RuntimeType("IMvvmDependencies")));
        var method = new MethodDefinition("__mvvmObserve", MethodAttributes.Private | MethodAttributes.Virtual |
            MethodAttributes.NewSlot | MethodAttributes.Final, _module.TypeSystem.Void);
        method.Overrides.Add(Runtime("IMvvmDependencies", "ObserveDependencies"));
        type.Methods.Add(method);
        var il = method.Body.GetILProcessor();
        var check = new MethodDefinition("__mvvmDependsOn", method.Attributes, _module.TypeSystem.Boolean);
        check.Overrides.Add(Runtime("IMvvmDependencies", "DependsOn"));
        check.Parameters.Add(new ParameterDefinition(RuntimeType("DependencyPath")));
        check.Parameters.Add(new ParameterDefinition(RuntimeType("DependencyPath")));
        type.Methods.Add(check);
        var test = check.Body.GetILProcessor();
        var found = Instruction.Create(OpCodes.Ldc_I4_1);
        foreach (var path in paths)
        {
            var field = new FieldDefinition("__mvvmPath" + type.Fields.Count, FieldAttributes.Private |
                FieldAttributes.NotSerialized, RuntimeType("DependencyPath"));
            type.Fields.Add(field);
            test.Emit(OpCodes.Ldarg_0);
            test.Emit(OpCodes.Ldfld, field);
            test.Emit(OpCodes.Ldarg_1);
            test.Emit(OpCodes.Ldarg_2);
            test.Emit(OpCodes.Call, Runtime("DependencyPath", "Reaches"));
            test.Emit(OpCodes.Brtrue, found);
            var root = path.Path.Substring(0, path.Path.IndexOf('.'));
            if (!updates.TryGetValue(root, out var actions)) updates.Add(root, actions = new());
            actions.Add(writer => Connect(writer, OpCodes.Ldc_I4_1));
            Connect(il, OpCodes.Ldc_I4_0);

            void Connect(ILProcessor writer, OpCode changed)
            {
                writer.Emit(OpCodes.Ldarg_0);
                writer.Emit(OpCodes.Ldflda, field);
                writer.Emit(OpCodes.Ldarg_0);
                writer.Emit(OpCodes.Ldstr, path.Target);
                writer.Emit(OpCodes.Ldstr, path.Path);
                writer.Emit(OpCodes.Ldarg_0);
                writer.Emit(OpCodes.Ldfld, listeners);
                writer.Emit(changed);
                writer.Emit(OpCodes.Call, Runtime("DependencyPath", "Connect"));
            }
        }
        il.Emit(OpCodes.Ret);
        test.Emit(OpCodes.Ldc_I4_0);
        test.Emit(OpCodes.Ret);
        if (paths.Length != 0)
        {
            test.Append(found);
            test.Emit(OpCodes.Ret);
        }
        return updates;
    }
}
