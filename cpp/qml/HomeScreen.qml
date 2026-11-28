import QtQuick
import QtQuick.Effects
import QtQuick.Shapes
import QtQuick.Particles
import EHOT.Controls 1.0

// Главный экран по новому концепту: большой мир слева, живой скин справа.
// Поднимающиеся искры, стеклянные карточки, настоящий 3D-превью скина.
Item {
    id: root
    signal toast(string message)
    signal navigate(string key)

    property string mode: "idle"          // idle | launching
    property real loadProgress: 0.0
    property string loader: "fabric"      // vanilla | optifine | forge | fabric
    property bool favorite: false
    property int skinIndex: 0
    property string currentSkin: "qrc:/assets/skins/enot.png"
    property string currentFace: "qrc:/assets/skins/enot_face.png"
    readonly property var skinCycle: [
        { skin: "qrc:/assets/skins/enot.png", face: "qrc:/assets/skins/enot_face.png" },
        { skin: "qrc:/assets/skins/lis.png",  face: "qrc:/assets/skins/lis_face.png" },
        { skin: "qrc:/assets/skins/cave.png", face: "qrc:/assets/skins/cave_face.png" }
    ]

    readonly property string selectedVersion: userSelectedVersion !== "" ? userSelectedVersion
        : versionsModel.latestRelease !== "" ? versionsModel.latestRelease : "1.21.11"
    property string userSelectedVersion: ""

    readonly property var loaders: [
        { id: "vanilla", label: "Vanilla" },
        { id: "optifine", label: "OptiFine" },
        { id: "forge", label: "Forge" },
        { id: "fabric", label: "Fabric" }
    ]

    // ══════════ Частицы: летящие искры ══════════
    ParticleSystem { id: embers }
    Emitter {
        system: embers
        anchors.left: parent.left; anchors.right: parent.right
        anchors.bottom: parent.bottom
        height: 90
        emitRate: 14
        lifeSpan: 4200
        lifeSpanVariation: 1800
        size: 5; sizeVariation: 4; endSize: 0
        velocity: AngleDirection { angle: -90; angleVariation: 22; magnitude: 55; magnitudeVariation: 45 }
        acceleration: PointDirection { x: 9; y: -4 }
        z: 1
    }
    ImageParticle {
        system: embers
        source: "qrc:/assets/ember.png"
        color: "#FFB066"
        colorVariation: 0.25
        alpha: 0.9
        alphaVariation: 0.4
        z: 1
    }

    // ══════════ Левая колонка ══════════
    Column {
        id: leftCol
        x: 34
        y: 44
        width: 580
        spacing: 13
        z: 2
        opacity: root.mode === "idle" ? 1.0 : 0.0
        visible: opacity > 0.02
        Behavior on opacity { NumberAnimation { duration: 180 } }

        Text {
            text: "Minecraft"
            color: "#FFFFFF"
            font.pixelSize: 54
            font.weight: Font.Black
            font.letterSpacing: -1
            font.family: "Segoe UI, Inter, Noto Sans, DejaVu Sans, sans-serif"
            style: Text.Outline
            styleColor: "#40000000"
        }
        Text {
            text: "Бесконечные приключения в твоих руках"
            color: "#E7E7EB"
            font.pixelSize: 15
            font.letterSpacing: 0.2
            leftPadding: 2
        }

        Item { width: 1; height: 10 }

        // ── Большая оранжевая «Играть» со свечением ──
        Item {
            id: playWrap
            width: 232; height: 62

            Rectangle {
                id: glow
                anchors.centerIn: parent
                width: playButton.width; height: playButton.height
                radius: 17
                color: "#F07832"
                opacity: 0.75
            }
            MultiEffect {
                anchors.fill: glow
                source: glow
                blurEnabled: true
                blur: 0.9
                blurMax: 34
                autoPaddingEnabled: true
            }
            Rectangle {
                id: playButton
                anchors.fill: parent
                radius: 17
                scale: playMouse.containsPress ? 0.96 : playMouse.containsMouse ? 1.03 : 1.0
                Behavior on scale { NumberAnimation { duration: 130; easing.type: Easing.OutCubic } }
                gradient: Gradient {
                    GradientStop { position: 0; color: playMouse.containsMouse ? "#FF9440" : "#FF8A3C" }
                    GradientStop { position: 0.5; color: "#F07832" }
                    GradientStop { position: 1; color: "#D65A24" }
                }
                Rectangle { // верхний блик
                    anchors.left: parent.left; anchors.right: parent.right; anchors.top: parent.top
                    anchors.margins: 1.5
                    height: parent.height * 0.46
                    radius: parent.radius - 1.5
                    gradient: Gradient {
                        GradientStop { position: 0; color: "#3DFFFFFF" }
                        GradientStop { position: 1; color: "#00FFFFFF" }
                    }
                }

                Row {
                    anchors.centerIn: parent
                    spacing: 12
                    Text {
                        anchors.verticalCenter: parent.verticalCenter
                        text: "Играть"
                        color: "#FFFFFF"
                        font.pixelSize: 21
                        font.weight: Font.Black
                        font.letterSpacing: 0.6
                        style: Text.Raised
                        styleColor: "#59180A00"
                    }
                    Icon {
                        anchors.verticalCenter: parent.verticalCenter
                        width: 20; height: 20
                        filled: true
                        color: "#FFFFFF"
                        pathData: "M8 5.2 18.6 12 8 18.8z"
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

        // ── Версия / Загрузчик / настройки / избранное ──
        Row {
            spacing: 8

            // Версия
            Rectangle {
                id: versionPill
                width: 142; height: 38
                radius: 11
                color: "#F6191922"
                border.color: dropdownOpen ? "#FF9A45" : "#3B3C46"
                border.width: 1
                property bool dropdownOpen: false

                Row {
                    anchors.centerIn: parent
                    spacing: 6
                    Text {
                        text: "Версия:"
                        color: "#8F9099"
                        font.pixelSize: 11
                        anchors.verticalCenter: parent.verticalCenter
                    }
                    Text {
                        id: versionValue
                        text: selectedVersion
                        color: "#FFFFFF"
                        font.pixelSize: 13
                        font.weight: Font.Bold
                        anchors.verticalCenter: parent.verticalCenter
                    }
                    Icon {
                        anchors.verticalCenter: parent.verticalCenter
                        width: 12; height: 12
                        pathData: "M5 9l7 7 7-7"
                        strokeWidth: 2
                        color: "#B9BBC4"
                        rotation: versionPill.dropdownOpen ? 180 : 0
                        Behavior on rotation { NumberAnimation { duration: 130 } }
                    }
                }
                MouseArea {
                    anchors.fill: parent
                    cursorShape: Qt.PointingHandCursor
                    onClicked: versionPill.dropdownOpen = !versionPill.dropdownOpen
                }

                // Выпадающий список версий (настоящий манифест Mojang)
                Rectangle {
                    id: dropdown
                    visible: versionPill.dropdownOpen
                    z: 60
                    anchors.top: parent.bottom
                    anchors.topMargin: 6
                    width: 168
                    height: Math.min(6 * 34 + 10, versionList.contentHeight + 10)
                    radius: 12
                    color: "#FA1F2027"
                    border.color: "#37383F"
                    border.width: 1
                    clip: true

                    ListView {
                        id: versionList
                        anchors.fill: parent
                        anchors.margins: 5
                        clip: true
                        model: versionsModel.releaseVersions
                        boundsBehavior: Flickable.StopAtBounds

                        delegate: Rectangle {
                            required property string modelData
                            width: versionList.width
                            height: 32
                            radius: 7
                            color: vm.containsMouse ? "#2A2B34" : "transparent"

                            Row {
                                anchors.fill: parent
                                anchors.leftMargin: 9
                                anchors.rightMargin: 9
                                spacing: 6
                                Text {
                                    anchors.verticalCenter: parent.verticalCenter
                                    text: modelData
                                    color: "#EDEEEF"
                                    font.pixelSize: 12
                                }
                                Item { width: 1 }
                                Text {
                                    anchors.verticalCenter: parent.verticalCenter
                                    visible: modelData === versionsModel.latestRelease
                                    text: "latest"
                                    color: "#FFB066"
                                    font.pixelSize: 9
                                    font.weight: Font.Bold
                                }
                            }
                            MouseArea {
                                id: vm
                                anchors.fill: parent
                                hoverEnabled: true
                                cursorShape: Qt.PointingHandCursor
                                onClicked: {
                                    root.userSelectedVersion = modelData
                                    versionPill.dropdownOpen = false
                                }
                            }
                        }
                    }
                }
            }

            // Загрузчик — клик переключает
            Rectangle {
                id: loaderPill
                width: 156; height: 38
                radius: 11
                color: "#F6191922"
                border.color: "#3B3C46"
                border.width: 1

                Row {
                    anchors.centerIn: parent
                    spacing: 6
                    Text {
                        text: "Загрузчик:"
                        color: "#8F9099"
                        font.pixelSize: 11
                        anchors.verticalCenter: parent.verticalCenter
                    }
                    Text {
                        text: loaderLabel
                        color: "#FFFFFF"
                        font.pixelSize: 12
                        font.weight: Font.Bold
                        anchors.verticalCenter: parent.verticalCenter
                    }
                }
                MouseArea {
                    anchors.fill: parent
                    cursorShape: Qt.PointingHandCursor
                    onClicked: root.cycleLoader()
                }
            }

            // Настройки → раздел
            Rectangle {
                width: 38; height: 38
                radius: 11
                color: gearMouse.containsMouse ? "#23242C" : "#E01C1B22"
                border.color: "#33343E"
                border.width: 1
                Behavior on color { ColorAnimation { duration: 110 } }
                Icon {
                    anchors.centerIn: parent
                    width: 18; height: 18
                    pathData: "M12 8.6a3.4 3.4 0 1 1 0 6.8 3.4 3.4 0 0 1 0-6.8zM19.2 12c0-.5 0-1-.1-1.4l2-1.4-1.9-3.3-2.3.9c-.7-.5-1.4-.9-2.2-1.2L14.3 3h-3.9l-.4 2.6c-.8.3-1.5.7-2.2 1.2l-2.3-.9-1.9 3.3 2 1.4c-.1.4-.1.9-.1 1.4s0 1 .1 1.4l-2 1.4 1.9 3.3 2.3-.9c.7.5 1.4.9 2.2 1.2l.4 2.6h3.9l.4-2.6c.8-.3 1.5-.7 2.2-1.2l2.3.9 1.9-3.3-2-1.4c.1-.4.1-.9.1-1.4z"
                    strokeWidth: 1.5
                    color: "#C9CAD0"
                }
                MouseArea {
                    id: gearMouse
                    anchors.fill: parent
                    hoverEnabled: true
                    cursorShape: Qt.PointingHandCursor
                    onClicked: root.navigate("settings")
                }
            }

            // Избранное
            Rectangle {
                width: 38; height: 38
                radius: 11
                color: starMouse.containsMouse ? "#23242C" : "#E01C1B22"
                border.color: root.favorite ? "#F0A53C" : "#33343E"
                border.width: 1
                Behavior on border.color { ColorAnimation { duration: 120 } }
                Icon {
                    anchors.centerIn: parent
                    width: 18; height: 18
                    filled: root.favorite
                    pathData: "M12 3l2.7 5.6 6.1.8-4.5 4.3 1.1 6.1L12 17l-5.4 2.8 1.1-6.1L3.2 9.4l6.1-.8z"
                    strokeWidth: 1.5
                    color: root.favorite ? "#FFB84D" : "#C9CAD0"
                }
                MouseArea {
                    id: starMouse
                    anchors.fill: parent
                    hoverEnabled: true
                    cursorShape: Qt.PointingHandCursor
                    onClicked: {
                        root.favorite = !root.favorite
                        root.toast(root.favorite ? "Версия " + selectedVersion + " добавлена в избранное" : "Убрано из избранного")
                    }
                }
            }
        }

        // ── Популярные моды ──
        Item { width: 1; height: 8 }

        Row {
            width: 570
            Text {
                text: "Популярные моды"
                color: "#FFFFFF"
                font.pixelSize: 16
                font.weight: Font.Bold
            }
            Item { width: 210; height: 1 }
            Row {
                spacing: 5
                anchors.verticalCenter: parent.verticalCenter
                Text {
                    text: "Показать все"
                    color: "#FF8A3C"
                    font.pixelSize: 11
                    font.weight: Font.Bold
                    anchors.verticalCenter: parent.verticalCenter
                }
                Icon {
                    width: 12; height: 12
                    pathData: "M5 12h14M13 6l6 6-6 6"
                    strokeWidth: 2
                    color: "#FF8A3C"
                    anchors.verticalCenter: parent.verticalCenter
                }
                TapHandler { onTapped: root.navigate("mods") }
            }
        }

        Row {
            spacing: 9

            Repeater {
                model: [
                    { name: "Sodium", dl: "12.5M", g0: "#3FBE5A", g1: "#1E7A2E", glyph: "flame" },
                    { name: "Iris Shaders", dl: "8.7M", g0: "#B95BF0", g1: "#6E2EA8", glyph: "flower" },
                    { name: "Xaero's Minimap", dl: "7.1M", g0: "#38C7D8", g1: "#146E7E", glyph: "map" },
                    { name: "JourneyMap", dl: "6.4M", g0: "#F09A3E", g1: "#8A4A12", glyph: "mountain" }
                ]
                delegate: Rectangle {
                    required property var modelData
                    width: 132; height: 96
                    radius: 13
                    color: "#E01C1B22"
                    border.color: cardMouse.containsMouse ? "#FF8A3C" : "#2E2F38"
                    border.width: 1
                    y: cardMouse.containsMouse ? -2 : 0
                    Behavior on border.color { ColorAnimation { duration: 120 } }
                    Behavior on y { NumberAnimation { duration: 120; easing.type: Easing.OutCubic } }

                    Column {
                        anchors.centerIn: parent
                        spacing: 6

                        Rectangle {
                            width: 42; height: 42
                            radius: 10
                            anchors.horizontalCenter: parent.horizontalCenter
                            gradient: Gradient {
                                GradientStop { position: 0; color: modelData.g0 }
                                GradientStop { position: 1; color: modelData.g1 }
                            }
                            // Глиф мода
                            Shape {
                                anchors.centerIn: parent
                                width: 22; height: 22
                                preferredRendererType: Shape.CurveRenderer
                                visible: modelData.glyph === "flame"
                                ShapePath {
                                    fillColor: "#FFFFFF"; strokeColor: "transparent"
                                    PathSvg { path: "M11 2c1.5 4.5-3 5.5-3 9.5a4.2 4.2 0 0 0 8.4 0c0-2-1-3.2-1-3.2s-.3 1.5-1.9 1.5c.3-3-1-6.2-2.5-7.8z" }
                                }
                            }
                            Item {
                                anchors.centerIn: parent
                                width: 22; height: 22
                                visible: modelData.glyph === "flower"
                                Repeater {
                                    model: 6
                                    delegate: Rectangle {
                                        required property int index
                                        width: 8; height: 10
                                        radius: 4
                                        color: "#FFFFFF"
                                        x: 11 - 4; y: 11 - 12
                                        transform: Rotation {
                                            origin.x: 4; origin.y: 12
                                            angle: index * 60
                                        }
                                    }
                                }
                                Rectangle { width: 7; height: 7; radius: 3.5; color: "#FFE066"; anchors.centerIn: parent }
                            }
                            Shape {
                                anchors.centerIn: parent
                                width: 24; height: 24
                                preferredRendererType: Shape.CurveRenderer
                                visible: modelData.glyph === "map"
                                ShapePath {
                                    fillColor: "transparent"; strokeColor: "#FFFFFF"; strokeWidth: 1.5
                                    capStyle: ShapePath.RoundCap; joinStyle: ShapePath.RoundJoin
                                    PathSvg { path: "M4 6l5.3-2 5.4 2 5.3-2v14l-5.3 2-5.4-2-5.3 2zM9.3 4v14M14.7 6v14" }
                                }
                            }
                            Shape {
                                anchors.centerIn: parent
                                width: 24; height: 24
                                preferredRendererType: Shape.CurveRenderer
                                visible: modelData.glyph === "mountain"
                                ShapePath {
                                    fillColor: "#FFFFFF"; strokeColor: "transparent"
                                    PathSvg { path: "M3 18l6.5-11 4.3 7.4 2.4-3.4 4.8 7z" }
                                }
                            }
                        }
                        Column {
                            spacing: 1
                            Text {
                                text: modelData.name
                                color: "#F2F2F4"
                                font.pixelSize: 10
                                font.weight: Font.Bold
                                anchors.horizontalCenter: parent.horizontalCenter
                            }
                            Row {
                                anchors.horizontalCenter: parent.horizontalCenter
                                spacing: 3
                                Icon {
                                    width: 10; height: 10
                                    pathData: "M12 4v12M7 11l5 5 5-5M5 20h14"
                                    strokeWidth: 2
                                    color: "#9A9BA4"
                                }
                                Text {
                                    text: modelData.dl
                                    color: "#9A9BA4"
                                    font.pixelSize: 9
                                }
                            }
                        }
                    }

                    MouseArea {
                        id: cardMouse
                        anchors.fill: parent
                        hoverEnabled: true
                        cursorShape: Qt.PointingHandCursor
                        onClicked: root.navigate("mods")
                    }
                }
            }
        }
    }

    // ══════════ Правая колонка: стеклянная панель «Ваш скин» ══════════
    Rectangle {
        id: skinPanel
        anchors.right: parent.right
        anchors.rightMargin: 16
        anchors.verticalCenter: parent.verticalCenter
        width: 266
        height: 494
        radius: 20
        z: 2

        // тёплый стеклянный градиент + верхняя кромка-блик
        gradient: Gradient {
            GradientStop { position: 0; color: "#F2211B18" }
            GradientStop { position: 1; color: "#F516171E" }
        }
        border.color: "#33FFFFFF"
        border.width: 1

        Rectangle { // верхняя светлая кромка
            anchors.left: parent.left; anchors.right: parent.right; anchors.top: parent.top
            anchors.margins: 1
            height: 1.5
            radius: 1
            color: "#3DFFFFFF"
        }

        Column {
            anchors.fill: parent
            anchors.margins: 14
            spacing: 6

            // Шапка панели
            Row {
                width: parent.width
                height: 26
                Text {
                    text: "ВАШ СКИН"
                    color: "#9B8F83"
                    font.pixelSize: 10
                    font.weight: Font.DemiBold
                    font.letterSpacing: 1.7
                    anchors.verticalCenter: parent.verticalCenter
                }
                Rectangle { // slim-бейдж
                    visible: skinView.slim
                    width: 40; height: 16
                    radius: 8
                    color: "#3A2A1E"
                    border.color: "#F07832"
                    border.width: 1
                    anchors.verticalCenter: parent.verticalCenter
                    x: 8
                    Text {
                        anchors.centerIn: parent
                        text: "SLIM"
                        color: "#FFB066"
                        font.pixelSize: 8
                        font.weight: Font.Black
                        font.letterSpacing: 1.2
                    }
                }
                Item { width: 1; height: 1 }
                // Обновить скин из Mojang
                Rectangle {
                    width: 26; height: 26
                    radius: 7
                    anchors.verticalCenter: parent.verticalCenter
                    color: refreshMouse.containsMouse ? "#2A2624" : "transparent"
                    Icon {
                        id: refreshIcon
                        anchors.centerIn: parent
                        width: 14; height: 14
                        pathData: "M20 12a8 8 0 1 1-2.6-5.9M20 4v4.4h-4.4"
                        strokeWidth: 1.6
                        color: skinFetcher.loading ? "#FF9A45" : "#B9AFA3"
                        RotationAnimation on rotation {
                            running: skinFetcher.loading
                            from: 0; to: 360
                            duration: 900
                            loops: Animation.Infinite
                        }
                    }
                    MouseArea {
                        id: refreshMouse
                        anchors.fill: parent
                        hoverEnabled: true
                        cursorShape: Qt.PointingHandCursor
                        onClicked: skinFetcher.fetchByNick("EhotPlay")
                    }
                }
            }

            // Превью: мягкая "сцена" + 3D-скин
            Rectangle {
                id: stage
                width: parent.width
                height: 280
                radius: 16
                clip: true
                gradient: Gradient {
                    GradientStop { position: 0; color: "#141218" }
                    GradientStop { position: 0.62; color: "#1D1712" }
                    GradientStop { position: 1; color: "#241A12" }
                }
                border.color: "#2A2422"
                border.width: 1

                // световой луч сверху
                Rectangle {
                    width: 130; height: 200
                    anchors.horizontalCenter: parent.horizontalCenter
                    y: -70
                    gradient: Gradient {
                        GradientStop { position: 0; color: "#1FFF9A45" }
                        GradientStop { position: 1; color: "#00FF9A45" }
                    }
                }
                // свечение-подиум под ногами
                Rectangle {
                    id: pedestalGlow
                    width: 168; height: 18
                    anchors.horizontalCenter: parent.horizontalCenter
                    anchors.bottom: parent.bottom
                    anchors.bottomMargin: 12
                    radius: 9
                    color: "#F07832"
                    opacity: 0.34
                }
                MultiEffect {
                    anchors.fill: pedestalGlow
                    source: pedestalGlow
                    blurEnabled: true
                    blur: 1.0
                    blurMax: 26
                    autoPaddingEnabled: true
                }
                Rectangle { // "пол" подиума
                    width: 150; height: 4
                    anchors.horizontalCenter: parent.horizontalCenter
                    anchors.bottom: parent.bottom
                    anchors.bottomMargin: 22
                    radius: 2.5
                    color: "#4A2E1C"
                }

                SkinPreview {
                    id: skinView
                    anchors.fill: parent
                    anchors.margins: 2
                    skinPath: root.currentSkin
                }
            }

            // Имя и тип аккаунта
            Text {
                text: "EhotPlay"
                color: "#FFFFFF"
                font.pixelSize: 19
                font.weight: Font.Bold
                anchors.horizontalCenter: parent.horizontalCenter
            }
            Text {
                text: "Microsoft · Java Edition"
                color: "#A89E92"
                font.pixelSize: 11
                anchors.horizontalCenter: parent.horizontalCenter
            }

            // Переключение встроенных скинов
            Row {
                anchors.horizontalCenter: parent.horizontalCenter
                spacing: 10

                Rectangle { // ‹
                    width: 32; height: 32
                    radius: 9
                    color: prevMouse.containsMouse ? "#2A2624" : "#211E1B"
                    border.color: "#3A3532"
                    border.width: 1
                    Icon { anchors.centerIn: parent; width: 13; height: 13; pathData: "M15 6l-6 6 6 6"; color: "#D8CFC4"; strokeWidth: 2 }
                    MouseArea { id: prevMouse; anchors.fill: parent; hoverEnabled: true; cursorShape: Qt.PointingHandCursor; onClicked: root.cycleSkin(-1) }
                }
                Rectangle {
                    width: 128; height: 32
                    radius: 9
                    color: changeMouse.containsMouse ? "#33251A" : "#291F17"
                    border.color: "#4A3A2C"
                    border.width: 1
                    Text { anchors.centerIn: parent; text: "Сменить скин"; color: "#FFB066"; font.pixelSize: 11; font.weight: Font.DemiBold }
                    MouseArea { id: changeMouse; anchors.fill: parent; hoverEnabled: true; cursorShape: Qt.PointingHandCursor; onClicked: root.cycleSkin(1) }
                }
                Rectangle { // ›
                    width: 32; height: 32
                    radius: 9
                    color: nextMouse.containsMouse ? "#2A2624" : "#211E1B"
                    border.color: "#3A3532"
                    border.width: 1
                    Icon { anchors.centerIn: parent; width: 13; height: 13; pathData: "M9 6l6 6-6 6"; color: "#D8CFC4"; strokeWidth: 2 }
                    MouseArea { id: nextMouse; anchors.fill: parent; hoverEnabled: true; cursorShape: Qt.PointingHandCursor; onClicked: root.cycleSkin(1) }
                }
            }

            Text {
                text: "64×64 · слои и оверлеи · тяните мышью"
                color: "#6F665C"
                font.pixelSize: 9
                anchors.horizontalCenter: parent.horizontalCenter
            }
        }
    }

    // ══════════ Нижняя новостная карточка ══════════
    Rectangle {
        id: newsCard
        x: 34
        anchors.bottom: parent.bottom
        anchors.bottomMargin: 18
        width: 616
        height: 104
        radius: 16
        z: 2
        gradient: Gradient {
            GradientStop { position: 0; color: "#EE1E1B22" }
            GradientStop { position: 1; color: "#EC17161D" }
        }
        border.color: "#2E2E37"
        border.width: 1

        Row {
            anchors.fill: parent
            anchors.margins: 11
            spacing: 14

            // Превью: тёплый кадр деревни из hero-арта
            Rectangle {
                width: 82; height: 82
                radius: 13
                clip: true
                border.color: "#3A2C22"
                border.width: 1
                Image {
                    anchors.fill: parent
                    source: "qrc:/assets/news-garden.jpg"
                    fillMode: Image.PreserveAspectCrop
                    smooth: true
                }
                Rectangle {
                    anchors.left: parent.left; anchors.bottom: parent.bottom
                    width: 24; height: 14
                    color: "#D63C2A"
                    Text { anchors.centerIn: parent; text: "NEW"; color: "#FFFFFF"; font.pixelSize: 8; font.weight: Font.Black }
                }
            }

            Column {
                anchors.verticalCenter: parent.verticalCenter
                spacing: 3
                Text {
                    text: "Обновление «The Garden Awakens»"
                    color: "#FFFFFF"
                    font.pixelSize: 14
                    font.weight: Font.Bold
                }
                Text {
                    text: "Новые биомы, мобы и функции — в официальном блоге."
                    color: "#A9A8B0"
                    font.pixelSize: 10
                    width: 420
                    elide: Text.ElideRight
                }
                Row {
                    spacing: 14
                    Text {
                        text: "minecraft.net"
                        color: "#7C7B85"
                        font.pixelSize: 10
                    }
                    Row {
                        spacing: 4
                        Text {
                            text: "Читать"
                            color: "#FF8A3C"
                            font.pixelSize: 11
                            font.weight: Font.Bold
                        }
                        Icon {
                            width: 10; height: 10
                            pathData: "M9 6l6 6-6 6"
                            strokeWidth: 2.2
                            color: "#FF8A3C"
                        }
                        TapHandler { onTapped: Qt.openUrlExternally("https://www.minecraft.net") }
                    }
                }
            }
        }
    }

    // ══════════ Режим запуска (демо) ══════════
    Column {
        id: launchCol
        x: 44
        y: 108
        width: 560
        spacing: 15
        z: 3
        opacity: root.mode === "launching" ? 1.0 : 0.0
        visible: opacity > 0.02
        Behavior on opacity { NumberAnimation { duration: 200 } }

        Text {
            text: "Запуск Minecraft…"
            color: "#FFFFFF"
            font.pixelSize: 27
            font.weight: Font.Black
        }
        Text {
            text: "Подготовка к игре · " + selectedVersion + " · " + loaderLabel
            color: "#D5D6DC"
            font.pixelSize: 12
        }

        Rectangle {
            width: 470; height: 11
            radius: 5.5
            color: "#26232C"
            border.color: "#33303A"
            border.width: 1
            Rectangle {
                height: parent.height
                radius: parent.radius
                width: parent.width * root.loadProgress
                gradient: Gradient {
                    GradientStop { position: 0; color: "#F07832" }
                    GradientStop { position: 1; color: "#FFB066" }
                }
            }
        }
        Text {
            text: Math.round(root.loadProgress * 100) + "%"
            color: "#FFFFFF"
            font.pixelSize: 23
            font.weight: Font.Bold
        }
        Text {
            text: "прототип оболочки · демонстрационный прогресс — игра не запускается"
            color: "#8A8578"
            font.pixelSize: 10
        }
    }

    // ══════════ Состояние и логика ══════════
    readonly property string loaderLabel: {
        for (let i = 0; i < root.loaders.length; i++)
            if (root.loaders[i].id === root.loader)
                return root.loaders[i].label
        return "Fabric"
    }

    function cycleLoader() {
        const order = ["vanilla", "optifine", "forge", "fabric"]
        const i = order.indexOf(loader)
        loader = order[(i + 1) % order.length]
        toast("Загрузчик: " + loaderLabel)
    }

    function cycleSkin(step) {
        skinIndex = (skinIndex + step + skinCycle.length) % skinCycle.length
        currentSkin = skinCycle[skinIndex].skin
        currentFace = skinCycle[skinIndex].face
    }

    function startDemoLaunch() {
        if (mode === "launching")
            return;
        mode = "launching"
        loadProgress = 0.0
        launchTimer.restart()
    }

    Component.onCompleted: skinFetcher.fetchByNick("EhotPlay")

    Connections {
        target: skinFetcher
        function onReady(path, face) {
            root.currentSkin = path
            if (face !== "")
                root.currentFace = face
            root.toast("Скин EhotPlay обновлён из Mojang")
        }
        function onFailed(message) { console.warn("skin fetch failed:", message) }
    }

    Timer {
        id: launchTimer
        interval: 33
        repeat: true
        onTriggered: {
            root.loadProgress = Math.min(1.0, root.loadProgress + (1.0 - root.loadProgress) * 0.018 + 0.002)
            if (root.loadProgress >= 0.995) {
                launchTimer.stop()
                root.loadProgress = 1.0
                finishTimer.restart()
            }
        }
    }
    Timer {
        id: finishTimer
        interval: 900
        onTriggered: {
            root.mode = "idle"
            root.loadProgress = 0.0
            root.toast("Прототип: запуск игры появится после полного переезда на C++")
        }
    }
}
