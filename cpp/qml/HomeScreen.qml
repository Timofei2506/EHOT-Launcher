import QtQuick
import QtQuick.Effects
import QtQuick.Shapes

// Главный экран — 1:1 с концептом: воксельный закат, приветствие, выбор версии,
// оранжевая «Играть», карточка Minecraft и раккун Енот.
Rectangle {
    id: root
    color: "#111216"

    property string mode: "idle"          // idle | launching
    property real loadProgress: 0.0
    signal toast(string message)

    // ── Фон: воксельная деревня на закате + затемнения под текст ──
    Image {
        id: bg
        anchors.fill: parent
        source: "qrc:/assets/home-bg.jpg"
        fillMode: Image.PreserveAspectCrop
        asynchronous: true
    }
    Rectangle { anchors.fill: parent; gradient: Gradient { GradientStop { position: 0; color: "#0F1015F4" } GradientStop { position: 0.48; color: "#0F101580" } GradientStop { position: 1; color: "#0F101500" } } }
    Rectangle { anchors.fill: parent; gradient: Gradient { GradientStop { position: 0; color: "#0D0E1200" } GradientStop { position: 1; color: "#0D0E12D9" } } }

    // Мягкое оранжевое свечение за маскотом
    Rectangle {
        width: 380; height: 380
        anchors.right: parent.right; anchors.bottom: parent.bottom
        anchors.rightMargin: -80; anchors.bottomMargin: -110
        radius: width / 2
        gradient: Gradient { GradientStop { position: 0; color: "#7A3A16" } GradientStop { position: 1; color: "#7A3A1600" } }
        opacity: 0.9
    }

    // Маскот справа, прижат к нижней кромке
    Image {
        id: raccoon
        source: "qrc:/assets/mascot-raccoon.png"
        anchors.right: parent.right
        anchors.bottom: parent.bottom
        anchors.rightMargin: 6
        height: Math.min(parent.height * 0.64, 420)
        fillMode: Image.PreserveAspectFit
        asynchronous: true
        opacity: root.mode === "launching" ? 0.28 : 1.0
        Behavior on opacity { NumberAnimation { duration: 240 } }
    }

    // ══════ Левая колонка: приветствие + выбор + Играть ══════
    Column {
        id: leftCol
        x: 44
        y: 40
        width: 585
        spacing: 18
        opacity: root.mode === "idle" ? 1.0 : 0.0
        visible: opacity > 0.02
        Behavior on opacity { NumberAnimation { duration: 180 } }

        Text {
            text: "Добро пожаловать!"
            color: "#FFFFFF"
            font.pixelSize: 33
            font.weight: Font.Black
            font.letterSpacing: -0.3
            font.family: "Segoe UI, Inter, Noto Sans, DejaVu Sans, sans-serif"
        }
        Text {
            text: "Выберите версию Minecraft и отправляйтесь в игру."
            color: "#C6C7CE"
            font.pixelSize: 13
            font.family: "Segoe UI, Inter, Noto Sans, DejaVu Sans, sans-serif"
            topPadding: -10
        }

        Row {
            spacing: 14

            // ── Карточка «Версия игры» с выпадающим списком ──
            Rectangle {
                id: versionCard
                width: 272; height: 108
                radius: 15
                color: "#1B1C22E6"
                border.color: dropdownOpen ? "#F07832" : "#2C2E36"
                border.width: dropdownOpen ? 1.6 : 1
                property bool dropdownOpen: false

                Column {
                    anchors.fill: parent
                    anchors.margins: 14
                    spacing: 7
                    Text {
                        text: "ВЕРСИЯ ИГРЫ"
                        color: "#8F9099"
                        font.pixelSize: 10
                        font.weight: Font.DemiBold
                        font.letterSpacing: 1.4
                    }
                    Row {
                        spacing: 8
                        Text {
                            id: versionValue
                            text: selectedVersion
                            color: "#FFFFFF"
                            font.pixelSize: 22
                            font.weight: Font.Bold
                        }
                        Icon {
                            y: 3
                            width: 16; height: 16
                            pathData: "M5 9l7 7 7-7"
                            strokeWidth: 2
                            color: "#B9BBC4"
                            rotation: versionCard.dropdownOpen ? 180 : 0
                            Behavior on rotation { NumberAnimation { duration: 140 } }
                        }
                    }
                }

                MouseArea {
                    anchors.fill: parent
                    cursorShape: Qt.PointingHandCursor
                    onClicked: versionCard.dropdownOpen = !versionCard.dropdownOpen
                }

                // Выпадающий список — настоящий, из официального манифеста Mojang
                Rectangle {
                    id: dropdown
                    visible: versionCard.dropdownOpen
                    z: 50
                    anchors.top: versionCard.bottom
                    anchors.topMargin: 8
                    width: versionCard.width
                    height: Math.min(6 * 44 + 12, versionList.contentHeight + 12)
                    radius: 13
                    color: "#1E1F26FA"
                    border.color: "#33353F"
                    border.width: 1
                    clip: true

                    ListView {
                        id: versionList
                        anchors.fill: parent
                        anchors.margins: 6
                        clip: true
                        model: versionsModel.releaseVersions
                        boundsBehavior: Flickable.StopAtBounds

                        delegate: Rectangle {
                            required property string modelData
                            width: versionList.width
                            height: 40
                            radius: 9
                            color: delegateMouse.containsMouse ? "#262732" : "transparent"

                            Row {
                                anchors.fill: parent
                                anchors.leftMargin: 12
                                anchors.rightMargin: 12
                                spacing: 10
                                Text {
                                    y: 11
                                    text: modelData
                                    color: "#EDEEEF"
                                    font.pixelSize: 14
                                    font.weight: Font.Normal
                                }
                                Item { width: 1 }
                                Text {
                                    y: 14
                                    visible: modelData === versionsModel.latestRelease
                                    text: "latest"
                                    color: "#FFB066"
                                    font.pixelSize: 10
                                    font.weight: Font.Bold
                                }
                            }
                            MouseArea {
                                id: delegateMouse
                                anchors.fill: parent
                                hoverEnabled: true
                                cursorShape: Qt.PointingHandCursor
                                onClicked: {
                                    root.userSelectedVersion = modelData
                                    versionCard.dropdownOpen = false
                                }
                            }
                        }
                    }
                }
            }

            // ── Карточка «Загрузчик» ──
            Rectangle {
                width: 291; height: 108
                radius: 15
                color: "#1B1C22E6"
                border.color: "#2C2E36"
                border.width: 1

                Column {
                    anchors.fill: parent
                    anchors.margins: 14
                    spacing: 10
                    Text {
                        text: "ЗАГРУЗЧИК"
                        color: "#8F9099"
                        font.pixelSize: 10
                        font.weight: Font.DemiBold
                        font.letterSpacing: 1.4
                    }
                    Row {
                        spacing: 7
                        Repeater {
                            model: [
                                { id: "vanilla", label: "Vanilla" },
                                { id: "optifine", label: "OptiFine" },
                                { id: "forge", label: "Forge" },
                                { id: "fabric", label: "Fabric" }
                            ]
                            delegate: Rectangle {
                                required property var modelData
                                readonly property bool selected: root.loader === modelData.id
                                width: loaderText.implicitWidth + 18
                                height: 30
                                radius: 9
                                gradient: Gradient {
                                    GradientStop { position: 0; color: parent.selected ? "#FF9A45" : "transparent" }
                                    GradientStop { position: 1; color: parent.selected ? "#D65A24" : "transparent" }
                                }
                                border.color: selected ? "#FF9A45" : "#3A3B45"
                                border.width: 1

                                Text {
                                    id: loaderText
                                    anchors.centerIn: parent
                                    text: parent.modelData.label
                                    color: parent.selected ? "#FFFFFF" : "#D7D8DE"
                                    font.pixelSize: 12
                                    font.weight: parent.selected ? Font.Bold : Font.Medium
                                }
                                MouseArea {
                                    anchors.fill: parent
                                    hoverEnabled: true
                                    cursorShape: Qt.PointingHandCursor
                                    onClicked: root.loader = parent.modelData.id
                                }
                            }
                        }
                    }
                }
            }
        }

        // ── Кнопка «Играть» с оранжевым свечением ──
        Item {
            width: 577; height: 64

            Rectangle {
                id: glow
                anchors.centerIn: parent
                width: playButton.width; height: playButton.height
                radius: 16
                color: "#F07832"
                opacity: 0.55
            }
            MultiEffect {
                anchors.fill: glow
                source: glow
                blurEnabled: true
                blur: 0.9
                blurMax: 36
                autoPaddingEnabled: true
            }

            Rectangle {
                id: playButton
                anchors.fill: parent
                radius: 15
                scale: playMouse.containsPress ? 0.985 : playMouse.containsMouse ? 1.02 : 1.0
                Behavior on scale { NumberAnimation { duration: 130; easing.type: Easing.OutCubic } }
                gradient: Gradient {
                    GradientStop { position: 0; color: playMouse.containsMouse ? "#FF9A45" : "#FF8A3C" }
                    GradientStop { position: 0.55; color: "#F07832" }
                    GradientStop { position: 1; color: "#D65A24" }
                }

                Row {
                    anchors.centerIn: parent
                    spacing: 12
                    Icon {
                        width: 22; height: 22
                        y: 0
                        filled: true
                        color: "#FFFFFF"
                        pathData: "M8 5.2 18.6 12 8 18.8z"
                    }
                    Text {
                        text: "Играть"
                        color: "#FFFFFF"
                        font.pixelSize: 18
                        font.weight: Font.Black
                        font.letterSpacing: 0.5
                    }
                }
                MouseArea {
                    id: playMouse
                    anchors.fill: parent
                    hoverEnabled: true
                    cursorShape: Qt.PointingHandCursor
                    onClicked: root.startDemoLaunch()
                }
            }
        }

        // ── Карточка «Minecraft 1.21.11 — что нового» ──
        Rectangle {
            width: 577; height: 92
            radius: 15
            color: "#1B1C22E6"
            border.color: "#2C2E36"
            border.width: 1

            Item {
                anchors.fill: parent
                anchors.margins: 13

                // Блок травы слева
                Shape {
                    width: 66; height: 66
                    y: 0
                    x: 0
                    preferredRendererType: Shape.CurveRenderer
                    ShapePath { fillGradient: LinearGradient { x1: 0; y1: 0; x2: 1; y2: 1; GradientStop { position: 0; color: "#6ED156" } GradientStop { position: 1; color: "#3F9B36" } }
                        strokeColor: "#2C6E28"; strokeWidth: 1.5
                        PathSvg { path: "M33 4 62 20 33 36 4 20z" } }
                    ShapePath { fillGradient: LinearGradient { x1: 0; y1: 0; x2: 0; y2: 1; GradientStop { position: 0; color: "#7B4E26" } GradientStop { position: 1; color: "#4E2E14" } }
                        strokeColor: "#38210F"; strokeWidth: 1.5
                        PathSvg { path: "M4 20v32l29 16V36z" } }
                    ShapePath { fillGradient: LinearGradient { x1: 0; y1: 0; x2: 0; y2: 1; GradientStop { position: 0; color: "#5E3A1E" } GradientStop { position: 1; color: "#33200E" } }
                        strokeColor: "#2A1A0C"; strokeWidth: 1.5
                        PathSvg { path: "M62 20v32l-29 16V36z" } }
                }

                Column {
                    x: 81
                    y: 13
                    spacing: 4
                    Text {
                        text: "Minecraft " + selectedVersion
                        color: "#FFFFFF"
                        font.pixelSize: 16
                        font.weight: Font.Bold
                    }
                    Text {
                        text: "Новые возможности и улучшения!"
                        color: "#9E9FA8"
                        font.pixelSize: 12
                    }
                }

                Row {
                    id: moreNews
                    x: parent.width - 118
                    y: 22
                    width: 112
                    height: 24
                    spacing: 5
                    Text {
                        y: 3
                        text: "Подробнее"
                        color: "#FF8A3C"
                        font.pixelSize: 13
                        font.weight: Font.Bold
                    }
                    Icon {
                        y: 3
                        width: 14; height: 14
                        pathData: "M9 6l6 6-6 6"
                        color: "#FF8A3C"
                        strokeWidth: 2
                    }
                    TapHandler {
                        onTapped: Qt.openUrlExternally("https://www.minecraft.net/article/minecraft-1-21-11")
                    }
                }
            }
        }
    }

    // ══════ Состояние запуска ══════
    Column {
        id: launchCol
        x: 44
        y: 96
        width: 585
        spacing: 16
        opacity: root.mode === "launching" ? 1.0 : 0.0
        visible: opacity > 0.02
        Behavior on opacity { NumberAnimation { duration: 200 } }

        Text {
            text: "Запуск Minecraft…"
            color: "#FFFFFF"
            font.pixelSize: 26
            font.weight: Font.Black
        }
        Text {
            id: launchDetail
            text: "Подготовка к игре · " + selectedVersion
            color: "#C6C7CE"
            font.pixelSize: 13
        }

        Rectangle {
            width: 470; height: 10
            radius: 5
            color: "#262932"
            Rectangle {
                height: parent.height
                radius: parent.radius
                width: parent.width * root.loadProgress
                gradient: Gradient {
                    GradientStop { position: 0; color: "#F07832" }
                    GradientStop { position: 1; color: "#FF9A45" }
                }
            }
        }
        Text {
            text: Math.round(root.loadProgress * 100) + "%"
            color: "#FFFFFF"
            font.pixelSize: 22
            font.weight: Font.Bold
        }
        Row {
            spacing: 8
            Rectangle {
                width: 26; height: 26; radius: 13
                y: 2
                color: "#2A2118"
                Text { anchors.centerIn: parent; text: "!"; color: "#FFB066"; font.pixelSize: 14; font.weight: Font.Black }
            }
            Text {
                y: 8
                text: "Совет: используйте OptiFine для лучшей производительности!"
                color: "#B9BBC4"
                font.pixelSize: 12
            }
        }
        Text {
            text: "прототип оболочки · демонстрационный прогресс, игра не запускается"
            color: "#6F7078"
            font.pixelSize: 10
            topPadding: 6
        }
    }

    // ── Состояние/данные ──
    property string loader: "vanilla"
    property string userSelectedVersion: ""
    readonly property string selectedVersion: userSelectedVersion !== "" ? userSelectedVersion
        : versionsModel.latestRelease !== "" ? versionsModel.latestRelease : "1.21.11"

    function startDemoLaunch() {
        if (mode === "launching")
            return;
        mode = "launching";
        loadProgress = 0.0;
        launchTimer.restart();
    }

    Timer {
        id: launchTimer
        interval: 33
        repeat: true
        onTriggered: {
            // Плавный «живой» прогресс с затуханием к 1.0
            root.loadProgress = Math.min(1.0, root.loadProgress + (1.0 - root.loadProgress) * 0.018 + 0.002);
            if (root.loadProgress >= 0.995) {
                launchTimer.stop();
                root.loadProgress = 1.0;
                finishTimer.restart();
            }
        }
    }

    Timer {
        id: finishTimer
        interval: 900
        onTriggered: {
            root.mode = "idle";
            root.loadProgress = 0.0;
            root.toast("Прототип: запуск игры появится после полного переезда на C++");
        }
    }
}
