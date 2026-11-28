#include "SkinPreviewItem.h"

#include <QMouseEvent>
#include <QWheelEvent>
#include <QPainter>
#include <QPainterPath>
#include <QTransform>
#include <QCursor>
#include <cmath>
#include <algorithm>

namespace {
constexpr double kPi = 3.14159265358979323846;
constexpr double kDegToRad = kPi / 180.0;

struct Projected { double x, y, z; };

Projected project(const double p[3], double yaw, double pitch)
{
    const double cosY = std::cos(yaw), sinY = std::sin(yaw);
    const double x = p[0] * cosY - p[2] * sinY;
    const double z = p[0] * sinY + p[2] * cosY;
    const double cosP = std::cos(pitch), sinP = std::sin(pitch);
    const double y = p[1] * cosP - z * sinP;
    const double z2 = p[1] * sinP + z * cosP;
    return { x, y, z2 };
}
} // namespace

SkinPreviewItem::SkinPreviewItem(QQuickItem* parent) : QQuickPaintedItem(parent)
{
    setOpaquePainting(false);
    setAntialiasing(true);
    setAcceptHoverEvents(true);
    setAcceptedMouseButtons(Qt::LeftButton);

    // Тихое покачивание в покое — превью «живое», но не раздражает.
    m_swayTimer.setInterval(33);
    connect(&m_swayTimer, &QTimer::timeout, this, [this]() {
        m_phase += 0.033;
        if (m_autoSway && !m_dragging)
            update();
    });
    m_swayTimer.start();

    rebuildModel();
}

void SkinPreviewItem::setSkinPath(const QString& path)
{
    if (m_skinPath == path)
        return;
    m_skinPath = path;
    loadSkin();
    emit skinPathChanged();
    update();
}

void SkinPreviewItem::setYaw(double value)
{
    const double clamped = std::clamp(value, -720.0, 720.0);
    if (qFuzzyCompare(m_yaw, clamped))
        return;
    m_yaw = clamped;
    emit yawChanged();
    update();
}

void SkinPreviewItem::setPitch(double value)
{
    const double clamped = std::clamp(value, -30.0, 30.0);
    if (qFuzzyCompare(m_pitch, clamped))
        return;
    m_pitch = clamped;
    emit pitchChanged();
    update();
}

void SkinPreviewItem::setAutoSway(bool value)
{
    if (m_autoSway == value)
        return;
    m_autoSway = value;
    emit autoSwayChanged();
}

void SkinPreviewItem::loadSkin()
{
    m_skin = QImage();
    m_texHeight = 64;
    m_slim = false;
    m_legacy = false;

    if (!m_skinPath.isEmpty())
    {
        QString local = m_skinPath;
        if (local.startsWith(QLatin1String("qrc:/")))
            local = QLatin1String(":/") + local.mid(5);
        else if (!local.startsWith(QLatin1String(":/")))
            local = m_skinPath; // обычный путь к файлу

        QImage img;
        img.load(local);
        if (!img.isNull())
        {
            m_skin = img.convertToFormat(QImage::Format_ARGB32);
            m_texHeight = m_skin.height();
            m_legacy = m_texHeight <= 32;

            // Slim (Alex): 4-й столбец передней грани правой руки (x=47, y=20..31) прозрачен.
            if (!m_legacy)
            {
                int transparent = 0;
                for (int y = 20; y < 32; ++y)
                    if (qAlpha(m_skin.pixel(47, y)) < 8)
                        ++transparent;
                m_slim = transparent >= 10;
            }
        }
    }

    rebuildModel();
}

SkinPreviewItem::Box SkinPreviewItem::makeBox(double x0, double y0, double z0, double x1, double y1, double z1,
                                              const BoxFace (&faces)[6], double inflate)
{
    Box box;
    box.x0 = x0 - inflate; box.y0 = y0 - inflate; box.z0 = z0 - inflate;
    box.x1 = x1 + inflate; box.y1 = y1 + inflate; box.z1 = z1 + inflate;
    for (int i = 0; i < 6; ++i)
        box.faces[i] = faces[i];
    return box;
}

