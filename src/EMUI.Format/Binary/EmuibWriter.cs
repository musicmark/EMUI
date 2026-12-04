// SPDX-License-Identifier: LGPL-3.0-or-later
using System;
using System.Collections.Generic;
using System.Text;
using EMUI.Format.Toml;

namespace EMUI.Format.Binary {
    /// <summary>
    /// 검증된 <see cref="EmuiDocument"/>를 .emuib로 씁니다 (빌드 타임: Generator, binary_layout = true).
    /// 섹션 순서: 헤더 · 문서 레코드 · 노드 테이블 · 속성 테이블 · 조건식 · i18n · 문자열 테이블 (모두 4바이트 정렬).
    /// </summary>
    public static class EmuibWriter {
        public static byte[] Write(EmuiDocument doc) {
            if (doc == null) throw new ArgumentNullException(nameof(doc));
            if (doc.Nodes.Count >= EmuibFormat.ParentOther) throw new InvalidOperationException(".emuib: 노드가 너무 많습니다.");
            var strings = new StringTable();
            var index = new Dictionary<EmuiNode, int>();
            for (int i = 0; i < doc.Nodes.Count; i++) index[doc.Nodes[i]] = i;

            // 속성 테이블 (창 속성이 맨 앞)
            var props = new Buf();
            int windowProps = WriteProps(props, doc.Window.Values, strings, node: false);
            var nodeProps = new int[doc.Nodes.Count];
            for (int i = 0; i < doc.Nodes.Count; i++) nodeProps[i] = WriteProps(props, doc.Nodes[i].Props.Values, strings, node: true);

            // 조건식
            var expr = new Buf();
            var enable = new ushort[doc.Nodes.Count];
            var visible = new ushort[doc.Nodes.Count];
            for (int i = 0; i < doc.Nodes.Count; i++) {
                enable[i] = WriteExpr(expr, doc.Nodes[i].EnableIf, doc, strings);
                visible[i] = WriteExpr(expr, doc.Nodes[i].VisibleIf, doc, strings);
            }
            if (expr.Length > EmuibFormat.MaxExprSection) throw new InvalidOperationException(".emuib: 조건식 섹션이 64 KB를 넘습니다 (EMUI004).");

            // 문서 레코드 + 사용 목록
            var docRec = new Buf();
            docRec.U16(strings.Ref(doc.DocId)); docRec.U16(strings.Ref(doc.DefaultLang)); docRec.U16(strings.Ref(doc.I18nDir));
            docRec.U16((ushort)Math.Max(0, Math.Min(ushort.MaxValue, doc.Format)));
            docRec.U32((uint)windowProps);
            docRec.U16((ushort)doc.UsedKeys.Count); docRec.U16((ushort)doc.UsedControls.Count); docRec.U16((ushort)doc.UsedSystems.Count); docRec.U16(0);
            foreach (var k in doc.UsedKeys) docRec.U16(strings.Ref(k));
            foreach (var k in doc.UsedControls) docRec.U16(strings.Ref(k));
            foreach (var k in doc.UsedSystems) docRec.U16(strings.Ref(k));
            docRec.Align();

            // 노드 테이블 (인덱스 = IdSlot = 소스 순서)
            var nodes = new Buf();
            for (int i = 0; i < doc.Nodes.Count; i++) {
                var n = doc.Nodes[i];
                ushort parent = n.Parent != null && index.TryGetValue(n.Parent, out var p) ? (ushort)p
                    : n.ParentId == "root" ? EmuibFormat.ParentRoot
                    : n.ParentId == "template" ? EmuibFormat.ParentTemplate : EmuibFormat.ParentOther;
                nodes.U16(parent);
                nodes.U8((byte)n.Kind);
                nodes.U8((byte)(n.IsIntegerValue ? 1 : 0));
                nodes.U16(strings.Ref(n.Id));
                nodes.U16(strings.Ref(n.Type));
                nodes.U16(enable[i]); nodes.U16(visible[i]);
                nodes.U8((byte)n.ValueType); nodes.U8(0); nodes.U16(0);
                nodes.I32((int)Math.Max(int.MinValue, Math.Min(int.MaxValue, n.Order)));
                nodes.U32((uint)nodeProps[i]);
            }

            // i18n (§6.7)
            Buf? i18n = null;
            if (doc.Languages.Count > 0) {
                var keys = new List<string>();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var lang in doc.Languages)
                    if (doc.I18n.TryGetValue(lang, out var table)) foreach (var k in table.Keys) if (seen.Add(k)) keys.Add(k);
                i18n = new Buf();
                i18n.U16((ushort)keys.Count); i18n.U16(0);
                foreach (var k in keys) i18n.U16(strings.Ref(k));
                i18n.Align();
                foreach (var lang in doc.Languages) {
                    doc.I18n.TryGetValue(lang, out var table);
                    i18n.U16(strings.Ref(lang)); i18n.U16(0);
                    foreach (var k in keys) i18n.U16(table != null && table.TryGetValue(k, out var v) ? strings.Ref(v) : EmuibFormat.None);
                    i18n.Align();
                }
            }

