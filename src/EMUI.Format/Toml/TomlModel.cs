// SPDX-License-Identifier: LGPL-3.0-or-later
using System.Collections.Generic;
using System.Globalization;

namespace EMUI.Format.Toml {
    public enum TomlKind { String, Integer, Float, Boolean, Array }

    /// <summary>TOML 서브셋 값. 위치(1부터)를 함께 기록합니다.</summary>
    public sealed class TomlValue {
        private TomlValue(TomlKind kind, int line, int column) { Kind = kind; Line = line; Column = column; }

        public TomlKind Kind { get; }
        public int Line { get; }
        public int Column { get; }
        public string String { get; private set; } = "";
        public long Integer { get; private set; }
        public double Float { get; private set; }
        public bool Boolean { get; private set; }
        public IReadOnlyList<TomlValue> Items { get; private set; } = new TomlValue[0];

        public bool IsNumber => Kind == TomlKind.Integer || Kind == TomlKind.Float;
        public double AsDouble => Kind == TomlKind.Integer ? Integer : Float;

        public static TomlValue Str(string s, int line, int col) => new TomlValue(TomlKind.String, line, col) { String = s };
        public static TomlValue Int(long v, int line, int col) => new TomlValue(TomlKind.Integer, line, col) { Integer = v };
        public static TomlValue Flt(double v, int line, int col) => new TomlValue(TomlKind.Float, line, col) { Float = v };
        public static TomlValue Bool(bool v, int line, int col) => new TomlValue(TomlKind.Boolean, line, col) { Boolean = v };
        public static TomlValue Arr(List<TomlValue> items, int line, int col) => new TomlValue(TomlKind.Array, line, col) { Items = items };

        public override string ToString() {
            switch (Kind) {
                case TomlKind.String: return "\"" + String + "\"";
                case TomlKind.Integer: return Integer.ToString(CultureInfo.InvariantCulture);
                case TomlKind.Float: return Float.ToString("R", CultureInfo.InvariantCulture);
                case TomlKind.Boolean: return Boolean ? "true" : "false";
                default: return "[" + string.Join(", ", Items) + "]";
            }
        }
    }

    /// <summary>키/값 한 줄. 점 키는 하나의 평면 키(점 포함 문자열)로 보존됩니다.</summary>
    public sealed class TomlEntry {
        public TomlEntry(string key, bool dotted, TomlValue value, int line, int column) {
            Key = key; Dotted = dotted; Value = value; Line = line; Column = column;
        }
        public string Key { get; }
        public bool Dotted { get; }
        public TomlValue Value { get; }
        public int Line { get; }
        public int Column { get; }
    }

    /// <summary>테이블 헤더 하나(루트 테이블은 경로가 비어 있음). 소스 순서를 보존합니다.</summary>
    public sealed class TomlTable {
        public TomlTable(IReadOnlyList<string> path, int line, int sourceIndex) { Path = path; Line = line; SourceIndex = sourceIndex; }
        public IReadOnlyList<string> Path { get; }
        public string Name => string.Join(".", Path);
        public int Line { get; }
        public int SourceIndex { get; }
        public List<TomlEntry> Entries { get; } = new List<TomlEntry>();

        public TomlEntry? Find(string key) {
            foreach (var e in Entries) if (e.Key == key) return e;
            return null;
        }
    }

    public sealed class TomlDocument {
        public List<TomlTable> Tables { get; } = new List<TomlTable>();
    }
}
