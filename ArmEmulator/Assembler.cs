using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text.RegularExpressions;

namespace ArmEmulator
{
    public class Assembler
    {
        private readonly Dictionary<string, uint> _labels = new(StringComparer.OrdinalIgnoreCase);

        public uint[] Assemble(string sourceCode)
        {
            _labels.Clear();
            var lines = sourceCode.Split(new[] { "\r\n", "\r", "\n" }, StringSplitOptions.None);
            var cleanLines = new List<(int LineNum, string Code)>();

            // 1-Й ПРОХОД: очистка от комментариев и сбор адресов меток (включая секции .data и .word)
            uint currentAddress = 0;
            for (int i = 0; i < lines.Length; i++)
            {
                string line = StripComments(lines[i]).Trim();
                if (string.IsNullOrEmpty(line)) continue;

                int colonIndex = line.IndexOf(':');
                if (colonIndex != -1)
                {
                    string labelName = line.Substring(0, colonIndex).Trim();
                    if (_labels.ContainsKey(labelName))
                        throw new Exception($"Строка {i + 1}: дублирование метки '{labelName}'");

                    _labels[labelName] = currentAddress;
                    line = line.Substring(colonIndex + 1).Trim();
                }

                if (string.IsNullOrEmpty(line)) continue;

                // Директивы секций (.text / .data) не занимают места в памяти
                if (line.Equals(".text", StringComparison.OrdinalIgnoreCase) ||
                    line.Equals(".data", StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                cleanLines.Add((i + 1, line));

                // Директива .word выделяет по 4 байта на каждое перечисленное число
                if (line.StartsWith(".word", StringComparison.OrdinalIgnoreCase))
                {
                    string valuesPart = line.Substring(5).Trim();
                    var items = valuesPart.Split(',', StringSplitOptions.RemoveEmptyEntries);
                    if (items.Length == 0)
                        throw new Exception($"Строка {i + 1}: директива .word требует хотя бы одно значение");

                    currentAddress += (uint)(items.Length * 4);
                }
                else
                {
                    currentAddress += 4;
                }
            }

            // 2-Й ПРОХОД: генерация машинного кода и данных
            var machineWords = new List<uint>();
            foreach (var (lineNum, code) in cleanLines)
            {
                try
                {
                    if (code.StartsWith(".word", StringComparison.OrdinalIgnoreCase))
                    {
                        string valuesPart = code.Substring(5).Trim();
                        var items = valuesPart.Split(',', StringSplitOptions.RemoveEmptyEntries);
                        foreach (var item in items)
                        {
                            machineWords.Add(ParseWordData(item.Trim()));
                        }
                    }
                    else
                    {
                        machineWords.Add(ParseInstruction(code));
                    }
                }
                catch (Exception ex)
                {
                    throw new Exception($"Ошибка компиляции в строке {lineNum} ('{code}'): {ex.Message}");
                }
            }

            return machineWords.ToArray();
        }

        private uint ParseWordData(string token)
        {
            if (_labels.TryGetValue(token, out uint labelAddr))
                return labelAddr;

            if (token.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                return uint.Parse(token.Substring(2), NumberStyles.HexNumber);

            if (token.StartsWith("-"))
                return unchecked((uint)int.Parse(token));

            return uint.Parse(token);
        }

        private uint ParseInstruction(string line)
        {
            int firstSpace = line.IndexOfAny(new[] { ' ', '\t' });
            string mnemonic = firstSpace == -1 ? line : line.Substring(0, firstSpace);
            string operandsPart = firstSpace == -1 ? "" : line.Substring(firstSpace + 1).Trim();

            var (op, cond) = ParseMnemonic(mnemonic);
            var inst = new DecodedInstruction { Op = op, Cond = cond };
            var args = SplitOperands(operandsPart);

            switch (op)
            {
                case Opcode.NOP:
                case Opcode.HLT:
                    break;

                case Opcode.B:
                case Opcode.BL:
                    if (args.Length != 1) throw new Exception("Ожидалась метка или адрес");
                    string target = args[0].Trim();
                    inst.Target21 = _labels.TryGetValue(target, out uint addr)
                        ? addr
                        : (uint)ParseImmediate(target);
                    break;

                case Opcode.BX:
                    if (args.Length != 1) throw new Exception("Ожидался регистр");
                    inst.Rn = ParseRegister(args[0]);
                    break;

                case Opcode.MOV:
                    if (args.Length != 2) throw new Exception("Формат: MOV Rd, Op2");
                    inst.Rd = ParseRegister(args[0]);
                    ParseOp2(args[1], ref inst);
                    break;

                case Opcode.CMP:
                    if (args.Length != 2) throw new Exception("Формат: CMP Rn, Op2");
                    inst.Rn = ParseRegister(args[0]);
                    ParseOp2(args[1], ref inst);
                    break;

                case Opcode.ADD:
                case Opcode.SUB:
                case Opcode.MUL:
                case Opcode.AND:
                case Opcode.ORR:
                case Opcode.EOR:
                case Opcode.LSL:
                case Opcode.LSR:
                    if (args.Length != 3) throw new Exception($"Формат: {op} Rd, Rn, Op2");
                    inst.Rd = ParseRegister(args[0]);
                    inst.Rn = ParseRegister(args[1]);
                    ParseOp2(args[2], ref inst);
                    break;

                case Opcode.LDR:
                case Opcode.STR:
                case Opcode.LDRB:
                case Opcode.STRB:
                    if (args.Length != 2) throw new Exception($"Формат: {op} Rd, [Rn, #offset]");
                    inst.Rd = ParseRegister(args[0]);
                    ParseMemoryOperand(args[1], ref inst);
                    break;
            }

            return inst.Encode();
        }

        private (Opcode, Condition) ParseMnemonic(string raw)
        {
            raw = raw.ToUpperInvariant();
            Condition cond = Condition.AL;

            if (raw.Length > 2 && raw != "HLT" && raw != "SUB")
            {
                string suffix = raw.Substring(raw.Length - 2);
                if (Enum.TryParse<Condition>(suffix, out var parsedCond) && parsedCond != Condition.AL)
                {
                    cond = parsedCond;
                    raw = raw.Substring(0, raw.Length - 2);
                }
            }

            if (!Enum.TryParse<Opcode>(raw, out var op))
                throw new Exception($"Неизвестная инструкция '{raw}'");

            return (op, cond);
        }

        private void ParseOp2(string token, ref DecodedInstruction inst)
        {
            token = token.Trim();
            if (token.StartsWith("#"))
            {
                inst.IsImmediate = true;
                string rawVal = token.Substring(1).Trim();
                // Поддержка загрузки адреса метки данных: MOV R2, #ARRAY
                inst.Imm13 = _labels.TryGetValue(rawVal, out uint labelAddr)
                    ? (int)labelAddr
                    : ParseImmediate(token);
            }
            else
            {
                inst.IsImmediate = false;
                inst.Rm = ParseRegister(token);
            }
        }

        private void ParseMemoryOperand(string token, ref DecodedInstruction inst)
        {
            token = token.Trim();
            if (!token.StartsWith("[") || !token.EndsWith("]"))
                throw new Exception("Адрес памяти должен быть в квадратных скобках, например [R1, #4]");

            string inner = token.Substring(1, token.Length - 2);
            var parts = inner.Split(',');

            inst.Rn = ParseRegister(parts[0]);
            inst.IsImmediate = true;
            inst.Imm13 = parts.Length > 1 ? ParseImmediate(parts[1]) : 0;
        }

        private int ParseRegister(string reg)
        {
            reg = reg.Trim().ToUpperInvariant();
            return reg switch
            {
                "SP" => 13,
                "LR" => 14,
                "PC" => 15,
                _ when reg.StartsWith("R") && int.TryParse(reg.Substring(1), out int n) && n >= 0 && n <= 15 => n,
                _ => throw new Exception($"Некорректный регистр '{reg}'")
            };
        }

        private int ParseImmediate(string imm)
        {
            imm = imm.Trim().TrimStart('#');
            int val = imm.StartsWith("0x", StringComparison.OrdinalIgnoreCase)
                ? int.Parse(imm.Substring(2), NumberStyles.HexNumber)
                : int.Parse(imm);

            if (val < -4096 || val > 4095)
                throw new Exception($"Константа {val} выходит за пределы 13 бит (-4096..4095)");

            return val;
        }

        private static string StripComments(string line)
        {
            int idx1 = line.IndexOf(';');
            int idx2 = line.IndexOf("//");
            int idx = (idx1 != -1 && idx2 != -1) ? Math.Min(idx1, idx2) : Math.Max(idx1, idx2);
            return idx == -1 ? line : line.Substring(0, idx);
        }

        private static string[] SplitOperands(string operands)
        {
            if (string.IsNullOrWhiteSpace(operands)) return Array.Empty<string>();

            var result = new List<string>();
            int bracketDepth = 0;
            int start = 0;

            for (int i = 0; i < operands.Length; i++)
            {
                if (operands[i] == '[') bracketDepth++;
                else if (operands[i] == ']') bracketDepth--;
                else if (operands[i] == ',' && bracketDepth == 0)
                {
                    result.Add(operands.Substring(start, i - start).Trim());
                    start = i + 1;
                }
            }

            result.Add(operands.Substring(start).Trim());
            return result.ToArray();
        }
    }
}