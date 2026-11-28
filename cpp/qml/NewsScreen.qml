import QtQuick
import QtQuick.Effects

// «Новости»: живые вкладки, реальные превью с minecraft.net, честные ссылки.
Item {
    id: root
    signal toast(string message)

    property string tab: "Все" // Все | Обновления | События | Лаунчер

    readonly property var items: [
        {
            type: "Обновления", tag: "ОБНОВЛЕНИЕ",
            img: "qrc:/assets/news-garden.jpg",
            title: "Java Edition 1.21.4 «The Garden Awakens»",
            body: "Бледные сады, Крикуша (Creaking) и Глазкоцвет — официальный дроп для Java Edition уже вышло.",
            date: "03.12.2024", source: "minecraft.net",
            url: "https://www.minecraft.net/en-us/article/minecraft-java-edition-1-21-4"
        },
        {
            type: "События", tag: "СОБЫТИЕ",
            img: "qrc:/assets/news-live.jpg",
            title: "Версии теперь по годам: ждём «26»",
            body: "Mojang перешла на нумерацию от года: следующий релиз — 26.x. Разбор в официальном блоге.",
            date: "02.12.2025", source: "minecraft.net",
            url: "https://www.minecraft.net/en-us/article/minecraft-new-version-numbering-system"
        },
        {
            type: "Лаунчер", tag: "ЛАУНЧЕР",
            img: "qrc:/assets/hero-cliff.jpg",
            title: "EHOT Launcher 0.7.0 (тестовый канал)",
            body: "Новый главный экран, 3D-превью скина, единый раздел модов и живые иконки проектов.",
            date: "27.11.2026", source: "EHOT Launcher",
            url: ""
        }
    ]

    function visibleItems() {
        return items.filter(function (it) { return root.tab === "Все" || it.type === root.tab })
    }

    function tagColors(tag) {
        if (tag === "ОБНОВЛЕНИЕ") return { fg: "#FFB066", bg: "#3A2417", border: "#5A3A22" };
        if (tag === "СОБЫТИЕ")   return { fg: "#D6B3FF", bg: "#2B2138", border: "#4A3A5E" };
        return { fg: "#8BF0B4", bg: "#1C2B24", border: "#2E4A3A" };
    }

    Column {
        anchors.fill: parent
        anchors.margins: 26
        spacing: 13

        // ══ Шапка ══
        Item {
            width: parent.width
            height: 48
            Column {
                anchors.left: parent.left
                anchors.verticalCenter: parent.verticalCenter
                spacing: 2
                Text {
                    text: "Новости"
                    color: "#FFFFFF"
                    font.pixelSize: 21
                    font.weight: Font.Black
                    font.letterSpacing: -0.2
                    font.family: "Segoe UI, Inter, Noto Sans, DejaVu Sans, sans-serif"
                }
                Text {
                    text: "Обновления, события и вести лаунчера"
                    color: "#8F9099"
                    font.pixelSize: 11
                }
            }
            Rectangle { // обновить ленту
                width: 38; height: 38
                radius: 11
                anchors.right: parent.right
                anchors.verticalCenter: parent.verticalCenter
                color: refreshMouse.containsMouse ? "#2A2632" : "#1E1C25"
                border.color: "#332F3D"
                Behavior on color { ColorAnimation { duration: 120 } }
                Icon {
                    id: refreshGlyph
                    anchors.centerIn: parent
                    width: 17; height: 17
                    pathData: "M20 12a8 8 0 1 1-2.6-5.9M20 4v4.4h-4.4"
                    strokeWidth: 1.6
                    color: "#D8D9DE"
                    RotationAnimation on rotation {
                        id: spinAnim
                        running: false
                        from: 0; to: 360
                        duration: 650
                        easing.type: Easing.InOutQuad
                    }
                }
                MouseArea {
                    id: refreshMouse
                    anchors.fill: parent
                    hoverEnabled: true
                    cursorShape: Qt.PointingHandCursor
                    onClicked: { spinAnim.restart(); root.toast("Лента обновлена") }
                }
            }
        }

        // ══ Вкладки ══
        Row {
            spacing: 8
            Repeater {
                model: ["Все", "Обновления", "События", "Лаунчер"]
                delegate: Rectangle {
                    required property string modelData
                    width: tabLabel.implicitWidth + 30
                    height: 34
                    radius: 17
                    readonly property bool selected: root.tab === modelData
                    gradient: Gradient {
                        GradientStop { position: 0; color: selected ? "#FF8A3C" : "#232130" }
                        GradientStop { position: 0.55; color: selected ? "#F07832" : "#1E1D25" }
                        GradientStop { position: 1; color: selected ? "#D65A24" : "#191820" }
                    }
                    border.color: selected ? "#66FFB066" : "#302E38"
                    border.width: 1
                    Behavior on border.color { ColorAnimation { duration: 130 } }
                    Rectangle {
                        visible: selected
                        anchors.left: parent.left; anchors.right: parent.right; anchors.top: parent.top
                        anchors.margins: 1
                        height: parent.height * 0.48
                        radius: parent.radius - 1
                        gradient: Gradient {
                            GradientStop { position: 0; color: "#38FFFFFF" }
                            GradientStop { position: 1; color: "#00FFFFFF" }
                        }
                    }
                    Text {
                        id: tabLabel
                        anchors.centerIn: parent
                        text: modelData
                        color: selected ? "#FFFFFF" : "#C9CAD0"
                        font.pixelSize: 12
                        font.weight: selected ? Font.Bold : Font.Medium
                    }
                    MouseArea {
                        anchors.fill: parent
                        cursorShape: Qt.PointingHandCursor
                        onClicked: root.tab = modelData
                    }
                }
            }
        }

        // ══ Лента ══
        Column {
            width: parent.width
            spacing: 12
            Repeater {
                model: root.visibleItems()
                delegate: Rectangle {
                    required property var modelData
                    width: parent.width
                    height: 152
                    radius: 16
                    gradient: Gradient {
                        GradientStop { position: 0; color: newsMouse.containsMouse ? "#221F28" : "#1D1B23" }
                        GradientStop { position: 1; color: newsMouse.containsMouse ? "#1A181F" : "#161419" }
                    }
                    border.color: newsMouse.containsMouse ? "#45424F" : "#2C2A34"
                    border.width: 1
                    Behavior on border.color { ColorAnimation { duration: 140 } }

                    Rectangle { // кромка-блик
                        anchors.left: parent.left; anchors.right: parent.right; anchors.top: parent.top
                        anchors.margins: 1
                        height: 1.3
                        radius: 1
                        color: "#1FFFFFFF"
                    }

                    MouseArea { // hover-only, под кнопкой «Читать»
                        id: newsMouse
                        anchors.fill: parent
                        hoverEnabled: true
                    }

                    Row {
                        anchors.fill: parent
                        anchors.margins: 12
                        spacing: 16

                        // Превью (реальное)
                        Rectangle {
                            width: 218; height: 128
                            anchors.verticalCenter: parent.verticalCenter
                            radius: 13
                            clip: true
                            color: "#141217"
                            border.color: "#332F3D"
                            border.width: 1
                            Image {
                                anchors.fill: parent
                                source: modelData.img
                                fillMode: Image.PreserveAspectCrop
                                smooth: true
                                mipmap: true
                            }
                            Rectangle { // мягкий градиент снизу поверх фото
                                anchors.left: parent.left; anchors.right: parent.right; anchors.bottom: parent.bottom
                                height: 40
                                gradient: Gradient {
                                    GradientStop { position: 0; color: "#00141217" }
                                    GradientStop { position: 1; color: "#A0141217" }
                                }
                            }
                        }

                        // Текст
                        Column {
                            anchors.verticalCenter: parent.verticalCenter
                            width: parent.width - 218 - 28
                            spacing: 5

                            Row {
                                spacing: 8
                                Rectangle {
                                    width: tagText.implicitWidth + 16
                                    height: 17
                                    radius: 8.5
                                    color: root.tagColors(modelData.tag).bg
                                    border.color: root.tagColors(modelData.tag).border
                                    border.width: 1
                                    Text {
                                        id: tagText
                                        anchors.centerIn: parent
                                        text: modelData.tag
                                        color: root.tagColors(modelData.tag).fg
                                        font.pixelSize: 8
                                        font.weight: Font.Black
                                        font.letterSpacing: 0.8
                                    }
                                }
                                Text {
                                    text: modelData.date
                                    color: "#7C7B85"
                                    font.pixelSize: 10
                                    anchors.verticalCenter: parent.verticalCenter
                                }
                            }

                            Text {
                                text: modelData.title
                                color: "#FFFFFF"
                                font.pixelSize: 15
                                font.weight: Font.Bold
                                width: parent.width
                                elide: Text.ElideRight
                            }
                            Text {
                                text: modelData.body
                                color: "#A9A8B0"
                                font.pixelSize: 11
                                width: parent.width
                                wrapMode: Text.WordWrap
                                maximumLineCount: 2
                                elide: Text.ElideRight
                                lineHeight: 1.3
                            }
                            Row {
                                spacing: 14
                                Text {
                                    text: modelData.source
                                    color: "#6F707B"
                                    font.pixelSize: 10
                                    anchors.verticalCenter: parent.verticalCenter
                                }
                                Row {
                                    id: readButton
                                    spacing: 4
                                    width: readLabel.implicitWidth + 22
                                    height: 24
                                    Text {
                                        id: readLabel
                                        text: modelData.url !== "" ? "Читать" : "Подробнее"
                                        color: "#FF8A3C"
                                        font.pixelSize: 11
                                        font.weight: Font.Bold
                                        anchors.verticalCenter: parent.verticalCenter
                                    }
                                    Icon {
                                        width: 10; height: 10
                                        y: 7
                                        pathData: "M9 6l6 6-6 6"
                                        strokeWidth: 2.2
                                        color: "#FF8A3C"
                                    }
                                    MouseArea {
                                        x: -7; y: 0
                                        width: parent.width + 14
                                        height: parent.height
                                        cursorShape: Qt.PointingHandCursor
                                        onClicked: modelData.url !== ""
                                            ? Qt.openUrlExternally(modelData.url)
                                            : root.toast("Тестовый релиз 0.7.0 — на GitHub (prerelease)")
                                    }
                                }
                            }
                        }
                    }

                }
            }
        }
    }
}
