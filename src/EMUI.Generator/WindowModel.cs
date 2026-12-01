// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Text;

namespace EMUI.Generator {
    /// <summary>진단 위치 (증분 캐시용 값 타입 정보).</summary>
    internal sealed class LocationInfo {
        public LocationInfo(string path, TextSpan span, LinePositionSpan lines) { Path = path; Span = span; Lines = lines; }
        public string Path { get; }
        public TextSpan Span { get; }
        public LinePositionSpan Lines { get; }
        public Location ToLocation() => Location.Create(Path, Span, Lines);
        public static LocationInfo? From(Location? l) =>
            l == null || l.SourceTree == null ? null : new LocationInfo(l.SourceTree.FilePath, l.SourceSpan, l.GetLineSpan().Span);
        public override string ToString() => $"{Path}:{Span}";
    }

    internal enum ClrKind { Other, Bool, Float, Double, Int, UInt, String, Enum, FlagsEnum, UnityColor, ListSource }

    /// <summary>바인딩 대상 C# 타입 요약.</summary>
    internal sealed class ClrType {
        public ClrKind Kind { get; set; }
        public string FullName { get; set; } = "";
        public string Display { get; set; } = "";
        /// <summary>enum 멤버 (선언 순서, flags는 0이 아닌 값만).</summary>
        public List<string> EnumMembers { get; } = new List<string>();
        public override string ToString() => Kind + ":" + FullName + ":" + string.Join(",", EnumMembers);

        public static ClrType From(ITypeSymbol t) {
            var c = new ClrType {
                FullName = t.ToDisplayString(SymbolDisplayFormat.FullyQualifiedFormat),
                Display = t.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
            };
            switch (t.SpecialType) {
                case SpecialType.System_Boolean: c.Kind = ClrKind.Bool; return c;
                case SpecialType.System_Single: c.Kind = ClrKind.Float; return c;
                case SpecialType.System_Double: c.Kind = ClrKind.Double; return c;
                case SpecialType.System_Int32: c.Kind = ClrKind.Int; return c;
                case SpecialType.System_UInt32: c.Kind = ClrKind.UInt; return c;
                case SpecialType.System_String: c.Kind = ClrKind.String; return c;
            }
            if (t.TypeKind == TypeKind.Enum && t is INamedTypeSymbol e) {
                bool flags = e.GetAttributes().Any(a => a.AttributeClass?.ToDisplayString() == "System.FlagsAttribute");
                c.Kind = flags ? ClrKind.FlagsEnum : ClrKind.Enum;
                foreach (var f in e.GetMembers().OfType<IFieldSymbol>()) {
                    if (!f.HasConstantValue) continue;
                    if (flags && Convert.ToInt64(f.ConstantValue) == 0) continue;
                    c.EnumMembers.Add(f.Name);
                }
                return c;
            }
            if (c.FullName == "global::UnityEngine.Color") { c.Kind = ClrKind.UnityColor; return c; }
            if (t.AllInterfaces.Any(i => i.ToDisplayString() == "EMUI.Bridge.IEmuiListSource") || t.ToDisplayString().StartsWith("EMUI.Bridge.IEmuiListSource", StringComparison.Ordinal))
                c.Kind = ClrKind.ListSource;
            return c;
        }
    }

    internal enum MemberRole { Bind, Action, Validate, OnChanged }

    internal sealed class MemberModel {
        public MemberRole Role { get; set; }
        public string Id { get; set; } = "";
        public string Name { get; set; } = "";
        public bool IsStatic { get; set; }
        public bool Persist { get; set; }
        public LocationInfo? Location { get; set; }
        // 프로퍼티
        public ClrType? Type { get; set; }
        public bool CanRead { get; set; }
        public bool CanWrite { get; set; }
        /// <summary>프로퍼티 초기화식 상수 (bool/double/string/enum 멤버 이름).</summary>
        public object? Initializer { get; set; }
        public string? InitializerEnumMember { get; set; }
        // 메서드
        public ClrType? ReturnType { get; set; }
        public List<ClrType> Parameters { get; } = new List<ClrType>();

        public override string ToString() =>
            $"{Role}|{Id}|{Name}|{IsStatic}|{Persist}|{Type}|{CanRead}|{CanWrite}|{Initializer}|{InitializerEnumMember}|{ReturnType}|{string.Join(";", Parameters)}|{Location}";
    }

    /// <summary>[EmuiWindow] 클래스 하나의 정보.</summary>
    internal sealed class WindowModel : IEquatable<WindowModel> {
        public string Namespace { get; set; } = "";
        public string ClassName { get; set; } = "";
        public string HintName { get; set; } = "";
        public bool IsPartial { get; set; }
        public bool IsNested { get; set; }
        public bool IsGeneric { get; set; }
        public string AttrPath { get; set; } = "";
        public string? ModId { get; set; }
        public string? DisplayName { get; set; }
        public LocationInfo? Location { get; set; }
        public List<MemberModel> Members { get; } = new List<MemberModel>();

        private string? _key;
        private string Key => _key ??= $"{Namespace}|{ClassName}|{IsPartial}|{IsNested}|{IsGeneric}|{AttrPath}|{ModId}|{DisplayName}|{Location}|" + string.Join("\n", Members);
        public bool Equals(WindowModel? other) => other != null && other.Key == Key;
        public override bool Equals(object? obj) => Equals(obj as WindowModel);
        public override int GetHashCode() => Key.GetHashCode();

