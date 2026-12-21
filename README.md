# ArmEmulator — учебный эмулятор 32-разрядного процессора

Учебная виртуальная машина на C# с 32-битной системой команд в духе ARM: регистры, флаги CPSR, предикатное выполнение, двухпроходный ассемблер, дизассемблер, MMIO-периферия, загрузчик бинарных образов ARM1 и автоматические тесты.

> **Важно:** это учебная ARM-inspired ISA с унифицированным 32-битным форматом слова. Она не является побитово совместимой с физическим ARMv4T/ARMv7 и не претендует на бинарную совместимость с ARM-кодом.

## Возможности

- Вычислительное ядро с 16 регистрами (`R0–R15`), `SP`, `LR`, `PC` и флагами `CPSR` (`N, Z, C, V`).
- Условное выполнение команд (`AL`, `EQ`, `NE`, `GT`, `LT`) и вызовы подпрограмм (`BL` / `BX`).
- Двухпроходный ассемблер `.armasm` и обратный дизассемблер.
- Загрузчик бинарных образов формата **ARM1** с заголовком, контрольной суммой и загрузкой в RAM.
- Полный цикл: `.armasm` → образ ARM1 → загрузчик → RAM → выполнение.
- Загрузка образа с магнитной ленты через MMIO-порты.
- Системная шина 64 КБ с проверкой границ и выравнивания, MMIO-принтер и магнитная лента.
- CLI: интерактивный режим, `--asm <path> --run`, `--step`, `--pack-tape`.
- Автоматический прогон одной командой: `demo.bat` / `demo.bat --ci`.
- 20 xUnit-тестов: АЛУ, флаги, переходы, подпрограммы, память, периферия, ассемблер, дизассемблер, загрузчик и полный цикл.

## Требования

- .NET SDK (Windows, Linux или macOS).

## Структура проекта

| Путь | Назначение |
| :--- | :--- |
| `ArmEmulator/` | Основной проект: ядро `ArmCpu`, `MemoryBus`, периферия, `Assembler`, `Disassembler`, `ImageLoader`, CLI |
| `ArmEmulator.Tests/` | Набор из 20 модульных и интеграционных тестов xUnit |
| `demo.bat` | Автоматическая сборка, тесты, полный цикл, загрузка образа и демо `.data` |

---

## 1. Модель процессора и структурные диаграммы

### 1.1. Диаграмма компонентов системы (по коду)

```text
Program.cs (CLI / ExecutePipeline)
 |
 +--> Assembler (2 прохода)
 |       |
 |       `--> DecodedInstruction.Encode()  [InstructionSet.cs]
 |
 +--> Disassembler
 |       |
 |       `--> DecodedInstruction.Decode()  [InstructionSet.cs]
 |
 +--> ImageLoader (ARM1 / Tape)
 |       |
 |       `--> MemoryBus
 |
 +--> ArmCpu (ядро)
         |
         +--> DecodedInstruction.Decode()
         |
         +--> MemoryBus (64K RAM + MMIO)
                 |
                 +--> PrinterDevice  0xFF00..0xFF03
                 |
                 `--> TapeDevice     0xFF10..0xFF13
```

### 1.2. Внутренняя структура и цикл работы `ArmCpu`

```text
ArmCpu (ядро)
 |
 +-- Regs[0..15]: R0-R12 (GPR), R13=SP (0xFF00), R14=LR, R15=PC (0x0000)
 +-- CPSR: N Z C V;  IsHalted: bool
 |
 +--> 1. FETCH
 |       rawWord = Bus.ReadWord(PC)
 |       PC += 4
 |
 +--> 2. DECODE
 |       inst = DecodedInstruction.Decode(rawWord)
 |
 +--> CheckCondition(inst.Cond): AL / EQ / NE / GT / LT
 |       |
 |       +-- false --> пропуск такта (условие ложно)
 |       |
 |       `-- true  --> 3. EXECUTE
 |                       switch (inst.Op)
 |                       op2 = inst.IsImmediate ? inst.Imm13 : Regs[inst.Rm]
 |                       |
 |                       +--> АЛУ: ADD/SUB/MUL/AND/ORR/EOR/LSL/LSR/CMP
 |                       |       `--> CPSR (N, Z, C, V)
 |                       |
 |                       +--> MemoryBus.Read/Write Word/Byte
 |                       |
 |                       `--> HLT --> IsHalted = true
 |
 `--> следующий такт Step() снова начинается с FETCH
```

