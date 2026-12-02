// SPDX-License-Identifier: LGPL-3.0-or-later
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.PortableExecutable;

namespace EMUI.Core.Tests;

/// <summary>
/// 게임 API 호환 검사 (ROADMAP Phase 3): EMUI 런타임 DLL이 참조하는 표준 라이브러리(netstandard) 형식·멤버가
/// 게임의 Managed/ 폴더(Unity Mono)에 실제로 있는지 메타데이터로 확인합니다. netstandard 2.1 참조 어셈블리에는 있어도
/// Unity Mono에는 없는 API를 쓰면 인게임에서 MissingMethodException이 나기 때문입니다.
/// 게임 경로(Directory.Build.props.user의 GamePath)가 없거나 빌드 산출물이 없으면 검사하지 않고 통과합니다.
/// 비교는 형식 이름 + 멤버 이름 + 매개변수 수(제네릭 인자 수)까지입니다.
/// </summary>
public class GameApiCompatTests {
    private static string Meta(string key) =>
        typeof(GameApiCompatTests).Assembly.GetCustomAttributes<AssemblyMetadataAttribute>().First(a => a.Key == key).Value ?? "";

    public static IEnumerable<object[]> Targets() => new[] {
        new object[] { "src/EMUI.Bridge/bin/Release/EMUI.Bridge.1.dll" },
        new object[] { "src/EMUI.Core/bin/Release/EMUI.Core.dll" },
        new object[] { "src/EMUI.Host/bin/Release/EMUI.Host.dll" },
        new object[] { "samples/EMUI.Sample.Embedded/bin/Release/EMUI.Sample.Embedded.dll" },
        new object[] { "samples/EMUI.Sample.EmbeddedFull/bin/Release/EMUI.Sample.EmbeddedFull.dll" },
    };

    [Theory]
    [MemberData(nameof(Targets))]
    public void Uses_only_bcl_apis_present_in_game(string relative) {
        var managed = Meta("EmuiManagedPath");
        var dll = Path.Combine(Meta("EmuiRepoRoot"), relative);
        if (!File.Exists(Path.Combine(managed, "netstandard.dll")) || !File.Exists(dll)) return; // 게임·산출물 없음: 검사 생략
        var game = new GameBcl(managed);
        var missing = GameBcl.ReferencedBclMembers(dll).Where(r => !game.Has(r)).Select(r => r.ToString()).Distinct().OrderBy(x => x).ToList();
        Assert.True(missing.Count == 0, $"{relative}: 게임 Managed/에 없는 API {missing.Count}개\n" + string.Join("\n", missing));
    }

    /// <summary>검사기 자체 확인: 실제로 참조를 읽고, 없는 API는 잡고, 있는 API(기반 형식 멤버 포함)는 찾는지.</summary>
    [Fact]
    public void Checker_detects_missing_and_finds_existing() {
        var managed = Meta("EmuiManagedPath");
        var dll = Path.Combine(Meta("EmuiRepoRoot"), "src/EMUI.Core/bin/Release/EMUI.Core.dll");
        if (!File.Exists(Path.Combine(managed, "netstandard.dll")) || !File.Exists(dll)) return;
        var game = new GameBcl(managed);
        Assert.True(GameBcl.ReferencedBclMembers(dll).Count() > 500);
        Assert.True(game.Has(new BclRef("System.String", "Concat", 2, 0, false)));
        Assert.True(game.Has(new BclRef("System.Collections.Generic.List`1", "GetHashCode", 0, 0, false))); // System.Object에 선언
        Assert.False(game.Has(new BclRef("System.String", "DoesNotExist", 0, 0, false)));
        Assert.False(game.Has(new BclRef("System.NoSuchType", null, 0, 0, false)));
    }
}

/// <summary>참조 한 건: 형식 전체 이름 + (선택) 멤버 이름·매개변수 수·제네릭 인자 수.</summary>
internal readonly record struct BclRef(string Type, string? Member, int Params, int GenericParams, bool IsField) {
    public override string ToString() => Member == null ? Type : $"{Type}::{Member}({Params}{(GenericParams > 0 ? $", <{GenericParams}>" : "")})";
}

