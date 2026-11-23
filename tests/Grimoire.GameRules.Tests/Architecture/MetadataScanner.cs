using System.Collections.Immutable;
using System.Reflection;
using System.Reflection.Emit;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;
using System.Reflection.PortableExecutable;

namespace Grimoire.GameRules.Tests.Architecture;

/// <summary>The shape of a type as a signature names it, with every generic argument kept.</summary>
internal sealed record TypeShape(string Name, TypeShapeKind Kind, ImmutableArray<TypeShape> Arguments, bool IsLocal)
{
    public static TypeShape Named(string name, bool isLocal) => new(name, TypeShapeKind.Named, [], isLocal);

    /// <summary>Every named type in this shape, including generic arguments, elements, and modifiers.</summary>
    public IEnumerable<TypeShape> NamedTypes()
    {
        if (Kind == TypeShapeKind.Named)
        {
            yield return this;
        }

        foreach (var argument in Arguments)
        {
            foreach (var named in argument.NamedTypes())
            {
                yield return named;
            }
        }
    }

    public override string ToString() => Kind switch
    {
        TypeShapeKind.Named when Arguments.IsEmpty => Name,
        TypeShapeKind.Named => $"{Name}<{string.Join(", ", Arguments)}>",
        TypeShapeKind.Array => $"{Arguments[0]}[]",
        _ => $"{Kind}({string.Join(", ", Arguments)})",
    };
}

internal enum TypeShapeKind
{
    Named,
    Array,
    Pointer,
    ByReference,
    Pinned,
    Modified,
    GenericParameter,
    FunctionPointer,
}

/// <summary>
/// One reference the scanned code makes: a type (<see cref="MemberName"/> is null) or a member of
/// <see cref="TypeName"/>. <see cref="Owner"/> is the outermost declaring type, so compiler-generated
/// lambda, local-function, and iterator code counts against the type that wrote it.
/// </summary>
internal sealed record ScannedReference(
    string Owner,
    string Location,
    string TypeName,
    string? MemberName,
    ImmutableArray<TypeShape> TypeArguments,
    ImmutableArray<TypeShape> MethodArguments,
    ImmutableArray<TypeShape> ParameterTypes,
    bool IsLocal,
    bool InIteratorStateMachine)
{
    public string Target => MemberName is null ? TypeName : $"{TypeName}::{MemberName}";
}

internal sealed record MetadataScan(
    ImmutableArray<string> ScannedTypes,
    ImmutableArray<ScannedReference> References,
    ImmutableArray<string> AssemblyReferences);

/// <summary>
/// Reads every metadata table that can name a type or member: type references, member
/// references, type and method specifications, field, method, property, and local-variable
/// signatures, method bodies, and custom attributes. Compiler-generated types and methods are
/// scanned like any other code.
/// </summary>
internal static class MetadataScanner
{
    private const string AssemblyOwner = "<assembly>";
    private const string MetadataOwner = "<metadata>";
    private static readonly OpCode[] OneByteOpCodes = OpCodeTable(twoByte: false);
    private static readonly OpCode[] TwoByteOpCodes = OpCodeTable(twoByte: true);

    /// <summary>
    /// Scans the types whose outermost declaring type <paramref name="ownerInScope"/> accepts. With
    /// <paramref name="sweepTables"/>, every reference row not reached through a type is added too.
    /// </summary>
    public static MetadataScan Scan(string assemblyPath, Func<string, bool> ownerInScope, bool sweepTables)
    {
        using var stream = File.OpenRead(assemblyPath);
        using var peReader = new PEReader(stream);
        var walker = new Walker(peReader, ownerInScope);
        walker.WalkTypes();
        if (ownerInScope(AssemblyOwner))
        {
            walker.WalkAssemblyAttributes();
        }

        if (sweepTables)
        {
            walker.SweepTables();
        }

        return walker.Result();
    }

    private sealed class Walker(PEReader peReader, Func<string, bool> ownerInScope) : ISignatureTypeProvider<TypeShape, GenericContext>
    {
        private readonly MetadataReader metadata = peReader.GetMetadataReader();
        private readonly List<ScannedReference> references = [];
        private readonly List<string> scannedTypes = [];