### 1.3. Архитектурные регистры и такт работы

- **R0–R12** — регистры общего назначения (`uint32`).
- **R13 (SP)** — указатель стека; при сбросе `SP = 0xFF00`, растёт вниз.
- **R14 (LR)** — регистр связи; при `BL` сохраняет `PC` (уже увеличенный на 4 после выборки `BL`).
- **R15 (PC)** — счётчик команд; указывает на следующую команду.
- **CPSR** — 4 булевых флага `N`, `Z`, `C`, `V`.
- **IsHalted** — флаг остановки процессора (`HLT`).

Такт `ArmCpu.Step()`:

1. **FETCH** — чтение 32-битного слова по `PC`, затем `PC += 4`.
2. **DECODE** — распаковка полей `Cond`, `Opcode`, `I`, `Rd`, `Rn`, `Op2`; проверка условия `CheckCondition`.
3. **EXECUTE** — выполнение операции, обращение к памяти/MMIO, обновление флагов.

---

## 2. Битовая карта ISA (32-битное машинное слово)

### 2.1. Формат инструкции (Data Processing / Load-Store / BX)

Биты нумеруются от младшего (`0`) к старшему (`31`). Все слова Little-Endian, выровнены по 4 байтам.

```text
бит:  31    28 27    22 21 20  17 16  13 12                0
     +--------+--------+--+------+------+-------------------+
     | Cond:4 | Op:6   |I | Rd:4 | Rn:4 | Op2:13            |
     +--------+--------+--+------+------+-------------------+
       4 бита   6 бит   1б  4 бита 4 бита 13 бит
```

| Биты | Поле | Размер | Описание |
|---:|---|---:|---|
| `31..28` | `Cond` | 4 | Условие выполнения (`0=AL`, `1=EQ`, `2=NE`, `3=GT`, `4=LT`) |
| `27..22` | `Opcode` | 6 | Код операции (`0x00..0x12`, всего 19 команд) |
| `21` | `I` | 1 | `0` — второй операнд в `Rm`; `1` — знаковая константа `Imm13` |
| `20..17` | `Rd` | 4 | Регистр назначения (`0..15`, где `13=SP`, `14=LR`, `15=PC`) |
| `16..13` | `Rn` | 4 | Первый регистр / база памяти / регистр для `BX` |
| `12..0` | `Op2` | 13 | `Imm13` при `I=1` (signed), либо `Rm` в битах `3..0` при `I=0` |

#### Декодирование `Op2` и знаковое расширение

```text
I = 1:
  Бит 12 — знаковый (sign bit) 13-битной константы.
  rawImm = (int)(word & 0x1FFF);
  if ((rawImm & 0x1000) != 0) rawImm |= unchecked((int)0xFFFFE000); // расширение до int32
  Диапазон: -4096 .. +4095.

I = 0:
  Rm = (int)(word & 0xF); // биты 12..4 равны 0 при генерации ассемблером
```

### 2.2. Формат инструкций перехода (`B` = `0x10`, `BL` = `0x11`)

Для переходов младшие 21 бит отданы под абсолютный адрес цели `Target21`:

```text
бит:  31    28 27    22 20                         0
     +--------+--------+---------------------------+
     | Cond:4 | Op:6   | Target21:21               |
     +--------+--------+---------------------------+
```

| Биты | Поле | Описание |
|---:|---|---|
| `31..28` | `Cond` | Условие выполнения |
| `27..22` | `Opcode` | `0x10` (`B`) или `0x11` (`BL`) |
| `20..0` | `Target21` | Абсолютный 21-битный адрес перехода (`0x00000..0x1FFFFF`, кратен 4) |

- Поле `I` (бит 21), `Rd`, `Rn`, `Imm13/Rm` для `B`/`BL` не используются.
- `B`: `PC = Target21`.
- `BL`: `LR = PC` (уже `PC + 4` после fetch); `PC = Target21`.
- `BX`: формат общий (`Op = 0x12`), переход по регистру `PC = Regs[Rn]`.

### 2.3. Сводная таблица опкодов

