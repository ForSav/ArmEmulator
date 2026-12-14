using System;

namespace ArmEmulator
{
    public class MemoryBus
    {
        private readonly byte[] _ram = new byte[65536]; // 64 КБ памяти
        public PrinterDevice Printer { get; }
        public TapeDevice Tape { get; }

        public MemoryBus(PrinterDevice printer, TapeDevice tape)
        {
            Printer = printer;
            Tape = tape;
        }

        public void LoadProgram(uint[] machineCode, uint startAddress = 0)
        {
            for (int i = 0; i < machineCode.Length; i++)
            {
                WriteWord(startAddress + (uint)(i * 4), machineCode[i]);
            }
        }

        public byte ReadByte(uint address)
        {
            if (address > 0xFFFF)
                throw new ArgumentOutOfRangeException(nameof(address), $"Выход за пределы памяти (64 КБ): 0x{address:X}");

            if (address >= 0xFF00 && address <= 0xFF03)
                return Printer.ReadByte(address - 0xFF00);

            if (address >= 0xFF10 && address <= 0xFF13)
                return Tape.ReadByte(address - 0xFF10);

            return _ram[address];
        }

        public void WriteByte(uint address, byte value)
        {
            if (address > 0xFFFF)
                throw new ArgumentOutOfRangeException(nameof(address), $"Выход за пределы памяти (64 КБ): 0x{address:X}");

            if (address >= 0xFF00 && address <= 0xFF03)
            {
                Printer.WriteByte(address - 0xFF00, value);
                return;
            }

            if (address >= 0xFF10 && address <= 0xFF13)
            {
                Tape.WriteByte(address - 0xFF10, value);
                return;
            }

            _ram[address] = value;
        }

        public uint ReadWord(uint address)
        {
            if (address % 4 != 0)
                throw new InvalidOperationException($"Невыравненный доступ к 32-битному слову по адресу 0x{address:X4}");

            uint b0 = ReadByte(address);
            uint b1 = ReadByte(address + 1);
            uint b2 = ReadByte(address + 2);
            uint b3 = ReadByte(address + 3);
            return b0 | (b1 << 8) | (b2 << 16) | (b3 << 24);
        }

        public void WriteWord(uint address, uint value)
        {
            if (address % 4 != 0)
                throw new InvalidOperationException($"Невыравненный доступ к 32-битному слову по адресу 0x{address:X4}");

            WriteByte(address, (byte)(value & 0xFF));
            WriteByte(address + 1, (byte)((value >> 8) & 0xFF));
            WriteByte(address + 2, (byte)((value >> 16) & 0xFF));
            WriteByte(address + 3, (byte)((value >> 24) & 0xFF));
        }
    }
}
