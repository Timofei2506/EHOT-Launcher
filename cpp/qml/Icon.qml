import QtQuick
import QtQuick.Shapes

// Строчный (stroke) SVG-путь иконки из Tokens.axaml лаунчера.
Shape {
    id: root
    width: 20
    height: 20
    preferredRendererType: Shape.CurveRenderer

    property color color: "#999BA6"
    property string pathData: ""
    property real strokeWidth: 1.6
    property bool filled: false

    ShapePath {
        fillColor: root.filled ? root.color : "transparent"
        strokeColor: root.filled ? "transparent" : root.color
        strokeWidth: root.strokeWidth
        capStyle: ShapePath.RoundCap
        joinStyle: ShapePath.RoundJoin
        PathSvg { path: root.pathData }
    }
}
