// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Text;
using EMUI.Format.Toml;

namespace EMUI.Format.Binary {
    /// <summary>
    /// .emuib를 <see cref="EmuiDocument"/>로 되살립니다. TOML 해석기·검증기(EmuiLoader)를 거치지 않으므로
    /// source-embedded 모드가 binary_layout = true면 그 코드를 DLL에서 뺄 수 있습니다.
    /// 빌드 타임에 이미 검증된 문서만 들어 있다고 가정하고, 구조 손상(경계·매직·버전)만 검사합니다.
    /// </summary>
    public static class EmuibReader {
        /// <exception cref="FormatException">손상되었거나 지원하지 않는 파일.</exception>
        public static EmuiDocument Read(byte[] data, string? path = null) {
            if (!EmuibFormat.IsEmuib(data)) throw new FormatException(".emuib: 매직이 맞지 않습니다.");
            var r = new Reader(data);
            if (r.U16(4) != EmuibFormat.Version) throw new FormatException($".emuib: 지원하지 않는 버전 {r.U16(4)}.");
            int nodeCount = r.U16(8);
            if (r.U32(12) != data.Length) throw new FormatException(".emuib: FileSize가 실제 크기와 다릅니다.");
            int docOff = r.Off(16), nodeOff = r.Off(20), propOff = r.Off(24), strOff = r.Off(28), i18nOff = r.Off(32), exprOff = r.Off(40);
            int exprSize = (int)r.U32(44);

            var strings = ReadStrings(r, strOff);
            string? S(ushort i) => i == EmuibFormat.None ? null : i < strings.Length ? strings[i] : throw new FormatException(".emuib: 문자열 인덱스가 범위를 벗어났습니다.");
            string Req(ushort i) => S(i) ?? "";

            var doc = new EmuiDocument(path);
            doc.DocId = Req(r.U16(docOff));
            doc.DefaultLang = S(r.U16(docOff + 2)) ?? "en";
            doc.I18nDir = S(r.U16(docOff + 4));
            doc.Format = r.U16(docOff + 6);
            foreach (var e in ReadProps(r, propOff + (int)r.U32(docOff + 8), S)) doc.Window[e.Key] = e;
            int usedKeys = r.U16(docOff + 12), usedControls = r.U16(docOff + 14), usedSystems = r.U16(docOff + 16);
            int at = docOff + 20;
            for (int i = 0; i < usedKeys; i++, at += 2) doc.UsedKeys.Add(Req(r.U16(at)));
            for (int i = 0; i < usedControls; i++, at += 2) doc.UsedControls.Add(Req(r.U16(at)));
            for (int i = 0; i < usedSystems; i++, at += 2) doc.UsedSystems.Add(Req(r.U16(at)));

            // 노드
            var parents = new ushort[nodeCount];
            var exprs = new (ushort enable, ushort visible)[nodeCount];
            for (int i = 0; i < nodeCount; i++) {
                int o = nodeOff + i * EmuibFormat.NodeRecordSize;
                parents[i] = r.U16(o);
                var kind = (NodeKind)r.U8(o + 2);
                var n = new EmuiNode(kind, Req(r.U16(o + 4)), 0, i) {
                    IsIntegerValue = (r.U8(o + 3) & 1) != 0,
                    Type = Req(r.U16(o + 6)),
                    ValueType = (ValueType)r.U8(o + 12),
                    Order = r.I32(o + 16),
                };
                exprs[i] = (r.U16(o + 8), r.U16(o + 10));
                n.Spec = Schema.FindType(kind, n.Type);
                n.Props["type"] = new TomlEntry("type", false, TomlValue.Str(n.Type, 0, 0), 0, 0);
                foreach (var e in ReadProps(r, propOff + (int)r.U32(o + 20), S)) n.Props[e.Key] = e;
                doc.Nodes.Add(n);
            }
            for (int i = 0; i < nodeCount; i++) {
                var n = doc.Nodes[i];
                ushort p = parents[i];
                n.ParentId = p < nodeCount ? doc.Nodes[p].Id : p == EmuibFormat.ParentRoot ? "root" : p == EmuibFormat.ParentTemplate ? "template" : null;
                if (n.ParentId != null && !n.Props.ContainsKey("parent")) n.Props["parent"] = new TomlEntry("parent", false, TomlValue.Str(n.ParentId, 0, 0), 0, 0);
                if (p < nodeCount) { n.Parent = doc.Nodes[p]; n.Parent.Children.Add(n); }
                else if (p == EmuibFormat.ParentRoot) doc.Roots.Add(n);
                else if (p == EmuibFormat.ParentTemplate) doc.Templates.Add(n);
                if (exprOff != 0) {
                    n.EnableIf = ReadExpr(r, exprOff, exprSize, exprs[i].enable, doc, S);
                    n.VisibleIf = ReadExpr(r, exprOff, exprSize, exprs[i].visible, doc, S);
                }
            }
            Sort(doc.Roots);
            foreach (var n in doc.Nodes) Sort(n.Children);

            // i18n
            if (i18nOff != 0) {
                int keyCount = r.U16(i18nOff);
                var keys = new string[keyCount];
                at = i18nOff + 4;
                for (int i = 0; i < keyCount; i++, at += 2) keys[i] = Req(r.U16(at));
                at = Align4(at);
                int langs = r.U16(10);
                for (int l = 0; l < langs; l++) {
                    var lang = Req(r.U16(at));
                    at += 4;
                    var table = new Dictionary<string, string>(StringComparer.Ordinal);
                    for (int k = 0; k < keyCount; k++, at += 2) { var v = S(r.U16(at)); if (v != null) table[keys[k]] = v; }
                    at = Align4(at);
                    doc.Languages.Add(lang);
                    doc.I18n[lang] = table;
                }
            }
            return doc;
        }