/// <summary>게임 Managed/의 BCL을 netstandard.dll 형식 전달(TypeForwardedTo)을 따라 읽어 형식·멤버 표를 만듭니다.</summary>
internal sealed class GameBcl {
    private sealed class TypeInfo {
        public string? BaseType;
        public readonly HashSet<string> Members = new(StringComparer.Ordinal); // "name/params/generic" 또는 "field:name"
        public readonly HashSet<string> Interfaces = new(StringComparer.Ordinal);
    }

    private readonly Dictionary<string, TypeInfo> _types = new(StringComparer.Ordinal);

    public GameBcl(string managed) {
        foreach (var file in Directory.EnumerateFiles(managed, "*.dll")) {
            var name = Path.GetFileNameWithoutExtension(file);
            if (!(name == "mscorlib" || name == "netstandard" || name.StartsWith("System", StringComparison.Ordinal))) continue;
            try { Load(file); } catch (BadImageFormatException) { /* 네이티브 DLL */ }
        }
    }

    private void Load(string file) {
        using var pe = new PEReader(File.OpenRead(file));
        if (!pe.HasMetadata) return;
        var md = pe.GetMetadataReader();
        foreach (var h in md.TypeDefinitions) {
            var td = md.GetTypeDefinition(h);
            var full = FullName(md, h);
            if (!_types.TryGetValue(full, out var info)) _types[full] = info = new TypeInfo();
            if (!td.BaseType.IsNil) info.BaseType ??= TypeName(md, td.BaseType);
            foreach (var ih in td.GetInterfaceImplementations()) info.Interfaces.Add(TypeName(md, md.GetInterfaceImplementation(ih).Interface));
            foreach (var mh in td.GetMethods()) {
                var m = md.GetMethodDefinition(mh);
                var sig = m.DecodeSignature(new CountProvider(), null);
                info.Members.Add($"{md.GetString(m.Name)}/{sig.ParameterTypes.Length}/{sig.GenericParameterCount}");
            }
            foreach (var fh in td.GetFields()) info.Members.Add("field:" + md.GetString(md.GetFieldDefinition(fh).Name));
        }
    }

    public bool Has(BclRef r) {
        if (!_types.ContainsKey(r.Type)) return false;
        if (r.Member == null) return true;
        var key = r.IsField ? "field:" + r.Member : $"{r.Member}/{r.Params}/{r.GenericParams}";
        // 멤버는 기반 형식이나(인터페이스 멤버 참조라면) 인터페이스에 선언되어 있을 수 있습니다.
        var seen = new HashSet<string>();
        var queue = new Queue<string>();
        queue.Enqueue(r.Type);
        while (queue.Count > 0) {
            var t = queue.Dequeue();
            if (!seen.Add(t) || !_types.TryGetValue(t, out var info)) continue;
            if (info.Members.Contains(key)) return true;
            if (info.BaseType != null) queue.Enqueue(info.BaseType);
            foreach (var i in info.Interfaces) queue.Enqueue(i);
        }
        return false;
    }

    /// <summary>대상 DLL이 netstandard 어셈블리에서 가져다 쓰는 형식과 멤버.</summary>
    public static IEnumerable<BclRef> ReferencedBclMembers(string dll) {
        using var pe = new PEReader(File.OpenRead(dll));
        var md = pe.GetMetadataReader();
        bool IsBcl(TypeReferenceHandle h) {
            var tr = md.GetTypeReference(h);
            while (tr.ResolutionScope.Kind == HandleKind.TypeReference) tr = md.GetTypeReference((TypeReferenceHandle)tr.ResolutionScope);
            if (tr.ResolutionScope.Kind != HandleKind.AssemblyReference) return false;
            var asm = md.GetString(md.GetAssemblyReference((AssemblyReferenceHandle)tr.ResolutionScope).Name);
            return asm == "netstandard" || asm == "mscorlib";
        }
        var result = new List<BclRef>();
        foreach (var h in md.TypeReferences) if (IsBcl(h)) result.Add(new BclRef(TypeName(md, h), null, 0, 0, false));
        foreach (var h in md.MemberReferences) {
            var mr = md.GetMemberReference(h);
            TypeReferenceHandle? owner = mr.Parent.Kind switch {
                HandleKind.TypeReference => (TypeReferenceHandle)mr.Parent,
                HandleKind.TypeSpecification => GenericOwner(md, (TypeSpecificationHandle)mr.Parent),
                _ => null,
            };
            if (owner == null || !IsBcl(owner.Value)) continue;
            var name = md.GetString(mr.Name);
            if (mr.GetKind() == MemberReferenceKind.Field) { result.Add(new BclRef(TypeName(md, owner.Value), name, 0, 0, true)); continue; }
            var sig = mr.DecodeMethodSignature(new CountProvider(), null);
            result.Add(new BclRef(TypeName(md, owner.Value), name, sig.ParameterTypes.Length, sig.GenericParameterCount, false));
        }
        return result;
    }

