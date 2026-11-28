import QtQuick
import QtQuick.Effects

// Кнопка со стеклянным/оранжевым стилем лаунчера: hover, pressed, focus.
Item {
    id: root
    implicitWidth: 120
    implicitHeight: 40
    property alias text: label.text
    property bool primary: false
    property bool enabled: true
    signal clicked()

    Rectangle {
        id: bg
        anchors.fill: parent
        radius: 12
        gradient: Gradient {
            GradientStop { position: 0; color: mouse.containsPress ? "#E06E2C" : mouse.containsMouse ? "#FF8A3C" : "#FF9A45" }
            GradientStop { position: 0.55; color: mouse.containsPress ? "#D0611F" : mouse.containsMouse ? "#F97F36" : "#F07832" }
            GradientStop { position: 1; color: mouse.containsPress ? "#BC5018" : mouse.containsMouse ? "#D6651F" : "#D65A24" }
        }
        visible: root.primary
        opacity: root.enabled ? 1.0 : 0.45

        Behavior on opacity { NumberAnimation { duration: 120 } }
    }

    Rectangle {
        anchors.fill: parent
        radius: 12
        color: mouse.containsPress ? "#23242B" : mouse.containsMouse ? "#22232A" : "#1D1E24"
        border.color: "#2C2E36"
        border.width: 1
        visible: !root.primary
        opacity: root.enabled ? 1.0 : 0.45
    }

    Row {
        anchors.centerIn: parent
        spacing: 10
        Icon {
            id: playIcon
            visible: root.primary
            width: 19; height: 19
            filled: true
            color: "#FFFFFF"
            pathData: "M8 5.2 18.6 12 8 18.8z"
        }
        Text {
            id: label
            text: ""
            color: "#FFFFFF"
            font.pixelSize: 15
            font.weight: Font.Bold
            font.family: "Segoe UI, Inter, Noto Sans, DejaVu Sans, sans-serif"
        }
    }

    MouseArea {
        id: mouse
        anchors.fill: parent
        hoverEnabled: true
        enabled: root.enabled
        cursorShape: Qt.PointingHandCursor
        onClicked: root.clicked()
    }
}
