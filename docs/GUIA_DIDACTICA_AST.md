# Guía didáctica en bable (asturianu)

Esta guía ye pa quien quier aprende a usar **`secadoras-buscar`** pasu a pasu. Nun fai falta saber nada de *scraping* de primeres.

## 1. ¿Qué fai esti programa?

1. Llee la llista de tiendes de `data/stores.json`.
2. Mira la URL de busca de cada tienda col término adecuáu: `secadora` n'España, `electric dryer` n'EE.XX. y `tumble dryer` nel Reinu Xuníu.
3. Saco les tarxetes de producto con selectores CSS, quito les repetíes y ordénoles pol preciu.

Cada tienda ye un **adaptador**. Un adaptador ye namás una entrada nel JSON: si camuda la web, camudes el selector, non el códigu.

## 2. Preparar les ferramientes

### Python

```bash
python3 --version   # 3.8 o posterior
```

Nun hai que instalar nada con `pip`: el script usa namás la biblioteca estándar de Python.

### .NET en Windows

```powershell
dotnet --version    # .NET 10 o posterior
```

Si baxes el ZIP de la release, l'exeutable yá vien con tol runtime dientro: nun precises instalar .NET.

## 3. La primer proba, ensin Internet

```bash
cd secadoras-buscar
python3 src/python/secadoras_buscar.py --demo
```

Vas ver una tabla con diez secadores d'exemplu. Fíxate en tres coses:

- `modo: demo` quier dicir que nun se consultó nenguna web.
- Aparez l'avisu de divisas porque hai EUR, USD y GBP xuntos.
- Los precios tan ordenaos, pero **nun tan convertios**: compara namás dientro d'una mesma divisa.

Prueba agora con filtros:

```bash
python3 src/python/secadoras_buscar.py --demo --country ES --max-price 350
python3 src/python/secadoras_buscar.py --demo --currency GBP
python3 src/python/secadoras_buscar.py --demo --query dryer --json salida.json
```

## 4. Busca de verdá

```bash
python3 src/python/secadoras_buscar.py --country ES --store mediamarkt-es -v
python3 src/python/secadoras_buscar.py --dry-run --country UK
```

Con `-v` vas ver l'estáu de cada tienda:

| Estáu | Qué quier dicir | Qué facer |
|---|---|---|
| `ok` | Atopó resultados | Nada |
| `no_results` | Cargó la páxina pero nun reconoció tarxetes | Revisa los selectores d'esa tienda |
| `parse_error` | El HTML camudó enforma | Revisa el selector `product` |
| `blocked` | HTTP 403/429 o posible CAPTCHA | Nun insistas: meyor una API oficial |
| `robots_denied` | `robots.txt` nun lo permite | Respeta la web |
| `not_found` / `error` | 404 o fallu de rede | Revisa la URL de busca |

El programa **nunca** salta un CAPTCHA nin finge ser otru usuariu. Si una tienda te bloquea, eso tamién ye un resultáu: avísase y sigue coles otres.

## 5. Entender `stores.json`

Dentro de `defaults` tan los valores comunes: `queries_by_country`, `timeout_seconds`, `delay_seconds`, `respect_robots` y los selectores por defectu. Cada tienda pue camudalos:

```json
{
  "id": "tienda-exemplu",
  "name": "Tienda Exemplu",
  "country": "ES",
  "currency": "EUR",
  "price_locale": "es",
  "url": "https://www.exemplu.es",
  "search_url": "https://www.exemplu.es/buscar?q={query}",
  "enabled": true,
  "requires_js": false,
  "selectors": { "product": "article.productu", "title": "h3", "price": ".preciu" }
}
```

`price_locale` ye importante: con `es`, `1.299,00` lléese como 1299; con `en`, `1,299.00` tamién. Sin esa pista, los precios saldríen mal.

## 6. Amestar una tienda

1. Busca una secadora na web y copia la URL resultante.
2. Sustituyi'l término por `{query}`.
3. Coles ferramientes de desarrollador del navegador, mira una tarxeta: etiqueta, clase, preciu y enllaz.
4. Añade la entrada a `data/stores.json`.
5. Comprueba la URL con `--dry-run --store la-to-id`.
6. Arranca con `-v --store la-to-id` y axusta los selectores hasta ver `ok`.
7. Escribe en `notes` si la tienda pide JavaScript.

## 7. Guardar los datos

```bash
python3 src/python/secadoras_buscar.py --demo --country ES --json es.json --csv es.csv
python3 src/python/secadoras_buscar.py --demo --currency EUR --csv euros.csv
```

Abre'l CSV con Excel o Calc. Antes de comparar, filtra por una sola divisa.

## 8. La versión .NET

```powershell
cd src\dotnet
dotnet run -c Release -- --demo --country ES
dotnet run -c Release -- --country US --max-price 700 --json usa.json
```

Dende'l ZIP: `.\secadoras-buscar.exe --demo`. Les opciones son les mesmes que en Python.

## 9. Comprobaciones

```bash
python3 -m unittest discover -s src/python -v
bash scripts/smoke_tests.sh
```

Les pruebes nun usen rede: comprueben precios, selectores y que Python y .NET dan lo mesmo en modo demo.

## 10. Bonos vezos

- Nun consultes una tienda munches vegaes seguíes: usa `--delay`.
- Si vas publicar precios, pon tamién la fecha y la fonte: camuden constantemente.
- Pa usu profesional, meyor una API oficial o un programa d'afiliaos.

Pa ver cómo se sincroniza'l proyeutu ente GitHub y GitLab, mira [MIRROR.md](MIRROR.md).
