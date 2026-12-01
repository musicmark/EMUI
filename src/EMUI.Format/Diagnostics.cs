// SPDX-License-Identifier: LGPL-3.0-or-later
using System.Collections.Generic;

namespace EMUI.Format {
    public enum EmuiSeverity { Info, Warning, Error }

    /// <summary>.emui / emui.conf / C# 바인딩 진단 하나.</summary>
    public sealed class EmuiDiagnostic {
        public EmuiDiagnostic(string code, string message, string? file, int line, int column) {
            Code = code;
            Message = message;
            File = file;
            Line = line;
            Column = column;
            Severity = EmuiDiagnosticCodes.DefaultSeverity(code);
        }

        public string Code { get; }
        public EmuiSeverity Severity { get; }
        public string Message { get; }
        public string? File { get; }
        /// <summary>1부터 시작. 0이면 위치 없음.</summary>
        public int Line { get; }
        public int Column { get; }

        public override string ToString() => $"{File}({Line},{Column}): {Severity.ToString().ToLowerInvariant()} {Code}: {Message}";
    }

    /// <summary>진단 코드 표 (spec/EMUI_FORMAT.md §5).</summary>
    public static class EmuiDiagnosticCodes {
        public const string Syntax = "EMUI000";
        public const string UnknownBindingId = "EMUI001";
        public const string IncompatibleSignature = "EMUI002";
        public const string FeatureDisabled = "EMUI003";
        public const string Expression = "EMUI004";
        public const string Tree = "EMUI005";
        public const string FormatVersion = "EMUI006";
        public const string MissingDefaultLangKey = "EMUI007";
        public const string MissingTranslation = "EMUI008";
        public const string UnknownThemeToken = "EMUI009";
        public const string HexColor = "EMUI010";
        public const string SliderRange = "EMUI011";
        public const string UnboundWidget = "EMUI012";
        public const string HostGlobalOptimize = "EMUI013";
        public const string UnknownType = "EMUI014";
        public const string UnknownProperty = "EMUI015";
        public const string InvalidValue = "EMUI016";
        public const string I18n = "EMUI017";
        public const string FloatEquality = "EMUI018";
        public const string PersistWithoutFeature = "EMUI019";
        public const string DefaultMismatch = "EMUI020";
        public const string IdsCollision = "EMUI021";

        public static readonly IReadOnlyList<string> All = new[] {
            Syntax, UnknownBindingId, IncompatibleSignature, FeatureDisabled, Expression, Tree, FormatVersion,
            MissingDefaultLangKey, MissingTranslation, UnknownThemeToken, HexColor, SliderRange, UnboundWidget,
            HostGlobalOptimize, UnknownType, UnknownProperty, InvalidValue, I18n, FloatEquality,
            PersistWithoutFeature, DefaultMismatch, IdsCollision,
        };

        public static EmuiSeverity DefaultSeverity(string code) {
            switch (code) {
                case MissingDefaultLangKey:
                case MissingTranslation:
                case UnknownThemeToken:
                case SliderRange:
                case UnknownProperty:
                case FloatEquality:
                case DefaultMismatch:
                    return EmuiSeverity.Warning;
                case HexColor:
                case UnboundWidget:
                case HostGlobalOptimize:
                    return EmuiSeverity.Info;
                default:
                    return EmuiSeverity.Error;
            }
        }
    }

    /// <summary>진단 수집기.</summary>
    public sealed class DiagnosticBag {
        private readonly List<EmuiDiagnostic> _items = new List<EmuiDiagnostic>();
        public DiagnosticBag(string? file) { File = file; }
        public string? File { get; }
        public IReadOnlyList<EmuiDiagnostic> Items => _items;
        public bool HasErrors { get; private set; }

        public void Add(string code, int line, int column, string message) => AddAt(File, code, line, column, message);

        /// <summary>다른 파일 위치로 진단을 기록합니다 (예: emui.conf 해석 중 .emui 위치).</summary>
        public void AddAt(string? file, string code, int line, int column, string message) {
            var d = new EmuiDiagnostic(code, message, file, line, column);
            if (d.Severity == EmuiSeverity.Error) HasErrors = true;
            _items.Add(d);
        }
    }
}
