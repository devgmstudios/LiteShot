# liteshot_yunet.dll: YuNet on OpenCV 5's DNN engine, linked statically (see build.cmd for how OpenCV is built).
cmake_minimum_required(VERSION 3.20)
project(liteshot_yunet CXX)
set(CMAKE_CXX_STANDARD 17)
set(CMAKE_MSVC_RUNTIME_LIBRARY "MultiThreaded")   # static C runtime: no Visual C++ runtime needed
find_package(OpenCV 5.1 REQUIRED COMPONENTS core dnn PATHS "${OPENCV_DIR}" NO_DEFAULT_PATH)
add_library(liteshot_yunet SHARED yunet.cpp)
target_link_libraries(liteshot_yunet PRIVATE ${OpenCV_LIBS})