    /// <summary>List&lt;int&gt; 같은 제네릭 인스턴스의 정의 형식.</summary>
    private static TypeReferenceHandle? GenericOwner(MetadataReader md, TypeSpecificationHandle h) {
        var blob = md.GetBlobReader(md.GetTypeSpecification(h).Signature);
        if (blob.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance) return null;
        blob.ReadSignatureTypeCode(); // class/valuetype
        var handle = blob.ReadTypeHandle();
        return handle.Kind == HandleKind.TypeReference ? (TypeReferenceHandle)handle : null;
    }

    private static string TypeName(MetadataReader md, EntityHandle h) => h.Kind switch {
        HandleKind.TypeDefinition => FullName(md, (TypeDefinitionHandle)h),
        HandleKind.TypeReference => TypeName(md, (TypeReferenceHandle)h),
        HandleKind.TypeSpecification => GenericOwnerName(md, (TypeSpecificationHandle)h),
        _ => "?",
    };

    private static string GenericOwnerName(MetadataReader md, TypeSpecificationHandle h) {
        var blob = md.GetBlobReader(md.GetTypeSpecification(h).Signature);
        if (blob.ReadSignatureTypeCode() != SignatureTypeCode.GenericTypeInstance) return "?";
        blob.ReadSignatureTypeCode();
        return TypeName(md, blob.ReadTypeHandle());
    }

    private static string TypeName(MetadataReader md, TypeReferenceHandle h) {
        var tr = md.GetTypeReference(h);
        var name = md.GetString(tr.Name);
        return tr.ResolutionScope.Kind == HandleKind.TypeReference
            ? TypeName(md, (TypeReferenceHandle)tr.ResolutionScope) + "/" + name
            : (tr.Namespace.IsNil ? "" : md.GetString(tr.Namespace) + ".") + name;
    }

    private static string FullName(MetadataReader md, TypeDefinitionHandle h) {
        var td = md.GetTypeDefinition(h);
        var name = md.GetString(td.Name);
        var outer = td.GetDeclaringType();
        return !outer.IsNil ? FullName(md, outer) + "/" + name : (td.Namespace.IsNil ? "" : md.GetString(td.Namespace) + ".") + name;
    }

    /// <summary>서명 해석은 매개변수 수만 필요하므로 형식은 버립니다.</summary>
    private sealed class CountProvider : ISignatureTypeProvider<int, object?> {
        public int GetArrayType(int e, ArrayShape s) => 0;
        public int GetByReferenceType(int e) => 0;
        public int GetFunctionPointerType(MethodSignature<int> s) => 0;
        public int GetGenericInstantiation(int g, System.Collections.Immutable.ImmutableArray<int> a) => 0;
        public int GetGenericMethodParameter(object? c, int i) => 0;
        public int GetGenericTypeParameter(object? c, int i) => 0;
        public int GetModifiedType(int m, int u, bool r) => 0;
        public int GetPinnedType(int e) => 0;
        public int GetPointerType(int e) => 0;
        public int GetPrimitiveType(PrimitiveTypeCode t) => 0;
        public int GetSZArrayType(int e) => 0;
        public int GetTypeFromDefinition(MetadataReader r, TypeDefinitionHandle h, byte k) => 0;
        public int GetTypeFromReference(MetadataReader r, TypeReferenceHandle h, byte k) => 0;
        public int GetTypeFromSpecification(MetadataReader r, object? c, TypeSpecificationHandle h, byte k) => 0;
    }
}
