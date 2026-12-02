// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace EMUI.Format.Config {
    /// <summary>emui.resolved.json 전용 최소 JSON 파서 (객체·배열·문자열·숫자·bool·null).</summary>
    internal static class MiniJson {
        public static object? Parse(string s) {
            int i = 0;
            try {
                var v = Value(s, ref i);
                Ws(s, ref i);
                return i == s.Length ? v : null;
            } catch (FormatException) {
                return null;
            }
        }

        private static object? Value(string s, ref int i) {
            Ws(s, ref i);
            if (i >= s.Length) throw new FormatException();
            char c = s[i];
            if (c == '{') {
                i++;
                var d = new Dictionary<string, object?>(StringComparer.Ordinal);
                Ws(s, ref i);
                if (i < s.Length && s[i] == '}') { i++; return d; }
                while (true) {
                    Ws(s, ref i);
                    var key = Str(s, ref i);
                    Ws(s, ref i);
                    Expect(s, ref i, ':');
                    d[key] = Value(s, ref i);
                    Ws(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    Expect(s, ref i, '}');
                    return d;
                }
            }
            if (c == '[') {
                i++;
                var list = new List<object?>();
                Ws(s, ref i);
                if (i < s.Length && s[i] == ']') { i++; return list; }
                while (true) {
                    list.Add(Value(s, ref i));
                    Ws(s, ref i);
                    if (i < s.Length && s[i] == ',') { i++; continue; }
                    Expect(s, ref i, ']');
                    return list;
                }
            }
            if (c == '"') return Str(s, ref i);
            if (Lit(s, ref i, "true")) return true;
            if (Lit(s, ref i, "false")) return false;
            if (Lit(s, ref i, "null")) return null;
            int start = i;
            while (i < s.Length && "+-0123456789.eE".IndexOf(s[i]) >= 0) i++;
            if (start == i) throw new FormatException();
            return double.Parse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture);
        }

        private static string Str(string s, ref int i) {
            Expect(s, ref i, '"');
            var sb = new StringBuilder();
            while (i < s.Length && s[i] != '"') {
                if (s[i] == '\\' && i + 1 < s.Length) {
                    char e = s[i + 1];
                    i += 2;
                    switch (e) {
                        case 'n': sb.Append('\n'); break;
                        case 't': sb.Append('\t'); break;
                        case 'r': sb.Append('\r'); break;
                        case 'b': sb.Append('\b'); break;
                        case 'f': sb.Append('\f'); break;
                        case 'u': sb.Append((char)int.Parse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture)); i += 4; break;
                        default: sb.Append(e); break;
                    }
                    continue;
                }
                sb.Append(s[i++]);
            }
            Expect(s, ref i, '"');
            return sb.ToString();
        }

        private static bool Lit(string s, ref int i, string w) {
            if (string.CompareOrdinal(s, i, w, 0, w.Length) != 0) return false;
            i += w.Length;
            return true;
        }

        private static void Expect(string s, ref int i, char c) {
            if (i >= s.Length || s[i] != c) throw new FormatException();
            i++;
        }

        private static void Ws(string s, ref int i) {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        }
    }
}
