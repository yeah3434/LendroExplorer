@echo off
setlocal EnableExtensions EnableDelayedExpansion
for /f "tokens=2 delims=:." %%c in ('chcp') do set "OLD_CP=%%c"
chcp 65001 >nul
cd /d "%~dp0"

set "APP_NAME=LendroExplorer"
set "APP_VERSION=1.0.0"
set "SOLUTION=LendroExplorer.sln"
set "APP_PROJECT=src\LendroExplorer\LendroExplorer.csproj"
set "TEST_PROJECT=tests\LendroExplorer.Core.Tests\LendroExplorer.Core.Tests.csproj"
set "ICON_PROJECT=tools\IconForge\IconForge.csproj"
set "ICON_SOURCE=src\LendroExplorer\Assets\Logo.xaml"
set "ICON_OUTPUT=src\LendroExplorer\Assets\LendroExplorer.ico"
set "DIST_DIR=%~dp0dist"
set "EXE_PATH=%DIST_DIR%\LendroExplorer.exe"
set "ZIP_PATH=%~dp0LendroExplorer_Source_v%APP_VERSION%.zip"
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"
set "DOTNET_NOLOGO=1"

for /f %%a in ('echo prompt $E^| cmd') do set "ESC=%%a"
set "C_OK=%ESC%[92m"
set "C_INFO=%ESC%[96m"
set "C_WARN=%ESC%[93m"
set "C_ERR=%ESC%[91m"
set "C_END=%ESC%[0m"

set "PAUSE_AT_END=0"
set "LAUNCHER=desconocido"
for /f "delims=" %%p in ('powershell -NoProfile -Command "$id = $PID; foreach ($step in 1..3) { $id = (Get-CimInstance Win32_Process -Filter ('ProcessId=' + $id)).ParentProcessId }; $parent = Get-Process -Id $id -ErrorAction SilentlyContinue; if ($parent) { $parent.ProcessName } else { 'desconocido' }" 2^>nul') do set "LAUNCHER=%%p"
if /i "!LAUNCHER!"=="explorer" set "PAUSE_AT_END=1"

set "MAKE_ZIP=0"
if /i "%~1"=="zip" set "MAKE_ZIP=1"

echo.
echo %C_INFO%=== %APP_NAME% %APP_VERSION% - compilación ===%C_END%
echo.

:check_sdk
echo %C_INFO%[1/6] Comprobando el SDK de .NET 10...%C_END%
where dotnet >nul 2>&1
if errorlevel 1 goto sdk_missing
dotnet --list-sdks 2>nul | findstr /r /b /c:"10\." >nul
if errorlevel 1 goto sdk_missing
for /f "tokens=1" %%v in ('dotnet --list-sdks ^| findstr /r /b /c:"10\."') do set "SDK_VERSION=%%v"
echo       SDK encontrado: !SDK_VERSION!
goto restore

:sdk_missing
echo %C_ERR%No se encontró el SDK de .NET 10.%C_END%
echo Instálalo con este comando y vuelve a ejecutar build.bat:
echo.
echo     winget install --id Microsoft.DotNet.SDK.10 -e
echo.
echo También puedes descargarlo de https://dotnet.microsoft.com/download/dotnet/10.0
set "FAIL_STEP=SDK de .NET"
goto fail

:restore
echo %C_INFO%[2/6] Restaurando paquetes NuGet...%C_END%
dotnet restore "%SOLUTION%" --nologo
if errorlevel 1 (
    set "FAIL_STEP=restauración de paquetes"
    goto fail
)

:icon
echo %C_INFO%[3/6] Generando el icono con IconForge...%C_END%
dotnet run --project "%ICON_PROJECT%" -c Release -- "%ICON_SOURCE%" "%ICON_OUTPUT%"
if errorlevel 1 (
    set "FAIL_STEP=generación del icono"
    goto fail
)

:tests
echo %C_INFO%[4/6] Ejecutando las pruebas...%C_END%
dotnet test "%TEST_PROJECT%" -c Release --nologo
if errorlevel 1 (
    set "FAIL_STEP=pruebas"
    goto fail
)

:publish
echo %C_INFO%[5/6] Publicando el ejecutable único en dist\...%C_END%
if exist "%EXE_PATH%" del /f /q "%EXE_PATH%" >nul 2>&1
if exist "%EXE_PATH%" (
    echo %C_ERR%No se puede reemplazar "%EXE_PATH%". Cierra LendroExplorer si se está ejecutando desde dist.%C_END%
    set "FAIL_STEP=publicación"
    goto fail
)
dotnet publish "%APP_PROJECT%" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:PublishReadyToRun=true -o "%DIST_DIR%" --nologo
if errorlevel 1 (
    set "FAIL_STEP=publicación"
    goto fail
)
if not exist "%EXE_PATH%" (
    set "FAIL_STEP=publicación"
    goto fail
)

:report
for %%I in ("%EXE_PATH%") do set "EXE_BYTES=%%~zI"
set /a EXE_MB=EXE_BYTES / 1048576
set /a EXE_TENTHS=(EXE_BYTES %% 1048576) * 10 / 1048576
echo.
echo %C_OK%Compilación correcta.%C_END%
echo   Ejecutable: %C_OK%%EXE_PATH%%C_END%
echo   Tamaño:     %C_OK%!EXE_MB!.!EXE_TENTHS! MB (!EXE_BYTES! bytes)%C_END%
echo.

if "%MAKE_ZIP%"=="0" goto done

:zip
echo %C_INFO%[6/6] Creando el zip del código fuente...%C_END%
set "STAGING=%TEMP%\LendroExplorerSource_%RANDOM%%RANDOM%"
robocopy "%~dp0." "%STAGING%" /E /NFL /NDL /NJH /NJS /NP /XD bin obj dist .vs .git TestResults /XF *.zip *.user >nul
if errorlevel 8 (
    set "FAIL_STEP=copia del código fuente"
    goto fail
)
if exist "%ZIP_PATH%" del /f /q "%ZIP_PATH%" >nul 2>&1
powershell -NoProfile -ExecutionPolicy Bypass -Command "Compress-Archive -Path (Join-Path $env:STAGING '*') -DestinationPath $env:ZIP_PATH -CompressionLevel Optimal -Force"
set "ZIP_RESULT=!errorlevel!"
rmdir /s /q "%STAGING%" >nul 2>&1
if not "!ZIP_RESULT!"=="0" (
    set "FAIL_STEP=compresión del zip"
    goto fail
)
for %%I in ("%ZIP_PATH%") do set "ZIP_BYTES=%%~zI"
set /a ZIP_KB=ZIP_BYTES / 1024
echo   Zip:        %C_OK%%ZIP_PATH%%C_END%
echo   Tamaño:     %C_OK%!ZIP_KB! KB (!ZIP_BYTES! bytes)%C_END%
echo.
goto done

:fail
echo.
echo %C_ERR%La compilación se detuvo en: !FAIL_STEP!.%C_END%
echo Revisa los mensajes de arriba para ver el detalle.
echo.
if "%PAUSE_AT_END%"=="1" pause
if defined OLD_CP chcp %OLD_CP% >nul
endlocal
exit /b 1

:done
if "%MAKE_ZIP%"=="0" echo %C_WARN%Consejo: ejecuta "build.bat zip" para generar también el zip del código fuente.%C_END%
if "%PAUSE_AT_END%"=="1" pause
if defined OLD_CP chcp %OLD_CP% >nul
endlocal
exit /b 0
