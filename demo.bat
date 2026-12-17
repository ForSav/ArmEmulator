@echo off
setlocal
cd /d "%~dp0"

echo ============================================================
echo 1. Running Unit Tests
echo ============================================================
dotnet test
if errorlevel 1 exit /b %errorlevel%

echo.
echo ============================================================
echo 2. Full cycle: program.armasm -^> ARM1 image -^> load -^> run
echo ============================================================
dotnet run --project ArmEmulator -- --asm ArmEmulator/program.armasm --run
if errorlevel 1 exit /b %errorlevel%

echo.
echo ============================================================
echo 3. Boot ARM1 image from magnetic tape
echo ============================================================
dotnet run --project ArmEmulator -- --pack-tape ArmEmulator/program.armasm ArmEmulator/boot.tap
if errorlevel 1 exit /b %errorlevel%

dotnet run --project ArmEmulator -- --asm ArmEmulator/boot.tap --run
if errorlevel 1 exit /b %errorlevel%

echo.
echo ============================================================
echo 4. Running math_demo.armasm (.data section and subroutines)
echo ============================================================
dotnet run --project ArmEmulator -- --asm ArmEmulator/math_demo.armasm --run
if errorlevel 1 exit /b %errorlevel%

echo.
echo ============================================================
echo ALL DEMO STEPS COMPLETED
echo ============================================================

rem Pause only in interactive mode; CI can call `demo.bat --ci`
if /I not "%~1"=="--ci" pause