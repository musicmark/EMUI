// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Globalization;

namespace EMUI.Format {
    public enum ExprOp { Eq, Neq, Lt, Lte, Gt, Gte, And, Or }

    public abstract class Expr {
        /// <summary>식 문자열 안의 0부터 시작하는 위치.</summary>
        public int Offset { get; internal set; }
    }

    public sealed class LiteralExpr : Expr {
        public ValueType Type { get; internal set; }
        public bool Bool { get; internal set; }
        public double Number { get; internal set; }
        public string String { get; internal set; } = "";
        public bool IsInteger { get; internal set; }
    }

    public sealed class IdentExpr : Expr {
        public string Name { get; internal set; } = "";
    }

    public sealed class NotExpr : Expr {
        public Expr Operand { get; internal set; } = null!;
    }

    public sealed class BinaryExpr : Expr {
        public ExprOp Op { get; internal set; }
        public Expr Left { get; internal set; } = null!;
        public Expr Right { get; internal set; } = null!;
    }

    /// <summary>조건식 파서 (spec/EMUI_FORMAT.md §3). 우선순위: () &gt; ! &gt; 비교 &gt; &amp;&amp; &gt; ||.</summary>
    public sealed class ExprParser {
        private readonly string _s;
        private int _p;

        private ExprParser(string s) { _s = s; }

        public sealed class ParseError : Exception {
            public ParseError(string message, int offset) : base(message) { Offset = offset; }
            public int Offset { get; }
        }

        public static Expr Parse(string text) {
            var p = new ExprParser(text);
            p.Ws();
            if (p._p >= p._s.Length) throw new ParseError("빈 조건식입니다.", 0);
            var e = p.Or();
            p.Ws();
            if (p._p < p._s.Length) throw new ParseError($"예상하지 못한 '{p._s[p._p]}'.", p._p);
            return e;
        }

        private Expr Or() {
            var left = And();
            while (true) {
                Ws();
                int at = _p;
                if (!Eat("||")) return left;
                left = new BinaryExpr { Op = ExprOp.Or, Left = left, Right = And(), Offset = at };
            }
        }

        private Expr And() {
            var left = Cmp();
            while (true) {
                Ws();
                int at = _p;
                if (!Eat("&&")) return left;
                left = new BinaryExpr { Op = ExprOp.And, Left = left, Right = Cmp(), Offset = at };
            }
        }

        private Expr Cmp() {
            var left = Unary();
            Ws();
            int at = _p;
            ExprOp op;
            if (Eat("==")) op = ExprOp.Eq;
            else if (Eat("!=")) op = ExprOp.Neq;
            else if (Eat("<=")) op = ExprOp.Lte;
            else if (Eat(">=")) op = ExprOp.Gte;
            else if (Eat("<")) op = ExprOp.Lt;
            else if (Eat(">")) op = ExprOp.Gt;
            else return left;
            var right = Unary();
            Ws();
            if (Peek("==") || Peek("!=") || Peek("<") || Peek(">"))
                throw new ParseError("비교 연산은 연쇄할 수 없습니다. 괄호와 &&를 사용하세요.", _p);
            return new BinaryExpr { Op = op, Left = left, Right = right, Offset = at };
        }

        private Expr Unary() {
            Ws();
            int at = _p;
            if (_p < _s.Length && _s[_p] == '!' && !Peek("!=")) {
                _p++;
                return new NotExpr { Operand = Unary(), Offset = at };
            }
            return Primary();
        }

        private Expr Primary() {
            Ws();
            int at = _p;
            if (_p >= _s.Length) throw new ParseError("식이 끝났습니다. 피연산자가 필요합니다.", _p);
            char c = _s[_p];
            if (c == '(') {
                _p++;
                var e = Or();
                Ws();
                if (_p >= _s.Length || _s[_p] != ')') throw new ParseError("')'가 필요합니다.", _p);
                _p++;
                return e;
            }
            if (c == '"') {
                _p++;
                int start = _p;
                while (_p < _s.Length && _s[_p] != '"') _p++;
                if (_p >= _s.Length) throw new ParseError("문자열 리터럴이 닫히지 않았습니다.", at);
                var str = _s.Substring(start, _p - start);
                _p++;
                return new LiteralExpr { Type = ValueType.String, String = str, Offset = at };
            }
            if (char.IsDigit(c) || (c == '-' && _p + 1 < _s.Length && char.IsDigit(_s[_p + 1]))) {
                int start = _p;
                _p++;
                while (_p < _s.Length && (char.IsDigit(_s[_p]) || _s[_p] == '.')) _p++;
                var raw = _s.Substring(start, _p - start);
                if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
                    throw new ParseError($"잘못된 숫자 '{raw}'.", at);
                return new LiteralExpr { Type = ValueType.Number, Number = d, IsInteger = raw.IndexOf('.') < 0, Offset = at };
            }
            if (char.IsLetter(c) || c == '_') {
                int start = _p;
                while (_p < _s.Length && (char.IsLetterOrDigit(_s[_p]) || _s[_p] == '_')) _p++;
                var word = _s.Substring(start, _p - start);
                if (word == "true" || word == "false")
                    return new LiteralExpr { Type = ValueType.Bool, Bool = word == "true", Offset = at };
                return new IdentExpr { Name = word, Offset = at };
            }
            throw new ParseError($"예상하지 못한 '{c}'.", at);
        }

        private void Ws() { while (_p < _s.Length && char.IsWhiteSpace(_s[_p])) _p++; }
        private bool Peek(string tok) => string.CompareOrdinal(_s, _p, tok, 0, tok.Length) == 0;
        private bool Eat(string tok) {
            if (!Peek(tok)) return false;
            _p += tok.Length;
            return true;
        }
    }

