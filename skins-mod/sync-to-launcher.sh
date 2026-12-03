#!/usr/bin/env bash
# Копирует собранные jar'ы мода во встроенные ресурсы лаунчера и печатает SHA-256.
# Запускать после изменений в skins-mod/ и пересборки (:build).
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
SRC_1201="$ROOT/skins-mod/ehot-skins-1.20.1/build/libs/ehot-skins-mc1.20.1-1.0.0.jar"
SRC_1211="$ROOT/skins-mod/ehot-skins-1.21.1/build/libs/ehot-skins-mc1.21.1-1.0.0.jar"
DST="$ROOT/src/EHOT.Launcher.Game/Assets/ehot-skins"

for f in "$SRC_1201" "$SRC_1211"; do
  if [[ ! -f "$f" ]]; then
    echo "Нет $f — сначала соберите: gradle :ehot-skins-1.20.1:build :ehot-skins-1.21.1:build" >&2
    exit 1
  fi
done

mkdir -p "$DST"
cp "$SRC_1201" "$DST/ehot-skins-mc1.20.1.jar"
cp "$SRC_1211" "$DST/ehot-skins-mc1.21.1.jar"

sha256sum "$DST/ehot-skins-mc1.20.1.jar" "$DST/ehot-skins-mc1.21.1.jar"
echo "Готово. Не забудьте пересобрать лаунчер и закоммитить Assets/ehot-skins/*.jar."
