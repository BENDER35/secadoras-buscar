# Guía didáctica (español)

Aprende a usar, entender y ampliar `secadoras-buscar` desde cero. No necesitas saber scraping previamente.

## 1. Idea básica

El programa hace tres cosas:

1. Lee una lista de tiendas de `data/stores.json`.
2. Visita la URL de búsqueda de cada tienda con el término adecuado (`secadora`, `electric dryer`, `tumble dryer`).
3. Extrae tarjetas de producto con un selector CSS y ordena los resultados por precio.

Cada tienda es un **adaptador**. Un adaptador es solo una entrada JSON: no hay que programar nada nuevo para cambiar un selector.

## 2. Preparar el entorno

### Python

```bash
python3 --version
# Si no está instalado: sudo apt install python3   (Debian/Ubuntu)
# Windows: https://www.python.org/downloads/  y marcar "Add Python to PATH"
```

No hay que instalar `pip`: el script usa solo la biblioteca estándar.

### .NET en Windows

```powershell
dotnet --version
# Si no está: https://dotnet.microsoft.com/download/dotnet/10.0
```

Si usas el ZIP de la release, ni siquiera necesitas instalar .NET: el ejecutable incluido es autónomo (`self-contained`).

## 3. Primera prueba sin Internet

```bash
cd secadoras-buscar
python3 src/python/secadoras_buscar.py --demo
```

Verás una tabla con diez productos de ejemplo. Fíjate en tres cosas:

- `modo: demo` indica que no se ha consultado ninguna web.
- El aviso de divisas aparece porque hay EUR, USD y GBP mezclados.
- Los precios están ordenados **dentro de cada divisa**; no se han convertido.

Prueba ahora filtros:

```bash
python3 src/python/secadoras_buscar.py --demo --country ES --max-price 350
python3 src/python/secadoras_buscar.py --demo --currency GBP
python3 src/python/secadoras_buscar.py --demo --query dryer --json salida.json
```

Abre `salida.json`: verás `results` (productos) y `summary` (contadores).

## 4. Búsqueda real

```bash
python3 src/python/secadoras_buscar.py --country ES --store mediamarkt-es -v
```

Con `-v` verás por stderr qué ocurre en cada tienda:

| Estado | Qué significa | Qué hacer |
|---|---|---|
| `ok` | Hay resultados | Nada |
| `no_results` | La página cargó pero no se reconocieron tarjetas | Revisa los selectores de esa tienda |
| `parse_error` | El HTML cambió tanto que no se pudo recorrer | Revisa el selector `product` |
| `blocked` | HTTP 403/429 o posible CAPTCHA | No insistas: usa API oficial o afiliado |
| `robots_denied` | `robots.txt` lo prohíbe | Respeta la decisión del sitio |
| `not_found` / `error` | 404 o fallo de red | Comprueba la URL de búsqueda |

El programa **nunca** salta un CAPTCHA. Si una tienda te bloquea, forma parte del resultado: se informa y se continúa.

### Consultar pocas tiendas para no saturar

```bash
python3 src/python/secadoras_buscar.py --store carrefour-es --store alcampo-es --delay 3 --timeout 10
```

Ver todas las URLs planeadas sin descargar nada:

```bash
python3 src/python/secadoras_buscar.py --dry-run --country UK
```

## 5. Entender `stores.json`

Abre `data/stores.json`. La parte `defaults` contiene valores comunes:

- `queries_by_country`: término de búsqueda según el país.
- `timeout_seconds`, `delay_seconds`: tiempos y cortesía.
- `respect_robots`: si es `true`, se lee `robots.txt`.
- `selectors`: selectores por defecto (`product`, `title`, `price`, `link`, `rating`, `image`).

Cada tienda puede sobrescribir esos selectores. Por ejemplo:

```json
{
  "id": "tienda-ejemplo",
  "name": "Tienda Ejemplo",
  "country": "ES",
  "currency": "EUR",
  "price_locale": "es",
  "url": "https://www.ejemplo.es",
  "search_url": "https://www.ejemplo.es/buscar?q={query}",
  "enabled": true,
  "requires_js": false,
  "selectors": { "product": "article.producto", "title": "h3", "price": ".precio" }
}
```

`price_locale` es importante: `es` interpreta `1.299,00` como mil doscientos noventa y nueve; `en` interpreta `1,299.00` igual. Sin esta pista, los precios se leerían mal.

## 6. Añadir una tienda paso a paso

1. Abre la web de la tienda y busca “secadora”.
2. Copia la URL resultante y sustituye el término por `{query}`.
3. Con las herramientas de desarrollador del navegador, inspecciona una tarjeta de producto: etiqueta, clase, dónde está el precio y el enlace.
4. Añade la entrada a `data/stores.json`.
5. Comprueba con `--dry-run --store tu-id` que la URL es correcta.
6. Ejecuta con `-v --store tu-id` y ajusta los selectores hasta ver `ok`.
7. Añade una nota en `notes` indicando si la tienda pide JavaScript.

## 7. Exportar y comparar

```bash
python3 src/python/secadoras_buscar.py --demo --country ES --json es.json --csv es.csv
```

En Excel/Calc abre el CSV. Consejo: para comparar de verdad, filtra primero por una sola divisa:

```bash
python3 src/python/secadoras_buscar.py --demo --currency EUR --csv euro.csv
```

## 8. Usar la versión .NET

```powershell
cd src\dotnet
dotnet run -c Release -- --demo --country ES
dotnet run -c Release -- --country US --max-price 700 --json usa.json
```

Desde el ZIP de la release:

```powershell
.\secadoras-buscar.exe --demo
```

Las opciones son las mismas que en Python. Si sale un error de runtime, instala .NET 10 o usa el ZIP autónomo.

## 9. Comprobaciones automáticas

```bash
python3 -m unittest discover -s src/python -v
bash scripts/smoke_tests.sh
```

Las pruebas no usan red: comprueban precios, selectores, configuración y que Python y .NET coinciden en modo demo.

## 10. Buenos hábitos

- Consulta como máximo una vez por tienda cada cierto tiempo; usa `--delay`.
- No aumentes el número de tiendas sin revisar `robots.txt`.
- Si vas a publicar precios, añade la fecha y la fuente: cambian constantemente.
- Si una tienda ofrece API oficial o programa de afiliados, úsalo para producción.

¿Quieres ver cómo se sincroniza el proyecto entre GitHub y GitLab? Continúa en [MIRROR.md](MIRROR.md).
