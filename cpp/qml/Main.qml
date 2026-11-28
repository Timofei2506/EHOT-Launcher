import QtQuick

// Окно прототипа: безрамочное, перетаскивание за шапку, кастомные кнопки окна.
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

    // ── Фоновое тело окна: рельс + контент ──
    NavRail {
        id: rail
        height: parent.height
        currentKey: win.currentKey
        onNavigate: (key) => win.currentKey = key
    }

    // ── Контент (справа от рельса) ──
    Item {
        anchors.left: rail.right
        anchors.right: parent.right
        anchors.top: parent.top
        anchors.bottom: parent.bottom
        clip: true

        HomeScreen {
            id: home
            anchors.fill: parent
            visible: win.currentKey === "play"
            onToast: (msg) => win.showToast(msg)
        }

        Loader {
            id: placeholderLoader
            anchors.fill: parent
            active: win.currentKey !== "play"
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

        // ── Шапка окна: перетаскивание + статус + кнопки окна ──
        Item {
            id: titleBar
            anchors.left: parent.left
            anchors.right: parent.right
            anchors.top: parent.top
            height: 46
            z: 100

            MouseArea {
                anchors.fill: parent
                // Перетаскивание окна за пустую область шапки
                onPressed: win.startSystemMove()
            }

            Row {
                anchors.right: parent.right
                anchors.rightMargin: 10
                anchors.verticalCenter: parent.verticalCenter
                spacing: 10

                // Статус справа-сверху
                Rectangle {
                    width: 132; height: 26
                    radius: 13
                    y: 2
                    color: "#161B16E6"
                    border.color: "#284B2F"
                    border.width: 1
                    Row {
                        anchors.centerIn: parent
                        spacing: 7
                        Rectangle { width: 7; height: 7; radius: 4; color: "#3DDC84"; anchors.verticalCenter: parent.verticalCenter }
                        Text {
                            text: "Готов к игре"
                            color: "#B9E6C9"
                            font.pixelSize: 11
                            font.weight: Font.Normal
                            font.family: "Segoe UI, Inter, Noto Sans, DejaVu Sans, sans-serif"
                            anchors.verticalCenter: parent.verticalCenter
                        }
                    }
                }

                Row {
                    spacing: 0

                    Rectangle { // свернуть
                        width: 44; height: 30
                        radius: 7
                        color: minMouse.containsMouse ? "#23242B" : "transparent"
                        Icon { anchors.centerIn: parent; width: 14; height: 14; pathData: "M5 12h14"; strokeWidth: 1.5; color: "#C9CAD0" }
                        MouseArea { id: minMouse; anchors.fill: parent; hoverEnabled: true; cursorShape: Qt.PointingHandCursor; onClicked: win.showMinimized() }
                    }
                    Rectangle { // развернуть/восстановить
                        width: 44; height: 30
                        radius: 7
                        color: maxMouse.containsMouse ? "#23242B" : "transparent"
                        Icon { anchors.centerIn: parent; width: 13; height: 13; pathData: "M6 6h12v12H6z"; strokeWidth: 1.5; color: "#C9CAD0" }
                        MouseArea { id: maxMouse; anchors.fill: parent; hoverEnabled: true; cursorShape: Qt.PointingHandCursor; onClicked: win.visibility === Window.Maximized ? win.showNormal() : win.showMaximized() }
                    }
                    Rectangle { // закрыть — красная подсветка на hover
                        width: 44; height: 30
                        radius: 7
                        color: closeMouse.containsMouse ? "#D83A34" : "transparent"
                        Icon { anchors.centerIn: parent; width: 14; height: 14; pathData: "M6 6l12 12M18 6 6 18"; strokeWidth: 1.6; color: closeMouse.containsMouse ? "#FFFFFF" : "#C9CAD0" }
                        MouseArea { id: closeMouse; anchors.fill: parent; hoverEnabled: true; cursorShape: Qt.PointingHandCursor; onClicked: win.close() }
                    }
                }
            }
        }
    }

    // ── Тост снизу по центру ──
    Rectangle {
        id: toast
        z: 200
        anchors.bottom: parent.bottom
        anchors.bottomMargin: 30
        anchors.horizontalCenter: parent.horizontalCenter
        width: toastLabel.implicitWidth + 84
        height: 48
        radius: 12
        color: "#1E1F26F5"
        border.color: "#33353F"
        border.width: 1
        opacity: win.toastVisible ? 1.0 : 0.0
        visible: opacity > 0.01
        Behavior on opacity { NumberAnimation { duration: 180 } }

        Behavior on y { NumberAnimation { duration: 180; easing.type: Easing.OutCubic } }

        Row {
            anchors.centerIn: parent
            spacing: 10
            Icon {
                width: 18; height: 18
                pathData: "M12 3.4a8.6 8.6 0 1 1 0 17.2 8.6 8.6 0 0 1 0-17.2zM12 10.2v6M12 7.4v.2"
                strokeWidth: 1.7
                color: "#FF9A45"
            }
            Text {
                id: toastLabel
                text: win.toastText
                color: "#EDEEEF"
                font.pixelSize: 12
                font.family: "Segoe UI, Inter, Noto Sans, DejaVu Sans, sans-serif"
            }
        }
    }

    Timer {
        id: toastTimer
        interval: 4200
        onTriggered: win.toastVisible = false
    }

    function showToast(msg) {
        toastText = msg;
        toastVisible = true;
        toastTimer.restart();
    }

    function itemInfo(key) {
        const r = rail.items;
        for (let i = 0; i < r.length; i++)
            if (r[i].key === key)
                return r[i];
        return { label: "Раздел", icon: "M12 3.4a8.6 8.6 0 1 1 0 17.2" };
    }
}
