using System;
using System.Collections.Generic;
using System.IO;

namespace ArmEmulator
{
    public class LoadedImage
    {
        public uint LoadAddress { get; set; }
        public uint EntryPoint { get; set; }
        public uint[] Code { get; set; } = Array.Empty<uint>();
    }

    public static class ImageLoader
    {
        public const uint MagicSignature = 0x314D5241; // "ARM1" little-endian
        public const int HeaderSize = 20;
        private const uint RamLimit = 0xFF00; // до начала MMIO-периферии

        public static bool IsArm1Image(byte[] image)
            => image != null && image.Length >= 4 && ReadUInt32(image, 0) == MagicSignature;

        public static byte[] BuildImage(uint[] machineCode, uint loadAddress = 0x0000, uint entryPoint = 0x0000)
        {
            if (machineCode == null || machineCode.Length == 0)
                throw new ArgumentException("Код образа не может быть пустым.", nameof(machineCode));

            if (loadAddress % 4 != 0 || entryPoint % 4 != 0)
                throw new ArgumentException("LoadAddress и EntryPoint должны быть кратны 4.");

            uint codeSizeBytes = (uint)(machineCode.Length * 4);
            if ((ulong)loadAddress + codeSizeBytes > RamLimit)
                throw new InvalidOperationException(
                    $"Образ не помещается в RAM: load=0x{loadAddress:X4}, size={codeSizeBytes}, лимит=0x{RamLimit:X4}.");

            byte[] image = new byte[HeaderSize + codeSizeBytes];
            WriteUInt32(image, 0, MagicSignature);
            WriteUInt32(image, 4, loadAddress);
            WriteUInt32(image, 8, entryPoint);
            WriteUInt32(image, 12, codeSizeBytes);
            WriteUInt32(image, 16, ComputeChecksum(machineCode));

            for (int i = 0; i < machineCode.Length; i++)
                WriteUInt32(image, HeaderSize + i * 4, machineCode[i]);

            return image;
        }

        public static void SaveImageToFile(string path, uint[] machineCode,
            uint loadAddress = 0x0000, uint entryPoint = 0x0000)
        {
            File.WriteAllBytes(path, BuildImage(machineCode, loadAddress, entryPoint));
        }

        public static LoadedImage LoadImageFromFile(string path, MemoryBus bus)
        {
            if (!File.Exists(path))
                throw new FileNotFoundException($"Файл образа '{path}' не найден.", path);

            return LoadImageFromBytes(File.ReadAllBytes(path), bus);
        }

        public static LoadedImage LoadImageFromBytes(byte[] image, MemoryBus bus)
        {
            if (image == null || image.Length < HeaderSize)
                throw new InvalidDataException("Повреждённый образ: размер меньше заголовка ARM1 (20 байт).");

            uint magic = ReadUInt32(image, 0);
            if (magic != MagicSignature)
                throw new InvalidDataException(
                    $"Неверная сигнатура образа: ожидалось 'ARM1' (0x{MagicSignature:X8}), получено 0x{magic:X8}.");

            uint loadAddress = ReadUInt32(image, 4);
            uint entryPoint = ReadUInt32(image, 8);
            uint codeSize = ReadUInt32(image, 12);
            uint expectedChecksum = ReadUInt32(image, 16);

            if (codeSize == 0 || codeSize % 4 != 0)
                throw new InvalidDataException($"Некорректный CodeSize: {codeSize} (должен быть > 0 и кратен 4).");

            if ((ulong)HeaderSize + codeSize > (ulong)image.Length)
                throw new InvalidDataException("Повреждённый образ: секция кода обрезана.");

            if (loadAddress % 4 != 0 || entryPoint % 4 != 0)
                throw new InvalidDataException("LoadAddress и EntryPoint должны быть кратны 4.");

            if (entryPoint >= RamLimit)
                throw new InvalidDataException($"EntryPoint 0x{entryPoint:X4} вне области RAM.");

            if ((ulong)loadAddress + codeSize > RamLimit)
                throw new InvalidOperationException(
                    $"Образ не помещается в RAM: load=0x{loadAddress:X4}, size={codeSize}, лимит=0x{RamLimit:X4}.");

            int wordCount = (int)(codeSize / 4);
            uint[] code = new uint[wordCount];
            for (int i = 0; i < wordCount; i++)
                code[i] = ReadUInt32(image, HeaderSize + i * 4);

            uint actualChecksum = ComputeChecksum(code);
            if (actualChecksum != expectedChecksum)
                throw new InvalidDataException(
                    $"Контрольная сумма не совпадает: ожидалось 0x{expectedChecksum:X8}, получено 0x{actualChecksum:X8}.");

            for (int i = 0; i < wordCount; i++)
                bus.WriteWord(loadAddress + (uint)(i * 4), code[i]);

            return new LoadedImage
            {
                LoadAddress = loadAddress,
                EntryPoint = entryPoint,
                Code = code
            };
        }

        // Загрузка образа ARM1 с магнитной ленты (порты 0xFF10..0xFF13)
        public static LoadedImage LoadImageFromTape(TapeDevice tape, MemoryBus bus)
        {
            if (tape == null) throw new ArgumentNullException(nameof(tape));

            var bytes = new List<byte>();
            const int maxImageBytes = 65536;
            while (tape.ReadByte(2) == 1) // статус: 1 — не EOF
            {
                bytes.Add(tape.ReadByte(0)); // читаем байт и сдвигаем головку
                if (bytes.Count > maxImageBytes)
                    throw new InvalidDataException("Образ на ленте превышает размер адресного пространства.");
            }

            return LoadImageFromBytes(bytes.ToArray(), bus);
        }

        // Запись образа ARM1 на ленту с перемоткой в начало (для тестов/демо)
        public static void WriteImageToTape(TapeDevice tape, uint[] machineCode,
            uint loadAddress = 0x0000, uint entryPoint = 0x0000)
        {
            if (tape == null) throw new ArgumentNullException(nameof(tape));
            byte[] image = BuildImage(machineCode, loadAddress, entryPoint);
            foreach (byte b in image)
                tape.WriteByte(1, b); // порт записи
            tape.WriteByte(3, 1);     // перемотка в начало
        }

        private static uint ComputeChecksum(uint[] words)
        {
            uint sum = 0;
            for (int i = 0; i < words.Length; i++)
                sum = unchecked(sum + words[i]);
            return sum;
        }

        private static void WriteUInt32(byte[] buffer, int offset, uint value)
        {
            buffer[offset] = (byte)(value & 0xFF);
            buffer[offset + 1] = (byte)((value >> 8) & 0xFF);
            buffer[offset + 2] = (byte)((value >> 16) & 0xFF);
            buffer[offset + 3] = (byte)((value >> 24) & 0xFF);
        }

        private static uint ReadUInt32(byte[] buffer, int offset)
        {
            return (uint)(buffer[offset]
                        | (buffer[offset + 1] << 8)
                        | (buffer[offset + 2] << 16)
                        | (buffer[offset + 3] << 24));
        }
    }
}