#pragma once

#include <QObject>
#include <QNetworkAccessManager>
#include <QNetworkReply>
#include <QUrl>
#include <QTimer>

/// Реальная загрузка скина игрока Minecraft: Mojang profile lookup → sessionserver
/// (base64 textures) → PNG в temp-файл. При любой ошибке сети отдаёт failed()
/// и UI молча остаётся на встроенном скине — превью никогда не ломается.
class SkinFetcher : public QObject
{
    Q_OBJECT
    Q_PROPERTY(bool loading READ loading NOTIFY loadingChanged)

public:
    explicit SkinFetcher(QObject* parent = nullptr);

    bool loading() const;

    Q_INVOKABLE void fetchByNick(const QString& nick);

Q_SIGNALS:
    void loadingChanged();
    void ready(const QString& localPath, const QString& facePath);
    void failed(const QString& message);

private:
    void setLoading(bool value);
    void withReply(const QUrl& url, std::function<void(QNetworkReply*)> onDone);
    void downloadSkin(const QUrl& url, const QString& localPath);
    static QString cachePathFor(const QString& nick);

    QNetworkAccessManager m_net;
    bool m_loading = false;
};