        public MetadataScan Result() => new(
            [.. scannedTypes],
            [.. references],
            [.. metadata.AssemblyReferences.Select(handle => metadata.GetString(metadata.GetAssemblyReference(handle).Name))]);

        public void WalkTypes()
        {
            foreach (var handle in metadata.TypeDefinitions)
            {
                var owner = TypeDefinitionName(Outermost(handle));
                if (!ownerInScope(owner))
                {
                    continue;
                }

                var type = metadata.GetTypeDefinition(handle);
                var typeName = TypeDefinitionName(handle);
                scannedTypes.Add(typeName);
                var site = new Site(owner, typeName, IsIteratorStateMachine(type));

                AddHandle(site.At("<base>"), type.BaseType, default);
                foreach (var implementation in type.GetInterfaceImplementations())
                {
                    AddHandle(site.At("<interface>"), metadata.GetInterfaceImplementation(implementation).Interface, default);
                }

                AddAttributes(site.At("<attribute>"), type.GetCustomAttributes());
                AddGenericParameters(site.At("<generic>"), type.GetGenericParameters());

                foreach (var fieldHandle in type.GetFields())
                {
                    var field = metadata.GetFieldDefinition(fieldHandle);
                    var at = site.At(metadata.GetString(field.Name));
                    AddShape(at, field.DecodeSignature(this, default));
                    AddAttributes(at, field.GetCustomAttributes());
                }

                foreach (var methodHandle in type.GetMethods())
                {
                    WalkMethod(site, methodHandle);
                }

                foreach (var propertyHandle in type.GetProperties())
                {
                    var property = metadata.GetPropertyDefinition(propertyHandle);
                    var at = site.At(metadata.GetString(property.Name));
                    AddSignature(at, property.DecodeSignature(this, default));
                    AddAttributes(at, property.GetCustomAttributes());
                }

                foreach (var eventHandle in type.GetEvents())
                {
                    var definition = metadata.GetEventDefinition(eventHandle);
                    var at = site.At(metadata.GetString(definition.Name));
                    AddHandle(at, definition.Type, default);
                    AddAttributes(at, definition.GetCustomAttributes());
                }

                foreach (var implementationHandle in type.GetMethodImplementations())
                {
                    var implementation = metadata.GetMethodImplementation(implementationHandle);
                    AddHandle(site.At("<methodimpl>"), implementation.MethodDeclaration, default);
                    AddHandle(site.At("<methodimpl>"), implementation.MethodBody, default);
                }
            }
        }

        public void WalkAssemblyAttributes()
        {
            var site = new Site(AssemblyOwner, AssemblyOwner, InIterator: false);
            AddAttributes(site.At("<assembly>"), metadata.GetAssemblyDefinition().GetCustomAttributes());
            AddAttributes(site.At("<module>"), metadata.GetModuleDefinition().GetCustomAttributes());
        }

        /// <summary>Adds every reference row whose target the type walk did not already find.</summary>
        public void SweepTables()
        {
            var found = references.Select(static reference => reference.Target).ToHashSet(StringComparer.Ordinal);
            var swept = new List<ScannedReference>();
            var walked = references.ToList();
            references.Clear();

            var site = new Site(MetadataOwner, MetadataOwner, InIterator: false).At("<table>");
            foreach (var handle in metadata.TypeReferences)
            {
                AddHandle(site, handle, default);
            }

            foreach (var handle in metadata.MemberReferences)
            {
                AddHandle(site, handle, default);
            }

            for (var row = 1; row <= metadata.GetTableRowCount(TableIndex.TypeSpec); row++)
            {
                AddHandle(site, MetadataTokens.TypeSpecificationHandle(row), default);
            }

            for (var row = 1; row <= metadata.GetTableRowCount(TableIndex.MethodSpec); row++)
            {
                AddHandle(site, MetadataTokens.MethodSpecificationHandle(row), default);
            }

            swept.AddRange(references.Where(reference => found.Add(reference.Target)));
            references.Clear();
            references.AddRange(walked);
            references.AddRange(swept);
        }

