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

            // Если переданы аргументы командной строки — запускаем неинтерактивный режим
            if (args.Length > 0)
            {
                RunNonInteractive(args);
                return;
            }

            // Интерактивный режим (если запущено без аргументов)
            while (true)
            {
                string asmPath = "program.armasm";
                Console.Write($"Введите путь к .armasm или .bin файлу (Enter для '{asmPath}', 'q' для выхода): ");
                string? inputPath = Console.ReadLine()?.Trim();

                if (inputPath != null && (inputPath.Equals("q", StringComparison.OrdinalIgnoreCase) ||
                                          inputPath.Equals("exit", StringComparison.OrdinalIgnoreCase)))
                {
                    break;
                }

                if (!string.IsNullOrEmpty(inputPath))
                    asmPath = inputPath;

                // Если файла нет в текущей папке запуска, проверяем подпапку проекта ArmEmulator/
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
        // Неинтерактивный режим: ArmEmulator.exe --asm program.armasm --run
        static void RunNonInteractive(string[] args)
        {
            string asmPath = "program.armasm";
            bool isStepMode = false;

            for (int i = 0; i < args.Length; i++)
            {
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

        static void ExecutePipeline(string filePath, bool isStepMode, bool interactiveStep)
        {
            uint[] machineCode;
            var disassembler = new Disassembler();

            // Загрузчик: поддерживаем как исходник .armasm, так и готовый бинарный образ .bin
            if (filePath.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
            {
                byte[] bytes = File.ReadAllBytes(filePath);
                if (bytes.Length % 4 != 0)
                {
                    Console.Error.WriteLine("Ошибка: размер бинарного образа должен быть кратен 4 байтам.");
                    return;
                }
                machineCode = new uint[bytes.Length / 4];
                Buffer.BlockCopy(bytes, 0, machineCode, 0, bytes.Length);
                Console.WriteLine($"Загружен бинарный образ '{filePath}' ({bytes.Length} байт).");
            }
            else
            {
                string asmCode = File.ReadAllText(filePath, Encoding.UTF8);
                var assembler = new Assembler();
                try
                {
                    machineCode = assembler.Assemble(asmCode);
                }
                catch (Exception ex)
                {
                    Console.WriteLine(ex.Message);
                    return;
                }

                // Сохраняем скомпилированный образ на внешний носитель (program.bin)
                byte[] binBytes = new byte[machineCode.Length * 4];
                Buffer.BlockCopy(machineCode, 0, binBytes, 0, binBytes.Length);
                File.WriteAllBytes("program.bin", binBytes);
            }

            Console.WriteLine("\n=== ДИЗАССЕМБЛЕРНЫЙ ЛИСТИНГ ===");
            Console.WriteLine(disassembler.DisassembleProgram(machineCode));

            var printer = new PrinterDevice();
            var tape = new TapeDevice("Hello from ARM tape! 12345\n");

            // Ищем tape.txt либо рядом с exe, либо рядом с запускаемым файлом программы
            string? fileDir = Path.GetDirectoryName(Path.GetFullPath(filePath));
            string localTape = fileDir != null ? Path.Combine(fileDir, "tape.txt") : "tape.txt";
            if (File.Exists("tape.txt"))
                tape.LoadFromFile("tape.txt");
            else if (File.Exists(localTape))
                tape.LoadFromFile(localTape);

            var bus = new MemoryBus(printer, tape);
            bus.LoadProgram(machineCode);
            var cpu = new ArmCpu(bus);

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

            string projectDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, @"..\..\.."));
            string outputPath = Directory.Exists(projectDir)
                ? Path.Combine(projectDir, "printer_output.txt")
                : "printer_output.txt";
            printer.SavePaperToFile(outputPath);

            Console.WriteLine("\n\n=== ВЫПОЛНЕНИЕ ЗАВЕРШЕНО ===");
            PrintRegisters(cpu);
        }

        static void PrintRegisters(ArmCpu cpu)
        {
            Console.WriteLine($"Флаги CPSR: N={(cpu.FlagN ? 1 : 0)} Z={(cpu.FlagZ ? 1 : 0)} C={(cpu.FlagC ? 1 : 0)} V={(cpu.FlagV ? 1 : 0)}");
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