void SkinPreviewItem::fillFaces(int u, int v, int w, int h, int d, int cellW, BoxFace (&out)[6])
{
    // Стандартная раскладка Minecraft: от левого верхнего угла области идут
    // верх (w×d), низ (w×d), право (d×h), перед (w×h), лево (d×h), зад (w×h).
    const int step = cellW > 0 ? cellW : w;
    const int top = u + d, bottom = u + d + step, right = u, front = u + d, left = u + d + step, back = u + d + step + d;
    out[0] = { front, v + d, w, h, 1.00, { 4, 5, 1, 0 } };
    out[1] = { back,  v + d, w, h, 0.80, { 6, 7, 3, 2 } };
    out[2] = { right, v + d, d, h, 0.90, { 5, 6, 2, 1 } };
    out[3] = { left,  v + d, d, h, 0.86, { 7, 4, 0, 3 } };
    out[4] = { top,   v,     w, d, 1.00, { 4, 5, 6, 7 } };
    out[5] = { bottom,v,     w, d, 0.65, { 3, 2, 1, 0 } };
}

SkinPreviewItem::Box SkinPreviewItem::head(bool hat)
{
    BoxFace faces[6];
    fillFaces(hat ? 32 : 0, 0, 8, 8, 8, -1, faces);
    return makeBox(-4, 24, -4, 4, 32, 4, faces, hat ? 0.35 : 0.0);
}

SkinPreviewItem::Box SkinPreviewItem::body(bool jacket)
{
    BoxFace faces[6];
    fillFaces(16, jacket ? 32 : 16, 8, 12, 4, -1, faces);
    return makeBox(-4, 12, -2, 4, 24, 2, faces, jacket ? 0.35 : 0.0);
}

SkinPreviewItem::Box SkinPreviewItem::limb(LimbKind kind, bool slim)
{
    BoxFace faces[6];
    switch (kind)
    {
    case RightArm:
        fillFaces(40, 16, slim ? 3 : 4, 12, 4, 4, faces);
        return slim ? makeBox(-8, 12, -2, -5, 24, 2, faces) : makeBox(-8, 12, -2, -4, 24, 2, faces);
    case LeftArm:
        fillFaces(32, 48, slim ? 3 : 4, 12, 4, 4, faces);
        return slim ? makeBox(5, 12, -2, 8, 24, 2, faces) : makeBox(4, 12, -2, 8, 24, 2, faces);
    case RightLeg:
        fillFaces(0, 16, 4, 12, 4, -1, faces);
        return makeBox(-4, 0, -2, 0, 12, 2, faces);
    default: // LeftLeg
        fillFaces(16, 48, 4, 12, 4, -1, faces);
        return makeBox(0, 0, -2, 4, 12, 2, faces);
    }
}

SkinPreviewItem::Box SkinPreviewItem::limbOverlay(LimbKind kind, bool slim)
{
    BoxFace faces[6];
    switch (kind)
    {
    case RightArm:
        fillFaces(40, 32, slim ? 3 : 4, 12, 4, 4, faces);
        return slim ? makeBox(-8, 12, -2, -5, 24, 2, faces, 0.35) : makeBox(-8, 12, -2, -4, 24, 2, faces, 0.35);
    case LeftArm:
        fillFaces(48, 48, slim ? 3 : 4, 12, 4, 4, faces);
        return slim ? makeBox(5, 12, -2, 8, 24, 2, faces, 0.35) : makeBox(4, 12, -2, 8, 24, 2, faces, 0.35);
    case RightLeg:
        fillFaces(0, 32, 4, 12, 4, -1, faces);
        return makeBox(-4, 0, -2, 0, 12, 2, faces, 0.35);
    default: // LeftLeg
        fillFaces(0, 48, 4, 12, 4, -1, faces);
        return makeBox(0, 0, -2, 4, 12, 2, faces, 0.35);
    }
}

