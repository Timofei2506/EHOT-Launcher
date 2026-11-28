import QtQuick
import QtQuick.Effects

// «Серверы»: список с реальными иконками и текущим онлайном (снят через
// статус-API 28.11.2026) + избранное + промо-блок «Создай свой сервер!».
// Вход на сервер — заглушка (прототип).
Item {
    id: root
    signal toast(string message)

    property string chip: "Все" // Все | Избранные | Мини-игры | Выживание
    property string query: ""

    readonly property var servers: [
        { name: "Hypixel Network", kind: "Мини-игры", addr: "hypixel.net", online: 28057, max: 200000, bars: 5, icon: "qrc:/assets/servers/hypixel.png", fav: false },
        { name: "MineBlaze", kind: "Выживание", addr: "mineblaze.ru", online: 6117, max: 20000, bars: 4, icon: "qrc:/assets/servers/mineblaze.png", fav: true },
        { name: "VimeWorld", kind: "Мини-игры", addr: "vimeworld.net", online: 2885, max: 20000, bars: 3, icon: "qrc:/assets/servers/vime.png", fav: false },
        { name: "ReallyWorld", kind: "Выживание", addr: "reallyworld.ru", online: 15072, max: 22500, bars: 4, icon: "qrc:/assets/servers/really.png", fav: false }
    ]
    property var favorites: ({ "MineBlaze": true })

    function visibleServers() {
        return servers.filter(function (s) {
            const fav = root.favorites[s.name] === true
            if (root.chip === "Избранные" && !fav) return false
            if (root.chip === "Мини-игры" && s.kind !== "Мини-игры") return false
            if (root.chip === "Выживание" && s.kind !== "Выживание") return false
            if (root.query !== "" && s.name.toLowerCase().indexOf(root.query.toLowerCase()) === -1) return false
            return true
        })
    }

    function toggleFav(name) {
        const favs = Object.assign({}, root.favorites)
        favs[name] = !favs[name]
        root.favorites = favs
    }

    Row {
        anchors.fill: parent
        anchors.margins: 26
        spacing: 20

        // ══ Левая колонка: список ══
        Column {
            width: parent.width - 316
            height: parent.height
            spacing: 13

            Item {
                width: parent.width
                height: 48
                Column {
                    anchors.left: parent.left
                    anchors.verticalCenter: parent.verticalCenter
                    spacing: 2
                    Text {
                        text: "Серверы"
                        color: "#FFFFFF"
                        font.pixelSize: 21
                        font.weight: Font.Black
                        font.letterSpacing: -0.2
                        font.family: "Segoe UI, Inter, Noto Sans, DejaVu Sans, sans-serif"
                    }
                    Text {
                        text: "Куда зайти сегодня — выбирай смело"
                        color: "#8F9099"
                        font.pixelSize: 11
                    }
                }
            }

            // Поиск + фильтры-чипы
            Row {
                width: parent.width
                height: 36
                spacing: 10
                Rectangle {
                    width: 210; height: 36
                    radius: 10
                    gradient: Gradient {
                        GradientStop { position: 0; color: "#232130" }
                        GradientStop { position: 1; color: "#1B1A22" }
                    }
                    border.color: serverSearch.activeFocus ? "#FF8A3C" : "#332F3D"
                    border.width: 1
                    Behavior on border.color { ColorAnimation { duration: 120 } }
                    Row {
                        anchors.fill: parent
                        anchors.leftMargin: 10
                        anchors.rightMargin: 10
                        spacing: 8
                        Icon { width: 14; height: 14; y: 10; pathData: "M10.5 3.5a7 7 0 1 1 0 14 7 7 0 0 1 0-14zM16 16l5 5"; strokeWidth: 1.7; color: "#9A9BA6" }
                        TextInput {
                            id: serverSearch
                            y: 9
                            width: parent.width - 30
                            color: "#F2F2F4"
                            font.pixelSize: 12
                            clip: true
                            selectByMouse: true
                            onTextEdited: root.query = text
                            Text {
                                visible: serverSearch.text === ""
                                anchors.verticalCenter: parent.verticalCenter
                                text: "Поиск серверов…"
                                color: "#6F707B"
                                font.pixelSize: 12
                            }
                        }
                    }
                }
                Row {
                    spacing: 7
                    Repeater {
                        model: ["Все", "Избранные", "Мини-игры", "Выживание"]
                        delegate: Rectangle {
                            required property string modelData
                            width: chipLabel.implicitWidth + 22
                            height: 36
                            radius: 10
                            readonly property bool selected: root.chip === modelData
                            color: selected ? "#3A2417" : "#1E1C25"
                            border.color: selected ? "#FF8A3C" : "#332F3D"
                            border.width: 1
                            Behavior on border.color { ColorAnimation { duration: 120 } }
                            Text {
                                id: chipLabel
                                anchors.centerIn: parent
                                text: modelData
                                color: selected ? "#FFB066" : "#C9CAD0"
                                font.pixelSize: 11
                                font.weight: selected ? Font.Bold : Font.Normal
                            }
                            MouseArea { anchors.fill: parent; cursorShape: Qt.PointingHandCursor; onClicked: root.chip = modelData }
                        }
                    }
                }
            }

            // Список серверов
            Column {
                width: parent.width
                spacing: 11
                Repeater {
                    model: root.visibleServers()
                    delegate: Rectangle {
                        required property var modelData
                        width: parent.width
                        height: 78
                        radius: 15
                        gradient: Gradient {
                            GradientStop { position: 0; color: rowMouse.containsMouse ? "#221F28" : "#1C1A22" }
                            GradientStop { position: 1; color: rowMouse.containsMouse ? "#1A181F" : "#161419" }
                        }
                        border.color: rowMouse.containsMouse ? "#FF8A3C" : "#2C2A34"
                        border.width: 1
                        Behavior on border.color { ColorAnimation { duration: 140 } }

                        Rectangle { // оранжевая кромка слева при наведении
                            visible: rowMouse.containsMouse
                            width: 3
                            anchors.top: parent.top; anchors.bottom: parent.bottom; anchors.left: parent.left
                            anchors.topMargin: 12; anchors.bottomMargin: 12
                            radius: 1.5
                            color: "#FF8A3C"
                        }
                        Rectangle { // кромка-блик сверху
                            anchors.left: parent.left; anchors.right: parent.right; anchors.top: parent.top
                            anchors.margins: 1
                            height: 1.2
                            radius: 1
                            color: "#1BFFFFFF"
                        }

                        MouseArea { // клик по строке; звёздочка выше по z
                            id: rowMouse
                            anchors.fill: parent
                            hoverEnabled: true
                            cursorShape: Qt.PointingHandCursor
                            onClicked: root.toast("Прототип: вход на «" + modelData.name + "» появится позже")
                        }

                        Row {
                            anchors.fill: parent
                            anchors.leftMargin: 12
                            anchors.rightMargin: 12
                            spacing: 13

                            // Избранное
                            Icon {
                                id: favStar
                                y: 26
                                width: 17; height: 17
                                filled: root.favorites[modelData.name] === true
                                pathData: "M12 3l2.7 5.6 6.1.8-4.5 4.3 1.1 6.1L12 17l-5.4 2.8 1.1-6.1L3.2 9.4l6.1-.8z"
                                strokeWidth: 1.5
                                color: root.favorites[modelData.name] === true ? "#FFB84D" : "#5A5B66"
                                TapHandler { onTapped: root.toggleFav(modelData.name) }
                            }

                            // Реальная иконка сервера (та же, что шлёт клиент в таб-листе)
                            Rectangle {
                                y: 12
                                width: 54; height: 54
                                radius: 11
                                clip: true
                                color: "#141217"
                                border.color: "#332F3D"
                                border.width: 1
                                Image {
                                    anchors.fill: parent
                                    source: modelData.icon
                                    fillMode: Image.PreserveAspectCrop
                                    smooth: false
                                }
                            }

                            Column {
                                y: 16
                                spacing: 3
                                Text {
                                    text: modelData.name
                                    color: "#FFFFFF"
                                    font.pixelSize: 14
                                    font.weight: Font.Bold
                                }
                                Text {
                                    text: modelData.kind + "  ·  " + modelData.addr
                                    color: "#8B8C95"
                                    font.pixelSize: 10
                                }
                            }

                            Item { width: 1 }

                            Column { // онлайн + «сигнал»
                                y: 15
                                spacing: 5
                                width: 150
                                Text {
                                    width: parent.width
                                    text: modelData.online.toLocaleString("ru-RU") + " / " + modelData.max.toLocaleString("ru-RU")
                                    color: "#DCDCE1"
                                    font.pixelSize: 12
                                    font.weight: Font.DemiBold
                                    horizontalAlignment: Text.AlignHCenter
                                }
                                Row {
                                    x: (150 - 37) / 2
                                    spacing: 3
                                    Repeater {
                                        model: 5
                                        delegate: Rectangle {
                                            required property int index
                                            width: 5
                                            height: 5 + index * 3.4
                                            y: (5 + 4 * 3.4) - height
                                            radius: 1.6
                                            color: index < modelData.bars ? "#3DDC84" : "#2A2B33"
                                        }
                                    }
                                }
                            }

                        }
                    }
                }
            }

            Rectangle { // Добавить сервер (внизу, на всю ширину)
                width: parent.width; height: 40
                radius: 12
                color: addMouse.containsMouse ? "#241F26" : "#1C1A21"
                border.color: "#3A3744"
                border.width: 1
                Behavior on color { ColorAnimation { duration: 120 } }
                Row {
                    anchors.centerIn: parent
                    spacing: 8
                    Icon { width: 13; height: 13; y: 1; pathData: "M12 5v14M5 12h14"; strokeWidth: 2.2; color: "#FFB066" }
                    Text { text: "Добавить сервер"; color: "#FFB066"; font.pixelSize: 12; font.weight: Font.DemiBold; anchors.verticalCenter: parent.verticalCenter }
                }
                MouseArea { id: addMouse; anchors.fill: parent; hoverEnabled: true; cursorShape: Qt.PointingHandCursor; onClicked: root.toast("Прототип: добавление серверов появится позже") }
            }

            Text {
                width: parent.width
                text: "Иконки и онлайн — сняты с серверов через статус-API 28.11.2026. Вход реализуется после полного переезда на C++."
                color: "#5E5F6B"
                font.pixelSize: 9
                wrapMode: Text.WordWrap
            }
        }

        // ══ Правая колонка: промо ══
        Item {
            width: 296
            height: parent.height

            Rectangle {
                id: promo
                anchors.bottom: parent.bottom
                anchors.bottomMargin: 0
                width: parent.width
                height: 380
                radius: 18
                clip: true
                border.color: "#3A3040"
                border.width: 1

                Image {
                    anchors.fill: parent
                    source: "qrc:/assets/hero-cliff.jpg"
                    fillMode: Image.PreserveAspectCrop
                    smooth: true
                }
                Rectangle {
                    anchors.fill: parent
                    gradient: Gradient {
                        GradientStop { position: 0; color: "#40120E16" }
                        GradientStop { position: 0.55; color: "#A0140E14" }
                        GradientStop { position: 1; color: "#D0140E14" }
                    }
                }
                // тёплая засветка снизу
                Rectangle {
                    anchors.left: parent.left; anchors.right: parent.right; anchors.bottom: parent.bottom
                    height: 130
                    gradient: Gradient {
                        GradientStop { position: 0; color: "#00F07832" }
                        GradientStop { position: 1; color: "#59F07832" }
                    }
                }

                Column {
                    anchors.fill: parent
                    anchors.margins: 20
                    spacing: 10
                    Item { height: 130 }
                    Text {
                        width: parent.width
                        text: "Создай свой сервер!"
                        color: "#FFFFFF"
                        font.pixelSize: 20
                        font.weight: Font.Black
                        font.letterSpacing: -0.2
                        wrapMode: Text.WordWrap
                        style: Text.Raised
                        styleColor: "#66000000"
                    }
                    Text {
                        width: parent.width
                        text: "Свой мир, свои правила, свои друзья — за пять минут"
                        color: "#EAE7EF"
                        font.pixelSize: 11
                        wrapMode: Text.WordWrap
                        lineHeight: 1.35
                    }
                    Item { height: 4 }
                    Rectangle {
                        width: 150; height: 36
                        radius: 11
                        gradient: Gradient {
                            GradientStop { position: 0; color: promoMouse.containsMouse ? "#FF9440" : "#FF8A3C" }
                            GradientStop { position: 0.55; color: "#F07832" }
                            GradientStop { position: 1; color: "#D65A24" }
                        }
                        Text { anchors.centerIn: parent; text: "Подробнее"; color: "#FFFFFF"; font.pixelSize: 12; font.weight: Font.Bold }
                        MouseArea { id: promoMouse; anchors.fill: parent; hoverEnabled: true; cursorShape: Qt.PointingHandCursor; onClicked: root.toast("Прототип: создание сервера появится позже") }
                    }
                }
            }
        }
    }
}
