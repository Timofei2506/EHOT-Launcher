#pragma once

#include <QQuickPaintedItem>
#include <QImage>
#include <QPointF>
#include <QTimer>
#include <vector>

class QMouseEvent;
class QWheelEvent;

/// Объёмное превью Minecraft-скина: персонаж собирается из областей текстуры
/// (голова/тело/руки/ноги + второй слой) и рисуется ортографической проекцией
/// с аффинным преобразованием граней. Перетаскивается мышью, покачивается в покое.
/// Поддерживаются текстуры 64×64, legacy 64×32 и slim-модель (Alex).
class SkinPreviewItem : public QQuickPaintedItem
{
    Q_OBJECT
    Q_PROPERTY(QString skinPath READ skinPath WRITE setSkinPath NOTIFY skinPathChanged)
    /// Местный путь/URL к PNG-текстуре (qrc или файл, в т.ч. скачанная c Mojang).
    Q_PROPERTY(double yaw READ yaw WRITE setYaw NOTIFY yawChanged)
    Q_PROPERTY(double pitch READ pitch WRITE setPitch NOTIFY pitchChanged)
    Q_PROPERTY(bool autoSway READ autoSway WRITE setAutoSway NOTIFY autoSwayChanged)
    Q_PROPERTY(bool slim READ slim NOTIFY skinPathChanged)
    Q_PROPERTY(bool hasSkin READ hasSkin NOTIFY skinPathChanged)

public:
    explicit SkinPreviewItem(QQuickItem* parent = nullptr);

    void paint(QPainter* painter) override;

    QString skinPath() const { return m_skinPath; }
    void setSkinPath(const QString& path);

    double yaw() const { return m_yaw; }
    void setYaw(double value);
    double pitch() const { return m_pitch; }
    void setPitch(double value);
    bool autoSway() const { return m_autoSway; }
    void setAutoSway(bool value);
    bool slim() const { return m_slim; }
    bool hasSkin() const { return !m_skin.isNull(); }

Q_SIGNALS:
    void skinPathChanged();
    void yawChanged();
    void pitchChanged();
    void autoSwayChanged();

protected:
    void mousePressEvent(QMouseEvent* event) override;
    void mouseMoveEvent(QMouseEvent* event) override;
    void mouseReleaseEvent(QMouseEvent* event) override;
    void wheelEvent(QWheelEvent* event) override;

private:
    struct BoxFace
    {
        int u = 0, v = 0, w = 0, h = 0;
        double light = 1.0;
        int corners[4]{};
    };
    struct Box
    {
        double x0{}, y0{}, z0{}, x1{}, y1{}, z1{};
        BoxFace faces[6]{};
    };

    static Box makeBox(double x0, double y0, double z0, double x1, double y1, double z1,
                       const BoxFace (&faces)[6], double inflate = 0.0);
    static void fillFaces(int u, int v, int w, int h, int d, int cellW, BoxFace (&out)[6]);
    static Box head(bool hat);
    static Box body(bool jacket);
    enum LimbKind { RightArm = 0, LeftArm = 1, RightLeg = 2, LeftLeg = 3 };
    static Box limb(LimbKind kind, bool slim);
    static Box limbOverlay(LimbKind kind, bool slim);
    static Box limbLegacy(LimbKind kind);
    static void corner(const Box& box, int index, double out[3]);

    void loadSkin();
    void rebuildModel();
    void drawPlaceholder(QPainter* painter) const;

    QString m_skinPath;
    QImage m_skin;
    int m_texHeight = 64;
    bool m_slim = false;
    bool m_legacy = false;

    double m_yaw = -28.0;
    double m_pitch = 6.0;
    double m_phase = 0.0;
    bool m_autoSway = true;
    bool m_dragging = false;
    QPointF m_last;
    QTimer m_swayTimer;

    std::vector<Box> m_model;
};
