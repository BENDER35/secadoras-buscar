#!/usr/bin/env bash
# Genera el ZIP de la release con el ejecutable Windows autocontenido.
# Uso: bash scripts/build_release_zip.sh [v0.1.0]
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
VERSION="${1:-v0.1.0}"
STAGE="$ROOT/.release-stage/$VERSION"
ZIP="$ROOT/dist/secadoras-buscar-${VERSION}-win-x64.zip"

rm -rf "$STAGE"
mkdir -p "$STAGE/dotnet" "$STAGE/python" "$STAGE/docs" "$ROOT/dist"

echo "Publicando .NET self-contained para win-x64..."
dotnet publish "$ROOT/src/dotnet/SecadorasBuscar.csproj" \
  -c Release -r win-x64 --self-contained true \
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true \
  -o "$STAGE/dotnet"

cp -R "$ROOT/src/python/." "$STAGE/python/"
find "$STAGE/python" -type d -name '__pycache__' -prune -exec rm -rf {} +
cp -R "$ROOT/data" "$STAGE/data"
cp "$ROOT/README.md" "$STAGE/README.md"
cp "$ROOT/LICENSE" "$STAGE/LICENSE"
cp -R "$ROOT/docs/." "$STAGE/docs/"

cat > "$STAGE/INICIO.txt" <<EOF
secadoras-buscar $VERSION para Windows (x64)

1) Ejecuta: dotnet\\secadoras-buscar.exe --demo
2) Busca real: dotnet\\secadoras-buscar.exe --country ES --max-price 400 --json resultados.json
3) Python (opcional, requiere Python 3.8+): python python\\secadoras_buscar.py --demo

El ejecutable de .NET es autocontenido: no necesitas instalar el runtime.
Guia completa en docs\\GUIA_DIDACTICA_ES.md (tambien EN y bable).
EOF

rm -f "$ZIP"
(cd "$STAGE" && zip -q -r "$ZIP" .)
echo "ZIP creado: $ZIP"
ls -lh "$ZIP"