| Opcode | Мнемоника | Синтаксис | Действие | Флаги |
|---:|---|---|---|---|
| `0x00` | `NOP` | `NOP` | Нет операции | — |
| `0x01` | `HLT` | `HLT` | Остановка (`IsHalted = true`) | — |
| `0x02` | `MOV` | `MOV Rd, Op2` | `Rd = Op2` | — |
| `0x03` | `ADD` | `ADD Rd, Rn, Op2` | `Rd = Rn + Op2` | N, Z, C, V |
| `0x04` | `SUB` | `SUB Rd, Rn, Op2` | `Rd = Rn - Op2` | N, Z, C, V |
| `0x05` | `MUL` | `MUL Rd, Rn, Op2` | `Rd = (Rn * Op2) mod 2^32` | N, Z |
| `0x06` | `AND` | `AND Rd, Rn, Op2` | `Rd = Rn & Op2` | N, Z |
| `0x07` | `ORR` | `ORR Rd, Rn, Op2` | `Rd = Rn \| Op2` | N, Z |
| `0x08` | `EOR` | `EOR Rd, Rn, Op2` | `Rd = Rn ^ Op2` | N, Z |
| `0x09` | `LSL` | `LSL Rd, Rn, Op2` | `Rd = Rn << (Op2 & 0x1F)` | N, Z |
| `0x0A` | `LSR` | `LSR Rd, Rn, Op2` | `Rd = Rn >> (Op2 & 0x1F)` | N, Z |
| `0x0B` | `CMP` | `CMP Rn, Op2` | `Rn - Op2` (без записи) | N, Z, C, V |
| `0x0C` | `LDR` | `LDR Rd, [Rn, #off]` | `Rd = mem32[Rn + op2]` | — |
| `0x0D` | `STR` | `STR Rd, [Rn, #off]` | `mem32[Rn + op2] = Rd` | — |
| `0x0E` | `LDRB` | `LDRB Rd, [Rn, #off]` | `Rd = mem8[Rn + op2]` (zero-ext) | — |
| `0x0F` | `STRB` | `STRB Rd, [Rn, #off]` | `mem8[Rn + op2] = Rd & 0xFF` | — |
| `0x10` | `B` | `B label` | `PC = Target21` | — |
| `0x11` | `BL` | `BL label` | `LR = PC; PC = Target21` | — |
| `0x12` | `BX` | `BX Rn` | `PC = Rn` | — |

### 2.4. Условия выполнения (`Cond`)

| Код | Суффикс | Проверка |
|---:|---|---|
| `0` | `AL` (без суффикса) | всегда истинно |
| `1` | `EQ` | `Z == 1` |
| `2` | `NE` | `Z == 0` |
| `3` | `GT` | `Z == 0 && N == V` |
| `4` | `LT` | `N != V` |
| другое | — | условие ложно |

### 2.5. Флаги CPSR (расчёт)

- **N** — 1, если установлен бит 31 результата (`result & 0x80000000 != 0`).
- **Z** — 1, если результат равен `0`.
- **C** — перенос при сложении (`(ulong)a + b > 0xFFFFFFFF`) или отсутствие заёма при вычитании (`a >= b`).
- **V** — знаковое переполнение:
  - сложение: `(~(a ^ b) & (a ^ res)) & 0x80000000 != 0`;
  - вычитание: `((a ^ b) & (a ^ res)) & 0x80000000 != 0`.

---

## 3. Ассемблер и дизассемблер

### 3.1. Грамматика языка ассемблера (EBNF, 1 страница)

Ассемблер двухпроходный, регистронезависимый для мнемоник, регистров и меток.

