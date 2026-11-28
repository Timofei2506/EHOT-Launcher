#include "SkinFetcher.h"

#include <QStandardPaths>
#include <QDir>
#include <QFile>
#include <QFileInfo>
#include <QJsonArray>
#include <QJsonDocument>
#include <QJsonObject>
#include <functional>
#include <QNetworkRequest>
#include <QDateTime>
#include <QImage>
#include <QColor>

namespace {
constexpr int kTimeoutMs = 8000;
} // namespace

SkinFetcher::SkinFetcher(QObject* parent) : QObject(parent)
{
    m_net.setTransferTimeout(kTimeoutMs);
}

bool SkinFetcher::loading() const
{
    return m_loading;
}

void SkinFetcher::setLoading(bool value)
{
    if (m_loading == value)
        return;
    m_loading = value;
    emit loadingChanged();
}

QString SkinFetcher::cachePathFor(const QString& nick)
{
    const QString dir = QStandardPaths::writableLocation(QStandardPaths::TempLocation) + QStringLiteral("/EHOT-Launcher/skins");
    QDir().mkpath(dir);
    return dir + QStringLiteral("/") + nick.toLower() + QStringLiteral(".png");
}

void SkinFetcher::fetchByNick(const QString& nick)
{
    const QString cleaned = nick.trimmed();
    if (cleaned.isEmpty())
    {
        emit failed(QStringLiteral("пустой ник"));
        return;
    }

    const QString cachePath = cachePathFor(cleaned);
    // Кэш младше 7 дней — отдаём сразу, без сети.
    if (QFileInfo::exists(cachePath))
    {
        const qint64 ageSec = QDateTime::currentSecsSinceEpoch() - QFileInfo(cachePath).lastModified().toSecsSinceEpoch();
        if (ageSec < 7 * 24 * 3600)
        {
            QString facePath = cachePath;
            facePath.replace(QStringLiteral(".png"), QStringLiteral(".face.png"));
            emit ready(cachePath, QFileInfo::exists(facePath) ? facePath : QString());
            return;
        }
    }

    setLoading(true);

    // 1) id профиля по нику
    const QUrl lookupUrl(QStringLiteral("https://api.minecraftservices.com/minecraft/profile/lookup/name/") + QUrl::toPercentEncoding(cleaned));
    withReply(lookupUrl, [this, cachePath](QNetworkReply* reply) {
        const QJsonDocument doc = QJsonDocument::fromJson(reply->readAll());
        const QString id = doc.object().value(QStringLiteral("id")).toString();
        if (id.isEmpty())
        {
            setLoading(false);
            emit failed(QStringLiteral("профиль не найден"));
            return;
        }
        // 2) текстуры профиля (base64 JSON)
        const QUrl sessionUrl(QStringLiteral("https://sessionserver.mojang.com/session/minecraft/profile/") + id);
        withReply(sessionUrl, [this, cachePath](QNetworkReply* sessionReply) {
            const QJsonDocument doc = QJsonDocument::fromJson(sessionReply->readAll());
            QString b64;
            const QJsonArray props = doc.object().value(QStringLiteral("properties")).toArray();
            for (const QJsonValue& v : props)
            {
                const QJsonObject obj = v.toObject();
                if (obj.value(QStringLiteral("name")).toString() == QLatin1String("textures"))
                {
                    b64 = obj.value(QStringLiteral("value")).toString();
                    break;
                }
            }
            const QJsonDocument texDoc = QJsonDocument::fromJson(QByteArray::fromBase64(b64.toLatin1()));
            const QString skinUrl = texDoc.object().value(QStringLiteral("textures")).toObject()
                .value(QStringLiteral("SKIN")).toObject().value(QStringLiteral("url")).toString();
            if (skinUrl.isEmpty())
            {
                setLoading(false);
                emit failed(QStringLiteral("скин не задан"));
                return;
            }
            downloadSkin(QUrl(skinUrl), cachePath);
        });
    });
}

void SkinFetcher::withReply(const QUrl& url, std::function<void(QNetworkReply*)> onDone)
{
    QNetworkRequest request(url);
    request.setHeader(QNetworkRequest::UserAgentHeader, QStringLiteral("EHOT-Launcher/Qt-Prototype"));
    QNetworkReply* reply = m_net.get(request);
    connect(reply, &QNetworkReply::finished, this, [this, reply, onDone = std::move(onDone)]() {
        reply->deleteLater();
        if (reply->error() != QNetworkReply::NoError)
        {
            setLoading(false);
            emit failed(reply->errorString());
            return;
        }
        onDone(reply);
    });
}

void SkinFetcher::downloadSkin(const QUrl& url, const QString& localPath)
{
    QNetworkRequest request(url);
    request.setHeader(QNetworkRequest::UserAgentHeader, QStringLiteral("EHOT-Launcher/Qt-Prototype"));
    QNetworkReply* reply = m_net.get(request);
    connect(reply, &QNetworkReply::finished, this, [this, reply, localPath]() {
        reply->deleteLater();
        setLoading(false);
        if (reply->error() != QNetworkReply::NoError)
        {
            emit failed(reply->errorString());
            return;
        }
        QFile file(localPath);
        if (!file.open(QIODevice::WriteOnly))
        {
            emit failed(QStringLiteral("не удалось сохранить скин"));
            return;
        }
        const QByteArray bytes = reply->readAll();
        file.write(bytes);
        file.close();

        // Лицо (8×8 базового слоя + шляпа), увеличенное в 8× — для аватара в рельсе
        QString facePath;
        QImage img;
        if (img.loadFromData(bytes))
        {
            QImage face(8, 8, QImage::Format_ARGB32);
            face.fill(Qt::transparent);
            for (int y = 0; y < 8; ++y)
                for (int x = 0; x < 8; ++x)
                    face.setPixelColor(x, y, img.pixelColor(8 + x, 8 + y));
            for (int y = 0; y < 8; ++y)
                for (int x = 0; x < 8; ++x)
                    if (img.width() >= 48 && qAlpha(img.pixel(40 + x, 8 + y)) > 0)
                        face.setPixelColor(x, y, img.pixelColor(40 + x, 8 + y));
            facePath = localPath;
            facePath.replace(QStringLiteral(".png"), QStringLiteral(".face.png"));
            face.scaled(64, 64, Qt::IgnoreAspectRatio, Qt::FastTransformation).save(facePath);
        }
        emit ready(localPath, facePath);
    });
}
