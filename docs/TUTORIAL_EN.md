# Tutorial (English)

A step-by-step guide to using, understanding and extending `secadoras-buscar`.

## 1. The idea

The program does three things:

1. Reads the store adapters from `data/stores.json`.
2. Requests each store's search URL using the right term (`secadora`, `electric dryer`, `tumble dryer`).
3. Extracts product cards with CSS selectors, deduplicates and sorts by price.

A **store adapter** is just a JSON entry. Changing a selector never requires editing code.

## 2. Setup

### Python

```bash
python3 --version   # 3.8+
```

No `pip install` is needed: the script uses only the standard library.

### .NET on Windows

```powershell
dotnet --version    # .NET 10+
```

The release ZIP contains a self-contained executable, so no runtime install is required.

## 3. First run, no network

```bash
python3 src/python/secadoras_buscar.py --demo
python3 src/python/secadoras_buscar.py --demo --country ES --max-price 350
python3 src/python/secadoras_buscar.py --demo --currency GBP
python3 src/python/secadoras_buscar.py --demo --query dryer --json out.json
```

`mode: demo` means no website was contacted. The mixed-currency warning is expected: EUR, USD and GBP are not converted.

## 4. Live search

```bash
python3 src/python/secadoras_buscar.py --country ES --store mediamarkt-es -v
python3 src/python/secadoras_buscar.py --store carrefour-es --store alcampo-es --delay 3
python3 src/python/secadoras_buscar.py --dry-run --country UK
```

Per-store states reported with `-v`:

| Status | Meaning | Action |
|---|---|---|
| `ok` | Results found | None |
| `no_results` | Page loaded but no cards recognized | Check that store's selectors |
| `parse_error` | HTML structure changed | Check the `product` selector |
| `blocked` | HTTP 403/429 or possible CAPTCHA | Stop; prefer an official API/affiliate feed |
| `robots_denied` | `robots.txt` forbids it | Respect the site |
| `not_found` / `error` | 404 or network failure | Check the search URL |

The tool **never** solves CAPTCHAs or rotates proxies. A block is reported, not bypassed.

## 5. How `stores.json` works

`defaults` holds shared values: `queries_by_country`, `timeout_seconds`, `delay_seconds`, `respect_robots` and the default `selectors`. Each store may override them:

```json
{
  "id": "example-store",
  "name": "Example Store",
  "country": "US",
  "currency": "USD",
  "price_locale": "en",
  "url": "https://www.example.com",
  "search_url": "https://www.example.com/search?q={query}",
  "enabled": true,
  "requires_js": false,
  "selectors": { "product": "article.item", "title": "h3", "price": ".price" }
}
```

`price_locale` controls number parsing: `es` reads `1.299,00` as 1299; `en` reads `1,299.00` as 1299.

## 6. Add a store

1. Search for a dryer on the site and copy the resulting URL.
2. Replace the search term with `{query}`.
3. Inspect a product card in DevTools: tag, class, price and link.
4. Append the JSON entry to `data/stores.json`.
5. Verify with `--dry-run --store your-id`.
6. Run with `-v --store your-id` and tune selectors until you see `ok`.

## 7. Export data

```bash
python3 src/python/secadoras_buscar.py --demo --country ES --json es.json --csv es.csv
python3 src/python/secadoras_buscar.py --demo --currency EUR --csv eur.csv
```

Compare prices only inside the same currency; the tool does not fetch exchange rates.

## 8. .NET usage

```powershell
cd src\dotnet
dotnet run -c Release -- --demo --country ES
dotnet run -c Release -- --country US --max-price 700 --json usa.json
```

From the release ZIP: `.\secadoras-buscar.exe --demo`. CLI flags match the Python version.

## 9. Tests

```bash
python3 -m unittest discover -s src/python -v
bash scripts/smoke_tests.sh
```

No network is used. The smoke test compares demo output from both implementations.

## 10. Responsible use

Keep delays reasonable, respect `robots.txt`, and prefer official APIs or affiliate programs for production. Prices change constantly: always verify on the store before buying.

For the two-way GitHub/GitLab setup, see [MIRROR.md](MIRROR.md).