        private void WalkMethod(Site site, MethodDefinitionHandle handle)
        {
            var method = metadata.GetMethodDefinition(handle);
            var at = site.At(metadata.GetString(method.Name));
            AddSignature(at, method.DecodeSignature(this, default));
            AddAttributes(at, method.GetCustomAttributes());
            AddGenericParameters(at, method.GetGenericParameters());
            foreach (var parameterHandle in method.GetParameters())
            {
                AddAttributes(at, metadata.GetParameter(parameterHandle).GetCustomAttributes());
            }

            if (method.RelativeVirtualAddress == 0)
            {
                return;
            }

            var body = peReader.GetMethodBody(method.RelativeVirtualAddress);
            if (!body.LocalSignature.IsNil)
            {
                var locals = metadata.GetStandaloneSignature(body.LocalSignature).DecodeLocalSignature(this, default);
                foreach (var local in locals)
                {
                    AddShape(at, local);
                }
            }

            foreach (var token in TokenOperands(body.GetILBytes()!))
            {
                AddHandle(at, MetadataTokens.EntityHandle(token), default);
            }
        }

        private void AddGenericParameters(Location at, GenericParameterHandleCollection parameters)
        {
            foreach (var parameterHandle in parameters)
            {
                var parameter = metadata.GetGenericParameter(parameterHandle);
                AddAttributes(at, parameter.GetCustomAttributes());
                foreach (var constraintHandle in parameter.GetConstraints())
                {
                    AddHandle(at, metadata.GetGenericParameterConstraint(constraintHandle).Type, default);
                }
            }
        }

        private void AddAttributes(Location at, CustomAttributeHandleCollection attributes)
        {
            foreach (var attributeHandle in attributes)
            {
                AddHandle(at, metadata.GetCustomAttribute(attributeHandle).Constructor, default);
            }
        }

        private void AddSignature(Location at, MethodSignature<TypeShape> signature)
        {
            AddShape(at, signature.ReturnType);
            foreach (var parameter in signature.ParameterTypes)
            {
                AddShape(at, parameter);
            }
        }

        private void AddShape(Location at, TypeShape shape)
        {
            foreach (var named in shape.NamedTypes())
            {
                AddType(at, named);
            }
        }

        private void AddType(Location at, TypeShape named) => references.Add(new ScannedReference(
            at.Owner, at.Description, named.Name, null, named.Arguments, [], [], named.IsLocal, at.InIterator));

        private void AddHandle(Location at, EntityHandle handle, ImmutableArray<TypeShape> methodArguments)
        {
            if (handle.IsNil)
            {
                return;
            }

            switch (handle.Kind)
            {
                case HandleKind.TypeReference:
                case HandleKind.TypeDefinition:
                case HandleKind.TypeSpecification:
                    AddShape(at, DecodeTypeHandle(handle, default));
                    break;
                case HandleKind.MemberReference:
                    AddMemberReference(at, (MemberReferenceHandle)handle, methodArguments);
                    break;
                case HandleKind.MethodSpecification:
                    var specification = metadata.GetMethodSpecification((MethodSpecificationHandle)handle);
                    var instantiation = specification.DecodeSignature(this, default);
                    foreach (var argument in instantiation)
                    {
                        AddShape(at, argument);
                    }

                    AddHandle(at, specification.Method, instantiation);
                    break;
                case HandleKind.StandaloneSignature:
                    var signature = metadata.GetStandaloneSignature((StandaloneSignatureHandle)handle);
                    if (signature.GetKind() == StandaloneSignatureKind.Method)
                    {
                        AddSignature(at, signature.DecodeMethodSignature(this, default));
                    }

                    break;
                default:
                    // Method and field definitions are this assembly's own members; their
                    // declaring types and signatures are walked with those types.
                    break;
            }
        }

