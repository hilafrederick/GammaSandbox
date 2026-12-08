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
  add_executable(foil_disk_geometry_test tests/FoilDiskGeometryTest.cc
    src/DetectorConstruction.cc src/ExpandedDetectorGeometry.cc src/PrimaryGeneratorAction.cc)
  target_include_directories(foil_disk_geometry_test PRIVATE "${PROJECT_SOURCE_DIR}/include" ${Geant4_INCLUDE_DIRS})
  target_link_libraries(foil_disk_geometry_test PRIVATE ${Geant4_LIBRARIES})
  add_test(NAME foil_disk_geometry_and_sampling COMMAND foil_disk_geometry_test
    "${PROJECT_SOURCE_DIR}/../../../tests/fixtures/type-m-foil.json")
  add_executable(custom_env_geometry_test tests/CustomEnvGeometryTest.cc
    src/DetectorConstruction.cc src/ExpandedDetectorGeometry.cc)
  target_include_directories(custom_env_geometry_test PRIVATE "${PROJECT_SOURCE_DIR}/include" ${Geant4_INCLUDE_DIRS})
  target_link_libraries(custom_env_geometry_test PRIVATE ${Geant4_LIBRARIES})
  add_test(NAME custom_env_geometry_and_materials COMMAND custom_env_geometry_test)
  add_executable(correlated_gamma_test tests/CorrelatedGammaTest.cc ${SOURCES} ${HEADERS})
  target_include_directories(correlated_gamma_test PRIVATE "${PROJECT_SOURCE_DIR}/include" ${Geant4_INCLUDE_DIRS})
  target_link_libraries(correlated_gamma_test PRIVATE ${Geant4_LIBRARIES})
  add_test(NAME correlated_gamma_angular_distribution COMMAND correlated_gamma_test)
endif()
