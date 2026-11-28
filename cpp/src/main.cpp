#include "VersionsModel.h"
#include "SkinPreviewItem.h"
#include "SkinFetcher.h"

#include <QGuiApplication>
#include <QQmlApplicationEngine>
#include <QQmlContext>

int main(int argc, char* argv[])
{
    QGuiApplication app(argc, argv);
    app.setApplicationName(QStringLiteral("EHOT Launcher"));
    app.setOrganizationName(QStringLiteral("EHOT"));

    qmlRegisterType<SkinPreviewItem>("EHOT.Controls", 1, 0, "SkinPreview");

    VersionsModel versions;
    SkinFetcher skinFetcher;

    QQmlApplicationEngine engine;
    engine.rootContext()->setContextProperty(QStringLiteral("versionsModel"), &versions);
    engine.rootContext()->setContextProperty(QStringLiteral("skinFetcher"), &skinFetcher);
    engine.load(QUrl(QStringLiteral("qrc:/qml/Main.qml")));

    if (engine.rootObjects().isEmpty())
        return -1;

    return app.exec();
}
