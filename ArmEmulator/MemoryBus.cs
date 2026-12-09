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
            address &= 0xFFFF; // Ограничиваем 64 КБ

            // Область принтера: 0xFF00 - 0xFF03
            if (address >= 0xFF00 && address <= 0xFF03)
                return Printer.ReadByte(address - 0xFF00);

            // Область ленты: 0xFF10 - 0xFF13
            if (address >= 0xFF10 && address <= 0xFF13)
                return Tape.ReadByte(address - 0xFF10);

            return _ram[address];
        }

        public void WriteByte(uint address, byte value)
        {
            address &= 0xFFFF;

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

        // Чтение 32-битного слова (Little-Endian)
        public uint ReadWord(uint address)
        {
            uint b0 = ReadByte(address);
            uint b1 = ReadByte(address + 1);
            uint b2 = ReadByte(address + 2);
            uint b3 = ReadByte(address + 3);
            return b0 | (b1 << 8) | (b2 << 16) | (b3 << 24);
        }

        // Запись 32-битного слова (Little-Endian)
        public void WriteWord(uint address, uint value)
        {
            WriteByte(address, (byte)(value & 0xFF));
            WriteByte(address + 1, (byte)((value >> 8) & 0xFF));
            WriteByte(address + 2, (byte)((value >> 16) & 0xFF));
            WriteByte(address + 3, (byte)((value >> 24) & 0xFF));
        }
    }
}
