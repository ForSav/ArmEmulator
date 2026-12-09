using System;
using System.Collections.Generic;

namespace ArmEmulator
{
    public enum Condition : uint
    {
        AL = 0b0000, // Всегда (без суффикса)
        EQ = 0b0001, // Равно (Z == 1)
        NE = 0b0010, // Не равно (Z == 0)
        GT = 0b0011, // Больше (Z == 0 && N == V)
        LT = 0b0100  // Меньше (N != V)
    }

    public enum Opcode : uint
    {
        NOP = 0x00,
        HLT = 0x01,
        MOV = 0x02,
        ADD = 0x03,
        SUB = 0x04,
        MUL = 0x05,
        AND = 0x06,
        ORR = 0x07,
        EOR = 0x08,
        LSL = 0x09,
        LSR = 0x0A,
        CMP = 0x0B,
        LDR = 0x0C,
        STR = 0x0D,
        LDRB = 0x0E,
        STRB = 0x0F,
        B = 0x10,
        BL = 0x11,
        BX = 0x12
    }

    public struct DecodedInstruction
    {
        public Condition Cond;
        public Opcode Op;
        public bool IsImmediate;
        public int Rd;
        public int Rn;
        public int Rm;
        public int Imm13;   // Знаковое 13-битное число (-4096..4095)
        public uint Target21; // 21-битный адрес для B и BL

        // Упаковка полей в 32-битное машинное слово
        public uint Encode()
        {
            uint word = ((uint)Cond & 0xF) << 28;
            word |= ((uint)Op & 0x3F) << 22;

            if (Op == Opcode.B || Op == Opcode.BL)
            {
                word |= (Target21 & 0x1FFFFF); // Младшие 21 бит под адрес перехода
                return word;
            }

            if (IsImmediate) word |= (1u << 21);
            word |= ((uint)Rd & 0xF) << 17;
            word |= ((uint)Rn & 0xF) << 13;

            if (IsImmediate)
                word |= ((uint)Imm13 & 0x1FFF);
            else
                word |= ((uint)Rm & 0xF);

            return word;
        }

        // Распаковка 32-битного слова в поля
        public static DecodedInstruction Decode(uint word)
        {
            var inst = new DecodedInstruction
            {
                Cond = (Condition)((word >> 28) & 0xF),
                Op = (Opcode)((word >> 22) & 0x3F),
                IsImmediate = ((word >> 21) & 0x1) == 1,
                Rd = (int)((word >> 17) & 0xF),
                Rn = (int)((word >> 13) & 0xF),
                Rm = (int)(word & 0xF),
                Target21 = word & 0x1FFFFF
            };

            // Знаковое расширение 13-битного числа в 32-битный int
            int rawImm = (int)(word & 0x1FFF);
            if ((rawImm & 0x1000) != 0) // Если 12-й бит (знаковый) равен 1
                rawImm |= unchecked((int)0xFFFFE000);
            inst.Imm13 = rawImm;

            return inst;
        }
    }
}
