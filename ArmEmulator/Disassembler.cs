using System;
using System.Text;

namespace ArmEmulator
{
    public class Disassembler
    {
        public string DisassembleInstruction(uint word)
        {
            var inst = DecodedInstruction.Decode(word);
            string condStr = inst.Cond == Condition.AL ? "" : inst.Cond.ToString();
            string opStr = $"{inst.Op}{condStr}";

            string op2Str = inst.IsImmediate
                ? $"#{inst.Imm13}"
                : FormatReg(inst.Rm);

            return inst.Op switch
            {
                Opcode.NOP or Opcode.HLT => opStr,
                Opcode.B or Opcode.BL => $"{opStr} 0x{inst.Target21:X4}",
                Opcode.BX => $"{opStr} {FormatReg(inst.Rn)}",
                Opcode.MOV => $"{opStr} {FormatReg(inst.Rd)}, {op2Str}",
                Opcode.CMP => $"{opStr} {FormatReg(inst.Rn)}, {op2Str}",
                Opcode.ADD or Opcode.SUB or Opcode.MUL or
                Opcode.AND or Opcode.ORR or Opcode.EOR or
                Opcode.LSL or Opcode.LSR => $"{opStr} {FormatReg(inst.Rd)}, {FormatReg(inst.Rn)}, {op2Str}",
                Opcode.LDR or Opcode.STR or
                Opcode.LDRB or Opcode.STRB => inst.Imm13 == 0
                    ? $"{opStr} {FormatReg(inst.Rd)}, [{FormatReg(inst.Rn)}]"
                    : $"{opStr} {FormatReg(inst.Rd)}, [{FormatReg(inst.Rn)}, #{inst.Imm13}]",
                _ => $"UNKNOWN (0x{word:X8})"
            };
        }

        public string DisassembleProgram(uint[] machineCode, uint startAddress = 0)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < machineCode.Length; i++)
            {
                uint addr = startAddress + (uint)(i * 4);
                uint word = machineCode[i];
                sb.AppendLine($"0x{addr:X4}:  {word:X8}    {DisassembleInstruction(word)}");
            }
            return sb.ToString();
        }

        private static string FormatReg(int reg) => reg switch
        {
            13 => "SP",
            14 => "LR",
            15 => "PC",
            _ => $"R{reg}"
        };
    }
}
