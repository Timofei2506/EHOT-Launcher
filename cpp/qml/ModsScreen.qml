import QtQuick

// Объединённый раздел «Моды, Ресурспаки и Шейдеры» (как на концепте):
// табы + поиск + живые фильтры/сортировка. Каталог демонстрационный:
// иконки и названия — настоящие (с Modrinth), установка — заглушка (прототип).
Item {
    id: root
    signal toast(string message)

    property string query: ""
    property string tab: "Все"                 // Все | Моды | Ресурспаки | Шейдеры
    property bool showMods: true
    property bool showPacks: true
    property bool showShaders: true
    property string versionFilter: "Все версии"
    property int sortIndex: 0                  // 0 = по популярности, 1 = по названию
    readonly property var sortNames: ["По популярности", "По названию"]
    readonly property var versionChoices: ["Все версии", "1.21.4", "1.20.1", "1.16.5"]

    readonly property var catalog: [
        { name: "Sodium", type: "Моды", desc: "Оптимизация и повышение FPS", dl: 12.5, dlText: "12.5M", ver: "1.20.4+", icon: "qrc:/assets/mods/sodium.png" },
        { name: "Iris Shaders", type: "Шейдеры", desc: "Красивые шейдеры для Minecraft", dl: 8.7, dlText: "8.7M", ver: "1.21+", icon: "qrc:/assets/mods/iris.png" },
        { name: "Xaero's Minimap", type: "Моды", desc: "Миникарта прямо в HUD", dl: 7.1, dlText: "7.1M", ver: "1.18+", icon: "qrc:/assets/mods/xaero.png" },
        { name: "JourneyMap", type: "Моды", desc: "Интерактивная карта мира", dl: 6.4, dlText: "6.4M", ver: "1.21+", icon: "qrc:/assets/mods/journeymap.png" },
        { name: "FerriteCore", type: "Моды", desc: "Меньше памяти — больше FPS", dl: 5.8, dlText: "5.8M", ver: "1.20.1+", icon: "qrc:/assets/mods/ferritecore.png" },
        { name: "Faithful 64x", type: "Ресурспаки", desc: "HD-текстуры в стиле ванили", dl: 4.2, dlText: "4.2M", ver: "1.21+", icon: "qrc:/assets/mods/faithful.png" },
        { name: "Complementary", type: "Шейдеры", desc: "Свет, вода и небо как в кино", dl: 3.1, dlText: "3.1M", ver: "1.20+", icon: "qrc:/assets/mods/complementary.png" },
        { name: "Fresh Animations", type: "Ресурспаки", desc: "Анимации мобов и животных", dl: 2.6, dlText: "2.6M", ver: "1.20+", icon: "qrc:/assets/mods/fresh.png" }
    ]

    ListModel { id: viewModel }

    function rebuild() {
        let list = catalog.filter(function (it) {
            if (tab !== "Все" && it.type !== tab) return false;
            if (it.type === "Моды" && !showMods) return false;
            if (it.type === "Ресурспаки" && !showPacks) return false;
            if (it.type === "Шейдеры" && !showShaders) return false;
            if (query !== "" && it.name.toLowerCase().indexOf(query.toLowerCase()) === -1) return false;
            return true;
        });
        if (sortIndex === 1)
            list.sort(function (a, b) { return a.name.localeCompare(b.name); });
        else
            list.sort(function (a, b) { return b.dl - a.dl; });
        viewModel.clear();
        for (let i = 0; i < list.length; i++)
            viewModel.append(list[i]);
    }

    onQueryChanged: rebuild()
    onTabChanged: rebuild()
    onShowModsChanged: rebuild()
    onShowPacksChanged: rebuild()
    onShowShadersChanged: rebuild()
    onSortIndexChanged: rebuild()
    Component.onCompleted: rebuild()

    function resetFilters() {
        query = ""; tab = "Все";
        showMods = true; showPacks = true; showShaders = true;
        versionFilter = "Все версии"; sortIndex = 0;
        toast("Фильтры сброшены");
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
                    text: "Моды, Ресурспаки и Шейдеры"
                    color: "#FFFFFF"
                    font.pixelSize: 21
                    font.weight: Font.Black
                    font.letterSpacing: -0.2
                    font.family: "Segoe UI, Inter, Noto Sans, DejaVu Sans, sans-serif"
                }
                Text {
                    text: "Всё для твоего Minecraft — в одном разделе"
                    color: "#8F9099"
                    font.pixelSize: 11
                }
            }

            Row {
                anchors.right: parent.right
                anchors.verticalCenter: parent.verticalCenter
                spacing: 10

                // Поиск
                Rectangle {
                    width: 236; height: 36
                    radius: 10
                    gradient: Gradient {
                        GradientStop { position: 0; color: "#232130" }
                        GradientStop { position: 1; color: "#1B1A22" }
                    }
                    border.color: searchInput.activeFocus ? "#FF8A3C" : "#332F3D"
                    border.width: 1
                    Behavior on border.color { ColorAnimation { duration: 120 } }

                    Row {
                        anchors.fill: parent
                        anchors.leftMargin: 11
                        anchors.rightMargin: 11
                        spacing: 8
                        Icon {
                            width: 15; height: 15
                            y: 10
                            pathData: "M10.5 3.5a7 7 0 1 1 0 14 7 7 0 0 1 0-14zM16 16l5 5"
                            strokeWidth: 1.7
                            color: "#9A9BA6"
                        }
                        TextInput {
                            id: searchInput
                            y: 9
                            width: parent.width - 32
                            color: "#F2F2F4"
                            font.pixelSize: 12
                            clip: true
                            selectByMouse: true
                            onTextEdited: root.query = text
                            Text {
                                visible: searchInput.text === ""
                                anchors.verticalCenter: parent.verticalCenter
                                text: "Поиск по названию…"
                                color: "#6F707B"
                                font.pixelSize: 12
                            }
                        }
                    }
                }
            }
        }

        // ══ Табы: Все / Моды / Ресурспаки / Шейдеры ══
        Row {
            spacing: 8
            Repeater {
                model: ["Все", "Моды", "Ресурспаки", "Шейдеры"]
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

                    Rectangle { // верхний блик выбранного таба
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

        // ══ Каталог + фильтры ══
        Row {
            width: parent.width
            height: parent.height - 48 - 13 - 34 - 13
            spacing: 16

            // Сетка карточек
            Item {
                width: parent.width - 214
                height: parent.height
                clip: true

                Grid {
                    id: gridFlow
                    width: parent.width
                    columns: 3
                    rowSpacing: 12
                    columnSpacing: 12

                    Repeater {
                        model: viewModel
                        delegate: Rectangle {
                            required property string name
                            required property string dlText
                            required property string ver
                            required property string icon
                            required property real dl
                            width: 186; height: 176
                            radius: 15
                            gradient: Gradient {
                                GradientStop { position: 0; color: cardMouse.containsMouse ? "#26232E" : "#211F28" }
                                GradientStop { position: 1; color: cardMouse.containsMouse ? "#1C1A22" : "#18161D" }
                            }
                            border.color: cardMouse.containsMouse ? "#FF8A3C" : "#2C2A34"
                            border.width: 1
                            Behavior on border.color { ColorAnimation { duration: 140 } }
                            // Grid сам управляет x/y — подъём делаем transform'ом
                            transform: Translate {
                                y: cardMouse.containsMouse ? -3 : 0
                                Behavior on y { NumberAnimation { duration: 140; easing.type: Easing.OutCubic } }
                            }

                            Rectangle { // стеклянная кромка сверху
                                anchors.left: parent.left; anchors.right: parent.right; anchors.top: parent.top
                                anchors.margins: 1
                                height: 1.3
                                radius: 1
                                color: "#1FFFFFFF"
                            }

                            Column {
                                anchors.fill: parent
                                anchors.margins: 10
                                spacing: 4

                                Rectangle { // иконка проекта (настоящая, с Modrinth)
                                    width: 54; height: 54
                                    radius: 12
                                    x: (parent.width - 54) / 2
                                    color: "#141217"
                                    clip: true
                                    border.color: "#2E2C35"
                                    border.width: 1
                                    Image {
                                        anchors.fill: parent
                                        source: icon
                                        fillMode: Image.PreserveAspectCrop
                                        smooth: true
                                        mipmap: true
                                    }
                                }
                                Text {
                                    width: parent.width
                                    text: name
                                    color: "#FFFFFF"
                                    font.pixelSize: 12
                                    font.weight: Font.Bold
                                    horizontalAlignment: Text.AlignHCenter
                                    elide: Text.ElideRight
                                }
                                Row {
                                    x: (parent.width - implicitWidth) / 2
                                    spacing: 5
                                    Icon {
                                        width: 11; height: 11
                                        y: 1
                                        pathData: "M12 4v12M7 11l5 5 5-5M5 20h14"
                                        strokeWidth: 2
                                        color: "#9A9BA4"
                                    }
                                    Text {
                                        text: dlText + "  ·  " + ver
                                        color: "#8F9099"
                                        font.pixelSize: 9
                                    }
                                }
                                Item { width: 1; height: 1 }
                                Rectangle { // Установить
                                    width: parent.width; height: 27
                                    radius: 9
                                    gradient: Gradient {
                                        GradientStop { position: 0; color: installMouse.containsMouse ? "#FF9440" : "#FF8A3C" }
                                        GradientStop { position: 0.55; color: "#F07832" }
                                        GradientStop { position: 1; color: "#D65A24" }
                                    }
                                    Text {
                                        anchors.centerIn: parent
                                        text: "Установить"
                                        color: "#FFFFFF"
                                        font.pixelSize: 10
                                        font.weight: Font.Bold
                                        style: Text.Raised
                                        styleColor: "#59180A00"
                                    }
                                    MouseArea {
                                        id: installMouse
                                        anchors.fill: parent
                                        hoverEnabled: true
                                        cursorShape: Qt.PointingHandCursor
                                        onClicked: root.toast("Прототип: установка «" + name + "» появится позже")
                                    }
                                }
                            }

                            MouseArea {
                                id: cardMouse
                                anchors.fill: parent
                                anchors.bottomMargin: 36 // не перехватывать кнопку
                                hoverEnabled: true
                                cursorShape: Qt.PointingHandCursor
                                onClicked: root.toast("Прототип: страница «" + name + "» позже")
                            }
                        }
                    }
                }

                Text { // пустое состояние
                    visible: viewModel.count === 0
                    anchors.centerIn: parent
                    text: "Ничего не нашлось.\nПопробуй другой запрос или сбрось фильтры."
                    color: "#6F707B"
                    font.pixelSize: 12
                    horizontalAlignment: Text.AlignHCenter
                    lineHeight: 1.4
                }
            }

            // Панель фильтров (стеклянная)
            Rectangle {
                width: 198
                height: parent.height
                radius: 16
                gradient: Gradient {
                    GradientStop { position: 0; color: "#1F1C26" }
                    GradientStop { position: 1; color: "#161420" }
                }
                border.color: "#2E2A38"
                border.width: 1

                Rectangle { // кромка-блик
                    anchors.left: parent.left; anchors.right: parent.right; anchors.top: parent.top
                    anchors.margins: 1
                    height: 1.4
                    radius: 1
                    color: "#22FFFFFF"
                }

                Column {
                    anchors.fill: parent
                    anchors.margins: 14
                    spacing: 10

                    Text {
                        text: "Фильтры"
                        color: "#FFFFFF"
                        font.pixelSize: 14
                        font.weight: Font.Bold
                    }

                    // Версия
                    Text { text: "Версия Minecraft"; color: "#8F9099"; font.pixelSize: 10 }
                    Rectangle {
                        width: parent.width; height: 32
                        radius: 9
                        color: "#232130"
                        border.color: "#332F3D"
                        Row {
                            anchors.fill: parent
                            anchors.leftMargin: 10
                            anchors.rightMargin: 10
                            spacing: 6
                            Text {
                                y: 9
                                text: root.versionFilter
                                color: "#EDEEEF"
                                font.pixelSize: 11
                                width: parent.width - 26
                                elide: Text.ElideRight
                            }
                            Icon {
                                y: 11
                                width: 10; height: 10
                                pathData: "M5 9l7 7 7-7"
                                strokeWidth: 2
                                color: "#B9BBC4"
                            }
                        }
                        MouseArea {
                            anchors.fill: parent
                            cursorShape: Qt.PointingHandCursor
                            onClicked: {
                                const i = root.versionChoices.indexOf(root.versionFilter);
                                root.versionFilter = root.versionChoices[(i + 1) % root.versionChoices.length];
                            }
                        }
                    }

                    // Тип (рабочие чекбоксы)
                    Text { text: "Тип"; color: "#8F9099"; font.pixelSize: 10 }
                    Repeater {
                        model: [
                            { label: "Моды", get: function () { return root.showMods }, set: function (v) { root.showMods = v } },
                            { label: "Ресурспаки", get: function () { return root.showPacks }, set: function (v) { root.showPacks = v } },
                            { label: "Шейдеры", get: function () { return root.showShaders }, set: function (v) { root.showShaders = v } }
                        ]
                        delegate: Row {
                            required property var modelData
                            spacing: 9
                            height: 22
                            Rectangle {
                                id: checkBox
                                width: 16; height: 16
                                radius: 4
                                y: 2
                                gradient: Gradient {
                                    GradientStop { position: 0; color: modelData.get() ? "#FF8A3C" : "#232130" }
                                    GradientStop { position: 1; color: modelData.get() ? "#D65A24" : "#1B1A22" }
                                }
                                border.color: modelData.get() ? "#FFB066" : "#3A3744"
                                border.width: 1
                                Icon {
                                    visible: modelData.get()
                                    anchors.centerIn: parent
                                    width: 10; height: 10
                                    pathData: "M4 12l5 5 10-11"
                                    strokeWidth: 2.4
                                    color: "#FFFFFF"
                                }
                                TapHandler { onTapped: modelData.set(!modelData.get()) }
                            }
                            Text {
                                y: 3
                                text: modelData.label
                                color: "#DCDCE1"
                                font.pixelSize: 11
                                TapHandler { onTapped: modelData.set(!modelData.get()) }
                            }
                        }
                    }

                    // Сортировка
                    Text { text: "Сортировка"; color: "#8F9099"; font.pixelSize: 10 }
                    Rectangle {
                        width: parent.width; height: 32
                        radius: 9
                        color: "#232130"
                        border.color: "#332F3D"
                        Row {
                            anchors.fill: parent
                            anchors.leftMargin: 10
                            anchors.rightMargin: 10
                            spacing: 6
                            Text {
                                y: 9
                                text: root.sortNames[root.sortIndex]
                                color: "#EDEEEF"
                                font.pixelSize: 11
                                width: parent.width - 26
                                elide: Text.ElideRight
                            }
                            Icon {
                                y: 11
                                width: 10; height: 10
                                pathData: "M5 9l7 7 7-7"
                                strokeWidth: 2
                                color: "#B9BBC4"
                            }
                        }
                        MouseArea {
                            anchors.fill: parent
                            cursorShape: Qt.PointingHandCursor
                            onClicked: root.sortIndex = (root.sortIndex + 1) % root.sortNames.length
                        }
                    }

                    Item { width: 1; height: 2 }

                    // Сбросить
                    Rectangle {
                        width: parent.width; height: 32
                        radius: 9
                        color: resetMouse.containsMouse ? "#2A2733" : "#221F29"
                        border.color: "#3A3744"
                        border.width: 1
                        Behavior on color { ColorAnimation { duration: 120 } }
                        Text {
                            anchors.centerIn: parent
                            text: "Сбросить"
                            color: "#EDEEEF"
                            font.pixelSize: 11
                            font.weight: Font.DemiBold
                        }
                        MouseArea {
                            id: resetMouse
                            anchors.fill: parent
                            hoverEnabled: true
                            cursorShape: Qt.PointingHandCursor
                            onClicked: root.resetFilters()
                        }
                    }

                    Text {
                        width: parent.width
                        text: "Каталог демо: названия и иконки настоящие, установка — заглушка (прототип)."
                        color: "#5E5F6B"
                        font.pixelSize: 8
                        lineHeight: 1.35
                        wrapMode: Text.WordWrap
                    }
                }
            }
        }
    }
}
