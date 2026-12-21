cmake_minimum_required(VERSION 3.21)

project(gomoku_engine VERSION 0.1.0 LANGUAGES C)

set(CMAKE_C_STANDARD 11)
set(CMAKE_C_STANDARD_REQUIRED ON)
set(CMAKE_C_EXTENSIONS OFF)
set(CMAKE_C_VISIBILITY_PRESET hidden)
set(CMAKE_VISIBILITY_INLINES_HIDDEN ON)

option(GOMOKU_ENABLE_SANITIZERS "Enable AddressSanitizer and UndefinedBehaviorSanitizer" OFF)
option(GOMOKU_BUILD_TESTS "Build CTest unit tests" ON)

function(gomoku_apply_strict_flags target_name)
  if(MSVC)
    target_compile_options(${target_name} PRIVATE /W4 /WX)
  else()
    target_compile_options(${target_name} PRIVATE -Wall -Wextra -Werror)
    if(GOMOKU_ENABLE_SANITIZERS)
      target_compile_options(${target_name} PRIVATE -fsanitize=address,undefined -fno-omit-frame-pointer)
      target_link_options(${target_name} PRIVATE -fsanitize=address,undefined)
    endif()
  endif()
endfunction()

# Static core library (linked by both shared C ABI library and CTest binaries)
add_library(gomoku_engine_core STATIC
  src/engine/board.c
  src/engine/eval.c
  src/engine/strategy_minimax.c
  src/engine/strategy_random.c
  src/engine/version.c
)
target_include_directories(gomoku_engine_core
  PUBLIC
    ${CMAKE_CURRENT_SOURCE_DIR}/include
  PRIVATE
    ${CMAKE_CURRENT_SOURCE_DIR}/src
)
target_compile_definitions(gomoku_engine_core PRIVATE
  GOMOKU_ENGINE_VERSION_STR="${PROJECT_VERSION}"
)
set_target_properties(gomoku_engine_core PROPERTIES POSITION_INDEPENDENT_CODE ON)
gomoku_apply_strict_flags(gomoku_engine_core)

# Shared C ABI library loaded by .NET via [LibraryImport("gomoku_engine")]
add_library(gomoku_engine SHARED
  src/api.c
)
target_link_libraries(gomoku_engine PRIVATE gomoku_engine_core)
target_include_directories(gomoku_engine
  PUBLIC
    ${CMAKE_CURRENT_SOURCE_DIR}/include
  PRIVATE
    ${CMAKE_CURRENT_SOURCE_DIR}/src
)
target_compile_definitions(gomoku_engine PRIVATE GOMOKU_ENGINE_EXPORTS)
if(WIN32)
  set_target_properties(gomoku_engine PROPERTIES PREFIX "")
endif()
gomoku_apply_strict_flags(gomoku_engine)

if(GOMOKU_BUILD_TESTS)
  enable_testing()
  add_executable(test_smoke tests/test_smoke.c)
  target_link_libraries(test_smoke PRIVATE gomoku_engine_core)
  target_include_directories(test_smoke PRIVATE ${CMAKE_CURRENT_SOURCE_DIR}/src)
  gomoku_apply_strict_flags(test_smoke)
  add_test(NAME smoke COMMAND test_smoke)

  add_executable(test_engine tests/test_engine.c src/api.c)
  target_link_libraries(test_engine PRIVATE gomoku_engine_core)
  target_include_directories(test_engine PRIVATE ${CMAKE_CURRENT_SOURCE_DIR}/src)
  target_compile_definitions(test_engine PRIVATE GOMOKU_ENGINE_EXPORTS)
  gomoku_apply_strict_flags(test_engine)
  add_test(NAME engine COMMAND test_engine)
endif()
