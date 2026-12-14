using System;

namespace ArmEmulator
{
    public class ArmCpu
    {
        public uint[] Regs { get; } = new uint[16];
        public MemoryBus Bus { get; }

        // Удобные свойства для системных регистров ARM
        public uint SP { get => Regs[13]; set => Regs[13] = value; }
        public uint LR { get => Regs[14]; set => Regs[14] = value; }
        public uint PC { get => Regs[15]; set => Regs[15] = value; }

        // Флаги состояния CPSR
        public bool FlagN { get; private set; } // Negative
        public bool FlagZ { get; private set; } // Zero
        public bool FlagC { get; private set; } // Carry
        public bool FlagV { get; private set; } // Overflow

        public bool IsHalted { get; private set; }

        public ArmCpu(MemoryBus bus)
        {
            Bus = bus;
            Reset();
        }

        public void Reset()
        {
            Array.Clear(Regs, 0, Regs.Length);
            SP = 0xFF00; // Стек начинается перед областью MMIO и растёт вниз
            PC = 0x0000;
            FlagN = FlagZ = FlagC = FlagV = false;
            IsHalted = false;
        }

        // Выполнить один такт (одну инструкцию)
        public void Step()
        {
            if (IsHalted) return;

            // 1. FETCH (Выборка)
            uint rawWord = Bus.ReadWord(PC);
            PC += 4;

            // 2. DECODE (Декодирование)
            var inst = DecodedInstruction.Decode(rawWord);

            // Проверка условного выполнения ARM (Cond)
            if (!CheckCondition(inst.Cond))
                return;

            // 3. EXECUTE (Исполнение)
            uint op2 = inst.IsImmediate ? unchecked((uint)inst.Imm13) : Regs[inst.Rm];

            switch (inst.Op)
            {
                case Opcode.NOP:
                    break;

                case Opcode.HLT:
                    IsHalted = true;
                    break;

                case Opcode.MOV:
                    Regs[inst.Rd] = op2;
                    break;

                case Opcode.ADD:
                    Regs[inst.Rd] = AddWithFlags(Regs[inst.Rn], op2);
                    break;

                case Opcode.SUB:
                    Regs[inst.Rd] = SubWithFlags(Regs[inst.Rn], op2);
                    break;

                case Opcode.MUL:
                    Regs[inst.Rd] = Regs[inst.Rn] * op2;
                    UpdateNZ(Regs[inst.Rd]);
                    break;

                case Opcode.AND:
                    Regs[inst.Rd] = Regs[inst.Rn] & op2;
                    UpdateNZ(Regs[inst.Rd]);
                    break;

                case Opcode.ORR:
                    Regs[inst.Rd] = Regs[inst.Rn] | op2;
                    UpdateNZ(Regs[inst.Rd]);
                    break;

                case Opcode.EOR:
                    Regs[inst.Rd] = Regs[inst.Rn] ^ op2;
                    UpdateNZ(Regs[inst.Rd]);
                    break;

                case Opcode.LSL:
                    Regs[inst.Rd] = Regs[inst.Rn] << (int)(op2 & 0x1F);
                    UpdateNZ(Regs[inst.Rd]);
                    break;

                case Opcode.LSR:
                    Regs[inst.Rd] = Regs[inst.Rn] >> (int)(op2 & 0x1F);
                    UpdateNZ(Regs[inst.Rd]);
                    break;

                case Opcode.CMP:
                    SubWithFlags(Regs[inst.Rn], op2); // Результат отбрасываем, ставим только флаги
                    break;

                case Opcode.LDR:
                    Regs[inst.Rd] = Bus.ReadWord(unchecked(Regs[inst.Rn] + op2));
                    break;

                case Opcode.STR:
                    Bus.WriteWord(unchecked(Regs[inst.Rn] + op2), Regs[inst.Rd]);
                    break;

                case Opcode.LDRB:
                    Regs[inst.Rd] = Bus.ReadByte(unchecked(Regs[inst.Rn] + op2));
                    break;

                case Opcode.STRB:
                    Bus.WriteByte(unchecked(Regs[inst.Rn] + op2), (byte)(Regs[inst.Rd] & 0xFF));
                    break;

                case Opcode.B:
                    PC = inst.Target21;
                    break;

                case Opcode.BL:
                    LR = PC; // Запоминаем адрес возврата
                    PC = inst.Target21;
                    break;

                case Opcode.BX:
                    PC = Regs[inst.Rn];
                    break;

                default:
                    throw new InvalidOperationException($"Неизвестный код операции (Opcode): 0x{(uint)inst.Op:X2} по адресу 0x{PC - 4:X4}");

            }
        }

        private bool CheckCondition(Condition cond) => cond switch
        {
            Condition.AL => true,
            Condition.EQ => FlagZ,
            Condition.NE => !FlagZ,
            Condition.GT => !FlagZ && (FlagN == FlagV),
            Condition.LT => FlagN != FlagV,
            _ => false
        };

        private void UpdateNZ(uint result)
        {
            FlagZ = result == 0;
            FlagN = (result & 0x80000000) != 0;
        }

        private uint AddWithFlags(uint a, uint b)
        {
            ulong sum = (ulong)a + b;
            uint res = (uint)sum;
            UpdateNZ(res);
            FlagC = sum > 0xFFFFFFFF;
            FlagV = ((~(a ^ b) & (a ^ res)) & 0x80000000) != 0;
            return res;
        }

        private uint SubWithFlags(uint a, uint b)
        {
            uint res = unchecked(a - b);
            UpdateNZ(res);
            FlagC = a >= b; // В ARM при вычитании C=1, если не было заёма
            FlagV = (((a ^ b) & (a ^ res)) & 0x80000000) != 0;
            return res;
        }
    }
}
