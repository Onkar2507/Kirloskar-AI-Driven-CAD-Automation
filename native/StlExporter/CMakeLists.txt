cmake_minimum_required(VERSION 3.20)
project(StlExporter LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_CXX_EXTENSIONS OFF)

# Default to the user's existing OCCT 7.9.0 installation; can be overridden via -DOCCT_ROOT=...
set(OCCT_ROOT "C:/OCCT790/occt-vc144-64-with-debug" CACHE PATH "Path to OCCT 7.9.0 installation")
set(OCCT_INCLUDE_DIR "${OCCT_ROOT}/inc")
set(OCCT_LIB_DIR "${OCCT_ROOT}/win64/vc14/lib")
set(OCCT_BIN_DIR "${OCCT_ROOT}/win64/vc14/bin")

if(NOT EXISTS "${OCCT_INCLUDE_DIR}/BRepTools.hxx")
    message(FATAL_ERROR "OCCT headers not found at ${OCCT_INCLUDE_DIR}")
endif()

if(NOT EXISTS "${OCCT_LIB_DIR}/TKernel.lib")
    message(FATAL_ERROR "OCCT release import libraries not found at ${OCCT_LIB_DIR}")
endif()

# Validate OCCT 7.9.0 without linking through OpenCASCADE's imported targets directly,
# because the prebuilt OpenCASCADEFoundationClassesTargets.cmake in this package
# contains hardcoded CI paths (C:/work/occt/3rdparty-vc14-64/...).
set(OCCT_REQUIRED_LIBS
    TKernel
    TKMath
    TKBRep
    TKTopAlgo
    TKMesh
    TKShHealing
    TKDESTL
)

set(OCCT_LINK_LIBRARIES "")
foreach(_lib IN LISTS OCCT_REQUIRED_LIBS)
    set(_lib_path "${OCCT_LIB_DIR}/${_lib}.lib")
    if(NOT EXISTS "${_lib_path}")
        message(FATAL_ERROR "Required OCCT library missing: ${_lib_path}")
    endif()
    list(APPEND OCCT_LINK_LIBRARIES "${_lib_path}")
endforeach()

add_executable(StlExporter main.cpp)

target_include_directories(StlExporter PRIVATE "${OCCT_INCLUDE_DIR}")
target_link_libraries(StlExporter PRIVATE ${OCCT_LINK_LIBRARIES})

if(MSVC)
    target_compile_options(StlExporter PRIVATE
        /W4
        /EHsc
        /MP
    )
    target_compile_definitions(StlExporter PRIVATE
        _CRT_SECURE_NO_WARNINGS
        UNICODE
        _UNICODE
    )
    # Use the Release dynamic CRT (/MD) to match OCCT's win64/vc14/bin DLLs.
    set_property(TARGET StlExporter PROPERTY MSVC_RUNTIME_LIBRARY "MultiThreadedDLL")
endif()

message(STATUS "StlExporter configured against OCCT at: ${OCCT_ROOT}")
message(STATUS "  Include dir : ${OCCT_INCLUDE_DIR}")
message(STATUS "  Library dir : ${OCCT_LIB_DIR}")
message(STATUS "  Binary dir  : ${OCCT_BIN_DIR}")