        private void AddMemberReference(Location at, MemberReferenceHandle handle, ImmutableArray<TypeShape> methodArguments)
        {
            var member = metadata.GetMemberReference(handle);
            if (member.Parent.Kind is not (HandleKind.TypeReference or HandleKind.TypeDefinition or HandleKind.TypeSpecification))
            {
                return;
            }

            // The member reference itself names its declaring type, so the rules see that type
            // through it; only the declaring type's generic arguments are added separately.
            var parent = DecodeTypeHandle(member.Parent, default);
            foreach (var argument in parent.Arguments)
            {
                AddShape(at, argument);
            }

            var context = new GenericContext(parent.Arguments, methodArguments.IsDefault ? [] : methodArguments);
            ImmutableArray<TypeShape> parameters;
            if (member.GetKind() == MemberReferenceKind.Method)
            {
                var signature = member.DecodeMethodSignature(this, context);
                AddSignature(at, signature);
                parameters = signature.ParameterTypes;
            }
            else
            {
                var fieldType = member.DecodeFieldSignature(this, context);
                AddShape(at, fieldType);
                parameters = [];
            }

            references.Add(new ScannedReference(
                at.Owner,
                at.Description,
                parent.Name,
                metadata.GetString(member.Name),
                parent.Arguments,
                methodArguments.IsDefault ? [] : methodArguments,
                parameters,
                parent.IsLocal,
                at.InIterator));
        }

        private TypeShape DecodeTypeHandle(EntityHandle handle, GenericContext context) => handle.Kind switch
        {
            HandleKind.TypeReference => GetTypeFromReference(metadata, (TypeReferenceHandle)handle, 0),
            HandleKind.TypeDefinition => GetTypeFromDefinition(metadata, (TypeDefinitionHandle)handle, 0),
            _ => metadata.GetTypeSpecification((TypeSpecificationHandle)handle).DecodeSignature(this, context),
        };

        private TypeDefinitionHandle Outermost(TypeDefinitionHandle handle)
        {
            while (true)
            {
                var declaring = metadata.GetTypeDefinition(handle).GetDeclaringType();
                if (declaring.IsNil)
                {
                    return handle;
                }

                handle = declaring;
            }
        }

        private string TypeDefinitionName(TypeDefinitionHandle handle)
        {
            var type = metadata.GetTypeDefinition(handle);
            var name = metadata.GetString(type.Name);
            var declaring = type.GetDeclaringType();
            if (!declaring.IsNil)
            {
                return $"{TypeDefinitionName(declaring)}+{name}";
            }

            var space = metadata.GetString(type.Namespace);
            return space.Length == 0 ? name : $"{space}.{name}";
        }

        private string TypeReferenceName(TypeReferenceHandle handle)
        {
            var type = metadata.GetTypeReference(handle);
            var name = metadata.GetString(type.Name);
            if (type.ResolutionScope.Kind == HandleKind.TypeReference)
            {
                return $"{TypeReferenceName((TypeReferenceHandle)type.ResolutionScope)}+{name}";
            }

            var space = metadata.GetString(type.Namespace);
            return space.Length == 0 ? name : $"{space}.{name}";
        }

        /// <summary>A compiler-generated iterator state machine: generated, and an <c>IEnumerator</c>.</summary>
        private bool IsIteratorStateMachine(TypeDefinition type)
        {
            var generated = type.GetCustomAttributes().Any(attribute =>
                AttributeTypeName(metadata.GetCustomAttribute(attribute)) ==
                "System.Runtime.CompilerServices.CompilerGeneratedAttribute");
            return generated && type.GetInterfaceImplementations().Any(implementation =>
                DecodeTypeHandle(metadata.GetInterfaceImplementation(implementation).Interface, default).Name ==
                "System.Collections.IEnumerator");
        }

        private string? AttributeTypeName(CustomAttribute attribute) => attribute.Constructor.Kind switch
        {
            HandleKind.MemberReference => DecodeTypeHandle(metadata.GetMemberReference((MemberReferenceHandle)attribute.Constructor).Parent, default).Name,
            HandleKind.MethodDefinition => TypeDefinitionName(metadata.GetMethodDefinition((MethodDefinitionHandle)attribute.Constructor).GetDeclaringType()),
            _ => null,
        };

        public TypeShape GetArrayType(TypeShape elementType, ArrayShape shape) => new("[]", TypeShapeKind.Array, [elementType], false);

        public TypeShape GetByReferenceType(TypeShape elementType) => new("&", TypeShapeKind.ByReference, [elementType], false);

        public TypeShape GetFunctionPointerType(MethodSignature<TypeShape> signature) =>
            new("fnptr", TypeShapeKind.FunctionPointer, [signature.ReturnType, .. signature.ParameterTypes], false);

