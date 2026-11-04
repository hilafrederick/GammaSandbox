cmake_minimum_required(VERSION 3.16...3.27)
project(g4_worker_nai LANGUAGES CXX)
include(CTest)

set(CMAKE_CXX_STANDARD 17)
set(CMAKE_CXX_STANDARD_REQUIRED ON)

# Headless configuration: only core Geant4 required (no Qt, OpenGL, or UI executives)
find_package(Geant4 REQUIRED)
include(${Geant4_USE_FILE})

file(GLOB_RECURSE SOURCES "${PROJECT_SOURCE_DIR}/src/*.cc")
file(GLOB_RECURSE HEADERS "${PROJECT_SOURCE_DIR}/include/*.hh")

add_executable(${PROJECT_NAME} 
  main.cc
  ${SOURCES}
  ${HEADERS}
)

target_include_directories(${PROJECT_NAME} PRIVATE
  ${PROJECT_SOURCE_DIR}/include
  ${Geant4_INCLUDE_DIRS}
)

target_link_libraries(${PROJECT_NAME} PRIVATE
  ${Geant4_LIBRARIES}
)

if(BUILD_TESTING)
  add_executable(decay_window_test tests/DecayWindowTest.cc)
  target_include_directories(decay_window_test PRIVATE "${PROJECT_SOURCE_DIR}/include")
  add_test(NAME decay_window_boundaries COMMAND decay_window_test)
  add_executable(detector_config_test tests/DetectorConfigTest.cc)
  target_include_directories(detector_config_test PRIVATE "${PROJECT_SOURCE_DIR}/include")
  add_test(NAME detector_copper_cup_geometry COMMAND detector_config_test)
endif()
