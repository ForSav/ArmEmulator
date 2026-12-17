using System;
using System.IO;
using System.Text;

namespace ArmEmulator
{
    internal class Program
    {
        static void Main(string[] args)
        {
            Console.OutputEncoding = Encoding.UTF8;

            if (args.Length > 0)
            {
                RunNonInteractive(args);
                return;
            }

            while (true)
            {
                string asmPath = "program.armasm";
                Console.Write(
                    $"Введите путь к .armasm, .bin (ARM1) или .tap образу (Enter для '{asmPath}', 'q' для выхода): ");

                string? inputPath = Console.ReadLine()?.Trim();

                if (inputPath != null &&
                    (inputPath.Equals("q", StringComparison.OrdinalIgnoreCase) ||
                     inputPath.Equals("exit", StringComparison.OrdinalIgnoreCase)))
                {
                    break;
                }

                if (!string.IsNullOrEmpty(inputPath))
                    asmPath = inputPath;

                if (!File.Exists(asmPath) && File.Exists(Path.Combine("ArmEmulator", asmPath)))
                    asmPath = Path.Combine("ArmEmulator", asmPath);

                if (!File.Exists(asmPath))
                {
                    Console.WriteLine($"Ошибка: файл '{asmPath}' не найден!\n");
                    continue;
                }

                Console.WriteLine("\nВыберите режим работы:");
                Console.WriteLine("1 - Выполнить программу целиком");
                Console.WriteLine("2 - Пошаговая отладка (с отображением регистров)");
                Console.Write("Ваш выбор: ");
                string choice = Console.ReadLine()?.Trim() ?? "1";

                ExecutePipeline(asmPath, isStepMode: choice == "2", interactiveStep: true);

                Console.WriteLine("\nНажмите Enter, чтобы начать заново (или закройте окно)...");
                Console.ReadLine();
                Console.WriteLine(new string('=', 60) + "\n");
            }
        }

        // Неинтерактивный режим:
        //   --asm program.armasm --run | --step
        //   --pack-tape program.armasm boot.tap
        static void RunNonInteractive(string[] args)
        {
            string asmPath = "program.armasm";
            bool isStepMode = false;

            for (int i = 0; i < args.Length; i++)
            {
                if (args[i] == "--pack-tape" && i + 2 < args.Length)
                {
                    PackTape(args[i + 1], args[i + 2]);
                    return;
                }

                if (args[i] == "--asm" && i + 1 < args.Length)
                    asmPath = args[++i];
                else if (args[i] == "--step")
                    isStepMode = true;
                else if (args[i] == "--run")
                    isStepMode = false;
            }

            if (!File.Exists(asmPath))
            {
                Console.Error.WriteLine($"Ошибка: файл '{asmPath}' не найден.");
                Environment.Exit(1);
            }

            ExecutePipeline(asmPath, isStepMode, interactiveStep: false);
        }

        // Сборка .armasm в образ ARM1 и запись на виртуальную ленту (.tap)
        static void PackTape(string asmPath, string tapPath)
        {
            if (!File.Exists(asmPath))
            {
                Console.Error.WriteLine($"Ошибка: файл '{asmPath}' не найден.");
                Environment.Exit(1);
            }

            uint[] machineCode;
            try
            {
                string asmCode = File.ReadAllText(asmPath, Encoding.UTF8);
                machineCode = new Assembler().Assemble(asmCode);
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine(ex.Message);
                Environment.Exit(1);
                return;
            }

            var tape = new TapeDevice();
            ImageLoader.WriteImageToTape(tape, machineCode, loadAddress: 0x0000, entryPoint: 0x0000);
            tape.SaveToFile(tapPath);

            Console.WriteLine($"Образ ARM1 записан на ленту: '{tapPath}'.");
        }

