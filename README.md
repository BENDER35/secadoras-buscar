# Mirror Status
- GitHub: https://github.com/BENDER35/busq_secadoras_7000
- GitLab: https://gitlab.com/BENDER_5000/busq_secadoras_7000

This project is mirrored between GitHub and GitLab for backup and accessibility.


Buscador de **secadoras de ropa** en tiendas, supermercados e hipermercados de **España, Estados Unidos y Reino Unido**, con dos implementaciones equivalentes:

- **Python** (`src/python/secadoras_buscar.py`): sin dependencias externas, Python 3.8+.
- **.NET 10** (`src/dotnet/`): nativo para Windows/Linux/macOS, sin paquetes NuGet.

> **Honestidad sobre el alcance**: no existe una lista cerrada de “todas las tiendas”. El proyecto incluye **29 adaptadores** configurables (Carrefour, Alcampo, Eroski, MediaMarkt, El Corte Inglés, PCComponentes, Amazon, Walmart, Target, Best Buy, Home Depot, Tesco, Sainsbury’s, Currys, Argos, Aldi, Lidl…). Puedes añadir cualquier otro sitio editando `data/stores.json`. Los sitios que usan JavaScript o bloquean bots se **reportan como tales**; nunca se intenta eludir un CAPTCHA.

## Características

- Consulta multilingüe automática: `secadora` (ES), `electric dryer` (US), `tumble dryer` (UK).
- Respeta `robots.txt`, identifica al agente y aplica un retardo mínimo por host.
- Detecta HTTP 403/429, CAPTCHAs y cambios de maquetación; continua con las demás tiendas.
- Normaliza precios (`1.299,00 €`, `$1,299.00`, `£499.00`), deduplica por URL y ordena por precio.
- Exporta **JSON** y **CSV**. Modo `--demo` sin red para probar y documentar.
- Selectores CSS editables por tienda: no hace falta tocar el código para ajustar un cambio web.
- Mirror automático GitHub → GitLab y sincronización inversa controlada GitLab → GitHub.

## Inicio rápido

### Python

```bash
python3 --version                 # 3.8 o superior
python3 src/python/secadoras_buscar.py --demo
python3 src/python/secadoras_buscar.py --country ES --max-price 400 --json resultados.json
python3 src/python/secadoras_buscar.py --list-stores
python3 src/python/secadoras_buscar.py --dry-run --country US
```

### .NET (Windows)

```powershell
dotnet --version                  # .NET 10 o superior
cd src\dotnet
dotnet run -c Release -- --demo
dotnet run -c Release -- --country ES,UK --currency GBP --csv resultados.csv
```

Si descargas el ZIP de la release, ejecuta directamente `secadoras-buscar.exe`:

```powershell
.\secadoras-buscar.exe --demo
.\secadoras-buscar.exe --country ES --max-price 400 --json resultados.json
```

### Opciones principales

| Opción | Significado |
|---|---|
| `-q, --query` | Término de búsqueda. Sin él se usa la traducción automática por país. |
| `-c, --country` | `ES`, `US`, `UK` (separados por comas). |
| `--store ID` | Una o varias tiendas concretas (repetible). |
| `--max-price N` | Precio máximo **en la divisa de cada tienda**. |
| `--currency` | `EUR,USD,GBP`. Recomendado para comparar precios sin conversión. |
| `--delay S` | Segundos mínimos entre peticiones al mismo host (por defecto 1.5). |
| `--timeout S` | Timeout HTTP (por defecto 12). |
| `--no-robots` | No consultar `robots.txt` (**no recomendado**). |
| `--demo` | Usa `data/sample_results.json`, sin acceso a red. |
| `--dry-run` | Imprime las URLs que se consultarían y sale. |
| `--json`, `--csv` | Guarda los resultados. |
| `-v, --verbose` | Muestra el estado de cada tienda por stderr. |

## Formato de salida

```json
{
  "query": "secadora",
  "mode": "live",
  "summary": { "results": 2, "stores_consulted": 29, "stores_ok": 3, "stores_blocked": 11 },
  "results": [
    {
      "store": "MediaMarkt", "store_id": "mediamarkt-es", "country": "ES",
      "currency": "EUR", "title": "Secadora bomba de calor 9 kg WiFi",
      "price": 549.0, "url": "https://...", "rating": "4.7", "status": "ok"
    }
  ],
  "statuses": [
    { "store_id": "amazon-es", "status": "blocked", "detail": "posible CAPTCHA/bloqueo: captcha" }
  ]
}
```

Los estados posibles por tienda son `ok`, `no_results`, `parse_error`, `blocked`, `robots_denied`, `not_found` y `error`. Un bloqueo **no** es un error del programa: es una señal para revisar los selectores o usar una API oficial.

## Añadir una tienda

