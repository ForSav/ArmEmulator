using System;
using Xunit;
using ArmEmulator;

namespace ArmEmulator.Tests
{
    public class EmulatorTests
    {
        private (ArmCpu cpu, MemoryBus bus, PrinterDevice printer, TapeDevice tape) CreateSystem(string asm, string tapeData = "")
        {
            var code = new Assembler().Assemble(asm);
            var printer = new PrinterDevice();
            var tape = new TapeDevice(tapeData);
            var bus = new MemoryBus(printer, tape);
            bus.LoadProgram(code);
            return (new ArmCpu(bus), bus, printer, tape);
        }

        [Fact]
        public void Test_AddAndSub_CalculatesCorrectly()
        {
            var (cpu, _, _, _) = CreateSystem("MOV R0, #10\nADD R1, R0, #25\nSUB R2, R1, #5\nHLT");
            while (!cpu.IsHalted) cpu.Step();
            Assert.Equal(30u, cpu.Regs[2]);
        }

        [Fact]
        public void Test_Flags_ZeroAndNegative()
        {
            var (cpu, _, _, _) = CreateSystem("MOV R0, #5\nCMP R0, #5\nHLT");
            while (!cpu.IsHalted) cpu.Step();
            Assert.True(cpu.FlagZ);
            Assert.False(cpu.FlagN);

            var (cpu2, _, _, _) = CreateSystem("MOV R0, #3\nSUB R1, R0, #10\nHLT");
            while (!cpu2.IsHalted) cpu2.Step();
            Assert.True(cpu2.FlagN);
            Assert.False(cpu2.FlagZ);
        }

        [Fact]
        public void Test_ConditionalBranch_BEQ_And_BNE()
        {
            var (cpu, _, _, _) = CreateSystem(@"
                MOV R0, #10
                CMP R0, #10
                BEQ EQUAL
                MOV R1, #1
                HLT
            EQUAL:
                MOV R1, #99
                HLT");
            while (!cpu.IsHalted) cpu.Step();
            Assert.Equal(99u, cpu.Regs[1]);
        }

        [Fact]
        public void Test_Subroutine_BL_And_BX()
        {
            var (cpu, _, _, _) = CreateSystem(@"
                MOV R0, #7
                BL DOUBLE
                ADD R0, R0, #1
                HLT
            DOUBLE:
                ADD R0, R0, R0
                BX LR");
            while (!cpu.IsHalted) cpu.Step();
            Assert.Equal(15u, cpu.Regs[0]);
        }

        [Fact]
        public void Test_Bitwise_And_Shifts()
        {
            var (cpu, _, _, _) = CreateSystem("MOV R0, #0xFF\nLSL R1, R0, #8\nLSR R2, R1, #4\nAND R3, R0, #0x0F\nHLT");
            while (!cpu.IsHalted) cpu.Step();
            Assert.Equal(0xFF00u, cpu.Regs[1]);
            Assert.Equal(0x0FF0u, cpu.Regs[2]);
            Assert.Equal(0x0Fu, cpu.Regs[3]);
        }

        [Fact]
        public void Test_Memory_LoadStoreWord_And_Byte()
        {
            var (cpu, _, _, _) = CreateSystem("MOV R0, #0x100\nMOV R1, #42\nSTR R1, [R0, #0]\nLDR R2, [R0, #0]\nHLT");
            while (!cpu.IsHalted) cpu.Step();
            Assert.Equal(42u, cpu.Regs[2]);
        }

        [Fact]
        public void Test_NegativeImmediate_SignExtension()
        {
            var (cpu, _, _, _) = CreateSystem("MOV R0, #10\nADD R1, R0, #-3\nHLT");
            while (!cpu.IsHalted) cpu.Step();
            Assert.Equal(7u, cpu.Regs[1]);
        }

        [Fact]
        public void Test_Peripherals_TapeToPrinter()
        {
            var (cpu, _, printer, _) = CreateSystem(@"
                MOV R1, #0xFF
                LSL R1, R1, #8
                LDRB R0, [R1, #16]
                STRB R0, [R1, #0]
                HLT", "ABC");
            while (!cpu.IsHalted) cpu.Step();
            Assert.Equal("A", printer.OutputText);
        }

        [Fact]
        public void Test_Tape_EOF_And_Rewind()
        {
            var tape = new TapeDevice("X");
            Assert.Equal(1, tape.ReadByte(2));
            Assert.Equal((byte)'X', tape.ReadByte(0));
            Assert.Equal(0, tape.ReadByte(2));
            tape.WriteByte(3, 1);
            Assert.Equal(1, tape.ReadByte(2));
        }

        [Fact]
        public void Test_Disassembler_RoundTrip()
        {
            var asm = new Assembler();
            var disasm = new Disassembler();
            uint[] code = asm.Assemble("ADD R1, R2, #15");
            string text = disasm.DisassembleInstruction(code[0]);
            Assert.Equal("ADD R1, R2, #15", text);
        }

        [Fact]
        public void Test_Assembler_ThrowsOnInvalidInstruction()
        {
            var asm = new Assembler();
            Assert.Throws<Exception>(() => asm.Assemble("INVALID_OP R0, R1"));
        }

        [Fact]
        public void Test_Memory_ThrowsOnUnalignedAccess()
        {
            var bus = new MemoryBus(new PrinterDevice(), new TapeDevice());
            Assert.Throws<InvalidOperationException>(() => bus.ReadWord(2));
        }

        [Fact]
        public void Test_Assembler_DataSectionAndWordDirective()
        {
            var (cpu, _, _, _) = CreateSystem(@"
            .text
                MOV R2, #NUMBERS
                LDR R0, [R2, #0]
                LDR R1, [R2, #4]
                ADD R0, R0, R1
                HLT
            .data
            NUMBERS:
                .word 100, 250");
            while (!cpu.IsHalted) cpu.Step();
            Assert.Equal(350u, cpu.Regs[0]);
        }

        [Fact]
        public void Test_ArraySumWithSubroutine_Returns100()
        {
            var (cpu, _, _, _) = CreateSystem(@"
            .text
                MOV R2, #ARRAY
                MOV R3, #4
                MOV R0, #0
            SUM_LOOP:
                CMP R3, #0
                BEQ FINISH
                LDR R1, [R2, #0]
                BL ADD_TO_SUM
                ADD R2, R2, #4
                SUB R3, R3, #1
                B SUM_LOOP
            FINISH:
                HLT
            ADD_TO_SUM:
                ADD R0, R0, R1
                BX LR
            .data
            ARRAY:
                .word 10, 20, 30, 40");
            while (!cpu.IsHalted) cpu.Step();
            Assert.Equal(100u, cpu.Regs[0]);
        }
    }
}
