@echo off
rem Runs cargo inside Visual Studio's x64 build environment, for shells where Rust can't find the MSVC linker by itself
rem (Git Bash's own "link" command shadows it, and some sandboxes hide Visual Studio's registration).
rem   cd native\yunet && ..\cargo-msvc.cmd build --release   (from the crate's folder, so cargo reads its .cargo\config.toml)
setlocal
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if exist "%VSWHERE%" for /f "usebackq tokens=*" %%i in (`"%VSWHERE%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VS=%%i"
rem vswhere finds nothing when Visual Studio's registration can't be read: try the usual folders.
if not defined VS for %%e in (BuildTools Community Professional Enterprise) do (
  if not defined VS if exist "%ProgramFiles%\Microsoft Visual Studio\2022\%%e\VC\Auxiliary\Build\vcvars64.bat" set "VS=%ProgramFiles%\Microsoft Visual Studio\2022\%%e"
  if not defined VS if exist "%ProgramFiles(x86)%\Microsoft Visual Studio\2022\%%e\VC\Auxiliary\Build\vcvars64.bat" set "VS=%ProgramFiles(x86)%\Microsoft Visual Studio\2022\%%e"
)
if not defined VS (
  echo Visual Studio's C++ build tools weren't found. Install the "Desktop development with C++" workload.
  exit /b 1
)
call "%VS%\VC\Auxiliary\Build\vcvars64.bat" >nul || exit /b 1
set "PATH=%USERPROFILE%\.cargo\bin;%PATH%"
cargo %*
