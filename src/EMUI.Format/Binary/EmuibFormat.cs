// SPDX-License-Identifier: LGPL-3.0-or-later
namespace EMUI.Format.Binary {
    /// <summary>.emuib 공용 상수 (spec/EMUI_FORMAT.md §6).</summary>
    public static class EmuibFormat {
        public const ushort Version = 1;
        public const int HeaderSize = 48;
        public const int NodeRecordSize = 24;
        public const ushort None = 0xFFFF;
        public const ushort ParentRoot = 0xFFFF, ParentTemplate = 0xFFFE, ParentOther = 0xFFFD;
        public const ushort FlagI18n = 1, FlagExpr = 2, FlagColor = 4;
        public const int MaxExprSection = 65535;

        // 조건식 바이트코드 (§6.9)
        public const byte OpLoadBool = 0x01, OpLoadNum = 0x02, OpLoadStr = 0x03, OpTrue = 0x04, OpFalse = 0x05,
            OpPushNum = 0x06, OpPushStr = 0x07, OpEq = 0x10, OpNeq = 0x11, OpLt = 0x12, OpLte = 0x13, OpGt = 0x14, OpGte = 0x15,
            OpNot = 0x18, OpAnd = 0x19, OpOr = 0x1A, OpRet = 0x1F;

        // 속성 값 종류 (§6.5). Bit7 = 점 키(dotted)
        public const byte ValString = 0, ValInteger = 1, ValFloat = 2, ValBool = 3, ValArray = 4, ValInt16 = 5, ValDotted = 0x80;

        public static bool IsEmuib(byte[]? data) =>
            data != null && data.Length >= HeaderSize && data[0] == 0x45 && data[1] == 0x4D && data[2] == 0x55 && data[3] == 0x49;
    }
}
