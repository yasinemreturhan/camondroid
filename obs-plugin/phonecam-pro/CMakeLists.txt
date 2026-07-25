cmake_minimum_required(VERSION 3.28)

project(phonecam-pro VERSION 0.1.0 LANGUAGES C)

include(CTest)

find_package(libobs REQUIRED)

add_library(phonecam-pro MODULE
  src/plugin-main.c
  src/phonecam-ports.c
)
target_compile_features(phonecam-pro PRIVATE c_std_17)
target_compile_definitions(phonecam-pro PRIVATE PHONECAM_PLUGIN_VERSION="${PROJECT_VERSION}")
target_compile_options(phonecam-pro PRIVATE
  $<$<C_COMPILER_ID:GNU,Clang>:-Wall -Wextra -Wpedantic -Werror>
  $<$<C_COMPILER_ID:MSVC>:/W4 /WX>
)
target_link_libraries(phonecam-pro PRIVATE OBS::libobs)
set_target_properties(phonecam-pro PROPERTIES PREFIX "")

if(WIN32)
  install(TARGETS phonecam-pro
    LIBRARY DESTINATION phonecam-pro/bin/64bit
    RUNTIME DESTINATION phonecam-pro/bin/64bit
  )
  install(DIRECTORY data/ DESTINATION phonecam-pro/data)
else()
  install(TARGETS phonecam-pro LIBRARY DESTINATION lib/obs-plugins)
  install(DIRECTORY data/ DESTINATION share/obs/obs-plugins/phonecam-pro)
endif()

if(BUILD_TESTING)
  add_executable(phonecam-port-tests tests/phonecam-ports-test.c src/phonecam-ports.c)
  target_compile_features(phonecam-port-tests PRIVATE c_std_17)
  target_compile_options(phonecam-port-tests PRIVATE
    $<$<C_COMPILER_ID:GNU,Clang>:-Wall -Wextra -Wpedantic -Werror>
    $<$<C_COMPILER_ID:MSVC>:/W4 /WX>
  )
  add_test(NAME phonecam-port-tests COMMAND phonecam-port-tests)

  set(PHONECAM_OBS_FFMPEG_MODULE "" CACHE FILEPATH "Path to the OBS FFmpeg plugin for the runtime smoke test")
  set(PHONECAM_OBS_FFMPEG_DATA "" CACHE PATH "Path to the OBS FFmpeg plugin data directory")
  if(PHONECAM_OBS_FFMPEG_MODULE AND PHONECAM_OBS_FFMPEG_DATA)
    add_executable(phonecam-obs-smoke tests/phonecam-obs-smoke.c)
    target_compile_features(phonecam-obs-smoke PRIVATE c_std_17)
    target_compile_options(phonecam-obs-smoke PRIVATE
      $<$<C_COMPILER_ID:GNU,Clang>:-Wall -Wextra -Wpedantic -Werror>
      $<$<C_COMPILER_ID:MSVC>:/W4 /WX>
    )
    target_link_libraries(phonecam-obs-smoke PRIVATE OBS::libobs)
    find_program(PHONECAM_XVFB_RUN xvfb-run)
    if(PHONECAM_XVFB_RUN)
      add_test(
        NAME phonecam-obs-smoke
        COMMAND "${PHONECAM_XVFB_RUN}" -a "$<TARGET_FILE:phonecam-obs-smoke>"
          "${PHONECAM_OBS_FFMPEG_MODULE}"
          "${PHONECAM_OBS_FFMPEG_DATA}"
          "$<TARGET_FILE:phonecam-pro>"
          "${CMAKE_CURRENT_SOURCE_DIR}/data"
      )
    else()
      add_test(
        NAME phonecam-obs-smoke
        COMMAND phonecam-obs-smoke
          "${PHONECAM_OBS_FFMPEG_MODULE}"
          "${PHONECAM_OBS_FFMPEG_DATA}"
          "$<TARGET_FILE:phonecam-pro>"
          "${CMAKE_CURRENT_SOURCE_DIR}/data"
      )
    endif()
  endif()
endif()