    /// <summary>식에서 참조하는 위젯의 값 정보.</summary>
    public sealed class ExprSymbol {
        public ExprSymbol(ValueType type, bool integer, bool equalityOnly) { Type = type; IsInteger = integer; EqualityOnly = equalityOnly; }
        public ValueType Type { get; }
        public bool IsInteger { get; }
        public bool EqualityOnly { get; }
    }

    /// <summary>타입 검사·참조 수집·스택 깊이 계산.</summary>
    public static class ExprChecker {
        public const int MaxStackDepth = 16;

        public sealed class Result {
            public List<string> Errors { get; } = new List<string>();
            public List<int> ErrorOffsets { get; } = new List<int>();
            public bool FloatEquality { get; internal set; }
            public HashSet<string> References { get; } = new HashSet<string>(StringComparer.Ordinal);
            public int StackDepth { get; internal set; }
        }

        /// <param name="resolve">식별자 → 심볼. 없으면 null(존재하지 않음), 참조 불가면 Type=None.</param>
        public static Result Check(Expr root, Func<string, ExprSymbol?> resolve) {
            var r = new Result();
            var t = TypeOf(root, resolve, r, out _);
            if (r.Errors.Count == 0 && t != ValueType.Bool) Err(r, "조건식의 결과는 bool이어야 합니다 (단독 식별자는 bool 위젯만 허용).", root.Offset);
            r.StackDepth = Depth(root);
            if (r.StackDepth > MaxStackDepth) Err(r, $"조건식이 너무 깊습니다 (스택 깊이 {r.StackDepth} > {MaxStackDepth}).", root.Offset);
            return r;
        }

        private static void Err(Result r, string msg, int offset) { r.Errors.Add(msg); r.ErrorOffsets.Add(offset); }

        private static ValueType TypeOf(Expr e, Func<string, ExprSymbol?> resolve, Result r, out bool nonInteger) {
            nonInteger = false;
            switch (e) {
                case LiteralExpr l:
                    nonInteger = l.Type == ValueType.Number && !l.IsInteger;
                    return l.Type;
                case IdentExpr id: {
                    r.References.Add(id.Name);
                    var sym = resolve(id.Name);
                    if (sym == null) { Err(r, $"존재하지 않는 ID '{id.Name}'.", id.Offset); return ValueType.None; }
                    if (sym.Type == ValueType.None) { Err(r, $"'{id.Name}'은(는) 조건식에서 참조할 수 없는 위젯입니다.", id.Offset); return ValueType.None; }
                    nonInteger = sym.Type == ValueType.Number && !sym.IsInteger;
                    return sym.Type;
                }
                case NotExpr n: {
                    var t = TypeOf(n.Operand, resolve, r, out _);
                    if (t != ValueType.None && t != ValueType.Bool) Err(r, "'!'의 피연산자는 bool이어야 합니다.", n.Offset);
                    return ValueType.Bool;
                }
                case BinaryExpr b: {
                    var lt = TypeOf(b.Left, resolve, r, out bool lf);
                    var rt = TypeOf(b.Right, resolve, r, out bool rf);
                    if (lt == ValueType.None || rt == ValueType.None) return ValueType.Bool;
                    if (b.Op == ExprOp.And || b.Op == ExprOp.Or) {
                        if (lt != ValueType.Bool || rt != ValueType.Bool) Err(r, $"'{OpText(b.Op)}'의 피연산자는 bool이어야 합니다.", b.Offset);
                        return ValueType.Bool;
                    }
                    if (lt != rt) { Err(r, $"{Name(lt)}와(과) {Name(rt)}는 비교할 수 없습니다.", b.Offset); return ValueType.Bool; }
                    bool equality = b.Op == ExprOp.Eq || b.Op == ExprOp.Neq;
                    if (!equality) {
                        if (lt != ValueType.Number) { Err(r, $"'{OpText(b.Op)}'는 숫자에만 쓸 수 있습니다.", b.Offset); return ValueType.Bool; }
                        if (EqualityOnlyIdent(b.Left, resolve) || EqualityOnlyIdent(b.Right, resolve))
                            Err(r, "multi_dropdown 비트마스크에는 '=='/'!='만 쓸 수 있습니다.", b.Offset);
                    } else if (lt == ValueType.Number && (lf || rf)) {
                        r.FloatEquality = true;
                    }
                    return ValueType.Bool;
                }
            }
            return ValueType.None;
        }

        private static bool EqualityOnlyIdent(Expr e, Func<string, ExprSymbol?> resolve) =>
            e is IdentExpr id && resolve(id.Name)?.EqualityOnly == true;

        private static int Depth(Expr e) {
            switch (e) {
                case NotExpr n: return Depth(n.Operand);
                case BinaryExpr b: return Math.Max(Depth(b.Left), Depth(b.Right) + 1);
                default: return 1;
            }
        }

        public static string OpText(ExprOp op) {
            switch (op) {
                case ExprOp.Eq: return "==";
                case ExprOp.Neq: return "!=";
                case ExprOp.Lt: return "<";
                case ExprOp.Lte: return "<=";
                case ExprOp.Gt: return ">";
                case ExprOp.Gte: return ">=";
                case ExprOp.And: return "&&";
                default: return "||";
            }
        }

        private static string Name(ValueType t) => t == ValueType.Number ? "number" : t == ValueType.String ? "string" : t == ValueType.Bool ? "bool" : "none";
    }
}