```ebnf
(* ─── Структура файла ─── *)
Program         = { Line } ;
Line            = [ LabelDef ] [ Statement ] [ Comment ] NewLine | Comment NewLine | NewLine ;
LabelDef        = Identifier ":" ;
Comment         = ( ";" | "//" ) { AnyCharExceptNewLine } ;

(* ─── Директивы и секции ─── *)
Statement       = Directive | Instruction ;
Directive       = SectionDir | WordDir ;
SectionDir      = ".text" | ".data" ;                   (* не занимают памяти *)
WordDir         = ".word" WordList ;
WordList        = WordData { "," WordData } ;
WordData        = Integer | HexLiteral | Identifier ;   (* метка → её адрес *)

(* ─── Инструкции ─── *)
Instruction     = Mnemonic [ Operands ] ;
Mnemonic        = BaseOp [ CondSuffix ] ;
BaseOp          = "NOP" | "HLT" | "MOV" | "ADD" | "SUB" | "MUL"
                | "AND" | "ORR" | "EOR" | "LSL" | "LSR" | "CMP"
                | "LDR" | "STR" | "LDRB" | "STRB" | "B" | "BL" | "BX" ;
CondSuffix      = "EQ" | "NE" | "GT" | "LT" ;
                (* Парсер выделяет суффикс, если длина мнемоники > 2,
                   мнемоника != "HLT" и != "SUB", а суффикс != "AL" *)

(* ─── Операнды по типам команд ─── *)
Operands        = ε                                     (* NOP, HLT *)
                | Target                                (* B, BL *)
                | Reg                                   (* BX *)
                | Reg "," Op2                           (* MOV, CMP *)
                | Reg "," Reg "," Op2                   (* ADD, SUB, MUL, AND,
                                                           ORR, EOR, LSL, LSR *)
                | Reg "," MemOperand ;                  (* LDR, STR, LDRB, STRB *)

Target          = Identifier | Integer | HexLiteral ;   (* адрес 21 бит *)
Op2             = "#" ImmValue | Reg ;
ImmValue        = Integer | HexLiteral | Identifier ;   (* метка → Imm13 *)
MemOperand      = "[" Reg [ "," ImmValue ] "]" ;        (* offset по умолчанию 0 *)

(* ─── Лексемы ─── *)
Reg             = ( "R" | "r" ) Digit { Digit }         (* 0..15 *)
                | "SP" | "LR" | "PC" ;
Identifier      = Letter { Letter | Digit | "_" } ;
Integer         = [ "-" ] Digit { Digit } ;
HexLiteral      = "0x" HexDigit { HexDigit } ;          (* также 0X *)
Digit           = "0" | "1" | ... | "9" ;
Letter          = "A".."Z" | "a".."z" ;
```

**Ограничения парсера:**
- `ImmValue` (константа/смещение) должен лежать в диапазоне `-4096..4095` (13 бит со знаком).
- Регистры `SP`, `LR`, `PC` соответствуют `R13`, `R14`, `R15`.
- В `ParseMnemonic` суффикс `EQ/NE/GT/LT` не выделяется у `HLT` и `SUB`.
- Директивы `.byte`, `.ascii`, `.asciz` и выражения (`label + 4`) не поддерживаются.
- Загрузка адреса метки через `MOV Rd, #LABEL` также укладывается в 13-битный знаковый диапазон (метка должна быть `< 0x1000`).

### 3.2. Дизассемблер

`Disassembler.DisassembleInstruction(uint word)` выполняет обратное декодирование и форматирует:
- `SP`/`LR`/`PC` вместо `R13`/`R14`/`R15`;
- `#imm` для `I=1`, `Rm` для `I=0`;
- `[Rn]` при нулевом смещении, иначе `[Rn, #off]`;
- `B`/`BL` — как `0xXXXX` (абсолютный 21-битный адрес).

### 3.3. Примеры программ

Пример `program.armasm` (вывод `OK\n` на принтер):

```armasm
; Вывод строки "OK\n" на виртуальный принтер (MMIO 0xFF00)
.text
main:
    MOV R1, #0xFF          ; формируем базу 0xFF00
    LSL R1, R1, #8         ; R1 = 0xFF00
    MOV R0, #0x4F          ; 'O'
    STRB R0, [R1, #0]
    MOV R0, #0x4B          ; 'K'
    STRB R0, [R1, #0]
    MOV R0, #0x0A          ; '\n'
    STRB R0, [R1, #0]
    HLT
```

Пример `math_demo.armasm` (`.data` + подпрограмма):

```armasm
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
    .word 10, 20, 30, 40
```

---

## 4. Карта памяти, стек и MMIO-периферия

### 4.1. Карта памяти (64 КБ, плоское адресное пространство)