Edita `data/stores.json` (lo leen las dos implementaciones):

```json
{
  "id": "mitienda-es",
  "name": "Mi Tienda",
  "country": "ES",
  "currency": "EUR",
  "price_locale": "es",
  "url": "https://www.mitienda.es",
  "search_url": "https://www.mitienda.es/buscar?q={query}",
  "enabled": true,
  "requires_js": false,
  "selectors": {
    "product": "article.producto",
    "title": "h3",
    "price": ".precio",
    "link": "a[href]",
    "rating": ".valoracion",
    "image": "img[src]"
  }
}
```

El selector CSS soporta etiqueta, `.clase`, `#id`, `[attr=valor]`, `[attr*=valor]`, `[attr^=valor]`, `[attr$=valor]`, listas por coma y descendencia. Consulta la [guía didáctica](docs/GUIA_DIDACTICA_ES.md) para un recorrido paso a paso.

## Pruebas

```bash
python3 -m unittest discover -s src/python -v
bash scripts/smoke_tests.sh
```

`smoke_tests.sh` ejecuta el modo demo en Python y .NET y comprueba que ambos devuelven la misma lista de tiendas.

## Estructura

```
data/stores.json                  Configuración compartida de adaptadores
data/sample_results.json          Datos de demostración
src/python/                       Script Python + pruebas
src/dotnet/                       Aplicación .NET (parser/selector propios)
docs/                             Guías en español, inglés y bable
scripts/reverse_sync.sh           Sincronización GitLab → GitHub en CI
scripts/build_release_zip.sh      Genera el ZIP de la release
.github/workflows/                Mirror GitHub → GitLab
.gitlab-ci.yml                    Sincronización inversa y verificación
```

## Mirror y release

- **GitHub (canónico)**: `https://github.com/BENDER35/secadoras-buscar`
- **GitLab (mirror)**: `https://gitlab.com/BENDER_5000/secadoras-buscar`
- GitHub Actions envía `main` y tags a GitLab al hacer push o publicar una release.
- GitLab CI, de forma programada/manual, reenvía a GitHub los commits creados en GitLab. Si hay divergencia real, **falla y lo reporta** en lugar de sobrescribir.
- Detalles y comandos de verificación: [docs/MIRROR.md](docs/MIRROR.md).
- La release `v0.1.0` incluye un ZIP con el ejecutable de Windows, el script Python, `data/` y las guías.

## Ética y límites

Este proyecto es para uso personal/informativo. No elude CAPTCHAs, no usa proxies rotatorios, no falsifica identidades ni ignora `robots.txt` por defecto. Para uso comercial o a gran escala, prefiere las APIs oficiales o acuerdos de afiliado de cada tienda. Los precios mostrados pueden estar desactualizados: **verifica siempre en la web de la tienda antes de comprar**.

## Licencia

MIT. Consulta [LICENSE](LICENSE).


## Uso en Windows

- **WSL2 (recomendado):** `wsl --install`, después abre Ubuntu y ejecuta los scripts `.sh` como en Linux.
- **PowerShell nativo:** los scripts de espejo tienen versión `.ps1` en `scripts/`:

```powershell
$env:GITLAB_TOKEN = "tu-token-de-gitlab"
.\scripts\mirror-to-gitlab.ps1
$env:GH_TOKEN = "tu-token-de-github"
.\scripts\mirror-to-github.ps1
```

- Si el script principal solo existe en Bash, ejecútalo desde WSL o Git Bash.


## Uso en Android

- **Termux (recomendado):** instala Termux desde F-Droid y ejecuta `pkg update && pkg install git openssh`; después clona el repositorio con `git clone <url>`.
- **Scripts de espejo para Termux:** están en `scripts/` con el sufijo `.termux.sh`:

```bash
export GITLAB_TOKEN="tu-token-de-gitlab"
./scripts/mirror-to-gitlab.termux.sh
export GH_TOKEN="tu-token-de-github"
./scripts/mirror-to-github.termux.sh
```

- Los scripts `.sh` originales también funcionan en Termux. Si alguna herramienta requiere escritorio, usa `proot-distro install ubuntu`.


## Versión Windows (.NET)

El espejo también está implementado en C#/.NET 10 en `dotnet/MirrorNet`:

```powershell
cd dotnet\MirrorNet
dotnet publish -c Release -r win-x64 --self-contained false
$env:GITLAB_TOKEN = "tu-token-de-gitlab"
.\bin\Release\net10.0\win-x64\publish\MirrorNet.exe --to=gitlab
$env:GH_TOKEN = "tu-token-de-github"
.\bin\Release\net10.0\win-x64\publish\MirrorNet.exe --to=github
```

Los repositorios de destino ya vienen configurados en `mirror.json`; también puedes indicarlos con `--repo=owner/name.git`.