        public TypeShape GetGenericInstantiation(TypeShape genericType, ImmutableArray<TypeShape> typeArguments) =>
            genericType with { Arguments = typeArguments };

        public TypeShape GetGenericMethodParameter(GenericContext genericContext, int index) =>
            !genericContext.MethodArguments.IsDefault && index < genericContext.MethodArguments.Length
                ? genericContext.MethodArguments[index]
                : new($"!!{index}", TypeShapeKind.GenericParameter, [], false);

        public TypeShape GetGenericTypeParameter(GenericContext genericContext, int index) =>
            !genericContext.TypeArguments.IsDefault && index < genericContext.TypeArguments.Length
                ? genericContext.TypeArguments[index]
                : new($"!{index}", TypeShapeKind.GenericParameter, [], false);

        public TypeShape GetModifiedType(TypeShape modifier, TypeShape unmodifiedType, bool isRequired) =>
            new("modified", TypeShapeKind.Modified, [unmodifiedType, modifier], false);

        public TypeShape GetPinnedType(TypeShape elementType) => new("pinned", TypeShapeKind.Pinned, [elementType], false);

        public TypeShape GetPointerType(TypeShape elementType) => new("*", TypeShapeKind.Pointer, [elementType], false);

        public TypeShape GetPrimitiveType(PrimitiveTypeCode typeCode) => TypeShape.Named($"System.{typeCode}", isLocal: false);

        public TypeShape GetSZArrayType(TypeShape elementType) => new("[]", TypeShapeKind.Array, [elementType], false);

        public TypeShape GetTypeFromDefinition(MetadataReader reader, TypeDefinitionHandle handle, byte rawTypeKind) =>
            TypeShape.Named(TypeDefinitionName(handle), isLocal: true);

        public TypeShape GetTypeFromReference(MetadataReader reader, TypeReferenceHandle handle, byte rawTypeKind) =>
            TypeShape.Named(TypeReferenceName(handle), isLocal: false);

        public TypeShape GetTypeFromSpecification(MetadataReader reader, GenericContext genericContext, TypeSpecificationHandle handle, byte rawTypeKind) =>
            reader.GetTypeSpecification(handle).DecodeSignature(this, genericContext);
    }

    private readonly record struct GenericContext(ImmutableArray<TypeShape> TypeArguments, ImmutableArray<TypeShape> MethodArguments);

    private sealed record Site(string Owner, string TypeName, bool InIterator)
    {
        public Location At(string member) => new(Owner, $"{TypeName}::{member}", InIterator);
    }

    private sealed record Location(string Owner, string Description, bool InIterator);

    private static IEnumerable<int> TokenOperands(byte[] il)
    {
        var offset = 0;
        while (offset < il.Length)
        {
            var opCode = il[offset] == 0xFE ? TwoByteOpCodes[il[offset + 1]] : OneByteOpCodes[il[offset]];
            offset += opCode.Size;
            switch (opCode.OperandType)
            {
                case OperandType.InlineMethod:
                case OperandType.InlineField:
                case OperandType.InlineType:
                case OperandType.InlineTok:
                case OperandType.InlineSig:
                    yield return BitConverter.ToInt32(il, offset);
                    offset += 4;
                    break;
                case OperandType.InlineSwitch:
                    offset += 4 + (4 * BitConverter.ToInt32(il, offset));
                    break;
                case OperandType.InlineNone:
                    break;
                case OperandType.ShortInlineBrTarget:
                case OperandType.ShortInlineI:
                case OperandType.ShortInlineVar:
                    offset += 1;
                    break;
                case OperandType.InlineVar:
                    offset += 2;
                    break;
                case OperandType.InlineI8:
                case OperandType.InlineR:
                    offset += 8;
                    break;
                default:
                    offset += 4;
                    break;
            }
        }
    }

    private static OpCode[] OpCodeTable(bool twoByte)
    {
        var table = new OpCode[256];
        foreach (var field in typeof(OpCodes).GetFields(BindingFlags.Public | BindingFlags.Static))
        {
            var opCode = (OpCode)field.GetValue(null)!;
            if ((opCode.Size == 2) == twoByte)
            {
                table[(ushort)opCode.Value & 0xFF] = opCode;
            }
        }

        return table;
    }
}