```text
  Адрес (hex)      Содержимое                                   Ограничения / поведение
 ┌──────────────┬──────────────────────────────────────────────┬──────────────────────────────────────┐
 │ 0x0000       │ .text (код) + .data (.word), подряд          │ LoadAddress/EntryPoint по умолчанию  │
 │      ↓       │ (метки, массивы)                             │ ImageLoader: load + size <= 0xFF00    │
 ├──────────────┼──────────────────────────────────────────────┼──────────────────────────────────────┤
 │   ...        │ Свободная RAM / стек (растёт вниз от 0xFF00) │ SP = 0xFF00 после Reset()            │
 │      ↑       │                                              │                                      │
 ├──────────────┼──────────────────────────────────────────────┼──────────────────────────────────────┤
 │ 0xFEFF       │ Верхняя граница RAM для образов              │ RamLimit = 0xFF00                    │
 ├──────────────┼──────────────────────────────────────────────┼──────────────────────────────────────┤
 │ 0xFF00       │ Printer: DATA   (W) — символ на печать       │ PrinterDevice                        │
 │ 0xFF01       │ Printer: STATUS (R) — 0x01 = готов           │ PrinterDevice                        │
 │ 0xFF02–03    │ Printer: RESERVED                            │ PrinterDevice                        │
 │ 0xFF04–0xFF0F│ Резерв (падение в _ram)                      │ Не для кода/данных                   │
 ├──────────────┼──────────────────────────────────────────────┼──────────────────────────────────────┤
 │ 0xFF10       │ Tape: DATA_R (R) — чтение + сдвиг головки    │ TapeDevice                           │
 │ 0xFF11       │ Tape: DATA_W (W) — запись байта              │ TapeDevice                           │
 │ 0xFF12       │ Tape: STATUS (R) — 1 = есть данные, 0 = EOF  │ TapeDevice                           │
 │ 0xFF13       │ Tape: CTRL   (W) — 1 = перемотка в начало    │ TapeDevice                           │
 │ 0xFF14–FFFF  │ Резерв (падение в _ram)                      │ Не для кода/данных                   │
 ├──────────────┼──────────────────────────────────────────────┼──────────────────────────────────────┤
 │ > 0xFFFF     │ Выход за пределы 64 КБ                       │ ArgumentOutOfRangeException          │
 └──────────────┴──────────────────────────────────────────────┴──────────────────────────────────────┘
```

**Важные уточнения:**
- **Код и `.data`** размещаются ассемблером последовательно от `0x0000` (если не указан иной `LoadAddress` в заголовке ARM1).
- **Стек** — это обычная RAM-область ниже `0xFF00`, адресуемая через `R13 (SP)` и растущая вниз. Аппаратных `PUSH/POP` нет; `BL` не меняет `SP`. Первое сохранённое слово после `SUB SP, SP, #4` попадает в `0xFEFC..0xFEFF`.
- **Ловушка `0xFF00`:** если записать по `[SP, #0]` до уменьшения `SP`, обращение уйдёт в `PrinterDevice` (MMIO), а не в RAM.
- **Периферия** реагирует только на адреса `0xFF00–0xFF03` и `0xFF10–0xFF13` при прямом обращении CPU через `MemoryBus`.
- Доступ к 32-битному слову (`LDR`/`STR`) требует выравнивания по 4 байтам (`addr % 4 == 0`), иначе `InvalidOperationException`.

### 4.2. Карта полей блока MMIO-контроллера

```text
Адресный декодер (MemoryBus):
  addr > 0xFFFF ? -> ArgumentOutOfRangeException
  addr in 0xFF00..0xFF03 -> PrinterDevice (offset = addr - 0xFF00)
  addr in 0xFF10..0xFF13 -> TapeDevice    (offset = addr - 0xFF10)
  иначе                  -> _ram[addr]
```

| Устройство | Адрес | Offset | Имя поля | Доступ | Бит(ы) / Значение | Описание |
|---|---|---:|---|---|---|---|
| `PrinterDevice` | `0xFF00` | `0` | `PRN_DATA` | W | `7..0`: ASCII-код | Запись символа в буфер печати и вывод в консоль |
| `PrinterDevice` | `0xFF01` | `1` | `PRN_STATUS` | R | `0`: `0x01` = готов | Статус принтера (всегда `1`) |
| `PrinterDevice` | `0xFF02..0xFF03` | `2..3` | `RESERVED` | R/W | `0x00` | Зарезервировано |
| `TapeDevice` | `0xFF10` | `0` | `TAPE_DATA_R` | R | `7..0`: байт | Чтение байта с текущей позиции и сдвиг головки (`0` при EOF) |
| `TapeDevice` | `0xFF11` | `1` | `TAPE_DATA_W` | W | `7..0`: байт | Запись байта на ленту (сдвиг позиции) |
| `TapeDevice` | `0xFF12` | `2` | `TAPE_STATUS` | R | `0`: `1` = не EOF, `0` = EOF | Индикатор наличия данных (`Position < Length`) |
| `TapeDevice` | `0xFF13` | `3` | `TAPE_CTRL` | W | `0`: `1` = rewind | Перемотка ленты в начало (`Position = 0`) |

