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

option(GS_BUILD_GEOMETRY_EXPORT "Build the standalone Geant4 geometry exporter" ON)
option(GS_BUILD_RUN_GEOMETRY_IDENTITY "Include constructed geometry identity in trace metadata" ON)
option(GS_TEST_RUN_GEOMETRY_DIAGNOSTICS "Allow native tests to log run descriptors" OFF)
if(GS_BUILD_GEOMETRY_EXPORT OR GS_BUILD_RUN_GEOMETRY_IDENTITY)
  set(geometry_inputs
    src/DetectorConstruction.cc src/ExpandedDetectorGeometry.cc
    include/DetectorConstruction.hh include/DetectorConfig.hh include/SourcePlacement.hh
    include/SimConfig.hh include/SimpleJson.hh
    geometry/WorldDescriptor.cc geometry/WorldDescriptor.hh geometry/SceneJson.cc geometry/SceneJson.hh)
  set(geometry_hashes "")
  foreach(input IN LISTS geometry_inputs)
    set_property(DIRECTORY APPEND PROPERTY CMAKE_CONFIGURE_DEPENDS "${input}")
    file(SHA256 "${CMAKE_CURRENT_SOURCE_DIR}/${input}" input_hash)
    string(APPEND geometry_hashes "${input_hash}")
  endforeach()
  string(SHA256 geometry_build "${geometry_hashes}")

  add_library(g4_world_descriptor STATIC geometry/WorldDescriptor.cc geometry/SceneJson.cc)
  target_compile_definitions(g4_world_descriptor PRIVATE GS_GEOMETRY_BUILD="${geometry_build}")
  target_include_directories(g4_world_descriptor PUBLIC geometry include)
  target_link_libraries(g4_world_descriptor PUBLIC Geant4::G4geometry Geant4::G4materials)
  if(WIN32)
    target_link_libraries(g4_world_descriptor PRIVATE bcrypt)
  else()
    find_package(OpenSSL REQUIRED COMPONENTS Crypto)
    target_link_libraries(g4_world_descriptor PRIVATE OpenSSL::Crypto)
  endif()

endif()

if(GS_BUILD_RUN_GEOMETRY_IDENTITY)
  target_link_libraries(${PROJECT_NAME} PRIVATE g4_world_descriptor)
  target_compile_definitions(${PROJECT_NAME} PRIVATE GS_RUN_GEOMETRY_IDENTITY)
  if(BUILD_TESTING AND GS_TEST_RUN_GEOMETRY_DIAGNOSTICS)
    target_compile_definitions(${PROJECT_NAME} PRIVATE GS_TEST_RUN_GEOMETRY_DIAGNOSTICS)
  endif()
endif()

if(GS_BUILD_GEOMETRY_EXPORT)
  add_executable(g4_geometry_export geometry/GeometryExport.cc geometry/GeometryMesh.cc
    src/DetectorConstruction.cc src/ExpandedDetectorGeometry.cc)
  target_link_libraries(g4_geometry_export PRIVATE g4_world_descriptor Geant4::G4graphics_reps Geant4::G4run)
endif()

if(BUILD_TESTING)
  if(GS_BUILD_GEOMETRY_EXPORT)
    add_executable(geometry_export_test tests/GeometryExportTest.cc geometry/GeometryMesh.cc
      src/DetectorConstruction.cc src/ExpandedDetectorGeometry.cc)
    target_link_libraries(geometry_export_test PRIVATE g4_world_descriptor Geant4::G4graphics_reps Geant4::G4run)
    set(fixtures "${PROJECT_SOURCE_DIR}/../../../tests/fixtures")
    foreach(steps IN ITEMS 48 96 192)
      add_test(NAME geometry_export_vial_${steps} COMMAND geometry_export_test vial
        "${fixtures}/geometry-export-audit.json" ${steps})
    endforeach()
    add_test(NAME geometry_export_hpge COMMAND geometry_export_test hpge)
    add_test(NAME geometry_export_foil_normal COMMAND geometry_export_test foil "${fixtures}/type-m-foil.json" normal)
    add_test(NAME geometry_export_foil_inverted COMMAND geometry_export_test foil "${fixtures}/type-m-foil.json" inverted)
    add_test(NAME geometry_export_well_floor COMMAND geometry_export_test well 0.1 0.5)
    add_test(NAME geometry_export_well_nominal COMMAND geometry_export_test well 15 15)
    add_test(NAME geometry_export_mesh_failures COMMAND geometry_export_test mesh-failures)
    add_test(NAME geometry_export_hierarchy COMMAND geometry_export_test hierarchy)
    add_test(NAME constructed_world_fingerprint_changes COMMAND geometry_export_test fingerprint-changes)
  endif()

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
