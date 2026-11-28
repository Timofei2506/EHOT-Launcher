import QtQuick
import QtQuick.Effects

// Окно прототипа по новому концепту: воксельный мир за стеклянным рельсом,
// тёплая "сценатика" справа с живым скином.
Window {
    id: win
    title: "EHOT Launcher"
    width: 1180
    height: 720
    minimumWidth: 1024
    minimumHeight: 620
    color: "#0E0F13"
    flags: Qt.Window | Qt.FramelessWindowHint
    visible: true

    property string currentKey: "play"
    property string toastText: ""
    property bool toastVisible: false

    // ══ Фон: воксельная деревня на закате ══
    Image {
        id: hero
        anchors.fill: parent
        source: "qrc:/assets/hero-cliff.jpg"
        fillMode: Image.PreserveAspectCrop
        smooth: true
        z: 0
    }
    // затемнение слева под текст + лёгкая виньетка по краям
    Rectangle {
        anchors.fill: parent
        z: 0
        gradient: Gradient {
            GradientStop { position: 0; color: "#D9121017" }
            GradientStop { position: 0.34; color: "#8C121017" }
            GradientStop { position: 0.62; color: "#33121017" }
            GradientStop { position: 1; color: "#00121017" }
        }
    }
    Rectangle { anchors.fill: parent; z: 0; color: "#100E14"; opacity: 0.18 }
    Image { // тёплый отблеск костров снизу справа
        source: "qrc:/assets/glow-warm.png"
        anchors.right: parent.right
        anchors.bottom: parent.bottom
        anchors.rightMargin: -160
        anchors.bottomMargin: -190
        width: 720; height: 720
        opacity: 0.75
        z: 0
    }

    // ══ Контент (справа от рельса) ══
    Item {
        id: content
        anchors.left: rail.right
        anchors.right: parent.right
        anchors.top: parent.top
        anchors.bottom: parent.bottom
        clip: true
        z: 1

        HomeScreen {
            id: home
            anchors.fill: parent
            visible: win.currentKey === "play"
            onToast: (msg) => win.showToast(msg)
            onNavigate: (key) => win.currentKey = key
        }

        ModsScreen {
            id: modsScreen
            anchors.fill: parent
            visible: win.currentKey === "mods"
            onToast: (msg) => win.showToast(msg)
        }

        NewsScreen {
            id: newsScreen
            anchors.fill: parent
            visible: win.currentKey === "news"
            onToast: (msg) => win.showToast(msg)
        }

        ServersScreen {
            id: serversScreen
            anchors.fill: parent
            visible: win.currentKey === "servers"
            onToast: (msg) => win.showToast(msg)
        }

        Loader {
            id: placeholderLoader
            anchors.fill: parent
            active: win.currentKey !== "play" && win.currentKey !== "mods"
                     && win.currentKey !== "news" && win.currentKey !== "servers"
            sourceComponent: placeholderComponent
        }

        Component {
            id: placeholderComponent
            PlaceholderScreen {
                anchors.fill: parent
                readonly property var itemInfo: win.itemInfo(win.currentKey)
                title: itemInfo.label
                iconPath: itemInfo.icon
                onBackToPlay: win.currentKey = "play"
            }
        }

        // ── Шапка окна: перетаскивание, статус, колокольчик, кнопки окна ──
        Item {
            id: titleBar
            anchors.left: parent.left
            anchors.right: parent.right
            anchors.top: parent.top
            height: 46
            z: 100

            Rectangle { // мягкое затемнение сверху под кнопки окна
                anchors.fill: parent
                gradient: Gradient {
                    GradientStop { position: 0; color: "#8C0E0F13" }
                    GradientStop { position: 0.55; color: "#380E0F13" }
                    GradientStop { position: 1; color: "#000E0F13" }
                }
            }

            MouseArea {
                anchors.fill: parent
                onPressed: win.startSystemMove()
            }

            Row {
                anchors.right: parent.right
                anchors.rightMargin: 10
                anchors.verticalCenter: parent.verticalCenter
                spacing: 9

                // Статус «Онлайн» с пульсирующей точкой
                Rectangle {
                    width: 112; height: 28
                    radius: 14
                    y: 0
                    color: "#E0121A14"
                    border.color: "#254A30"
                    border.width: 1
                    anchors.verticalCenter: parent.verticalCenter
                    Row {
                        anchors.centerIn: parent
                        spacing: 7
                        Rectangle {
                            id: onlineDot
                            width: 8; height: 8; radius: 4
                            color: "#3DDC84"
                            anchors.verticalCenter: parent.verticalCenter
                            SequentialAnimation on opacity {
                                loops: Animation.Infinite
                                running: true
                                NumberAnimation { from: 1.0; to: 0.35; duration: 1100; easing.type: Easing.InOutSine }
                                NumberAnimation { from: 0.35; to: 1.0; duration: 1100; easing.type: Easing.InOutSine }
                            }
                        }
                        Text {
                            text: "Онлайн"
                            color: "#C9F2D8"
                            font.pixelSize: 11
                            font.weight: Font.Medium
                            anchors.verticalCenter: parent.verticalCenter
                        }
                    }
                }

                // Колокольчик уведомлений
                Rectangle {
                    width: 32; height: 30
                    radius: 8
                    color: bellMouse.containsMouse ? "#E623242B" : "transparent"
                    anchors.verticalCenter: parent.verticalCenter
                    Behavior on color { ColorAnimation { duration: 110 } }
                    Icon {
                        anchors.centerIn: parent
                        width: 16; height: 16
                        pathData: "M12 4a5 5 0 0 1 5 5v3.6l1.7 3.4a.62.62 0 0 1-.56.8H5.86a.62.62 0 0 1-.56-.8L7 12.6V9a5 5 0 0 1 5-5zM10.2 20a2 2 0 0 0 3.6 0"
                        strokeWidth: 1.6
                        color: "#D8D9DE"
                    }
                    MouseArea {
                        id: bellMouse
                        anchors.fill: parent
                        hoverEnabled: true
                        cursorShape: Qt.PointingHandCursor
                        onClicked: win.showToast("Уведомлений нет — всё спокойно")
                    }
                }

                // Проверка обновлений
                Rectangle {
                    width: 32; height: 30
                    radius: 8
                    color: refreshMouse2.containsMouse ? "#E623242B" : "transparent"
                    anchors.verticalCenter: parent.verticalCenter
                    Behavior on color { ColorAnimation { duration: 110 } }
                    Icon {
                        id: refreshGlyph
                        anchors.centerIn: parent
                        width: 15; height: 15
                        pathData: "M20 12a8 8 0 1 1-2.6-5.9M20 4v4.4h-4.4"
                        strokeWidth: 1.6
                        color: "#D8D9DE"
                    }
                    MouseArea {
                        id: refreshMouse2
                        anchors.fill: parent
                        hoverEnabled: true
                        cursorShape: Qt.PointingHandCursor
                        onClicked: {
                            win.showToast("Проверяю обновления…")
                            refreshGlyph.rotation = 0
                            spinAnimation.restart()
                            updateCheckTimer.restart()
                        }
                    }
                }

                Rectangle { width: 1; height: 20; color: "#2A2B33"; anchors.verticalCenter: parent.verticalCenter }

                // Свернуть
                Rectangle {
                    width: 44; height: 30
                    radius: 7
                    color: minMouse.containsMouse ? "#23242B" : "transparent"
                    Icon { anchors.centerIn: parent; width: 14; height: 14; pathData: "M5 12h14"; strokeWidth: 1.5; color: "#C9CAD0" }
                    MouseArea { id: minMouse; anchors.fill: parent; hoverEnabled: true; cursorShape: Qt.PointingHandCursor; onClicked: win.showMinimized() }
                }
                // Развернуть
                Rectangle {
                    width: 44; height: 30
                    radius: 7
                    color: maxMouse.containsMouse ? "#23242B" : "transparent"
                    Icon { anchors.centerIn: parent; width: 13; height: 13; pathData: "M6 6h12v12H6z"; strokeWidth: 1.5; color: "#C9CAD0" }
                    MouseArea { id: maxMouse; anchors.fill: parent; hoverEnabled: true; cursorShape: Qt.PointingHandCursor; onClicked: win.visibility === Window.Maximized ? win.showNormal() : win.showMaximized() }
                }
                // Закрыть — красная подсветка
                Rectangle {
                    width: 44; height: 30
                    radius: 7
                    color: closeMouse.containsMouse ? "#D83A34" : "transparent"
                    Icon { anchors.centerIn: parent; width: 14; height: 14; pathData: "M6 6l12 12M18 6 6 18"; strokeWidth: 1.6; color: closeMouse.containsMouse ? "#FFFFFF" : "#C9CAD0" }
                    MouseArea { id: closeMouse; anchors.fill: parent; hoverEnabled: true; cursorShape: Qt.PointingHandCursor; onClicked: win.close() }
                }
            }
        }
    }

    // ══ Рельс: стеклянный, поверх фона ══
    NavRail {
        id: rail
        height: parent.height
        z: 3
        currentKey: win.currentKey
        faceSource: home.currentFace
        backdrop: "qrc:/assets/hero-cliff.jpg"
        backdropWidth: win.width
        onNavigate: (key) => win.currentKey = key
    }

    // ══ Вращение иконки обновления ══
    RotationAnimation {
        id: spinAnimation
        target: refreshGlyph
        from: 0; to: 360
        duration: 700
        easing.type: Easing.InOutQuad
    }
    Timer {
        id: updateCheckTimer
        interval: 1700
        onTriggered: win.showToast("Лаунчер обновлён · 0.7.0 (тестовый канал)")
    }

    // ══ Тост ══
    Rectangle {
        id: toast
        z: 200
        anchors.bottom: parent.bottom
        anchors.bottomMargin: 26
        anchors.horizontalCenter: parent.horizontalCenter
        width: toastLabel.implicitWidth + 78
        height: 46
        radius: 12
        gradient: Gradient {
            GradientStop { position: 0; color: "#2B242C" }
            GradientStop { position: 1; color: "#1E1B22" }
        }
        border.color: "#3B3742"
        border.width: 1

        Rectangle { // кромка-блик
            anchors.left: parent.left; anchors.right: parent.right; anchors.top: parent.top
            anchors.margins: 1
            height: 1.2
            radius: 1
            color: "#1EFFFFFF"
        }
        opacity: win.toastVisible ? 1.0 : 0.0
        visible: opacity > 0.01
        Behavior on opacity { NumberAnimation { duration: 170 } }

        Row {
            anchors.centerIn: parent
            spacing: 10
            Icon {
                anchors.verticalCenter: parent.verticalCenter
                width: 17; height: 17
                pathData: "M12 3.4a8.6 8.6 0 1 1 0 17.2 8.6 8.6 0 0 1 0-17.2zM12 10.2v6M12 7.4v.2"
                strokeWidth: 1.7
                color: "#FF9A45"
            }
            Text {
                id: toastLabel
                anchors.verticalCenter: parent.verticalCenter
                text: win.toastText
                color: "#EDEEEF"
                font.pixelSize: 12
            }
        }
    }

    Timer {
        id: toastTimer
        interval: 4200
        onTriggered: win.toastVisible = false
    }

    function showToast(msg) {
        toastText = msg
        toastVisible = true
        toastTimer.restart()
    }

    function itemInfo(key) {
        const r = rail.items
        for (let i = 0; i < r.length; i++)
            if (r[i].key === key)
                return r[i]
        return { label: "Раздел", icon: "M12 3.4a8.6 8.6 0 1 1 0 17.2" }
    }
}