        private static int Align4(int n) => (n + 3) & ~3;

        private static void Sort(List<EmuiNode> list) {
            if (list.Count < 2) return;
            var copy = list.ToArray();
            Array.Sort(copy, (a, b) => a.Order != b.Order ? a.Order.CompareTo(b.Order) : a.SourceIndex.CompareTo(b.SourceIndex));
            list.Clear();
            list.AddRange(copy);
        }

        private static string[] ReadStrings(Reader r, int off) {
            int count = (int)r.U32(off);
            if (count < 0 || count > 0xFFFF) throw new FormatException(".emuib: 문자열 수가 잘못되었습니다.");
            int pool = off + 4 + count * 4;
            var result = new string[count];
            for (int i = 0; i < count; i++) {
                int at = pool + (int)r.U32(off + 4 + i * 4);
                uint len = 0; int shift = 0; byte b;
                do { b = r.U8(at++); len |= (uint)(b & 0x7F) << shift; shift += 7; } while ((b & 0x80) != 0 && shift < 35);
                result[i] = r.Utf8(at, (int)len);
            }
            return result;
        }

        private static List<TomlEntry> ReadProps(Reader r, int off, Func<ushort, string?> s) {
            int count = r.U16(off);
            int at = off + 4;
            var list = new List<TomlEntry>(count);
            for (int i = 0; i < count; i++) {
                var key = s(r.U16(at)) ?? throw new FormatException(".emuib: 속성 키가 없습니다.");
                at += 2;
                byte tag = r.U8(at);
                var v = ReadValue(r, ref at, s);
                list.Add(new TomlEntry(key, (tag & EmuibFormat.ValDotted) != 0, v, 0, 0));
            }
            return list;
        }

        private static TomlValue ReadValue(Reader r, ref int at, Func<ushort, string?> s) {
            byte kind = (byte)(r.U8(at++) & 0x7F);
            switch (kind) {
                case EmuibFormat.ValString: { var v = TomlValue.Str(s(r.U16(at)) ?? "", 0, 0); at += 2; return v; }
                case EmuibFormat.ValInteger: { var v = TomlValue.Int(r.I64(at), 0, 0); at += 8; return v; }
                case EmuibFormat.ValInt16: { var v = TomlValue.Int(unchecked((short)r.U16(at)), 0, 0); at += 2; return v; }
                case EmuibFormat.ValFloat: { var v = TomlValue.Flt(BitConverter.Int64BitsToDouble(r.I64(at)), 0, 0); at += 8; return v; }
                case EmuibFormat.ValBool: return TomlValue.Bool(r.U8(at++) != 0, 0, 0);
                case EmuibFormat.ValArray: {
                    int n = r.U16(at); at += 2;
                    var items = new List<TomlValue>(n);
                    for (int i = 0; i < n; i++) items.Add(ReadValue(r, ref at, s));
                    return TomlValue.Arr(items, 0, 0);
                }
                default: throw new FormatException($".emuib: 알 수 없는 값 종류 {kind}.");
            }
        }