SkinPreviewItem::Box SkinPreviewItem::limbLegacy(LimbKind kind)
{
    BoxFace faces[6];
    switch (kind)
    {
    case RightArm:
        fillFaces(40, 16, 4, 12, 4, -1, faces);
        return makeBox(-8, 12, -2, -4, 24, 2, faces);
    case LeftArm:
        fillFaces(40, 16, 4, 12, 4, -1, faces); // у legacy своей области нет — берём правые
        return makeBox(4, 12, -2, 8, 24, 2, faces);
    case RightLeg:
        fillFaces(0, 16, 4, 12, 4, -1, faces);
        return makeBox(-4, 0, -2, 0, 12, 2, faces);
    default:
        fillFaces(0, 16, 4, 12, 4, -1, faces);
        return makeBox(0, 0, -2, 4, 12, 2, faces);
    }
}

void SkinPreviewItem::corner(const Box& box, int index, double out[3])
{
    // 0..3 — нижние (y0), 4..7 — верхние (y1); порядок CCW снаружи для front-face winding не важен (двусторонний рендер)
    switch (index)
    {
    case 0: out[0] = box.x0; out[1] = box.y0; out[2] = box.z1; return; // левый перед нижний
    case 1: out[0] = box.x1; out[1] = box.y0; out[2] = box.z1; return;
    case 2: out[0] = box.x1; out[1] = box.y0; out[2] = box.z0; return;
    case 3: out[0] = box.x0; out[1] = box.y0; out[2] = box.z0; return;
    case 4: out[0] = box.x0; out[1] = box.y1; out[2] = box.z1; return; // левый перед верхний
    case 5: out[0] = box.x1; out[1] = box.y1; out[2] = box.z1; return;
    case 6: out[0] = box.x1; out[1] = box.y1; out[2] = box.z0; return;
    default: out[0] = box.x0; out[1] = box.y1; out[2] = box.z0; return;
    }
}

void SkinPreviewItem::rebuildModel()
{
    m_model.clear();
    if (m_legacy)
    {
        m_model.push_back(limbLegacy(RightArm));
        m_model.push_back(limbLegacy(LeftArm));
        m_model.push_back(limbLegacy(RightLeg));
        m_model.push_back(limbLegacy(LeftLeg));
        m_model.push_back(body(false));
        m_model.push_back(head(false));
        return;
    }
    m_model.push_back(limb(RightArm, m_slim));
    m_model.push_back(limb(LeftArm, m_slim));
    m_model.push_back(limb(RightLeg, false));
    m_model.push_back(limb(LeftLeg, false));
    m_model.push_back(body(false));
    m_model.push_back(head(false));
    m_model.push_back(limbOverlay(RightArm, m_slim));
    m_model.push_back(limbOverlay(LeftArm, m_slim));
    m_model.push_back(limbOverlay(RightLeg, false));
    m_model.push_back(limbOverlay(LeftLeg, false));
    m_model.push_back(body(true));
    m_model.push_back(head(true));
}

void SkinPreviewItem::mousePressEvent(QMouseEvent* event)
{
    m_dragging = true;
    m_last = event->position();
    setCursor(Qt::SizeAllCursor);
    event->accept();
}

void SkinPreviewItem::mouseMoveEvent(QMouseEvent* event)
{
    if (!m_dragging)
        return;
    const QPointF d = event->position() - m_last;
    setYaw(m_yaw + d.x() * 0.6);
    setPitch(m_pitch - d.y() * 0.4);
    m_last = event->position();
    event->accept();
}

void SkinPreviewItem::mouseReleaseEvent(QMouseEvent* event)
{
    m_dragging = false;
    unsetCursor();
    event->accept();
}

void SkinPreviewItem::wheelEvent(QWheelEvent* event)
{
    setYaw(m_yaw + event->angleDelta().y() * 0.05);
    event->accept();
}