### 4.3. Интерфейс взаимодействия с процессором

Периферия реализует общий интерфейс:

```csharp
public interface IPeripheralDevice
{
    byte ReadByte(uint offset);
    void WriteByte(uint offset, byte value);
}
```

Процессор обращается к периферии только через инструкции `LDRB`/`STRB` (и `LDR`/`STR` для выровненных адресов):

```text
ArmCpu ──ReadByte(0xFF12)──► MemoryBus ──0xFF12 in 0xFF10..0xFF13?──► TapeDevice.ReadByte(2)
ArmCpu ◄──── status ─────── MemoryBus ◄──────── 1 (не EOF) ────────── TapeDevice
ArmCpu ──ReadByte(0xFF10)──► MemoryBus ─────────────────────────────► TapeDevice.ReadByte(0)
ArmCpu ◄──── byte ───────── MemoryBus ◄──────── byte + сдвиг головки ─ TapeDevice
ArmCpu ──WriteByte(0xFF00)─► MemoryBus ──0xFF00 in 0xFF00..0xFF03?──► PrinterDevice.WriteByte(0, ch)
```

**Пример опроса ленты и печати байта:**

```armasm
MOV R1, #0xFF
LSL R1, R1, #8          ; R1 = 0xFF00 (база MMIO)
LDRB R0, [R1, #18]      ; 0xFF12 = TAPE_STATUS
CMP R0, #0
BEQ DONE                ; EOF
LDRB R0, [R1, #16]      ; 0xFF10 = TAPE_DATA_R (чтение + сдвиг)
STRB R0, [R1, #0]       ; 0xFF00 = PRN_DATA (печать)
```

---

## 5. Формат образа ARM1 и загрузчик

Файл `.bin` в формате ARM1 состоит из 20-байтного заголовка и машинных слов (Little-Endian):

| Смещение | Размер | Поле | Смысл |
|---:|---:|---|---|
| 0 | 4 | `Magic` | `0x314D5241` (ASCII `"ARM1"`) |
| 4 | 4 | `LoadAddress` | адрес загрузки в RAM (кратен 4, `< 0xFF00`) |
| 8 | 4 | `EntryPoint` | начальный `PC` (кратен 4, `< 0xFF00`) |
| 12 | 4 | `CodeSize` | размер кода в байтах (`>0`, кратен 4) |
| 16 | 4 | `Checksum` | сумма 32-битных слов кода (`unchecked`) |
| 20 | N | `Code` | машинные слова |

Загрузчик `ImageLoader`:
- `BuildImage` / `SaveImageToFile` — сборка и сохранение образа ARM1;
- проверяет сигнатуру, размер, кратность 4, контрольную сумму и границу `LoadAddress + CodeSize <= 0xFF00`;
- пишет слова в RAM через `MemoryBus.WriteWord`;
- читает образ с файла (`LoadImageFromFile`) и с магнитной ленты (`LoadImageFromTape`, порты `0xFF10..0xFF13`);
- возвращает `EntryPoint`, который используется для запуска CPU.

Полный цикл в `Program.cs`:

```text
.armasm → Assembler → ImageLoader.SaveImageToFile (ARM1)
        → ImageLoader.LoadImageFromFile → RAM → ArmCpu.PC = EntryPoint → выполнение
```

Для обратной совместимости сырой `.bin` без сигнатуры `ARM1` загружается fallback-путём как набор 32-битных слов с адреса `0x0000`.

---

## 6. Сборка, запуск и тестирование

Из корневого каталога репозитория:

```bash
dotnet build
dotnet test
```

Один-командный прогон тестов и демонстраций (Windows):

```bat
demo.bat
```

Для CI/автоматического запуска без паузы:

```bat
demo.bat --ci
```

### Запуск программы

Интерактивный режим (без параметров) открывает меню выбора режима и пошаговой отладки.

Компиляция `.armasm` и выполнение до `HLT`:

```bash
dotnet run --project ArmEmulator -- --asm ArmEmulator/program.armasm --run
```

