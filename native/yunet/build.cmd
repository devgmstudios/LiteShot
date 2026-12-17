@echo off
rem Builds liteshot_yunet.dll (YuNet on OpenCV 5's DNN engine) into native\yunet\build. The first run fetches OpenCV
rem 5.1.0's source with git and builds only what face detection needs, statically, with every optional extra that could
rem bring in other code (ONNX Runtime, OpenVINO, Intel IPP, OpenCL, CUDA, tracing, codecs) switched off; that takes
rem several minutes. Later runs only rebuild yunet.cpp. Needs Visual Studio's C++ tools (with their CMake) and git.
setlocal
set "D=%~dp0"
set "OPENCV_TAG=5.1.0"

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
set "CMAKE=%VS%\Common7\IDE\CommonExtensions\Microsoft\CMake\CMake\bin\cmake.exe"
set "PATH=%VS%\Common7\IDE\CommonExtensions\Microsoft\CMake\Ninja;%PATH%"
if not exist "%CMAKE%" (
  echo CMake wasn't found in Visual Studio. Add "C++ CMake tools for Windows" to the C++ workload.
  exit /b 1
)

set "OPENCV=%D%opencv"
set "OPENCV_LIBS=%OPENCV%\install\x64\vc17\staticlib"
if not exist "%OPENCV_LIBS%\opencv_dnn510.lib" (
  if not exist "%OPENCV%\src\CMakeLists.txt" (
    git clone --quiet --depth 1 --branch %OPENCV_TAG% https://github.com/opencv/opencv.git "%OPENCV%\src" || exit /b 1
  )
  "%CMAKE%" -S "%OPENCV%\src" -B "%OPENCV%\build" -G Ninja -DCMAKE_BUILD_TYPE=Release "-DCMAKE_INSTALL_PREFIX=%OPENCV%\install" ^
    -DBUILD_LIST=core,imgproc,geometry,dnn -DBUILD_SHARED_LIBS=OFF -DBUILD_WITH_STATIC_CRT=ON ^
    -DWITH_ONNXRUNTIME=OFF -DWITH_OPENVINO=OFF -DWITH_INF_ENGINE=OFF -DWITH_IPP=OFF -DWITH_OPENCL=OFF -DWITH_CUDA=OFF ^
    -DWITH_ITT=OFF -DCV_TRACE=OFF -DWITH_EIGEN=OFF -DWITH_LAPACK=OFF -DWITH_OPENMP=OFF -DWITH_TBB=OFF -DWITH_ADE=OFF ^
    -DWITH_VULKAN=OFF -DWITH_KLEIDICV=OFF -DWITH_FASTCV=OFF -DWITH_DIRECTX=OFF -DWITH_VA=OFF -DWITH_VA_INTEL=OFF ^
    -DWITH_HARFBUZZ=OFF -DWITH_FFMPEG=OFF -DWITH_MSMF=OFF -DWITH_DSHOW=OFF -DWITH_WIN32UI=OFF -DWITH_PNG=OFF -DWITH_JPEG=OFF ^
    -DWITH_TIFF=OFF -DWITH_WEBP=OFF -DWITH_OPENEXR=OFF -DWITH_OPENJPEG=OFF -DWITH_JASPER=OFF -DWITH_IMGCODEC_HDR=OFF ^
    -DWITH_FLATBUFFERS=OFF -DWITH_TIMVX=OFF -DWITH_HALIDE=OFF -DWITH_WEBNN=OFF -DOPENCV_DNN_OPENCL=OFF ^
    -DWITH_PROTOBUF=ON -DBUILD_PROTOBUF=ON -DBUILD_TESTS=OFF -DBUILD_PERF_TESTS=OFF -DBUILD_EXAMPLES=OFF -DBUILD_DOCS=OFF ^
    -DBUILD_opencv_apps=OFF -DBUILD_JAVA=OFF -DBUILD_opencv_python3=OFF -DBUILD_opencv_python_bindings_generator=OFF ^
    -DBUILD_opencv_java_bindings_generator=OFF -DBUILD_opencv_js_bindings_generator=OFF ^
    -DBUILD_opencv_objc_bindings_generator=OFF -DOPENCV_GENERATE_PKGCONFIG=OFF || exit /b 1
  "%CMAKE%" --build "%OPENCV%\build" --target install || exit /b 1
)

"%CMAKE%" -S "%D%." -B "%D%build" -G Ninja -DCMAKE_BUILD_TYPE=Release "-DOPENCV_DIR=%OPENCV_LIBS%" || exit /b 1
"%CMAKE%" --build "%D%build" || exit /b 1