            var str = strings.Build();

            // 배치
            int off = EmuibFormat.HeaderSize;
            int docOff = off; off += docRec.Length;
            int nodeOff = off; off += nodes.Length;
            int propOff = off; off += Align4(props.Length);
            int exprOff = expr.Length > 0 ? off : 0; off += Align4(expr.Length);
            int i18nOff = i18n != null ? off : 0; off += i18n?.Length ?? 0;
            int strOff = off; off += str.Length;

            var h = new Buf();
            h.U8(0x45); h.U8(0x4D); h.U8(0x55); h.U8(0x49);
            h.U16(EmuibFormat.Version);
            h.U16((ushort)((i18n != null ? EmuibFormat.FlagI18n : 0) | (expr.Length > 0 ? EmuibFormat.FlagExpr : 0)));
            h.U16((ushort)doc.Nodes.Count);
            h.U16((ushort)doc.Languages.Count);
            h.U32((uint)off);
            h.U32((uint)docOff); h.U32((uint)nodeOff); h.U32((uint)propOff); h.U32((uint)strOff);
            h.U32((uint)i18nOff); h.U32(0); h.U32((uint)exprOff); h.U32((uint)expr.Length);

            var result = new byte[off];
            int at = 0;
            foreach (var part in new[] { h.ToArray(), docRec.ToArray(), nodes.ToArray(), Pad(props), Pad(expr), i18n?.ToArray() ?? new byte[0], str }) {
                Buffer.BlockCopy(part, 0, result, at, part.Length);
                at += part.Length;
            }
            return result;
        }

        private static int Align4(int n) => (n + 3) & ~3;
        private static byte[] Pad(Buf b) { b.Align(); return b.ToArray(); }

        // 노드의 type·parent는 노드 레코드(TypeRef·ParentIndex)에 있으므로 속성으로는 쓰지 않습니다 (읽을 때 되살림).
        private static int WriteProps(Buf b, IEnumerable<TomlEntry> entries, StringTable strings, bool node) {
            b.Align();
            int start = b.Length;
            var list = new List<TomlEntry>();
            foreach (var e in entries) {
                if (e.Key == "enable_if" || e.Key == "visible_if") continue; // 조건식은 바이트코드로
                if (node && (e.Key == "type" || e.Key == "parent") && e.Value.Kind == TomlKind.String && !e.Dotted) continue;
                list.Add(e);
            }
            b.U16((ushort)list.Count); b.U16(0);
            foreach (var e in list) {
                b.U16(strings.Ref(e.Key));
                WriteValue(b, e.Value, strings, e.Dotted);
            }
            return start;
        }

        private static void WriteValue(Buf b, TomlValue v, StringTable strings, bool dotted = false) {
            byte flag = dotted ? EmuibFormat.ValDotted : (byte)0;
            switch (v.Kind) {
                case TomlKind.String: b.U8((byte)(EmuibFormat.ValString | flag)); b.U16(strings.Ref(v.String)); break;
                case TomlKind.Integer:
                    // 작은 정수(크기·범위·순서 대부분)는 2바이트로
                    if (v.Integer >= short.MinValue && v.Integer <= short.MaxValue) { b.U8((byte)(EmuibFormat.ValInt16 | flag)); b.U16(unchecked((ushort)(short)v.Integer)); }
                    else { b.U8((byte)(EmuibFormat.ValInteger | flag)); b.I64(v.Integer); }
                    break;
                case TomlKind.Float: b.U8((byte)(EmuibFormat.ValFloat | flag)); b.I64(BitConverter.DoubleToInt64Bits(v.Float)); break;
                case TomlKind.Boolean: b.U8((byte)(EmuibFormat.ValBool | flag)); b.U8((byte)(v.Boolean ? 1 : 0)); break;
                default:
                    b.U8((byte)(EmuibFormat.ValArray | flag)); b.U16((ushort)v.Items.Count);
                    foreach (var item in v.Items) WriteValue(b, item, strings);
                    break;
            }
        }

