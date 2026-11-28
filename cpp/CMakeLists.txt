cmake_minimum_required(VERSION 3.22)
project(EHOTLauncherPrototype VERSION 0.7.0 LANGUAGES CXX)

set(CMAKE_CXX_STANDARD 20)
set(CMAKE_CXX_STANDARD_REQUIRED ON)
set(CMAKE_AUTOMOC ON)
set(CMAKE_AUTORCC ON)

find_package(Qt6 REQUIRED COMPONENTS Quick Network Gui Qml)

qt_standard_project_setup(REQUIRES 6.5)

qt_add_executable(ehot-launcher-prototype
    src/main.cpp
    src/VersionsModel.cpp
    src/VersionsModel.h
    src/SkinPreviewItem.cpp
    src/SkinPreviewItem.h
    src/SkinFetcher.cpp
    src/SkinFetcher.h
    resources.qrc
)

target_link_libraries(ehot-launcher-prototype PRIVATE Qt6::Quick Qt6::Network Qt6::Gui Qt6::Qml)

set_target_properties(ehot-launcher-prototype PROPERTIES
    WIN32_EXECUTABLE TRUE
    MACOSX_BUNDLE TRUE
)
