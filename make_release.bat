@echo off
rem Buduje program i sklada gotowy folder do skopiowania na serwer.
rem   make_release.bat        -> release\TABLEUP       (wydanie dla wszystkich)
rem   make_release.bat test   -> release_test\TABLEUP  (wydanie testowe, tylko do sprawdzania u siebie)
rem Przed nowym wydaniem zwieksz <Version> w trzech csproj (TableUp, TableUp.Cad, TableUp.Cad.Loader).
rem Wersja z dopiskiem "-test" (np. 1.5.0-test) NIE moze trafic do release\ - tylko do release_test\.
setlocal
cd /d "%~dp0"
set "OUT=release\TABLEUP"
if /i "%~1"=="test" set "OUT=release_test\TABLEUP"
findstr /r /c:"<Version>.*-test" src\TableUp\TableUp.csproj >nul
if not errorlevel 1 if /i not "%~1"=="test" (
  echo BLAD: wersja testowa ^(-test w ^<Version^>^) - buduj: make_release.bat test
  exit /b 1
)
cd /d "%~dp0src\TableUp"
set "DOTNET=%LOCALAPPDATA%\Microsoft\dotnet\dotnet.exe"
if not exist "%DOTNET%" set "DOTNET=dotnet"
"%DOTNET%" publish -c Release -o "%~dp0app" || goto :err
cd /d "%~dp0"
if exist "%OUT%" rmdir /s /q "%OUT%"
mkdir "%OUT%"
copy /y app\TableUp.exe "%OUT%\" >nul || goto :err
copy /y tableup.lsp "%OUT%\" >nul || goto :err
copy /y INSTRUKCJA.txt "%OUT%\" >nul || goto :err
copy /y ZMIANY.txt "%OUT%\" >nul || goto :err
copy /y MANUAL.txt "%OUT%\" >nul || goto :err
copy /y CHANGES.txt "%OUT%\" >nul || goto :err
copy /y LICENSE "%OUT%\" >nul || goto :err
copy /y LICENSE-EXCEPTION.md "%OUT%\" >nul || goto :err
copy /y THIRD-PARTY-NOTICES.md "%OUT%\" >nul || goto :err
rem karta wstazki i pasek narzedzi dla AutoCAD LT; nowy plik: narzedzie src\tools\MakeCuiLt
copy /y src\TableUp\Cui\TABLEUP_LT.cuix "%OUT%\" >nul || goto :err
copy /y src\TableUp\Cui\TABLEUP_LT_en.cuix "%OUT%\" >nul || goto :err
rem wtyczka dla pelnego AutoCAD 2025+ (wariant "wbudowany", .NET 8) -> cad
"%DOTNET%" publish src\TableUp.Cad -c Release -f net8.0-windows -o "%~dp0%OUT%\cad" || goto :err
"%DOTNET%" publish src\TableUp.Cad.Loader -c Release -f net8.0-windows -o "%~dp0%OUT%\cad" || goto :err
rem wtyczka dla pelnego AutoCAD 2021-2024 (.NET Framework 4.8) -> cad48
"%DOTNET%" publish src\TableUp.Cad -c Release -f net48 -o "%~dp0%OUT%\cad48" || goto :err
"%DOTNET%" publish src\TableUp.Cad.Loader -c Release -f net48 -o "%~dp0%OUT%\cad48" || goto :err
echo.
echo Gotowe: %~dp0%OUT%
echo Skopiuj caly folder TABLEUP na serwer. Instalacja: dwuklik na TableUp.exe.
exit /b 0
:err
echo BLAD - wydanie nie zostalo zbudowane.
exit /b 1
