#include "VersionsModel.h"

#include <QGuiApplication>
#include <QQmlApplicationEngine>
#include <QQmlContext>

int main(int argc, char* argv[])
{
    QGuiApplication app(argc, argv);
    app.setApplicationName(QStringLiteral("EHOT Launcher"));
    app.setOrganizationName(QStringLiteral("EHOT"));

    VersionsModel versions;

    QQmlApplicationEngine engine;
    engine.rootContext()->setContextProperty(QStringLiteral("versionsModel"), &versions);
    engine.load(QUrl(QStringLiteral("qrc:/qml/Main.qml")));

    return app.exec();
}
