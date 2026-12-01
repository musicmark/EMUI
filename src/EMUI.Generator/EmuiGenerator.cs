// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Linq;
using System.Text;
using EMUI.Format;
using EMUI.Format.Config;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.Text;
using C = EMUI.Format.EmuiDiagnosticCodes;

namespace EMUI.Generator {
    /// <summary>
    /// [EmuiWindow] partial 클래스에 Ids·정적 바인딩·조건 평가·ResetAllToDefaults·IEmuiGeneratedWindow 구현을 생성합니다.
    /// 피처 게이팅은 결정하지 않으며(EMUI.Build), .emui 자체의 문법·린트 진단도 EMUI.Build가 보고합니다.
    /// 이 생성기는 C# 바인딩 진단(EMUI001, 002, 012, 019, 020, 021)만 보고합니다.
    /// </summary>
    [Generator(LanguageNames.CSharp)]
    public sealed class EmuiGenerator : IIncrementalGenerator {
        public void Initialize(IncrementalGeneratorInitializationContext context) {
            var windows = context.SyntaxProvider.ForAttributeWithMetadataName(
                "EMUI.Attributes.EmuiWindowAttribute",
                static (node, _) => node is Microsoft.CodeAnalysis.CSharp.Syntax.ClassDeclarationSyntax,
                static (ctx, ct) => WindowModel.Create(ctx, ct))
                .Where(static m => m != null)
                .Select(static (m, _) => m!);

            var emuiFiles = context.AdditionalTextsProvider
                .Where(static t => t.Path.EndsWith(".emui", StringComparison.OrdinalIgnoreCase))
                .Select(static (t, ct) => new EmuiFileModel(t.Path, t.GetText(ct)?.ToString() ?? ""))
                .Collect();

            var resolved = context.AdditionalTextsProvider
                .Where(static t => t.Path.EndsWith("emui.resolved.json", StringComparison.OrdinalIgnoreCase))
                .Select(static (t, ct) => t.GetText(ct)?.ToString() ?? "")
                .Collect();

            var input = windows.Combine(emuiFiles).Combine(resolved);
            context.RegisterSourceOutput(input, static (spc, data) => {
                var ((window, files), configs) = data;
                Execute(spc, window, files, configs.FirstOrDefault());
            });
        }

        // ------------------------------------------------------------------ diagnostics

        private static readonly Dictionary<string, DiagnosticDescriptor> Descriptors = C.All.ToDictionary(
            code => code,
            code => new DiagnosticDescriptor(code, "EMUI " + code, "{0}", "EMUI",
                ToRoslyn(C.DefaultSeverity(code)), isEnabledByDefault: true));

        private static DiagnosticSeverity ToRoslyn(EmuiSeverity s) =>
            s == EmuiSeverity.Error ? DiagnosticSeverity.Error : s == EmuiSeverity.Warning ? DiagnosticSeverity.Warning : DiagnosticSeverity.Info;

        private static void Report(SourceProductionContext spc, string code, Location? loc, string message) =>
            spc.ReportDiagnostic(Diagnostic.Create(Descriptors[code], loc ?? Location.None, message));

        private static Location EmuiLocation(EmuiFileModel file, int line, int col) {
            var text = SourceText.From(file.Text);
            if (line < 1 || line > text.Lines.Count) return Location.Create(file.Path, default, default);
            var l = text.Lines[line - 1];
            int c = Math.Max(0, Math.Min(col - 1, l.Span.Length));
            var pos = new LinePosition(line - 1, c);
            return Location.Create(file.Path, new TextSpan(l.Start + c, 0), new LinePositionSpan(pos, pos));
        }

        // ------------------------------------------------------------------ main

        private static void Execute(SourceProductionContext spc, WindowModel w, ImmutableArray<EmuiFileModel> files, string? resolvedJson) {
            var wloc = w.Location?.ToLocation();
            if (!w.IsPartial) { Report(spc, C.IncompatibleSignature, wloc, $"[EmuiWindow] 클래스 '{w.ClassName}'는 partial이어야 합니다."); return; }
            if (w.IsNested) { Report(spc, C.IncompatibleSignature, wloc, $"[EmuiWindow] 클래스 '{w.ClassName}'는 중첩 클래스일 수 없습니다."); return; }
            if (w.IsGeneric) { Report(spc, C.IncompatibleSignature, wloc, $"[EmuiWindow] 클래스 '{w.ClassName}'는 제네릭일 수 없습니다."); return; }

            var file = files.FirstOrDefault(f => f.Matches(w.AttrPath));
            if (file == null) {
                Report(spc, C.UnknownBindingId, wloc, $"'{w.AttrPath}'에 해당하는 .emui가 AdditionalFiles에 없습니다 (EMUI.Build targets가 *.emui를 자동 등록합니다).");
                return;
            }
            var bag = new DiagnosticBag(file.Path);
            var doc = EmuiDocument.Load(file.Text, file.Path, bag);
            if (bag.HasErrors) return; // 문법·린트 오류는 EMUI.Build가 보고

            var config = string.IsNullOrEmpty(resolvedJson) ? null : ResolvedConfig.FromJson(resolvedJson!);
            var plan = BindingPlan.Build(w, doc, file, config, (code, loc, msg) => Report(spc, code, loc, msg), EmuiLocation);
            if (plan == null) return;
            spc.AddSource(w.HintName + ".emui.g.cs", SourceText.From(CodeEmitter.Emit(w, doc, file, plan, config), Encoding.UTF8));
        }
    }
}