        /// <summary>스택 바이트코드를 조건식 AST로 되돌립니다 (평가는 생성 코드가 하므로 런타임은 존재 여부·참조만 씁니다).</summary>
        private static Expr? ReadExpr(Reader r, int exprOff, int size, ushort rel, EmuiDocument doc, Func<ushort, string?> s) {
            if (rel == EmuibFormat.None) return null;
            int at = exprOff + rel, end = exprOff + size;
            var stack = new Stack<Expr>();
            Expr Pop() => stack.Count > 0 ? stack.Pop() : throw new FormatException(".emuib: 조건식 스택이 비었습니다.");
            while (at < end) {
                byte op = r.U8(at++);
                switch (op) {
                    case EmuibFormat.OpLoadBool: case EmuibFormat.OpLoadNum: case EmuibFormat.OpLoadStr: {
                        int slot = r.U16(at); at += 2;
                        if (slot >= doc.Nodes.Count) throw new FormatException(".emuib: 조건식 슬롯이 범위를 벗어났습니다.");
                        stack.Push(new IdentExpr { Name = doc.Nodes[slot].Id });
                        break;
                    }
                    case EmuibFormat.OpTrue: stack.Push(new LiteralExpr { Type = ValueType.Bool, Bool = true }); break;
                    case EmuibFormat.OpFalse: stack.Push(new LiteralExpr { Type = ValueType.Bool, Bool = false }); break;
                    case EmuibFormat.OpPushNum: {
                        double d = BitConverter.Int64BitsToDouble(r.I64(at)); at += 8;
                        stack.Push(new LiteralExpr { Type = ValueType.Number, Number = d, IsInteger = Math.Floor(d) == d && !double.IsInfinity(d) });
                        break;
                    }
                    case EmuibFormat.OpPushStr: stack.Push(new LiteralExpr { Type = ValueType.String, String = s(r.U16(at)) ?? "" }); at += 2; break;
                    case EmuibFormat.OpNot: stack.Push(new NotExpr { Operand = Pop() }); break;
                    case EmuibFormat.OpRet:
                        if (stack.Count != 1) throw new FormatException(".emuib: 조건식 스택이 맞지 않습니다.");
                        return stack.Pop();
                    default: {
                        ExprOp bop;
                        switch (op) {
                            case EmuibFormat.OpEq: bop = ExprOp.Eq; break;
                            case EmuibFormat.OpNeq: bop = ExprOp.Neq; break;
                            case EmuibFormat.OpLt: bop = ExprOp.Lt; break;
                            case EmuibFormat.OpLte: bop = ExprOp.Lte; break;
                            case EmuibFormat.OpGt: bop = ExprOp.Gt; break;
                            case EmuibFormat.OpGte: bop = ExprOp.Gte; break;
                            case EmuibFormat.OpAnd: bop = ExprOp.And; break;
                            case EmuibFormat.OpOr: bop = ExprOp.Or; break;
                            default: throw new FormatException($".emuib: 알 수 없는 명령어 0x{op:X2}.");
                        }
                        var right = Pop(); var left = Pop();
                        stack.Push(new BinaryExpr { Op = bop, Left = left, Right = right });
                        break;
                    }
                }
            }
            throw new FormatException(".emuib: 조건식이 OP_RET 없이 끝났습니다.");
        }

        private readonly struct Reader {
            private readonly byte[] _d;
            public Reader(byte[] d) { _d = d; }
            private void Check(int at, int n) { if (at < 0 || at + n > _d.Length) throw new FormatException(".emuib: 범위를 벗어난 읽기."); }
            public byte U8(int at) { Check(at, 1); return _d[at]; }
            public ushort U16(int at) { Check(at, 2); return (ushort)(_d[at] | _d[at + 1] << 8); }
            public uint U32(int at) { Check(at, 4); return (uint)(_d[at] | _d[at + 1] << 8 | _d[at + 2] << 16 | _d[at + 3] << 24); }
            public int I32(int at) => unchecked((int)U32(at));
            public long I64(int at) => (long)U32(at) | (long)U32(at + 4) << 32;
            public int Off(int at) { uint v = U32(at); if (v > _d.Length) throw new FormatException(".emuib: 섹션 오프셋이 범위를 벗어났습니다."); return (int)v; }
            public string Utf8(int at, int len) { Check(at, len); return Encoding.UTF8.GetString(_d, at, len); }
        }
    }
}