        public static WindowModel? Create(GeneratorAttributeSyntaxContext ctx, CancellationToken ct) {
            if (!(ctx.TargetSymbol is INamedTypeSymbol type)) return null;
            var attr = ctx.Attributes.FirstOrDefault();
            if (attr == null) return null;
            var m = new WindowModel {
                Namespace = type.ContainingNamespace.IsGlobalNamespace ? "" : type.ContainingNamespace.ToDisplayString(),
                ClassName = type.Name,
                IsNested = type.ContainingType != null,
                IsGeneric = type.TypeParameters.Length > 0,
                IsPartial = type.DeclaringSyntaxReferences.Any(r => r.GetSyntax(ct) is ClassDeclarationSyntax c && c.Modifiers.Any(x => x.Text == "partial")),
                Location = LocationInfo.From(attr.ApplicationSyntaxReference?.GetSyntax(ct).GetLocation() ?? type.Locations.FirstOrDefault()),
            };
            m.HintName = (m.Namespace.Length > 0 ? m.Namespace + "." : "") + type.MetadataName;
            if (attr.ConstructorArguments.Length > 0 && attr.ConstructorArguments[0].Value is string p) m.AttrPath = p;
            foreach (var na in attr.NamedArguments) {
                if (na.Key == "ModId") m.ModId = na.Value.Value as string;
                if (na.Key == "DisplayName") m.DisplayName = na.Value.Value as string;
            }

            foreach (var member in type.GetMembers()) {
                ct.ThrowIfCancellationRequested();
                foreach (var a in member.GetAttributes()) {
                    var name = a.AttributeClass?.ToDisplayString();
                    MemberRole role;
                    switch (name) {
                        case "EMUI.Attributes.EmuiBindAttribute": role = MemberRole.Bind; break;
                        case "EMUI.Attributes.EmuiActionAttribute": role = MemberRole.Action; break;
                        case "EMUI.Attributes.EmuiValidateAttribute": role = MemberRole.Validate; break;
                        case "EMUI.Attributes.EmuiOnChangedAttribute": role = MemberRole.OnChanged; break;
                        default: continue;
                    }
                    var mm = new MemberModel {
                        Role = role,
                        Name = member.Name,
                        IsStatic = member.IsStatic,
                        Id = a.ConstructorArguments.Length > 0 ? a.ConstructorArguments[0].Value as string ?? "" : "",
                        Location = LocationInfo.From(a.ApplicationSyntaxReference?.GetSyntax(ct).GetLocation() ?? member.Locations.FirstOrDefault()),
                    };
                    foreach (var na in a.NamedArguments) if (na.Key == "Persist" && na.Value.Value is bool b) mm.Persist = b;

                    if (member is IPropertySymbol prop) {
                        mm.Type = ClrType.From(prop.Type);
                        mm.CanRead = prop.GetMethod != null;
                        mm.CanWrite = prop.SetMethod != null && !prop.SetMethod.IsInitOnly;
                        ReadInitializer(prop, ctx.SemanticModel, mm, ct);
                    } else if (member is IMethodSymbol method) {
                        mm.ReturnType = ClrType.From(method.ReturnType);
                        if (method.ReturnsVoid) mm.ReturnType.Kind = ClrKind.Other;
                        mm.ReturnType.FullName = method.ReturnsVoid ? "void" : mm.ReturnType.FullName;
                        foreach (var prm in method.Parameters) mm.Parameters.Add(ClrType.From(prm.Type));
                    } else {
                        mm.ReturnType = null;
                    }
                    m.Members.Add(mm);
                }
            }
            return m;
        }

        private static void ReadInitializer(IPropertySymbol prop, SemanticModel model, MemberModel mm, CancellationToken ct) {
            foreach (var r in prop.DeclaringSyntaxReferences) {
                if (!(r.GetSyntax(ct) is PropertyDeclarationSyntax pd) || pd.Initializer == null) continue;
                var sm = model.SyntaxTree == pd.SyntaxTree ? model : model.Compilation.GetSemanticModel(pd.SyntaxTree);
                var cv = sm.GetConstantValue(pd.Initializer.Value, ct);
                if (cv.HasValue) {
                    var v = cv.Value;
                    if (v is bool || v is string) mm.Initializer = v;
                    else if (v is float f) mm.Initializer = (double)f;
                    else if (v is double d) mm.Initializer = d;
                    else if (v is int i) mm.Initializer = (double)i;
                    else if (v is uint u) mm.Initializer = (double)u;
                }
                if (sm.GetSymbolInfo(pd.Initializer.Value, ct).Symbol is IFieldSymbol fs && fs.ContainingType?.TypeKind == TypeKind.Enum)
                    mm.InitializerEnumMember = fs.Name;
            }
        }
    }

    /// <summary>프로젝트의 .emui 추가 파일 하나.</summary>
    internal sealed class EmuiFileModel : IEquatable<EmuiFileModel> {
        public EmuiFileModel(string path, string text) { Path = path; Text = text; }
        public string Path { get; }
        public string Text { get; }
        public bool Equals(EmuiFileModel? o) => o != null && o.Path == Path && o.Text == Text;
        public override bool Equals(object? obj) => Equals(obj as EmuiFileModel);
        public override int GetHashCode() => Path.GetHashCode() ^ Text.GetHashCode();

        public static string Normalize(string p) => p.Replace('\\', '/').TrimStart('.', '/').ToLowerInvariant();
        public bool Matches(string attrPath) {
            var full = Path.Replace('\\', '/').ToLowerInvariant();
            var rel = Normalize(attrPath);
            return full == rel || full.EndsWith("/" + rel, StringComparison.Ordinal);
        }
    }

    internal static class Names {
        /// <summary>snake_case → PascalCase (spec: ARCHITECTURE.md §4.1).</summary>
        public static string Pascal(string id) {
            var sb = new StringBuilder();
            foreach (var part in id.Split('_')) {
                if (part.Length == 0) continue;
                sb.Append(char.ToUpperInvariant(part[0])).Append(part.Substring(1));
            }
            return sb.ToString();
        }
    }
}
