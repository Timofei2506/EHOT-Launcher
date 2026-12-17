#!/usr/bin/env bash
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")" && pwd)"
OUTPUT="${1:-$ROOT/build/ehot-skin-agent.jar}"
BYTE_BUDDY_VERSION="1.17.8"
BYTE_BUDDY_SHA256="2b5ddc8c1f4234bdb7cb45338a8e10a13e0e3ca473e91d5d821d681127ea8ba1"
WORK_DIR="$(mktemp -d)"
trap 'rm -rf "$WORK_DIR"' EXIT

BYTE_BUDDY_JAR="$WORK_DIR/byte-buddy.jar"
curl --fail --location --silent --show-error \
  "https://repo.maven.apache.org/maven2/net/bytebuddy/byte-buddy/${BYTE_BUDDY_VERSION}/byte-buddy-${BYTE_BUDDY_VERSION}.jar" \
  --output "$BYTE_BUDDY_JAR"
echo "$BYTE_BUDDY_SHA256  $BYTE_BUDDY_JAR" | sha256sum --check --status

CLASSES_DIR="$WORK_DIR/classes"
mkdir -p "$CLASSES_DIR" "$(dirname "$OUTPUT")"
javac --release 8 -encoding UTF-8 -classpath "$BYTE_BUDDY_JAR" \
  -d "$CLASSES_DIR" \
  "$ROOT/src/main/java/dev/ehot/skins/agent/EhotSkinAgent.java" \
  "$ROOT/src/main/java/dev/ehot/skins/agent/EhotSkinLookup.java"

(
  cd "$CLASSES_DIR"
  jar xf "$BYTE_BUDDY_JAR"
)
rm -f "$CLASSES_DIR/META-INF/MANIFEST.MF" \
  "$CLASSES_DIR/META-INF/"*.SF \
  "$CLASSES_DIR/META-INF/"*.DSA \
  "$CLASSES_DIR/META-INF/"*.RSA

MANIFEST="$WORK_DIR/MANIFEST.MF"
cat > "$MANIFEST" <<'EOF'
Manifest-Version: 1.0
Premain-Class: dev.ehot.skins.agent.EhotSkinAgent
Can-Redefine-Classes: true
Can-Retransform-Classes: true

EOF

jar cfm "$OUTPUT" "$MANIFEST" -C "$CLASSES_DIR" .