void SkinPreviewItem::drawPlaceholder(QPainter* painter) const
{
    const double unit = std::min(width(), height()) / 16.0;
    const double cx = width() / 2.0;
    const double top = height() / 2.0 - (10.0 * unit / 2.0);

    painter->setRenderHint(QPainter::Antialiasing, true);
    const QColor muted(0x2E, 0x31, 0x3B);
    const QColor line(0x3A, 0x3E, 0x4A);
    painter->setPen(QPen(line, 1));
    painter->setBrush(muted);

    painter->setBrush(muted);
    painter->drawRoundedRect(QRectF(cx - 2.1 * unit, top, 4.2 * unit, 4.2 * unit), 1.6 * unit, 1.6 * unit);
    painter->drawRoundedRect(QRectF(cx - 2.5 * unit, top + 5.0 * unit, 5.0 * unit, 7.0 * unit), 1.6 * unit, 1.6 * unit);
    painter->drawRoundedRect(QRectF(cx - 2.5 * unit, top + 12.6 * unit, 2.0 * unit, 4.6 * unit), 0.9 * unit, 0.9 * unit);
    painter->drawRoundedRect(QRectF(cx + 0.5 * unit, top + 12.6 * unit, 2.0 * unit, 4.6 * unit), 0.9 * unit, 0.9 * unit);
}

void SkinPreviewItem::paint(QPainter* painter)
{
    painter->setRenderHint(QPainter::Antialiasing, true);
    painter->setRenderHint(QPainter::SmoothPixmapTransform, false); // пиксельная текстура — без размытия

    const double w = width();
    const double h = height();
    if (w <= 0 || h <= 0)
        return;

    if (m_skin.isNull())
    {
        drawPlaceholder(painter);
        return;
    }

    const double swayYaw = (m_autoSway && !m_dragging) ? std::sin(m_phase * 0.9) * 5.0 : 0.0;
    const double swayY = (m_autoSway && !m_dragging) ? std::sin(m_phase * 1.8) * 1.6 : 0.0;
    const double yaw = (m_yaw + swayYaw) * kDegToRad;
    const double pitch = m_pitch * kDegToRad;
    const double scale = std::min(w / 22.0, h / 44.0);
    const double cx = w / 2.0;
    const double cy = h / 2.0 + swayY;

    struct FaceDraw { QPolygonF poly; const BoxFace* src; double depth; };
    std::vector<FaceDraw> out;
    out.reserve(m_model.size() * 6);

    for (const Box& box : m_model)
    {
        for (const BoxFace& face : box.faces)
        {
            QPolygonF poly;
            poly.reserve(4);
            double depth = 0.0;
            for (int i = 0; i < 4; ++i)
            {
                double c[3];
                corner(box, face.corners[i], c);
                const Projected p = project(c, yaw, pitch);
                depth += p.z;
                poly << QPointF(cx + p.x * scale, cy - (p.y - 16.0) * scale);
            }
            out.push_back({ poly, &face, depth / 4.0 });
        }
    }

    std::stable_sort(out.begin(), out.end(), [](const FaceDraw& a, const FaceDraw& b) { return a.depth < b.depth; });

    for (const FaceDraw& fd : out)
    {
        const BoxFace& src = *fd.src;
        const QPointF c0 = fd.poly.at(0);
        const QPointF c1 = fd.poly.at(1);
        const QPointF c3 = fd.poly.at(3);

        const QPointF u((c1 - c0) / src.w);
        const QPointF v((c3 - c0) / src.h);

        painter->save();
        painter->setTransform(QTransform(u.x(), u.y(), v.x(), v.y(), c0.x(), c0.y()));
        painter->drawImage(QRectF(0, 0, src.w, src.h), m_skin, QRectF(src.u, src.v, src.w, src.h));
        painter->restore();

        // затемнение нелицевых граней — читаемый объём
        if (src.light < 1.0)
        {
            const int alpha = (int)std::clamp((1.0 - src.light) * 200.0, 0.0, 255.0);
            painter->setPen(Qt::NoPen);
            painter->setBrush(QColor(10, 8, 6, alpha));
            painter->drawPolygon(fd.poly);
        }
    }
}
