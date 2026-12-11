@echo off
setlocal
cd /d "%~dp0"
rem Pbx release builder - Windows mirror of release.sh (TASK-027).
rem
rem Modes:
rem   release.bat tool              .NET global tool package (dist\tool\Pbx.<version>.nupkg),
rem                                 self-tested by installing it into an isolated tool path.
rem   release.bat bins              framework-dependent set for the host RID into Pbx\bin\
rem                                 (the in-tree "legacy Prebuild.dll" model).
rem   release.bat archives          self-contained single-file binaries for the full RID
rem                                 matrix (dist\pbx-<version>-<rid>.tar.gz|zip) + SHA256SUMS.
rem   release.bat place <root>      copy the framework-dependent set into <root>\bin\
rem                                 (e.g. an OpenSim checkout, replicating the legacy
rem                                 dotnet bin\prebuild.dll placement).
rem   release.bat all               tool + archives + SHA256SUMS (default).
rem
rem The version is read from Pbx.Cli\Pbx.Cli.csproj (<Version>) - the single
rem source of truth shared by the banner, /version, the nupkg, and the archives.
rem
rem Requirements: .NET 8+ SDK (pbx rolls forward to any newer major runtime); tar.exe (Windows 10 1803+ ships bsdtar) for the
rem linux/osx archives; Windows PowerShell 5.1 (built into every supported
rem Windows release) for the win-x64 zip and the SHA256SUMS listing.

set "CLI=Pbx.Cli\Pbx.Cli.csproj"
set "DIST=dist"
set "RIDS=linux-x64 linux-arm64 osx-x64 osx-arm64 win-x64"

rem --- version: first <Version> element in the CLI csproj wins (like head -1) ---
set "VERSION="
for /f "tokens=3 delims=<>" %%v in ('findstr /c:"<Version>" "%CLI%" 2^>nul') do (
    if not defined VERSION set "VERSION=%%v"
)
if not defined VERSION (
    echo ERROR: could not read ^<Version^> from %CLI% 1>&2
    exit /b 1
)

rem --- host RID (mirrors release.sh's python3 detection) ---
set "HOST_RID=win-x64"
if /i "%PROCESSOR_ARCHITECTURE%"=="ARM64" set "HOST_RID=win-arm64"
if /i "%PROCESSOR_ARCHITECTURE%"=="x86" if defined PROCESSOR_ARCHITEW6432 if /i "%PROCESSOR_ARCHITEW6432%"=="ARM64" set "HOST_RID=win-arm64"

set "MODE=%~1"
if not defined MODE set "MODE=all"

if /i "%MODE%"=="tool"     goto :do_tool
if /i "%MODE%"=="bins"     goto :do_bins
if /i "%MODE%"=="archives" goto :do_archives
if /i "%MODE%"=="place"    goto :do_place
if /i "%MODE%"=="all"      goto :do_all

echo usage: release.bat [tool^|bins^|archives^|place ^<root^>^|all] 1>&2
exit /b 2

:do_tool
call :build_tool
if errorlevel 1 exit /b 1
goto :summary

:do_bins
call :build_bins
if errorlevel 1 exit /b 1
goto :summary

:do_archives
call :build_archives
if errorlevel 1 exit /b 1
goto :summary

:do_place
call :place "%~2"
if errorlevel 1 exit /b 1
goto :summary

:do_all
call :build_tool
if errorlevel 1 exit /b 1
call :build_archives
if errorlevel 1 exit /b 1
goto :summary

:summary
echo Pbx %VERSION% distribution artifacts: %DIST%\
exit /b 0

:build_tool
echo ==^> Packing .NET global tool (Pbx %VERSION%)...
if not exist "%DIST%\tool" mkdir "%DIST%\tool"
dotnet pack "%CLI%" -c Release -o "%DIST%\tool" --nologo -v q
if errorlevel 1 exit /b 1

rem Empirical gate: install into an isolated tool path and run it. A tool
rem package that cannot be installed/self-tested is not a release artifact.
set "TOOLROOT=%DIST%\toolroot"
if exist "%TOOLROOT%" rmdir /s /q "%TOOLROOT%"
set DOTNET_CLI_TELEMETRY_OPTOUT=1
dotnet tool install --tool-path "%TOOLROOT%" --add-source "%DIST%\tool" Pbx
if errorlevel 1 exit /b 1
"%TOOLROOT%\pbx.exe" /version
if errorlevel 1 exit /b 1
echo OK: global tool self-tested -^> %TOOLROOT%\pbx.exe
exit /b 0

:build_bins
echo ==^> Framework-dependent managed set for %HOST_RID% -^> Pbx\bin\ ...
set "OUT=Pbx\bin.release.tmp"
if exist "%OUT%" rmdir /s /q "%OUT%"
rem Multi-file framework-dependent publish (NO single-file): the managed set
rem {pbx.exe + pbx.dll + deps/runtimeconfig + dependencies} is the
rem Pbx equivalent of the legacy dotnet bin\prebuild.dll placement model.
dotnet publish "%CLI%" -c Release -r %HOST_RID% --self-contained false -p:PublishSingleFile=false -o "%OUT%" --nologo -v q
if errorlevel 1 exit /b 1
if not exist "Pbx\bin" mkdir "Pbx\bin"
copy /y "%OUT%\pbx.exe" "Pbx\bin\" >nul || exit /b 1
copy /y "%OUT%\pbx.dll" "Pbx\bin\" >nul || exit /b 1
copy /y "%OUT%\pbx.deps.json" "Pbx\bin\" >nul || exit /b 1
copy /y "%OUT%\pbx.runtimeconfig.json" "Pbx\bin\" >nul || exit /b 1
copy /y "%OUT%\Pbx.Core.dll" "Pbx\bin\" >nul || exit /b 1
copy /y "%OUT%\Microsoft.Build.Locator.dll" "Pbx\bin\" >nul || exit /b 1
rmdir /s /q "%OUT%"
echo OK: framework-dependent set in Pbx\bin\
exit /b 0

:place
set "ROOT=%~1"
if not defined ROOT (
    echo usage: release.bat place ^<opensim-root^> ^(an OpenSim checkout^) 1>&2
    exit /b 1
)
if not exist "%ROOT%\" (
    echo ERROR: not a directory: %ROOT% 1>&2
    exit /b 1
)
if not exist "Pbx\bin\pbx.dll" call :build_bins
if errorlevel 1 exit /b 1
if not exist "%ROOT%\bin" mkdir "%ROOT%\bin"
copy /y "Pbx\bin\pbx.exe" "%ROOT%\bin\" >nul || exit /b 1
copy /y "Pbx\bin\pbx.dll" "%ROOT%\bin\" >nul || exit /b 1
copy /y "Pbx\bin\pbx.deps.json" "%ROOT%\bin\" >nul || exit /b 1
copy /y "Pbx\bin\pbx.runtimeconfig.json" "%ROOT%\bin\" >nul || exit /b 1
copy /y "Pbx\bin\Pbx.Core.dll" "%ROOT%\bin\" >nul || exit /b 1
copy /y "Pbx\bin\Microsoft.Build.Locator.dll" "%ROOT%\bin\" >nul || exit /b 1
echo OK: placed framework-dependent Pbx set in %ROOT%\bin\
echo     invoke: dotnet bin\pbx.dll /file prebuild.xml   (or bin\pbx.exe /file prebuild.xml)
exit /b 0

