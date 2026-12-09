using System;
using System.IO;
using System.Text;

namespace ArmEmulator
{
    public interface IPeripheralDevice
    {
        byte ReadByte(uint offset);
        void WriteByte(uint offset, byte value);
    }

    // УСТРОЙСТВО 1: Принтер (адреса 0xFF00 - 0xFF03)
    // Offset 0 (0xFF00): запись символа на печать
    // Offset 1 (0xFF01): статус (1 = готов)
    public class PrinterDevice : IPeripheralDevice
    {
        private readonly StringBuilder _paperBuffer = new();
        public string OutputText => _paperBuffer.ToString();

        public byte ReadByte(uint offset)
        {
            return offset switch
            {
                1 => 1, // Принтер всегда готов к печати
                _ => 0
            };
        }

        public void WriteByte(uint offset, byte value)
        {
            if (offset == 0)
            {
                char ch = (char)value;
                _paperBuffer.Append(ch);
                Console.ForegroundColor = ConsoleColor.Green;
                Console.Write(ch); // Сразу печатаем символ в консоль в реальном времени
                Console.ResetColor();
            }
        }

        public void SavePaperToFile(string filePath)
        {
            File.WriteAllText(filePath, _paperBuffer.ToString(), Encoding.ASCII);
        }
    }

    // УСТРОЙСТВО 2: Магнитная / перфолента (адреса 0xFF10 - 0xFF13)
    // Offset 0 (0xFF10): чтение 1 байта с ленты (сдвиг головки вперёд)
    // Offset 1 (0xFF11): запись 1 байта на ленту
    // Offset 2 (0xFF12): статус (1 = есть данные, 0 = конец ленты EOF)
    // Offset 3 (0xFF13): управление (запись 1 = перемотать в начало)
    public class TapeDevice : IPeripheralDevice
    {
        private MemoryStream _tapeStream;

        public TapeDevice(string initialContent = "")
        {
            byte[] data = Encoding.ASCII.GetBytes(initialContent);
            _tapeStream = new MemoryStream();
            _tapeStream.Write(data, 0, data.Length);
            _tapeStream.Position = 0; // Головка в начале ленты
        }

        public void LoadFromFile(string filePath)
        {
            byte[] data = File.ReadAllBytes(filePath);
            _tapeStream = new MemoryStream();
            _tapeStream.Write(data, 0, data.Length);
            _tapeStream.Position = 0;
        }

        public void SaveToFile(string filePath)
        {
            File.WriteAllBytes(filePath, _tapeStream.ToArray());
        }

        public byte ReadByte(uint offset)
        {
            switch (offset)
            {
                case 0: // Чтение байта с текущей позиции
                    int b = _tapeStream.ReadByte();
                    return b == -1 ? (byte)0 : (byte)b;

                case 2: // Статус: 1 — не конец ленты, 0 — EOF
                    return _tapeStream.Position < _tapeStream.Length ? (byte)1 : (byte)0;

                default:
                    return 0;
            }
        }

        public void WriteByte(uint offset, byte value)
        {
            switch (offset)
            {
                case 1: // Запись байта на ленту
                    _tapeStream.WriteByte(value);
                    break;

                case 3: // Перемотка ленты в начало
                    if (value == 1)
                        _tapeStream.Position = 0;
                    break;
            }
        }

        public string DumpTape() => Encoding.ASCII.GetString(_tapeStream.ToArray());
    }
}
