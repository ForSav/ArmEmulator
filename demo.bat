@echo off
echo === 1. Running Unit Tests ===
dotnet test
if %errorlevel% neq 0 exit /b %errorlevel%
echo.
echo === 2. Compiling and running program.armasm ===
dotnet run --project ArmEmulator -- --asm ArmEmulator/program.armasm --run
echo.
echo === 3. Loading and running program.bin ===
dotnet run --project ArmEmulator -- --asm program.bin --run
pause
