import QtQuick
import QtQuick.Effects

// Левый рельс на новом концепте: матовое тёмное стекло поверх мира,
// мягкий блюр фона, верхняя кромка-блик, аккуратная карточка аккаунта внизу.
Rectangle {
    id: root
    width: 236

    property string currentKey: "play"
    property string faceSource: "qrc:/assets/skins/enot_face.png"
    /// Путь к арту фона — тот же, что под окном; нужен для блюра под стеклом.
    property url backdrop: "qrc:/assets/hero-cliff.jpg"
    property real backdropWidth: 1280
    signal navigate(string key)

    readonly property var items: [
        { key: "play",     label: "Играть",      icon: "M8 5.2 18.6 12 8 18.8z", filled: true },
        { key: "mods",     label: "Моды",        icon: "M9 3h3v2.2a1.8 1.8 0 1 0 3.6 0V3H19a1 1 0 0 1 1 1v4.4h-2.2a1.8 1.8 0 1 0 0 3.6H20V20a1 1 0 0 1-1 1H5a1 1 0 0 1-1-1v-8h2.2a1.8 1.8 0 1 0 0-3.6H4V4a1 1 0 0 1 1-1z", filled: false },
        { key: "gallery",  label: "Галерея",     icon: "M4 5h16a1.4 1.4 0 0 1 1.4 1.4v11.2A1.4 1.4 0 0 1 20 19H4a1.4 1.4 0 0 1-1.4-1.4V6.4A1.4 1.4 0 0 1 4 5zM4 15l4.5-4.2 4.2 3.7L17.4 9 21 12.8", filled: false },
        { key: "news",     label: "Новости",     icon: "M5 4h11a1 1 0 0 1 1 1v14M5 4a1 1 0 0 0-1 1v14a1 1 0 0 0 1 1h11M8 8h5M8 12h5M8 16h3", filled: false },
        { key: "servers",  label: "Серверы",     icon: "M4 5.5h16a1.4 1.4 0 0 1 1.4 1.4v3.2a1.4 1.4 0 0 1-1.4 1.4H4a1.4 1.4 0 0 1-1.4-1.4V6.9A1.4 1.4 0 0 1 4 5.5zM4 14h16a1.4 1.4 0 0 1 1.4 1.4v3.2a1.4 1.4 0 0 1-1.4 1.4H4a1.4 1.4 0 0 1-1.4-1.4v-3.2A1.4 1.4 0 0 1 4 14zM7.2 8.6h.1M7.2 17.1h.1", filled: false },
        { key: "builds",   label: "Сборки",      icon: "M12 3 4 7v10l8 4 8-4V7zM4 7l8 4 8-4M12 11v10", filled: false },
        { key: "settings", label: "Настройки",   icon: "M12 8.6a3.4 3.4 0 1 1 0 6.8 3.4 3.4 0 0 1 0-6.8zM19.2 12c0-.5 0-1-.1-1.4l2-1.4-1.9-3.3-2.3.9c-.7-.5-1.4-.9-2.2-1.2L14.3 3h-3.9l-.4 2.6c-.8.3-1.5.7-2.2 1.2l-2.3-.9-1.9 3.3 2 1.4c-.1.4-.1.9-.1 1.4s0 1 .1 1.4l-2 1.4 1.9 3.3 2.3-.9c.7.5 1.4.9 2.2 1.2l.4 2.6h3.9l.4-2.6c.8-.3 1.5-.7 2.2-1.2l2.3.9 1.9-3.3-2-1.4c.1-.4.1-.9.1-1.4z", filled: false },
        { key: "about",    label: "О лаунчере",  icon: "M12 3.4a8.6 8.6 0 1 1 0 17.2 8.6 8.6 0 0 1 0-17.2zM12 10.2v6M12 7.4v.2", filled: false }
    ]

    color: "transparent" // сам — только стекло; фон рисует Main под рельсом

    // ── Стекло: блюр фона + тёмный тинт + блики ──
    Item {
        id: glass
        anchors.fill: parent
        clip: true

        Image {
            id: bgCopy
            source: root.backdrop
            width: root.backdropWidth
            height: root.height
            fillMode: Image.PreserveAspectCrop
        }
        MultiEffect {
            anchors.fill: parent
            source: bgCopy
            blurEnabled: true
            blur: 0.72
            blurMax: 44
            brightness: -0.22
            autoPaddingEnabled: false
        }
        // тёмное стекло с лёгким тёплым отливом снизу (от костров мира)
        Rectangle {
            anchors.fill: parent
            gradient: Gradient {
                GradientStop { position: 0; color: "#F312131C" }
                GradientStop { position: 0.55; color: "#EC120F17" }
                GradientStop { position: 1; color: "#F2141310" }
            }
        }
        // тёплая засветка снизу (от мира) — стекло ловит отблеск
        Image {
            source: "qrc:/assets/glow-warm.png"
            width: 380; height: 380
            anchors.horizontalCenter: parent.horizontalCenter
            anchors.bottom: parent.bottom
            anchors.bottomMargin: -150
            opacity: 0.5
        }
        // диагональная полоса-блик (стеклянная кромка по диагонали)
        Rectangle {
            x: -66; y: -70
            width: 110; height: 620
            rotation: 16
            gradient: Gradient {
                orientation: Gradient.Horizontal
                GradientStop { position: 0; color: "#1FFFFFFF" }
                GradientStop { position: 0.45; color: "#0AFFFFFF" }
                GradientStop { position: 1; color: "#00FFFFFF" }
            }
        }
        // еле заметный диагональный блик слева сверху — стеклянная кромка
        Rectangle {
            anchors.fill: parent
            gradient: Gradient {
                GradientStop { position: 0; color: "#142B2C36" }
                GradientStop { position: 0.22; color: "#101B1C24" }
                GradientStop { position: 0.5; color: "#0012131B" }
            }
        }
        // левый внутренний блик (стеклянная кромка)
        Rectangle { anchors.left: parent.left; width: 1; height: parent.height; color: "#26FFFFFF" }
        // правая граница: мягкая белая линия + тень
        Rectangle { anchors.right: parent.right; width: 1; height: parent.height; color: "#2B2C34" }
        Rectangle { anchors.right: parent.right; width: 1; height: parent.height; color: "#0A000000" }
    }

    Column {
        anchors.fill: parent
        anchors.topMargin: 16
        anchors.leftMargin: 14
        anchors.rightMargin: 14
        anchors.bottomMargin: 16
        spacing: 3
        z: 2

        // Лого + вордмарк
        Row {
            spacing: 9
            height: 42
            Image {
                source: "qrc:/assets/ehot-logo-orange.png"
                width: 32; height: 32
                fillMode: Image.PreserveAspectFit
                anchors.verticalCenter: parent.verticalCenter
            }
            Row {
                anchors.verticalCenter: parent.verticalCenter
                spacing: 5
                Text {
                    text: "EHOT"
                    color: "#FFFFFF"
                    font.pixelSize: 17
                    font.weight: Font.Black
                    font.letterSpacing: 0.4
                    leftPadding: 0
                }
                Text {
                    text: "Launcher"
                    color: "#FF8A3C"
                    font.pixelSize: 17
                    font.weight: Font.Black
                    font.letterSpacing: 0.4
                }
            }
        }

        Item { width: 1; height: 12 }

        // Разделы
        Repeater {
            model: root.items
            delegate: Rectangle {
                id: row
                width: parent.width
                height: 41
                radius: 11
                required property var modelData

                readonly property bool selected: root.currentKey === modelData.key
                readonly property bool hovered: hoverArea.containsMouse

                gradient: Gradient {
                    GradientStop { position: 0; color: row.selected ? "#FF8A3C" : "#00000000" }
                    GradientStop { position: 0.55; color: row.selected ? "#F07832" : "#00000000" }
                    GradientStop { position: 1; color: row.selected ? "#C85A22" : "#00000000" }
                }
                color: !row.selected && row.hovered ? "#1E1F26" : "transparent"
                border.color: row.selected ? "#66FFB066" : "#00000000"
                border.width: 1

                Behavior on color { ColorAnimation { duration: 100 } }
                Behavior on border.color { ColorAnimation { duration: 100 } }

                // свечение выбранного пункта + внутренняя кромка
                Rectangle {
                    visible: row.selected
                    anchors.fill: parent
                    radius: parent.radius
                    color: "#F07832"
                    opacity: 0.22
                }
                Rectangle { // верхний блик на выбранной пилюле
                    visible: row.selected
                    anchors.left: parent.left; anchors.right: parent.right; anchors.top: parent.top
                    anchors.margins: 1
                    height: parent.height * 0.48
                    radius: parent.radius - 1
                    gradient: Gradient {
                        GradientStop { position: 0; color: "#33FFFFFF" }
                        GradientStop { position: 1; color: "#00FFFFFF" }
                    }
                }

                Row {
                    anchors.fill: parent
                    anchors.leftMargin: 11
                    anchors.rightMargin: 11
                    spacing: 12
                    Icon {
                        width: 21; height: 21
                        y: 10
                        pathData: row.modelData.icon
                        filled: row.modelData.filled
                        color: row.selected ? "#FFFFFF" : "#C4C5CD"
                        strokeWidth: 1.55
                    }
                    Text {
                        y: 11
                        text: row.modelData.label
                        color: row.selected ? "#FFFFFF" : "#DCDCE1"
                        font.pixelSize: 13
                        font.weight: row.selected ? Font.Bold : Font.Normal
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

        // ── Карточка аккаунта (прижата к низу) ──
        Item { width: 1; height: Math.max(1, parent.height - 560) }

        Rectangle {
            width: parent.width
            height: 64
            radius: 13
            gradient: Gradient {
                GradientStop { position: 0; color: accountArea.containsMouse ? "#282019" : "#211C18" }
                GradientStop { position: 1; color: accountArea.containsMouse ? "#1D1815" : "#191512" }
            }
            border.color: accountArea.containsMouse ? "#4A3A2E" : "#2E2925"
            border.width: 1
            Behavior on border.color { ColorAnimation { duration: 110 } }

            Rectangle { // стеклянная кромка сверху карточки
                anchors.left: parent.left; anchors.right: parent.right; anchors.top: parent.top
                anchors.margins: 1
                height: 1.2
                radius: 1
                color: "#1EFFFFFF"
            }

            Row {
                anchors.fill: parent
                anchors.margins: 9
                spacing: 11

                Rectangle {
                    width: 44; height: 44
                    radius: 10
                    y: 1
                    color: "#241D18"
                    clip: true
                    // Лицо скина (голова + шляпа, 8× апскейл) — синхронно с превью
                    Image {
                        anchors.fill: parent
                        source: root.faceSource
                        fillMode: Image.Stretch
                        smooth: false
                    }
                }
                Column {
                    y: 8
                    spacing: 2
                    Text {
                        text: "EhotPlay"
                        color: "#FFFFFF"
                        font.pixelSize: 13
                        font.weight: Font.Bold
                    }
                    Text {
                        text: "Microsoft · Java"
                        color: "#8B8C95"
                        font.pixelSize: 10
                    }
                }
                Item { width: 1 }
                Icon {
                    y: 17
                    width: 14; height: 14
                    pathData: "M9 6l6 6-6 6"
                    strokeWidth: 1.8
                    color: accountArea.containsMouse ? "#D8D8DE" : "#8B8C95"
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
}
