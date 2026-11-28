import QtQuick
import QtQuick.Effects

// Левый рельс навигации — концепт: куб EHOT вверху, пункты, карточка аккаунта внизу.
Rectangle {
    id: root
    width: 232
    color: "#131419"

    property string currentKey: "play"
    signal navigate(string key)

    readonly property var items: [
        { key: "play",     label: "Играть",      icon: "M8 5.2 18.6 12 8 18.8z", filled: true },
        { key: "mods",     label: "Моды",        icon: "M9 3h3v2.2a1.8 1.8 0 1 0 3.6 0V3H19a1 1 0 0 1 1 1v4.4h-2.2a1.8 1.8 0 1 0 0 3.6H20V20a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1v-8h2.2a1.8 1.8 0 1 0 0-3.6H4V4a1 1 0 0 1 1-1z", filled: false },
        { key: "rp",       label: "Ресурспаки",  icon: "M12 3 3 7.5 12 12l9-4.5zM3 12.2l9 4.5 9-4.5M3 16.8l9 4.5 9-4.5", filled: false },
        { key: "gallery",  label: "Галерея",     icon: "M4 5h16a1.4 1.4 0 0 1 1.4 1.4v11.2A1.4 1.4 0 0 1 20 19H4a1.4 1.4 0 0 1-1.4-1.4V6.4A1.4 1.4 0 0 1 4 5zM4 15l4.5-4.2 4.2 3.7L17.4 9 21 12.8", filled: false },
        { key: "news",     label: "Новости",     icon: "M5 4h11a1 1 0 0 1 1 1v14M5 4a1 1 0 0 0-1 1v14a1 1 0 0 0 1 1h11M8 8h5M8 12h5M8 16h3", filled: false },
        { key: "servers",  label: "Серверы",     icon: "M4 5.5h16a1.4 1.4 0 0 1 1.4 1.4v3.2a1.4 1.4 0 0 1-1.4 1.4H4a1.4 1.4 0 0 1-1.4-1.4V6.9A1.4 1.4 0 0 1 4 5.5zM4 14h16a1.4 1.4 0 0 1 1.4 1.4v3.2a1.4 1.4 0 0 1-1.4 1.4H4a1.4 1.4 0 0 1-1.4-1.4v-3.2A1.4 1.4 0 0 1 4 14z", filled: false },
        { key: "builds",   label: "Сборки",      icon: "M12 3 4 7v10l8 4 8-4V7zM4 7l8 4 8-4M12 11v10", filled: false },
        { key: "settings", label: "Настройки",   icon: "M12 8.6a3.4 3.4 0 1 1 0 6.8 3.4 3.4 0 0 1 0-6.8zM19.2 12c0-.5 0-1-.1-1.4l2-1.4-1.9-3.3-2.3.9c-.7-.5-1.4-.9-2.2-1.2L14.3 3h-3.9l-.4 2.6c-.8.3-1.5.7-2.2 1.2l-2.3-.9-1.9 3.3 2 1.4c-.1.4-.1.9-.1 1.4s0 1 .1 1.4l-2 1.4 1.9 3.3 2.3-.9c.7.5 1.4.9 2.2 1.2l.4 2.6h3.9l.4-2.6c.8-.3 1.5-.7 2.2-1.2l2.3.9 1.9-3.3-2-1.4c.1-.4.1-.9.1-1.4z", filled: false },
        { key: "about",    label: "О лаунчере",  icon: "M12 3.4a8.6 8.6 0 1 1 0 17.2 8.6 8.6 0 0 1 0-17.2zM12 10.2v6M12 7.4v.2", filled: false }
    ]

    // Тонкая правая граница — отделение от фона
    Rectangle { width: 1; height: parent.height; anchors.left: parent.right; color: "#1F2127" }

    Column {
        anchors.fill: parent
        anchors.topMargin: 18
        anchors.leftMargin: 16
        anchors.rightMargin: 16
        anchors.bottomMargin: 16
        spacing: 4

        // Куб + вордмарк
        Row {
            spacing: 10
            height: 44
            Image {
                source: "qrc:/assets/ehot-logo-orange.png"
                width: 34; height: 34
                fillMode: Image.PreserveAspectFit
            }
            Row {
                spacing: 5
                y: 7
                Text {
                    text: "EHOT"
                    color: "#FFFFFF"
                    font.pixelSize: 17
                    font.weight: Font.Black
                    font.letterSpacing: 0.4
                    font.family: "Segoe UI, Inter, Noto Sans, DejaVu Sans, sans-serif"
                }
                Text {
                    text: "Launcher"
                    color: "#FF8A3C"
                    font.pixelSize: 17
                    font.weight: Font.Black
                    font.letterSpacing: 0.4
                    font.family: "Segoe UI, Inter, Noto Sans, DejaVu Sans, sans-serif"
                }
            }
        }

        Item { width: 1; height: 14 }

        Repeater {
            model: root.items
            delegate: Rectangle {
                id: row
                width: parent.width
                height: 42
                radius: 11
                required property var modelData

                readonly property bool selected: root.currentKey === modelData.key
                readonly property bool hovered: hoverArea.containsMouse

                gradient: Gradient {
                    GradientStop { position: 0; color: row.selected ? "#FF8A3C" : "transparent" }
                    GradientStop { position: 0.55; color: row.selected ? "#F07832" : "transparent" }
                    GradientStop { position: 1; color: row.selected ? "#D65A24" : "transparent" }
                }
                color: !row.selected && row.hovered ? "#1D1E24" : "transparent"

                Behavior on color { ColorAnimation { duration: 100 } }

                Row {
                    anchors.fill: parent
                    anchors.leftMargin: 12
                    anchors.rightMargin: 12
                    spacing: 13
                    Icon {
                        width: 21; height: 21
                        y: 10
                        pathData: row.modelData.icon
                        filled: row.modelData.filled
                        color: row.selected ? "#FFFFFF" : "#B9BBC4"
                        strokeWidth: 1.55
                    }
                    Text {
                        y: 12
                        text: row.modelData.label
                        color: row.selected ? "#FFFFFF" : "#D7D8DE"
                        font.pixelSize: 13
                        font.weight: row.selected ? Font.Bold : Font.Normal
                        font.family: "Segoe UI, Inter, Noto Sans, DejaVu Sans, sans-serif"
                    }
                }

                MouseArea {
                    id: hoverArea
                    anchors.fill: parent
                    hoverEnabled: true
                    cursorShape: Qt.PointingHandCursor
                    onClicked: root.navigate(row.modelData.key)
                }
            }
        }

        // Распорка-пружинка не нужна: аккаунт прижат к низу отдельно.
    }

    // Карточка аккаунта — прижата к низу рельса
    Rectangle {
            anchors.left: parent.left
            anchors.right: parent.right
            anchors.bottom: parent.bottom
            anchors.leftMargin: 16
            anchors.rightMargin: 16
            anchors.bottomMargin: 18
            height: 64
            radius: 13
            color: accountArea.containsMouse ? "#1E1F26" : "#1A1B21"
            border.color: "#262932"
            border.width: 1

            Row {
                anchors.fill: parent
                anchors.margins: 9
                spacing: 11

                Rectangle {
                    width: 44; height: 44
                    y: 1
                    radius: 11
                    color: "#241D18"
                    clip: true
                    Image {
                        anchors.fill: parent
                        source: "qrc:/assets/mascot-raccoon.png"
                        fillMode: Image.PreserveAspectCrop
                    }
                }
                Column {
                    y: 8
                    spacing: 2
                    Text {
                        text: "EHOT_EHOTы4"
                        color: "#FFFFFF"
                        font.pixelSize: 12
                        font.weight: Font.Bold
                        font.family: "Segoe UI, Inter, Noto Sans, DejaVu Sans, sans-serif"
                    }
                    Text {
                        text: "UUID: ab6969eb…"
                        color: "#8B8D97"
                        font.pixelSize: 10
                        font.family: "Segoe UI, Inter, Noto Sans, DejaVu Sans, sans-serif"
                    }
                }
                Item { width: 1 }
                Icon {
                    y: 17
                    width: 14; height: 14
                    pathData: "M9 6l6 6-6 6"
                    strokeWidth: 1.8
                    color: "#8B8D97"
                }
            }

            MouseArea {
                id: accountArea
                anchors.fill: parent
                hoverEnabled: true
                cursorShape: Qt.PointingHandCursor
                onClicked: root.navigate("account")
            }
        }
}