Загрузка готового образа ARM1 `.bin` и выполнение:

```bash
dotnet run --project ArmEmulator -- --asm ArmEmulator/program.bin --run
```

Загрузка образа с ленты `.tap`/`.img`:

```bash
dotnet run --project ArmEmulator -- --asm ArmEmulator/boot.tap --run
```

Пошаговое выполнение с трассой регистров:

```bash
dotnet run --project ArmEmulator -- --asm ArmEmulator/program.armasm --step
```

### Параметры CLI

| Параметр | Назначение |
|---|---|
| `--asm <путь>` | `.armasm` (исходник), `.bin` (образ ARM1 или сырой fallback), `.tap`/`.img` (образ на ленте) |
| `--run` | Выполнить до `HLT` без остановки |
| `--step` | Выполнять по тактам с выводом состояния регистров |
| `--pack-tape <asm> <tap>` | Собрать `.armasm` и записать образ ARM1 на виртуальную ленту `.tap` |

---

## 7. Обработка ошибок и диагностика

| Ситуация | Поведение |
|---|---|
| `addr > 0xFFFF` в `ReadByte`/`WriteByte` | `ArgumentOutOfRangeException` |
| Невыравненный доступ `ReadWord`/`WriteWord` (`addr % 4 != 0`) | `InvalidOperationException` |
| Неизвестный opcode при выполнении | `InvalidOperationException` |
| Неизвестная инструкция/регистр/константа вне `-4096..4095` | `Exception` с номером строки |
| Дублирование метки | `Exception` с номером строки |
| Повреждённый образ ARM1 / неверная сигнатура / checksum | `InvalidDataException` |
| Образ выходит за `0xFF00` | `InvalidOperationException` |
| Размер сырого `.bin` не кратен 4 | Сообщение в stderr, выход без выполнения |

---

## 8. Тесты и ограничения

В проекте **20 xUnit-тестов** (`EmulatorTests.cs`):
- АЛУ и флаги: `Test_AddAndSub_CalculatesCorrectly`, `Test_Flags_ZeroAndNegative`, `Test_NegativeImmediate_SignExtension`.
- Переходы и подпрограммы: `Test_ConditionalBranch_BEQ_And_BNE`, `Test_Subroutine_BL_And_BX`, `Test_ArraySumWithSubroutine_Returns100`.
- Логика и сдвиги: `Test_Bitwise_And_Shifts`.
- Память: `Test_Memory_LoadStoreWord_And_Byte`, `Test_Memory_ThrowsOnUnalignedAccess`, `Test_Memory_ThrowsOnOutOfBounds`.
- Периферия: `Test_Peripherals_TapeToPrinter`, `Test_Tape_EOF_And_Rewind`.
- Ассемблер/дизассемблер: `Test_Disassembler_RoundTrip`, `Test_Assembler_ThrowsOnInvalidInstruction`, `Test_Assembler_DataSectionAndWordDirective`.
- Загрузчик ARM1 и полный цикл: `Test_FullCycle_AssembleSaveImageLoadAndExecute`, `Test_Bootloader_LoadImageFromTape`, `Test_ImageLoader_ThrowsOnInvalidSignature`, `Test_ImageLoader_ThrowsOnChecksumMismatch`, `Test_ImageLoader_ThrowsWhenLoadCrossesMmio`.

### Ограничения реализации

- Унифицированный 32-битный формат инструкции; нет побитовой совместимости с ARMv4T/ARMv7.
- Нет VFP/FPU, NEON, Thumb, IRQ/FIQ и привилегированных режимов.
- Поддержаны только условия `AL`, `EQ`, `NE`, `GT`, `LT`.
- Константа ограничена 13 битами (`-4096..4095`); загрузка больших адресов выполняется через `MOV` + `LSL`.
- Ассемблер поддерживает только `.text`, `.data`, `.word`; нет `.byte`, `.ascii`, `.asciz` и выражений.
- Память 64 КБ, без банков/страничной организации.

---

## Назначение проекта

Проект предназначен для изучения:
- построения системы команд и кодирования машинных слов;
- работы АЛУ и флагов состояния;
- организации регистров, стека и вызовов подпрограмм;
- двухпроходного ассемблера и обратного дизассемблера;
- загрузки бинарных образов и полного цикла «исходник → образ → RAM → CPU»;
- взаимодействия процессора с периферией через MMIO.