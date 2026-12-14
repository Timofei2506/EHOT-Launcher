#!/usr/bin/env bash
# Собирает Linux-артефакты: .tar.gz (переносимый архив) и .deb (Ubuntu/Debian).
# Использование: packaging/linux/make-linux-packages.sh <publish-dir> <версия> <arch> <куда-положить>
# Пример:        packaging/linux/make-linux-packages.sh artifacts/linux-x64 0.8.2 x64 artifacts/installers
set -euo pipefail

SRC="${1:?укажите папку publish}"
VERSION="${2:?укажите версию}"
ARCH="${3:?укажите архитектуру (x64)}"
OUT="${4:-artifacts/installers}"

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/../.." && pwd)"
NAME="EHOT-Launcher-${VERSION}-linux-${ARCH}"
TARBALL="$OUT/${NAME}.tar.gz"
DEB="$OUT/${NAME}.deb"
ICON_SRC="$ROOT/src/EHOT.Launcher.UI/Assets/ehot-512.png"

if [ ! -x "$SRC/EHOT.Launcher" ]; then
  echo "ОШИБКА: $SRC/EHOT.Launcher не найден или без права на исполнение" >&2
  exit 1
fi

mkdir -p "$OUT"

# ---------- 1. tar.gz ----------
STAGE="$(mktemp -d)"
mkdir -p "$STAGE/ehot-launcher"
cp -R "$SRC"/. "$STAGE/ehot-launcher/"
chmod +x "$STAGE/ehot-launcher/EHOT.Launcher"
find "$STAGE" -name '*.pdb' -delete
cp "$ICON_SRC" "$STAGE/ehot-launcher/icon.png"
cp "$ROOT/packaging/common/guide-linux.html" "$STAGE/ehot-launcher/НАЧНИТЕ ЗДЕСЬ.html"
cat > "$STAGE/ehot-launcher/README-LINUX.txt" <<README
EHOT Launcher ${VERSION} (Linux x64)

Запуск:      ./ehot-launcher/EHOT.Launcher
Установка:   распакуйте архив куда удобно и запустите бинарник.
             Для ярлыка в меню скопируйте icon.png и создайте .desktop-файл
             (для Ubuntu/Debian проще ставить .deb-пакет — там ярлык ставится сам).
Зависимости: X11/Wayland, libx11, libice, libsm, fontconfig, freetype, libgl, libxkbcommon, libicu.
README
tar -C "$STAGE" -czf "$TARBALL" ehot-launcher
rm -rf "$STAGE"
echo "Готово: $TARBALL ($(du -h "$TARBALL" | cut -f1))"

# ---------- 2. .deb (Ubuntu/Debian) ----------
PKG="$(mktemp -d)"
mkdir -p "$PKG/DEBIAN" "$PKG/usr/lib/ehot-launcher" "$PKG/usr/bin" \
         "$PKG/usr/share/applications" "$PKG/usr/share/icons/hicolor/512x512/apps"

cp -R "$SRC"/. "$PKG/usr/lib/ehot-launcher/"
chmod +x "$PKG/usr/lib/ehot-launcher/EHOT.Launcher"
find "$PKG" -name '*.pdb' -delete
ln -sfn /usr/lib/ehot-launcher/EHOT.Launcher "$PKG/usr/bin/ehot-launcher"
cp "$ICON_SRC" "$PKG/usr/share/icons/hicolor/512x512/apps/ehot-launcher.png"

cat > "$PKG/usr/share/applications/ehot-launcher.desktop" <<'DESKTOP'
[Desktop Entry]
Type=Application
Name=EHOT Launcher
Comment=Minecraft-лаунчер: версии, моды, сборки
Exec=ehot-launcher
Icon=ehot-launcher
Terminal=false
Categories=Game;
DESKTOP

cat > "$PKG/DEBIAN/control" <<CONTROL
Package: ehot-launcher
Version: ${VERSION}
Section: games
Priority: optional
Architecture: amd64
Maintainer: EHOT Launcher Team <support@ehot.example>
Depends: libx11-6, libice6, libsm6, libfontconfig1, libfreetype6, libgl1, libegl1, libxkbcommon0, libxrandr2, libxi6, libdbus-1-3, ca-certificates, libicu78 | libicu74 | libicu72 | libicu70
Description: EHOT Launcher — Minecraft-лаунчер
 Версии Minecraft (vanilla/Fabric/Forge/NeoForge/Quilt/Sodium), каталог модов и ресурспаков,
 сборки .mrpack, Game Network. Оффлайн и Microsoft-аккаунты.
CONTROL

cat > "$PKG/DEBIAN/postinst" <<'POSTINST'
#!/bin/sh
set -e
chmod +x /usr/lib/ehot-launcher/EHOT.Launcher || true
if command -v update-desktop-database >/dev/null 2>&1; then
  update-desktop-database /usr/share/applications || true
fi
exit 0
POSTINST
chmod 0755 "$PKG/DEBIAN/postinst"

dpkg-deb --build "$PKG" "$DEB" > /dev/null
rm -rf "$PKG"
echo "Готово: $DEB ($(du -h "$DEB" | cut -f1))"
