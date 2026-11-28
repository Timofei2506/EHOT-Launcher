#pragma once

#include <QObject>
#include <QStringList>

class QNetworkAccessManager;
class QNetworkReply;

/// Мост backend → QML: список релизных версий Minecraft из официального манифеста Mojang.
/// При недоступности сети отдаём встроенный запасной список — UI никогда не пуст.
class VersionsModel : public QObject
{
    Q_OBJECT
    Q_PROPERTY(QStringList releaseVersions READ releaseVersions NOTIFY releaseVersionsChanged)
    Q_PROPERTY(QString latestRelease READ latestRelease NOTIFY releaseVersionsChanged)
    Q_PROPERTY(bool loading READ loading NOTIFY loadingChanged)
    Q_PROPERTY(QString source READ source NOTIFY releaseVersionsChanged)

public:
    explicit VersionsModel(QObject* parent = nullptr);

    QStringList releaseVersions() const { return m_versions; }
    QString latestRelease() const { return m_latest; }
    bool loading() const { return m_loading; }
    QString source() const { return m_source; }

Q_SIGNALS:
    void releaseVersionsChanged();
    void loadingChanged();

private Q_SLOTS:
    void onManifestReply(QNetworkReply* reply);

private:
    void applyFallback();

    QNetworkAccessManager* m_net = nullptr;
    QStringList m_versions;
    QString m_latest;
    QString m_source = QStringLiteral("fallback");
    bool m_loading = true;
};
