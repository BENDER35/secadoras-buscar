#!/usr/bin/env bash
# Pruebas rapidas sin red: unidades Python + paridad Python/.NET en modo demo.
set -euo pipefail

ROOT="$(cd "$(dirname "${BASH_SOURCE[0]}")/.." && pwd)"
TMP="$(mktemp -d)"
trap 'rm -rf "$TMP"' EXIT

cd "$ROOT"
echo "== Pruebas unitarias Python =="
python3 -m unittest discover -s src/python -v

echo "== Compilacion .NET =="
dotnet build src/dotnet/SecadorasBuscar.csproj -c Release -v q

echo "== Paridad de salida (demo, EUR) =="
python3 src/python/secadoras_buscar.py --demo --currency EUR --json "$TMP/py.json" >/dev/null
dotnet src/dotnet/bin/Release/net10.0/secadoras-buscar.dll --demo --currency EUR --json "$TMP/cs.json" >/dev/null

python3 - "$TMP/py.json" "$TMP/cs.json" <<'PY'
import json, sys
py = json.load(open(sys.argv[1], encoding="utf-8"))
cs = json.load(open(sys.argv[2], encoding="utf-8"))
left = [(r["store_id"], r["price"]) for r in py["results"]]
right = [(r["store_id"], r["price"]) for r in cs["results"]]
assert left == right, "Las implementaciones difieren:\nPython: %s\n.NET:   %s" % (left, right)
print("OK: %d resultados identicos en Python y .NET" % len(left))
PY
