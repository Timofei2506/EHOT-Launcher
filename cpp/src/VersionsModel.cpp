#include "VersionsModel.h"

#include <QJsonArray>
#include <QJsonDocument>
#include <QJsonObject>
#include <QNetworkAccessManager>
#include <QNetworkReply>
#include <QNetworkRequest>
#include <QUrl>

namespace {
constexpr auto kManifestUrl = "https://piston-meta.mojang.com/mc/game/version_manifest_v2.json";
constexpr int kReleasesToExpose = 24;
} // namespace

VersionsModel::VersionsModel(QObject* parent) : QObject(parent)
{
    m_net = new QNetworkAccessManager(this);
    connect(m_net, &QNetworkAccessManager::finished, this, &VersionsModel::onManifestReply);

    QNetworkRequest request{ QUrl(QString::fromLatin1(kManifestUrl)) };
    request.setHeader(QNetworkRequest::UserAgentHeader, QStringLiteral("EHOT-Launcher/Qt-Prototype"));
    m_net->get(request);
}

void VersionsModel::onManifestReply(QNetworkReply* reply)
{
    reply->deleteLater();

    QStringList releases;
    if (reply->error() == QNetworkReply::NoError)
    {
        const QJsonDocument doc = QJsonDocument::fromJson(reply->readAll());
        const QJsonArray versions = doc.object().value(QStringLiteral("versions")).toArray();
        for (const QJsonValue& value : versions)
        {
            const QJsonObject entry = value.toObject();
            if (entry.value(QStringLiteral("type")).toString() == QLatin1String("release"))
            {
                const QString id = entry.value(QStringLiteral("id")).toString();
                if (!id.isEmpty())
                    releases.append(id);
            }
            if (releases.size() >= kReleasesToExpose)
                break;
        }
    }

    m_loading = false;
    emit loadingChanged();

    if (releases.isEmpty())
    {
        applyFallback();
        return;
    }

    // В манифесте версии отсортированы от новых к старым — так и отдаём.
    m_versions = releases;
    m_latest = releases.constFirst();
    m_source = QStringLiteral("mojang");
    emit releaseVersionsChanged();
}

void VersionsModel::applyFallback()
{
    // Встроенный запасной список на случай оффлайна/недоступности Mojang:
    // всегда есть что показать в выпадающем списке.
    m_versions = { QStringLiteral("1.21.11"), QStringLiteral("1.21.10"), QStringLiteral("1.21.9"),
                   QStringLiteral("1.21.8"),  QStringLiteral("1.21.7"),  QStringLiteral("1.21.6"),
                   QStringLiteral("1.21.1"),  QStringLiteral("1.21"),    QStringLiteral("1.20.6"),
                   QStringLiteral("1.20.4"),  QStringLiteral("1.19.4"),  QStringLiteral("1.18.2") };
    m_latest = m_versions.constFirst();
    m_source = QStringLiteral("fallback");
    emit releaseVersionsChanged();
}
