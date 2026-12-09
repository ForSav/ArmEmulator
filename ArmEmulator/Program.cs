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
            while (true)
            {
                string asmPath = "program.armasm";
                Console.Write($"Введите путь к .armasm файлу (Enter для '{asmPath}'): ");
                string inputPath = Console.ReadLine()?.Trim();
                if (!string.IsNullOrEmpty(inputPath))
                    asmPath = inputPath;

                if (!File.Exists(asmPath))
                {
                    Console.WriteLine($"Ошибка: файл '{asmPath}' не найден!");
                    return;
                }

                string asmCode = File.ReadAllText(asmPath, Encoding.UTF8);

                // 1. Компиляция (Ассемблер)
                var assembler = new Assembler();
                uint[] machineCode;
                try
                {
                    machineCode = assembler.Assemble(asmCode);
                }
                catch (Exception ex)
                {
                    Console.WriteLine(ex.Message);
                    return;
                }

                // 2. Дизассемблирование (проверка обратного перевода)
                var disassembler = new Disassembler();
                Console.WriteLine("\n=== ДИЗАССЕМБЛЕРНЫЙ ЛИСТИНГ ===");
                Console.WriteLine(disassembler.DisassembleProgram(machineCode));

                // 3. Инициализация периферии и процессора
                var printer = new PrinterDevice();
                var tape = new TapeDevice("Hello from ARM tape! 12345\n");

                // Если рядом лежит tape.txt — загружаем данные с него
                if (File.Exists("tape.txt"))
                    tape.LoadFromFile("tape.txt");

                var bus = new MemoryBus(printer, tape);
                bus.LoadProgram(machineCode);

                var cpu = new ArmCpu(bus);

                Console.WriteLine($"Содержимое ленты: \"{tape.DumpTape().Trim()}\"");
                Console.WriteLine("\nВыберите режим работы:");
                Console.WriteLine("1 - Выполнить программу целиком");
                Console.WriteLine("2 - Пошаговая отладка (с отображением регистров)");
                Console.Write("Ваш выбор: ");
                string choice = Console.ReadLine() ?? "1";

                Console.WriteLine("\n=== ВЫВОД ПРИНТЕРА ===");

                if (choice == "2")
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
                            Console.Write("Enter — след. такт | 'r' — довыполнить до конца | 'q' — выход: ");
                            string cmd = Console.ReadLine()?.Trim().ToLower() ?? "";
                            if (cmd == "q") break;
                            if (cmd == "r") autoRun = true;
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

                // Сохраняем распечатку принтера в файл для отчёта
                string projectDir = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, @"..\..\.."));
                string outputPath = Path.Combine(projectDir, "printer_output.txt");
                printer.SavePaperToFile(outputPath);


                Console.WriteLine("\n\n=== ВЫПОЛНЕНИЕ ЗАВЕРШЕНО ===");
                Console.WriteLine("Результат печати также сохранён в файл 'printer_output.txt'.");
                PrintRegisters(cpu);
                Console.ReadKey();
            }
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