        private static ushort WriteExpr(Buf b, Expr? e, EmuiDocument doc, StringTable strings) {
            if (e == null) return EmuibFormat.None;
            int start = b.Length;
            Emit(b, e, doc, strings);
            b.U8(EmuibFormat.OpRet);
            if (start >= EmuibFormat.None) throw new InvalidOperationException(".emuib: 조건식 섹션이 64 KB를 넘습니다 (EMUI004).");
            return (ushort)start;
        }

        private static void Emit(Buf b, Expr e, EmuiDocument doc, StringTable strings) {
            switch (e) {
                case LiteralExpr l:
                    if (l.Type == ValueType.Bool) b.U8(l.Bool ? EmuibFormat.OpTrue : EmuibFormat.OpFalse);
                    else if (l.Type == ValueType.Number) { b.U8(EmuibFormat.OpPushNum); b.I64(BitConverter.DoubleToInt64Bits(l.Number)); }
                    else { b.U8(EmuibFormat.OpPushStr); b.U16(strings.Ref(l.String)); }
                    break;
                case IdentExpr id: {
                    var n = doc.Find(id.Name) ?? throw new InvalidOperationException($".emuib: 조건식이 없는 ID '{id.Name}'을(를) 참조합니다.");
                    b.U8(n.ValueType == ValueType.Number ? EmuibFormat.OpLoadNum : n.ValueType == ValueType.String ? EmuibFormat.OpLoadStr : EmuibFormat.OpLoadBool);
                    b.U16((ushort)n.IdSlot);
                    break;
                }
                case NotExpr not: Emit(b, not.Operand, doc, strings); b.U8(EmuibFormat.OpNot); break;
                case BinaryExpr bin:
                    Emit(b, bin.Left, doc, strings); Emit(b, bin.Right, doc, strings);
                    b.U8(bin.Op switch {
                        ExprOp.Eq => EmuibFormat.OpEq, ExprOp.Neq => EmuibFormat.OpNeq, ExprOp.Lt => EmuibFormat.OpLt, ExprOp.Lte => EmuibFormat.OpLte,
                        ExprOp.Gt => EmuibFormat.OpGt, ExprOp.Gte => EmuibFormat.OpGte, ExprOp.And => EmuibFormat.OpAnd, _ => EmuibFormat.OpOr,
                    });
                    break;
                default: throw new InvalidOperationException(".emuib: 알 수 없는 조건식 노드.");
            }
        }

        /// <summary>중복 제거 문자열 테이블 (§6.6): StringCount, Offset[], 풀(LEB128 길이 + UTF-8).</summary>
        private sealed class StringTable {
            private readonly Dictionary<string, ushort> _index = new Dictionary<string, ushort>(StringComparer.Ordinal);
            private readonly List<string> _list = new List<string>();

            public ushort Ref(string? s) {
                if (s == null) return EmuibFormat.None;
                if (_index.TryGetValue(s, out var i)) return i;
                if (_list.Count >= EmuibFormat.ParentOther) throw new InvalidOperationException(".emuib: 문자열이 너무 많습니다.");
                i = (ushort)_list.Count;
                _list.Add(s); _index[s] = i;
                return i;
            }

            public byte[] Build() {
                var pool = new Buf();
                var offsets = new List<uint>();
                foreach (var s in _list) {
                    offsets.Add((uint)pool.Length);
                    var bytes = Encoding.UTF8.GetBytes(s);
                    uint len = (uint)bytes.Length;
                    do { byte x = (byte)(len & 0x7F); len >>= 7; pool.U8(len != 0 ? (byte)(x | 0x80) : x); } while (len != 0);
                    pool.Bytes(bytes);
                }
                var b = new Buf();
                b.U32((uint)_list.Count);
                foreach (var o in offsets) b.U32(o);
                b.Bytes(pool.ToArray());
                b.Align();
                return b.ToArray();
            }
        }

        private sealed class Buf {
            private readonly List<byte> _b = new List<byte>();
            public int Length => _b.Count;
            public void U8(byte v) => _b.Add(v);
            public void U16(ushort v) { _b.Add((byte)v); _b.Add((byte)(v >> 8)); }
            public void U32(uint v) { for (int i = 0; i < 4; i++) _b.Add((byte)(v >> (8 * i))); }
            public void I32(int v) => U32(unchecked((uint)v));
            public void I64(long v) { for (int i = 0; i < 8; i++) _b.Add((byte)(v >> (8 * i))); }
            public void Bytes(byte[] v) => _b.AddRange(v);
            public void Align() { while ((_b.Count & 3) != 0) _b.Add(0); }
            public byte[] ToArray() => _b.ToArray();
        }
    }
}
