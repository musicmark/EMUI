// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace EMUI.Format.Toml {
    /// <summary>
    /// TOML 1.0 서브셋 파서 (spec/EMUI_FORMAT.md §1.1).
    /// 허용: 표준 테이블, bare/기본 문자열 키, 점 키, 기본 문자열, 정수, 실수, 불리언, 단일 타입 배열.
    /// 금지(EMUI000): 인라인 테이블, 테이블 배열, 날짜/시간, 여러 줄·리터럴 문자열, 중복 정의.
    /// 테이블과 키의 소스 순서를 보존합니다.
    /// </summary>
    public sealed class TomlParser {
        private readonly string _src;
        private readonly DiagnosticBag _diag;
        private int _pos;
        private int _line = 1;
        private int _lineStart;

        private TomlParser(string src, DiagnosticBag diag) {
            _src = src.Length > 0 && src[0] == '﻿' ? src.Substring(1) : src;
            _diag = diag;
        }

        public static TomlDocument Parse(string text, DiagnosticBag diag) => new TomlParser(text, diag).ParseDocument();

        private int Col => _pos - _lineStart + 1;
        private char Cur => _pos < _src.Length ? _src[_pos] : '\0';
        private char Peek(int o) => _pos + o < _src.Length ? _src[_pos + o] : '\0';
        private bool AtEnd => _pos >= _src.Length;

        private sealed class AbortLine : Exception { }

        private void Error(string msg, int line, int col) => _diag.Add(EmuiDiagnosticCodes.Syntax, line, col, msg);
        private Exception Fail(string msg) { Error(msg, _line, Col); return new AbortLine(); }

        private TomlDocument ParseDocument() {
            var doc = new TomlDocument();
            var root = new TomlTable(new string[0], 1, 0);
            doc.Tables.Add(root);
            var current = root;
            var seenTables = new HashSet<string>(StringComparer.Ordinal) { "" };

            while (!AtEnd) {
                SkipWs();
                if (AtEnd) break;
                char c = Cur;
                if (c == '#') { SkipToEol(); continue; }
                if (c == '\r' || c == '\n') { NewLine(); continue; }
                int line = _line, col = Col;
                try {
                    if (c == '[') {
                        if (Peek(1) == '[') throw Fail("테이블 배열 '[[...]]'은 지원하지 않습니다.");
                        _pos++;
                        SkipWs();
                        var path = ParseKeyPath(out _);
                        SkipWs();
                        if (Cur != ']') throw Fail("테이블 헤더가 ']'로 끝나지 않았습니다.");
                        _pos++;
                        ExpectLineEnd();
                        var name = string.Join(".", path);
                        if (!seenTables.Add(name)) {
                            Error($"테이블 [{name}]이(가) 중복 정의되었습니다.", line, col);
                        }
                        current = new TomlTable(path, line, doc.Tables.Count);
                        doc.Tables.Add(current);
                    } else {
                        var keyPath = ParseKeyPath(out bool dotted);
                        SkipWs();
                        if (Cur != '=') throw Fail("키 뒤에 '='가 필요합니다.");
                        _pos++;
                        SkipWs();
                        var value = ParseValue();
                        ExpectLineEnd();
                        var key = string.Join(".", keyPath);
                        if (current.Find(key) != null) {
                            Error($"키 '{key}'가 [{current.Name}]에 중복 정의되었습니다.", line, col);
                        } else {
                            current.Entries.Add(new TomlEntry(key, dotted, value, line, col));
                        }
                    }
                } catch (AbortLine) {
                    SkipToEol();
                }
            }

            // 테이블 경로와 키 경로가 겹치면 TOML상 성립하지 않습니다 (예: [a] b = 1 과 [a.b]).
            foreach (var t in doc.Tables) {
                for (int n = 1; n < t.Path.Count; n++) {
                    var parentName = string.Join(".", Sub(t.Path, n));
                    var tail = string.Join(".", Sub(t.Path, n, t.Path.Count - n));
                    foreach (var p in doc.Tables) {
                        if (p.Name != parentName) continue;
                        var e = p.Find(tail);
                        if (e != null) Error($"[{t.Name}]이(가) 키 '{parentName}.{tail}'와 충돌합니다.", t.Line, 1);
                    }
                }
            }
            return doc;
        }

        private static IEnumerable<string> Sub(IReadOnlyList<string> list, int count) {
            for (int i = 0; i < count; i++) yield return list[i];
        }
        private static IEnumerable<string> Sub(IReadOnlyList<string> list, int start, int count) {
            for (int i = start; i < start + count; i++) yield return list[i];
        }

        private List<string> ParseKeyPath(out bool dotted) {
            var parts = new List<string> { ParseKey() };
            SkipWs();
            while (Cur == '.') {
                _pos++;
                SkipWs();
                parts.Add(ParseKey());
                SkipWs();
            }
            dotted = parts.Count > 1;
            return parts;
        }

        private string ParseKey() {
            char c = Cur;
            if (c == '"') return ParseBasicString();
            if (c == '\'') throw Fail("리터럴 문자열 키 '...'는 지원하지 않습니다.");
            int start = _pos;
            while (!AtEnd && (char.IsLetterOrDigit(Cur) && Cur < 128 || Cur == '_' || Cur == '-')) _pos++;
            if (_pos == start) throw Fail($"키가 필요한 위치에 '{Printable(c)}'이(가) 있습니다.");
            return _src.Substring(start, _pos - start);
        }

        private TomlValue ParseValue() {
            int line = _line, col = Col;
            char c = Cur;
            switch (c) {
                case '"':
                    if (Peek(1) == '"' && Peek(2) == '"') throw Fail("여러 줄 문자열 \"\"\"...\"\"\"은 지원하지 않습니다.");
                    return TomlValue.Str(ParseBasicString(), line, col);
                case '\'':
                    throw Fail("리터럴 문자열 '...'은 지원하지 않습니다. 큰따옴표를 사용하세요.");
                case '{':
                    throw Fail("인라인 테이블 {...}은 지원하지 않습니다.");
                case '[':
                    return ParseArray(line, col);
                case 't':
                case 'f':
                    if (Match("true")) return TomlValue.Bool(true, line, col);
                    if (Match("false")) return TomlValue.Bool(false, line, col);
                    break;
            }
            if (c == '+' || c == '-' || char.IsDigit(c) || c == 'i' || c == 'n') return ParseNumber(line, col);
            throw Fail($"값이 필요한 위치에 '{Printable(c)}'이(가) 있습니다.");
        }

        private TomlValue ParseArray(int line, int col) {
            _pos++; // [
            var items = new List<TomlValue>();
            while (true) {
                SkipWsCommentsNewlines();
                if (AtEnd) throw Fail("배열이 ']'로 닫히지 않았습니다.");
                if (Cur == ']') { _pos++; break; }
                var v = ParseValue();
                if (items.Count > 0 && !SameKind(items[0], v))
                    Error("배열 원소의 타입이 섞여 있습니다.", v.Line, v.Column);
                items.Add(v);
                SkipWsCommentsNewlines();
                if (Cur == ',') { _pos++; continue; }
                if (Cur == ']') { _pos++; break; }
                throw Fail("배열 원소 사이에 ','가 필요합니다.");
            }
            return TomlValue.Arr(items, line, col);
        }

        private static bool SameKind(TomlValue a, TomlValue b) =>
            a.Kind == b.Kind || (a.IsNumber && b.IsNumber);

        private TomlValue ParseNumber(int line, int col) {
            int start = _pos;
            while (!AtEnd && "+-0123456789._eExXoObBinfa:TZ".IndexOf(Cur) >= 0) _pos++;
            var raw = _src.Substring(start, _pos - start);
            if (raw.IndexOf(':') >= 0 || (raw.Length >= 8 && raw[4] == '-' && char.IsDigit(raw[0])))
                throw Fail("날짜/시간 값은 지원하지 않습니다.");
            var s = raw.Replace("_", "");
            if (s.IndexOf("inf", StringComparison.Ordinal) >= 0 || s.IndexOf("nan", StringComparison.Ordinal) >= 0)
                throw Fail("inf/nan은 지원하지 않습니다.");
            if (s.StartsWith("0x") || s.StartsWith("0o") || s.StartsWith("0b"))
                throw Fail("16/8/2진수 정수는 지원하지 않습니다.");
            bool isFloat = s.IndexOfAny(new[] { '.', 'e', 'E' }) >= 0;
            if (isFloat) {
                if (double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                    return TomlValue.Flt(d, line, col);
            } else if (long.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var l)) {
                return TomlValue.Int(l, line, col);
            }
            throw Fail($"잘못된 숫자 '{raw}'.");
        }

        private string ParseBasicString() {
            _pos++; // opening quote
            var sb = new StringBuilder();
            while (true) {
                if (AtEnd || Cur == '\n' || Cur == '\r') throw Fail("문자열이 닫히지 않았습니다.");
                char c = Cur;
                if (c == '"') { _pos++; break; }
                if (c == '\\') {
                    char e = Peek(1);
                    _pos += 2;
                    switch (e) {
                        case '"': sb.Append('"'); break;
                        case '\\': sb.Append('\\'); break;
                        case 'n': sb.Append('\n'); break;
                        case 't': sb.Append('\t'); break;
                        case 'u':
                            if (_pos + 4 > _src.Length || !int.TryParse(_src.Substring(_pos, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int cp))
                                throw Fail("잘못된 \\uXXXX 이스케이프.");
                            sb.Append((char)cp);
                            _pos += 4;
                            break;
                        default:
                            throw Fail($"지원하지 않는 이스케이프 '\\{Printable(e)}'.");
                    }
                    continue;
                }
                sb.Append(c);
                _pos++;
            }
            return sb.ToString();
        }

        private bool Match(string word) {
            if (string.CompareOrdinal(_src, _pos, word, 0, word.Length) != 0) return false;
            char after = Peek(word.Length);
            if (char.IsLetterOrDigit(after) || after == '_') return false;
            _pos += word.Length;
            return true;
        }

        private void ExpectLineEnd() {
            SkipWs();
            if (AtEnd) return;
            if (Cur == '#') { SkipToEol(); return; }
            if (Cur == '\r' || Cur == '\n') return;
            throw Fail($"줄 끝이 필요한 위치에 '{Printable(Cur)}'이(가) 있습니다.");
        }

        private void SkipWs() {
            while (!AtEnd && (Cur == ' ' || Cur == '\t')) _pos++;
        }

        private void SkipWsCommentsNewlines() {
            while (!AtEnd) {
                if (Cur == ' ' || Cur == '\t') _pos++;
                else if (Cur == '#') SkipToEol();
                else if (Cur == '\r' || Cur == '\n') NewLine();
                else break;
            }
        }

        private void SkipToEol() {
            while (!AtEnd && Cur != '\n' && Cur != '\r') _pos++;
        }

        private void NewLine() {
            if (Cur == '\r' && Peek(1) == '\n') _pos++;
            _pos++;
            _line++;
            _lineStart = _pos;
        }

        private static string Printable(char c) => c == '\0' ? "EOF" : c == '\n' || c == '\r' ? "줄바꿈" : c.ToString();
    }
}
