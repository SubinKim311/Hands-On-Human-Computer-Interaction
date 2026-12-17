@echo off
setlocal
rem Copies the game data files (one CSV per game) from the Quest to the PC.
rem Plug the Quest in with USB (developer mode on, "Allow USB debugging" accepted in the headset), then double-click.
rem The files go to the Desktop, outside the project (they hold the players' names: never commit them).

set "PACKAGE=com.DefaultCompany.VRTemplate"
set "DEST=%USERPROFILE%\Desktop\Spaceship Game Data"

rem adb: in the PATH, or the one installed with Unity's Android module, or Meta Quest Developer Hub's.
set "ADB="
for /f "delims=" %%A in ('where adb 2^>nul') do if not defined ADB set "ADB=%%A"
if not defined ADB for /d %%V in ("%ProgramFiles%\Unity\Hub\Editor\*") do if exist "%%V\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe" set "ADB=%%V\Editor\Data\PlaybackEngines\AndroidPlayer\SDK\platform-tools\adb.exe"
if not defined ADB if exist "%ProgramFiles%\Meta Quest Developer Hub\resources\bin\adb.exe" set "ADB=%ProgramFiles%\Meta Quest Developer Hub\resources\bin\adb.exe"
if not defined ADB (
    echo adb was not found. Install Unity's Android module, or Meta Quest Developer Hub.
    pause
    exit /b 1
)

"%ADB%" start-server >nul 2>&1
"%ADB%" get-state >nul 2>&1
if errorlevel 1 (
    echo No Quest found. Plug it in with USB, put the headset on and accept "Allow USB debugging", then try again.
    pause
    exit /b 1
)

if not exist "%DEST%" mkdir "%DEST%"
echo Copying the game data from the Quest...
"%ADB%" pull "/sdcard/Android/data/%PACKAGE%/files/GameData/." "%DEST%"
if errorlevel 1 (
    echo.
    echo Nothing copied: no game has been played on this Quest yet, or the game is not installed.
    pause
    exit /b 1
)

echo.
echo Done: the files are in "%DEST%" (the ones on the Quest are kept).
start "" "%DEST%"
pause
