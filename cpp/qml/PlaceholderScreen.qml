import QtQuick
import QtQuick.Effects

// Честный экран-заглушка прототипа: показывает, что раздел ещё не перенесён,
// и даёт вернуться к рабочему «Играть».
Rectangle {
    id: root
    color: "#111216"

    property string itemKey: ""
    property string title: "Раздел"
    property string iconPath: ""
    signal backToPlay()

    Rectangle { anchors.fill: parent; gradient: Gradient { GradientStop { position: 0; color: "#18171066" } GradientStop { position: 1; color: "#111216" } } }

    Column {
        anchors.centerIn: parent
        spacing: 18
        width: 460

        Rectangle {
            anchors.horizontalCenter: parent.horizontalCenter
            width: 84; height: 84
            radius: 22
            color: "#1E1F26"
            border.color: "#2C2E36"
            gradient: Gradient {
                GradientStop { position: 0; color: "#26272E" }
                GradientStop { position: 1; color: "#1B1C22" }
            }
            Icon {
                anchors.centerIn: parent
                width: 38; height: 38
                strokeWidth: 1.5
                color: "#FF9A45"
                pathData: root.iconPath
            }
        }
        Text {
            text: root.title
            color: "#FFFFFF"
            font.pixelSize: 24
            font.weight: Font.Black
            font.family: "Segoe UI, Inter, Noto Sans, DejaVu Sans, sans-serif"
            anchors.horizontalCenter: parent.horizontalCenter
        }
        Text {
            text: "Экран ещё не перенесён в C++-прототип.\nОценивайте оболочку: рельс, окно и «Играть» полностью рабочие."
            color: "#9E9FA8"
            font.pixelSize: 13
            font.family: "Segoe UI, Inter, Noto Sans, DejaVu Sans, sans-serif"
            horizontalAlignment: Text.AlignHCenter
            lineHeight: 1.35
            anchors.horizontalCenter: parent.horizontalCenter
        }
        GlassButton {
            text: "К «Играть»"
            primary: true
            implicitWidth: 168; implicitHeight: 46
            anchors.horizontalCenter: parent.horizontalCenter
            onClicked: root.backToPlay()
        }
    }
}
