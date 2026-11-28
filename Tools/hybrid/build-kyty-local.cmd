@echo off
rem Builds kyty_gpu.dll from a Kyty checkout with Source\kyty-hybrid applied (and local changes), the way
rem build-kyty-pgo.cmd does, with paths taken from the environment instead of one PC's folders:
rem   KYTY_SRC        Kyty checkout              (required)
rem   KYTY_OUT        build folder               (default %KYTY_SRC%\_build-hybrid)
rem   KYTY_DLL_OUT    folder for kyty_gpu.dll    (default %KYTY_OUT%\dll)
rem   STREAMLINE_DIR  NVIDIA Streamline SDK 2.14.16 (include + external\ngx-sdk); empty: no DLSS / DLSS-G
rem   FFX_DIR         AMD FidelityFX SDK 2.4.0 Kits\FidelityFX folder; empty: no FSR
rem   LLVM_BIN        clang-cl / lld-link / llvm-lib folder (default C:\Program Files\LLVM\bin)
rem   VULKAN_SDK      Vulkan SDK (default C:\VulkanSDK\1.4.363.0)
rem Usage: build-kyty-local.cmd [configure|build|link|all]   (default all)
setlocal
if "%KYTY_SRC%"=="" ( echo KYTY_SRC is not set & exit /b 2 )
if "%KYTY_OUT%"=="" set "KYTY_OUT=%KYTY_SRC%\_build-hybrid"
if "%KYTY_DLL_OUT%"=="" set "KYTY_DLL_OUT=%KYTY_OUT%\dll"
if "%LLVM_BIN%"=="" set "LLVM_BIN=C:\Program Files\LLVM\bin"
if "%VULKAN_SDK%"=="" set "VULKAN_SDK=C:\VulkanSDK\1.4.363.0"
call "C:\Program Files (x86)\Microsoft Visual Studio\2022\BuildTools\VC\Auxiliary\Build\vcvars64.bat" >nul || exit /b 10
rem Git: 3rdparty\ffmpeg-core names its prebuilt package after its commit (git rev-parse).
set "PATH=%LLVM_BIN%;%VULKAN_SDK%\Bin;%ProgramFiles%\Git\cmd;%PATH%"
set "LLVM=%LLVM_BIN:\=/%"
set "SDKARGS="
if not "%STREAMLINE_DIR%"=="" set SDKARGS=%SDKARGS% -DKYTY_STREAMLINE_DIR="%STREAMLINE_DIR%" -DKYTY_NGX_SDK_DIR="%STREAMLINE_DIR%\external\ngx-sdk"
if not "%FFX_DIR%"=="" set SDKARGS=%SDKARGS% -DKYTY_FFX_SDK_DIR="%FFX_DIR%"
set "STEP=%1"
if "%STEP%"=="" set "STEP=all"
if "%STEP%"=="build" goto build
if "%STEP%"=="link" goto link
cmake -S "%KYTY_SRC%" -B "%KYTY_OUT%" -G Ninja ^
  -DCMAKE_BUILD_TYPE=Release ^
  -DCMAKE_C_COMPILER="%LLVM%/clang-cl.exe" -DCMAKE_CXX_COMPILER="%LLVM%/clang-cl.exe" ^
  -DCMAKE_LINKER="%LLVM%/lld-link.exe" -DCMAKE_AR="%LLVM%/llvm-lib.exe" ^
  -DKYTY_BUILD_LAUNCHER=OFF -DKYTY_EMULATOR_IPO=ON -DKYTY_CP_DIAGNOSTICS=OFF ^
  -DKYTY_PGO_USE="%KYTY_SRC:\=/%/tools/pgo/u59-int21-1.profdata" ^
  -DKYTY_BUILD_ORIGIN=Source -DKYTY_MARCH= %SDKARGS% || exit /b 11
if "%STEP%"=="configure" exit /b 0
:build
cmake --build "%KYTY_OUT%" --target kyty_emulator --parallel %NUMBER_OF_PROCESSORS% || exit /b 12
if "%STEP%"=="build" exit /b 0
:link
if not exist "%KYTY_DLL_OUT%" mkdir "%KYTY_DLL_OUT%"
python -I "%KYTY_SRC%\tools\hybrid\build_kyty_gpu.py" "%KYTY_OUT%" "%KYTY_DLL_OUT%" || exit /b 13
exit /b 0