        static void ExecutePipeline(string filePath, bool isStepMode, bool interactiveStep)
        {
            var disassembler = new Disassembler();

            var printer = new PrinterDevice();
            var tape = new TapeDevice("Hello from ARM tape! 12345\n");

            // Ищем tape.txt либо рядом с exe/рабочей папкой, либо рядом с запускаемым файлом
            string? fileDir = Path.GetDirectoryName(Path.GetFullPath(filePath));
            string localTape = fileDir != null ? Path.Combine(fileDir, "tape.txt") : "tape.txt";

            if (File.Exists("tape.txt"))
                tape.LoadFromFile("tape.txt");
            else if (File.Exists(localTape))
                tape.LoadFromFile(localTape);

            var bus = new MemoryBus(printer, tape);
            LoadedImage loaded;

            try
            {
                if (filePath.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
                {
                    byte[] bytes = File.ReadAllBytes(filePath);

                    if (ImageLoader.IsArm1Image(bytes))
                    {
                        loaded = ImageLoader.LoadImageFromBytes(bytes, bus);
                        Console.WriteLine(
                            $"Загружен образ ARM1 '{filePath}' (RAM 0x{loaded.LoadAddress:X4}, вход 0x{loaded.EntryPoint:X4}).");
                    }
                    else
                    {
                        // Совместимость со старым сырым .bin без заголовка
                        if (bytes.Length % 4 != 0)
                        {
                            Console.Error.WriteLine("Ошибка: размер сырого бинарного образа должен быть кратен 4 байтам.");
                            return;
                        }

                        uint[] raw = new uint[bytes.Length / 4];
                        Buffer.BlockCopy(bytes, 0, raw, 0, bytes.Length);
                        bus.LoadProgram(raw);

                        loaded = new LoadedImage
                        {
                            LoadAddress = 0x0000,
                            EntryPoint = 0x0000,
                            Code = raw
                        };

                        Console.WriteLine(
                            $"Загружен сырой бинарный образ '{filePath}' ({bytes.Length} байт) через fallback-загрузчик.");
                    }
                }
                else if (filePath.EndsWith(".tap", StringComparison.OrdinalIgnoreCase) ||
                         filePath.EndsWith(".img", StringComparison.OrdinalIgnoreCase))
                {
                    var bootTape = new TapeDevice();
                    bootTape.LoadFromFile(filePath);

                    loaded = ImageLoader.LoadImageFromTape(bootTape, bus);
                    Console.WriteLine(
                        $"Загружен образ ARM1 с ленты '{filePath}' (RAM 0x{loaded.LoadAddress:X4}, вход 0x{loaded.EntryPoint:X4}).");
                }
                else
                {
                    string asmCode = File.ReadAllText(filePath, Encoding.UTF8);
                    uint[] machineCode = new Assembler().Assemble(asmCode);

                    // Полный цикл: .armasm -> образ ARM1 на диск -> загрузка загрузчиком в RAM
                    string imagePath = Path.Combine(
                        fileDir ?? ".",
                        Path.GetFileNameWithoutExtension(filePath) + ".bin");

                    ImageLoader.SaveImageToFile(imagePath, machineCode, loadAddress: 0x0000, entryPoint: 0x0000);
                    loaded = ImageLoader.LoadImageFromFile(imagePath, bus);

                    Console.WriteLine(
                        $"Полный цикл: '{filePath}' -> '{imagePath}' (ARM1) -> RAM (вход 0x{loaded.EntryPoint:X4}).");
                }
            }
            catch (Exception ex)
            {
                Console.Error.WriteLine($"Ошибка загрузки образа: {ex.Message}");
                return;
            }

            Console.WriteLine("\n=== ДИЗАССЕМБЛЕРНЫЙ ЛИСТИНГ ===");
            Console.WriteLine(disassembler.DisassembleProgram(loaded.Code, loaded.LoadAddress));

            var cpu = new ArmCpu(bus) { PC = loaded.EntryPoint };

            Console.WriteLine($"Содержимое ленты: \"{tape.DumpTape().Trim()}\"");
            Console.WriteLine("\n=== ВЫВОД ПРИНТЕРА ===");

            if (isStepMode)
            {
                bool autoRun = false;

                while (!cpu.IsHalted)
                {
                    uint currentPc = cpu.PC;
                    uint rawInst = bus.ReadWord(currentPc);
                    string disasm = disassembler.DisassembleInstruction(rawInst);

                    cpu.Step();

                    if (!autoRun)
                    {
                        Console.WriteLine($"\n[PC: 0x{currentPc:X4}] Выполнили: {disasm}");
                        PrintRegisters(cpu);

                        if (interactiveStep)
                        {
                            Console.Write("Enter — след. такт | 'r' — до конца | 'q' — выход: ");
                            string cmd = Console.ReadLine()?.Trim().ToLower() ?? "";
                            if (cmd == "q") break;
                            if (cmd == "r") autoRun = true;
                        }
                    }
                }
            }
            else
            {
                int safetyCounter = 0;
                while (!cpu.IsHalted && safetyCounter < 10000)
                {
                    cpu.Step();
                    safetyCounter++;
                }
            }

            // Не затираем printer_output.txt пустым выводом (например, math_demo принтер не использует)
            if (!string.IsNullOrEmpty(printer.OutputText))
            {
                string projectDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, @"..\..\.."));
                string outputPath = Directory.Exists(projectDir)
                    ? Path.Combine(projectDir, "printer_output.txt")
                    : "printer_output.txt";

                printer.SavePaperToFile(outputPath);
            }

            Console.WriteLine("\n\n=== ВЫПОЛНЕНИЕ ЗАВЕРШЕНО ===");
            PrintRegisters(cpu);
        }

        static void PrintRegisters(ArmCpu cpu)
        {
            Console.WriteLine(
                $"Флаги CPSR: N={(cpu.FlagN ? 1 : 0)} Z={(cpu.FlagZ ? 1 : 0)} C={(cpu.FlagC ? 1 : 0)} V={(cpu.FlagV ? 1 : 0)}");

            for (int i = 0; i < 16; i += 4)
            {
                Console.WriteLine(
                    $"R{i,-2}: 0x{cpu.Regs[i]:X8}   " +
                    $"R{i + 1,-2}: 0x{cpu.Regs[i + 1]:X8}   " +
                    $"R{i + 2,-2}: 0x{cpu.Regs[i + 2]:X8}   " +
                    $"R{i + 3,-2}: 0x{cpu.Regs[i + 3]:X8}");
            }
        }
    }
}