:build_archives
echo ==^> Building self-contained single-file archives for: %RIDS%
where tar >nul 2>&1
if errorlevel 1 (
    echo ERROR: tar.exe not found - required for the linux/osx archives ^(Windows 10 1803+ ships bsdtar^) 1>&2
    exit /b 1
)
if not exist "%DIST%\stage" mkdir "%DIST%\stage"
del /q "%DIST%\pbx-%VERSION%-*.tar.gz" 2>nul
del /q "%DIST%\pbx-%VERSION%-*.zip" 2>nul
for %%r in (%RIDS%) do (
    echo     -^> %%r
    call :archive_one %%r
    if errorlevel 1 exit /b 1
)
rmdir /s /q "%DIST%\stage"
rmdir /s /q "%DIST%\single"
powershell -NoProfile -Command "Get-FileHash -Algorithm SHA256 '%DIST%\pbx-%VERSION%-*.tar.gz','%DIST%\pbx-%VERSION%-*.zip' | ForEach-Object { '{0}  {1}' -f $_.Hash.ToLower(), (Split-Path $_.Path -Leaf) }" > "%DIST%\SHA256SUMS"
if errorlevel 1 exit /b 1
echo OK: archives + SHA256SUMS in %DIST%\
exit /b 0

:archive_one
rem %1 = RID
set "RID=%~1"
set "AOUT=%DIST%\single\%RID%"
if exist "%AOUT%" rmdir /s /q "%AOUT%"
call :publish_rid %RID% true "%AOUT%"
if errorlevel 1 exit /b 1
set "EXE=pbx"
if "%RID:~0,3%"=="win" set "EXE=pbx.exe"
if not exist "%AOUT%\%EXE%" (
    echo ERROR: publish produced no %EXE% for %RID% 1>&2
    exit /b 1
)
set "STAGE=%DIST%\stage\pbx-%VERSION%-%RID%"
if exist "%STAGE%" rmdir /s /q "%STAGE%"
mkdir "%STAGE%"
copy /y "%AOUT%\%EXE%" "%STAGE%\" >nul || exit /b 1
xcopy /e /i /y /q "contrib\completion" "%STAGE%\completion" >nul || exit /b 1
if "%RID:~0,3%"=="win" goto :zip_archive
goto :tgz_archive

:zip_archive
powershell -NoProfile -Command "Compress-Archive -LiteralPath '%STAGE%' -DestinationPath '%DIST%\pbx-%VERSION%-%RID%.zip' -Force"
if errorlevel 1 exit /b 1
powershell -NoProfile -Command "Add-Type -AssemblyName System.IO.Compression.FileSystem; $z=[System.IO.Compression.ZipFile]::OpenRead('%DIST%\pbx-%VERSION%-%RID%.zip'); if (-not ($z.Entries | Where-Object { $_.FullName -like '*pbx.exe' })) { $z.Dispose(); exit 1 }; $z.Dispose()"
if errorlevel 1 (
    echo ERROR: win archive is missing pbx.exe 1>&2
    exit /b 1
)
goto :archive_done

:tgz_archive
tar -czf "%DIST%\pbx-%VERSION%-%RID%.tar.gz" -C "%DIST%\stage" "pbx-%VERSION%-%RID%"
if errorlevel 1 exit /b 1
tar -tzf "%DIST%\pbx-%VERSION%-%RID%.tar.gz" 2>nul | findstr /r "/pbx$" >nul
if errorlevel 1 (
    echo ERROR: %RID% archive is missing pbx 1>&2
    exit /b 1
)

:archive_done
exit /b 0

:publish_rid
rem %1=rid %2=self-contained %3=outdir
dotnet publish "%CLI%" -c Release -r %~1 --self-contained %~2 -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o "%~3" --nologo -v q
if errorlevel 1 exit /b 1
exit /b 0
