#!/usr/bin/env python3
"""Busca secadoras en tiendas, supermercados e hipermercados de ES, US y UK.

Filosofia: scraping respetuoso. Se lee robots.txt, se limita la frecuencia, se
identifica con un User-Agent honesto y NUNCA se intenta saltar un CAPTCHA o un
bloqueo. Si una tienda bloquea o cambia su maquetacion, se informa del estado y
se continua con las demas. No hay dependencias externas: solo Python 3.8+.
"""

from __future__ import annotations

import argparse
import csv
import json
import re
import sys
import time
import urllib.error
import urllib.parse
import urllib.request
from dataclasses import asdict, dataclass, field
from datetime import datetime, timezone
from html.parser import HTMLParser
from pathlib import Path
from typing import Any, Dict, Iterable, List, Optional, Sequence, Tuple

try:
    from urllib.robotparser import RobotFileParser
except ImportError:  # pragma: no cover - Python siempre lo trae
    RobotFileParser = None  # type: ignore

VERSION = "0.1.0"
VOID_TAGS = {
    "area", "base", "br", "col", "embed", "hr", "img", "input", "link",
    "meta", "param", "source", "track", "wbr",
}
SKIP_TAGS = {"script", "style", "noscript", "svg"}
CAPTCHA_MARKERS = (
    "captcha", "are you a human", "verify you are human", "robot check",
    "access denied", "request blocked", "enable javascript",
    "activa javascript", "acceso denegado",
)


# --------------------------------------------------------------------------- #
# Modelo de datos
# --------------------------------------------------------------------------- #
@dataclass
class Product:
    store: str
    store_id: str
    country: str
    currency: str
    title: str
    price: Optional[float]
    url: str
    rating: str = ""
    image: str = ""
    status: str = "ok"


@dataclass
class StoreStatus:
    store_id: str
    store: str
    country: str
    status: str
    detail: str
    url: str = ""
    count: int = 0


@dataclass
class Node:
    tag: str
    attrs: Dict[str, str]
    parent: Optional["Node"] = None
    children: List["Node"] = field(default_factory=list)
    text_parts: List[str] = field(default_factory=list)

    def text(self) -> str:
        bits = list(self.text_parts)
        for child in self.children:
            t = child.text()
            if t:
                bits.append(t)
        return clean_text(" ".join(bits))


# --------------------------------------------------------------------------- #
# Parser HTML minimo + selector CSS (subconjunto suficiente para los adapters)
# --------------------------------------------------------------------------- #
class TreeBuilder(HTMLParser):
    def __init__(self, max_nodes: int = 60000) -> None:
        super().__init__(convert_charrefs=True)
        self.root = Node("#root", {})
        self.stack: List[Node] = [self.root]
        self.max_nodes = max_nodes
        self.nodes = 0

    def _in_skip_tag(self) -> bool:
        return any(n.tag in SKIP_TAGS for n in self.stack[1:])

    def handle_starttag(self, tag: str, attrs: Sequence[Tuple[str, Optional[str]]]) -> None:
        self.nodes += 1
        if self.nodes > self.max_nodes:
            raise ValueError("HTML demasiado grande para analizar (max_nodes)")
        node = Node(tag.lower(), {k.lower(): (v or "") for k, v in attrs}, self.stack[-1])
        self.stack[-1].children.append(node)
        if tag.lower() not in VOID_TAGS:
            self.stack.append(node)

    def handle_startendtag(self, tag: str, attrs: Sequence[Tuple[str, Optional[str]]]) -> None:
        self.handle_starttag(tag, attrs)
        if tag.lower() not in VOID_TAGS and len(self.stack) > 1:
            self.stack.pop()

    def handle_endtag(self, tag: str) -> None:
        tag = tag.lower()
        for i in range(len(self.stack) - 1, 0, -1):
            if self.stack[i].tag == tag:
                del self.stack[i:]
                return

    def handle_data(self, data: str) -> None:
        text = data.strip()
        if text and not self._in_skip_tag():
            self.stack[-1].text_parts.append(text)


def build_tree(html: str, max_nodes: int = 60000) -> Node:
    parser = TreeBuilder(max_nodes)
    parser.feed(html)
    parser.close()
    return parser.root


PART_RE = re.compile(r"([A-Za-z][\w-]*)|(\.[\w-]+)|(#[\w-]+)|(\[[^\]]+\])")


def parse_compound(selector: str) -> Tuple[str, List[str], List[str], List[Tuple[str, str, str]]]:
    tag = ""
    classes: List[str] = []
    ids: List[str] = []
    attrs: List[Tuple[str, str, str]] = []
    pos = 0
    for m in PART_RE.finditer(selector):
        if m.start() != pos:
            raise ValueError("Selector CSS no soportado: %r" % selector)
        pos = m.end()
        if m.group(1):
            tag = m.group(1).lower()
        elif m.group(2):
            classes.append(m.group(2)[1:])
        elif m.group(3):
            ids.append(m.group(3)[1:])
        else:
            inner = m.group(4)[1:-1].strip()
            am = re.match(r"^([\w:-]+)(?:\s*([*^$]?=)\s*(.+))?$", inner)
            if not am:
                raise ValueError("Atributo no soportado: %r" % m.group(4))
            name, op, raw = am.group(1), am.group(2) or "", am.group(3)
            if raw:
                raw = raw.strip()
                if len(raw) >= 2 and raw[0] == raw[-1] and raw[0] in "\"'":
                    raw = raw[1:-1]
            attrs.append((name.lower(), op, raw or ""))
    if pos != len(selector):
        raise ValueError("Selector CSS no soportado: %r" % selector)
    return tag, classes, ids, attrs


def node_matches(node: Node, parts: Tuple[str, List[str], List[str], List[Tuple[str, str, str]]]) -> bool:
    tag, classes, ids, attrs = parts
    if node.tag == "#root":
        return False
    if tag and node.tag != tag:
        return False
    node_classes = node.attrs.get("class", "").split()
    if any(c not in node_classes for c in classes):
        return False
    if any(node.attrs.get("id") != i for i in ids):
        return False
    for name, op, value in attrs:
        if name not in node.attrs:
            return False
        actual = node.attrs[name]
        if not op:
            continue
        if op == "=" and actual != value:
            return False
        if op == "*=" and value not in actual:
            return False
        if op == "^=" and not actual.startswith(value):
            return False
        if op == "$=" and not actual.endswith(value):
            return False
    return True


def iter_descendants(node: Node) -> Iterable[Node]:
    for child in node.children:
        yield child
        yield from iter_descendants(child)


def select(root: Node, selector: str) -> List[Node]:
    """Devuelve nodos que coinciden con una lista de selectores separada por comas.

    Soporta: etiqueta, .clase, #id, [attr], [attr=val], [attr*=val], [attr^=val],
    [attr$=val] y combinadores de descendencia (espacio).
    """
    found: List[Node] = []
    seen: set = set()
    for group in selector.split(","):
        chain = [c for c in group.strip().split() if c]
        if not chain:
            continue
        current: List[Node] = [root]
        for compound in chain:
            parts = parse_compound(compound)
            next_level: List[Node] = []
            local_seen: set = set()
            for base in current:
                for desc in iter_descendants(base):
                    key = id(desc)
                    if key in local_seen:
                        continue
                    if node_matches(desc, parts):
                        local_seen.add(key)
                        next_level.append(desc)
            current = next_level
            if not current:
                break
        for node in current:
            key = id(node)
            if key not in seen:
                seen.add(key)
                found.append(node)
    return found


def clean_text(text: str) -> str:
    return re.sub(r"\s+", " ", text or "").strip()


# --------------------------------------------------------------------------- #
# Precio, URLs y robots
# --------------------------------------------------------------------------- #
def parse_price(text: str, locale: str = "es") -> Optional[float]:
    """Convierte '1.299,00 €', '$1,299.00' o '799,00 £' a float."""
    if not text:
        return None
    compact = clean_text(text).replace("\u00a0", " ")
    matches = re.findall(r"\d[\d.,\s]*\d|\d", compact)
    for raw in matches:
        token = re.sub(r"\s+", "", raw)
        if not any(ch.isdigit() for ch in token):
            continue
        seps = [c for c in token if c in ".,"]
        if len(seps) > 1:
            last = seps[-1]
            token = token.replace("," if last == "." else ".", "").replace(last, ".")
        elif seps:
            sep = seps[0]
            tail = token.rsplit(sep, 1)[1]
            decimal = (len(tail) == 2) if locale == "en" else (len(tail) in (1, 2))
            if decimal:
                token = token.replace(sep, ".")
            else:
                token = token.replace(sep, "")
        try:
            value = float(token)
        except ValueError:
            continue
        if 1.0 <= value <= 20000.0:
            return round(value, 2)
    return None


def search_url(store: Dict[str, Any], query: str) -> str:
    template = store.get("search_url") or store["url"]
    if "{query}" not in template:
        return template.rstrip("/") + "/" + urllib.parse.quote(query)
    split = urllib.parse.urlsplit(template)
    encoded = urllib.parse.quote(query) if "{query}" in split.path else urllib.parse.quote_plus(query)
    return template.replace("{query}", encoded)


class RobotsCache:
    def __init__(self, user_agent: str, timeout: float, respect: bool) -> None:
        self.user_agent = user_agent
        self.timeout = timeout
        self.respect = respect
        self.cache: Dict[str, Tuple[bool, Optional[float]]] = {}

    def check(self, url: str) -> Tuple[bool, Optional[float]]:
        if not self.respect or RobotFileParser is None:
            return True, None
        parts = urllib.parse.urlsplit(url)
        origin = "%s://%s" % (parts.scheme, parts.netloc)
        if origin in self.cache:
            return self.cache[origin]
        robots_url = origin + "/robots.txt"
        parser = RobotFileParser()
        try:
            req = urllib.request.Request(robots_url, headers={"User-Agent": self.user_agent})
            with urllib.request.urlopen(req, timeout=self.timeout) as resp:
                text = resp.read(500000).decode("utf-8", "replace")
            parser.parse(text.splitlines())
        except urllib.error.HTTPError as exc:
            if exc.code in (401, 403):
                result = (False, None)
            else:
                parser.parse([])  # 404 -> sin restricciones
                result = (True, None)
        except Exception:
            result = (True, None)  # falla de red: no bloquear por defecto
        else:
            result = (parser.can_fetch(self.user_agent, url), parser.crawl_delay(self.user_agent))
        self.cache[origin] = result
        return result


def fetch_html(url: str, user_agent: str, timeout: float, max_bytes: int, language: str) -> Tuple[str, str, str]:
    """Devuelve (html, estado, detalle)."""
    req = urllib.request.Request(
        url,
        headers={
            "User-Agent": user_agent,
            "Accept": "text/html,application/xhtml+xml;q=0.9,*/*;q=0.8",
            "Accept-Language": language,
        },
    )
    try:
        with urllib.request.urlopen(req, timeout=timeout) as resp:
            status = getattr(resp, "status", 200)
            raw = resp.read(max_bytes + 1)
            charset = resp.headers.get_content_charset() or "utf-8"
    except urllib.error.HTTPError as exc:
        if exc.code in (401, 403, 429):
            return "", "blocked", "HTTP %d" % exc.code
        if exc.code == 404:
            return "", "not_found", "HTTP 404"
        return "", "error", "HTTP %d" % exc.code
    except Exception as exc:
        return "", "error", type(exc).__name__
    if status >= 400:
        return "", "blocked" if status in (401, 403, 429) else "error", "HTTP %d" % status
    if len(raw) > max_bytes:
        raw = raw[:max_bytes]
    html = raw.decode(charset, "replace")
    lower = html[:400000].lower()
    for marker in CAPTCHA_MARKERS:
        if marker in lower:
            return "", "blocked", "posible CAPTCHA/bloqueo: %s" % marker
    return html, "ok", ""


# --------------------------------------------------------------------------- #
# Motor de busqueda
# --------------------------------------------------------------------------- #
def load_json(path: Path) -> Dict[str, Any]:
    with path.open("r", encoding="utf-8") as fh:
        return json.load(fh)


def resolve_data_dir(cli_value: Optional[str]) -> Path:
    if cli_value:
        return Path(cli_value).expanduser().resolve()
    env = __import__("os").environ.get("SECADORAS_DATA_DIR")
    if env:
        return Path(env).expanduser().resolve()
    here = Path(__file__).resolve().parent
    for candidate in (here.parent.parent / "data", here.parent / "data", Path.cwd() / "data"):
        if candidate.is_dir():
            return candidate
    return here.parent.parent / "data"


def parse_store(
    store: Dict[str, Any], html: str, defaults: Dict[str, Any], max_nodes: int
) -> Tuple[List[Product], str, str]:
    selectors: Dict[str, str] = dict(defaults.get("selectors", {}))
    selectors.update(store.get("selectors", {}) or {})
    try:
        tree = build_tree(html, max_nodes)
        cards = select(tree, selectors.get("product", "article"))
    except (ValueError, Exception) as exc:  # HTML roto no debe tumbar la busqueda
        return [], "parse_error", "%s: %s" % (type(exc).__name__, exc)
    results: List[Product] = []
    limit = int(store.get("max_results_per_store") or defaults.get("max_results_per_store") or 20)
    for card in cards:
        title_node = first(select(card, selectors["title"]))
        price_node = first(select(card, selectors["price"]))
        if not title_node or not price_node:
            continue
        price = parse_price(price_node.text(), store.get("price_locale", "es"))
        if price is None:
            continue
        title = clean_text(title_node.text())
        if not title:
            continue
        link_node = first(select(card, selectors["link"]))
        href = link_node.attrs.get("href", "") if link_node else ""
        raw_url = urllib.parse.urljoin(store.get("url", "https://example.com"), href) if href else search_url(store, "secadora")
        url = canonical_url(raw_url)
        rating_node = first(select(card, selectors["rating"]))
        image_node = first(select(card, selectors["image"]))
        image = ""
        if image_node:
            image = image_node.attrs.get("data-src") or image_node.attrs.get("src") or ""
            image = urllib.parse.urljoin(store.get("url", "https://example.com"), image) if image else ""
        results.append(
            Product(
                store=store["name"],
                store_id=store["id"],
                country=store["country"],
                currency=store["currency"],
                title=title[:180],
                price=price,
                url=url,
                rating=clean_text(rating_node.text())[:40] if rating_node else "",
                image=image,
            )
        )
        if len(results) >= limit:
            break
    status = "ok" if results else "no_results"
    detail = "" if results else "sin tarjetas con precio reconocible (revisa los selectores)"
    return results, status, detail


def first(nodes: List[Node]) -> Optional[Node]:
    return nodes[0] if nodes else None


TRACKING = {"utm_source", "utm_medium", "utm_campaign", "utm_term", "utm_content", "gclid", "fbclid", "mc_cid", "mc_eid"}


def canonical_url(url: str) -> str:
    parts = urllib.parse.urlsplit(url)
    query = [(k, v) for k, v in urllib.parse.parse_qsl(parts.query) if k.lower() not in TRACKING]
    return urllib.parse.urlunsplit((parts.scheme, parts.netloc, parts.path.rstrip("/"), urllib.parse.urlencode(query), ""))


def dedupe(products: List[Product]) -> List[Product]:
    seen: set = set()
    out: List[Product] = []
    for p in products:
        key = canonical_url(p.url).lower() if p.url else clean_text(p.title).lower()
        if key in seen:
            continue
        seen.add(key)
        out.append(p)
    out.sort(key=lambda p: (p.price is None, p.price if p.price is not None else 0.0, p.title.lower()))
    return out


def query_terms(query: str, auto: bool) -> List[str]:
    """Terminos aceptados al filtrar titulos.

    En modo automatico se usan traducciones: una secadora es 'dryer' en US y
    'tumble dryer' en UK, asi que un mismo titulo valido no debe descartarse.
    """
    if not auto:
        return [query.lower()] if query else []
    return ["secadora", "secador", "dryer", "tumble"]


def matches_filters(
    p: Product,
    query: str,
    countries: Sequence[str],
    max_price: Optional[float],
    auto: bool = False,
    currencies: Sequence[str] = (),
) -> bool:
    if countries and p.country not in countries:
        return False
    if currencies and p.currency not in currencies:
        return False
    if max_price is not None and (p.price is None or p.price > max_price):
        return False
    terms = query_terms(query, auto)
    if terms and not any(t in p.title.lower() for t in terms):
        return False
    return True


LANGUAGES = {"ES": "es-ES,es;q=0.9", "US": "en-US,en;q=0.9", "UK": "en-GB,en;q=0.9"}


def run_search(args: argparse.Namespace, config: Dict[str, Any]) -> Dict[str, Any]:
    defaults = dict(config.get("defaults", {}))
    stores: List[Dict[str, Any]] = [s for s in config.get("stores", []) if s.get("enabled", True)]
    countries = [c.strip().upper() for c in args.country.split(",") if c.strip()] if args.country else []
    currencies = [c.strip().upper() for c in args.currency.split(",") if c.strip()] if args.currency else []
    wanted = set(args.store or [])
    if wanted:
        stores = [s for s in stores if s["id"] in wanted]
    if countries:
        stores = [s for s in stores if s["country"] in countries]
    auto_query = not bool(args.query)
    query = args.query or defaults.get("query", "secadora")
    country_queries: Dict[str, str] = dict(defaults.get("queries_by_country", {}))
    ua = args.user_agent or defaults.get("user_agent", "SecadorasBuscar/%s" % VERSION)
    timeout = args.timeout if args.timeout is not None else float(defaults.get("timeout_seconds", 12.0))
    delay = args.delay if args.delay is not None else float(defaults.get("delay_seconds", 1.5))
    robots = RobotsCache(ua, timeout, not args.no_robots)
    max_bytes = int(defaults.get("max_html_bytes", 3000000))
    max_nodes = int(defaults.get("max_nodes", 60000))

    products: List[Product] = []
    statuses: List[StoreStatus] = []
    last_request: Dict[str, float] = {}

    for store in stores:
        store_query = country_queries.get(store["country"], query) if auto_query else query
        url = search_url(store, store_query)
        if args.verbose and store_query != query:
            print("[%s] buscando %r" % (store["id"], store_query), file=sys.stderr)
        store_delay = delay
        allowed, robot_delay = robots.check(url)
        if not allowed:
            statuses.append(StoreStatus(store["id"], store["name"], store["country"], "robots_denied", "robots.txt no permite esta URL", url))
            if args.verbose:
                print("[%s] robots.txt deniega %s" % (store["id"], url), file=sys.stderr)
            continue
        if robot_delay:
            store_delay = max(store_delay, float(robot_delay))
        host = urllib.parse.urlsplit(url).netloc
        wait = store_delay - (time.monotonic() - last_request.get(host, 0.0))
        if wait > 0:
            time.sleep(wait)
        html, status, detail = fetch_html(
            url, ua, timeout, max_bytes, LANGUAGES.get(store["country"], "en;q=0.9")
        )
        last_request[host] = time.monotonic()
        if status != "ok":
            statuses.append(StoreStatus(store["id"], store["name"], store["country"], status, detail, url))
            if args.verbose:
                print("[%s] %s: %s" % (store["id"], status, detail), file=sys.stderr)
            continue
        found, parse_status, parse_detail = parse_store(store, html, defaults, max_nodes)
        statuses.append(
            StoreStatus(store["id"], store["name"], store["country"], parse_status, parse_detail, url, len(found))
        )
        products.extend(found)
        if args.verbose:
            print("[%s] %s: %d resultados" % (store["id"], parse_status, len(found)), file=sys.stderr)

    products = dedupe(
        [
            p
            for p in products
            if matches_filters(p, query, countries, args.max_price, auto_query, currencies)
        ]
    )
    ok = sum(1 for s in statuses if s.status == "ok")
    blocked = sum(1 for s in statuses if s.status in ("blocked", "robots_denied"))
    return {
        "query": query,
        "countries": countries or ["ES", "US", "UK"],
        "generated_at": datetime.now(timezone.utc).isoformat(timespec="seconds"),
        "mode": "live",
        "summary": {
            "results": len(products),
            "stores_consulted": len(statuses),
            "stores_ok": ok,
            "stores_blocked": blocked,
        },
        "results": [asdict(p) for p in products],
        "statuses": [asdict(s) for s in statuses],
    }


def run_demo(args: argparse.Namespace, data_dir: Path) -> Dict[str, Any]:
    payload = load_json(data_dir / "sample_results.json")
    countries = [c.strip().upper() for c in args.country.split(",") if c.strip()] if args.country else []
    currencies = [c.strip().upper() for c in args.currency.split(",") if c.strip()] if args.currency else []
    auto = not bool(args.query)
    query = args.query or payload.get("query", "secadora")
    items = [Product(**r) for r in payload.get("results", [])]
    items = [
        p for p in items if matches_filters(p, query, countries, args.max_price, auto, currencies)
    ]
    items = dedupe(items)
    return {
        "query": query,
        "countries": countries or ["ES", "US", "UK"],
        "generated_at": payload.get("generated_at"),
        "mode": "demo",
        "summary": {"results": len(items), "stores_consulted": 0, "stores_ok": 0, "stores_blocked": 0},
        "results": [asdict(p) for p in items],
        "statuses": [],
    }


def print_table(payload: Dict[str, Any]) -> None:
    results = payload["results"]
    if not results:
        print("Sin resultados. Prueba --demo para ver el formato con datos de ejemplo.")
        return
    print("Query: %s | modo: %s | resultados: %d" % (payload["query"], payload["mode"], len(results)))
    used = sorted({r["currency"] for r in results})
    if len(used) > 1:
        print("AVISO: hay varias divisas (%s). Los precios NO estan convertidos; usa --currency para comparar." % ",".join(used))
    print("-" * 100)
    print("%-3s %-19s %-6s %-52s %12s  %s" % ("#", "TIENDA", "PAIS", "PRODUCTO", "PRECIO", "URL"))
    for i, r in enumerate(results, 1):
        price = "%s %.2f" % (r["currency"], r["price"]) if r["price"] is not None else "n/d"
        print(
            "%-3d %-19s %-6s %-52s %12s  %s"
            % (i, r["store_id"][:19], r["country"], r["title"][:52], price, r["url"][:70])
        )
    print("-" * 100)
    statuses = payload.get("statuses", [])
    if statuses:
        print("Estados de tiendas:")
        for s in statuses:
            print("  %-16s %-13s %s" % (s["store_id"], s["status"], s["detail"]))


def write_outputs(payload: Dict[str, Any], json_path: Optional[str], csv_path: Optional[str]) -> None:
    if json_path:
        p = Path(json_path).expanduser()
        p.parent.mkdir(parents=True, exist_ok=True)
        p.write_text(json.dumps(payload, indent=2, ensure_ascii=False), encoding="utf-8")
        print("JSON guardado en %s" % p)
    if csv_path:
        p = Path(csv_path).expanduser()
        p.parent.mkdir(parents=True, exist_ok=True)
        with p.open("w", encoding="utf-8", newline="") as fh:
            writer = csv.writer(fh)
            writer.writerow(["store_id", "store", "country", "currency", "title", "price", "url", "rating", "status"])
            for r in payload["results"]:
                writer.writerow([r[k] for k in ("store_id", "store", "country", "currency", "title", "price", "url", "rating", "status")])
        print("CSV guardado en %s" % p)


def build_parser() -> argparse.ArgumentParser:
    p = argparse.ArgumentParser(
        prog="secadoras_buscar.py",
        description="Busca secadoras en tiendas/supermercados/hipermercados de ES, US y UK (scraping respetuoso).",
        epilog="Ejemplo: python3 secadoras_buscar.py --demo --country ES,UK --max-price 400 --json salida.json",
    )
    p.add_argument("-q", "--query", help="Termino de busqueda (por defecto: secadora / dryer / tumble dryer)")
    p.add_argument("-c", "--country", help="Filtrar paises: ES,US,UK (separados por comas)")
    p.add_argument("--store", action="append", help="ID de tienda (repetible). Ver --list-stores")
    p.add_argument("--max-price", type=float, help="Precio maximo (en la divisa de cada tienda)")
    p.add_argument("--currency", help="Filtrar divisas: EUR,USD,GBP (separadas por comas)")
    p.add_argument("--config", help="Ruta a stores.json")
    p.add_argument("--data-dir", help="Directorio con stores.json y sample_results.json")
    p.add_argument("--timeout", type=float, help="Timeout HTTP en segundos")
    p.add_argument("--delay", type=float, help="Retardo minimo entre peticiones a un mismo host")
    p.add_argument("--user-agent", help="User-Agent personalizado")
    p.add_argument("--no-robots", action="store_true", help="No consultar robots.txt (no recomendado)")
    p.add_argument("--demo", action="store_true", help="Usar datos de ejemplo, sin red")
    p.add_argument("--dry-run", action="store_true", help="Mostrar URLs planeadas y salir")
    p.add_argument("--list-stores", action="store_true", help="Listar adaptadores disponibles")
    p.add_argument("--json", dest="json_out", help="Guardar resultado JSON")
    p.add_argument("--csv", dest="csv_out", help="Guardar resultado CSV")
    p.add_argument("-v", "--verbose", action="store_true", help="Informar por tienda en stderr")
    p.add_argument("--version", action="version", version="secadoras_buscar " + VERSION)
    return p


def main(argv: Optional[Sequence[str]] = None) -> int:
    args = build_parser().parse_args(argv)
    data_dir = resolve_data_dir(args.data_dir)
    config_path = Path(args.config).expanduser() if args.config else data_dir / "stores.json"
    try:
        config = load_json(config_path)
    except Exception as exc:
        print("Error al leer %s: %s" % (config_path, exc), file=sys.stderr)
        return 2

    if args.list_stores:
        print("%-16s %-5s %-8s %-22s %s" % ("ID", "PAIS", "ACTIVO", "TIENDA", "URL DE BUSQUEDA"))
        country_queries = dict(config.get("defaults", {}).get("queries_by_country", {}))
        for s in config.get("stores", []):
            q = country_queries.get(s["country"], "secadora")
            print(
                "%-16s %-5s %-8s %-22s %s"
                % (s["id"], s["country"], "si" if s.get("enabled", True) else "no", s["name"][:22], search_url(s, q))
            )
        return 0

    if args.demo:
        payload = run_demo(args, data_dir)
    else:
        if args.dry_run:
            countries = [c.strip().upper() for c in args.country.split(",") if c.strip()] if args.country else []
            country_queries = dict(config.get("defaults", {}).get("queries_by_country", {}))
            for s in config.get("stores", []):
                if s.get("enabled", True) and (not countries or s["country"] in countries):
                    term = args.query or country_queries.get(s["country"], "secadora")
                    print("%-16s %s" % (s["id"], search_url(s, term)))
            return 0
        try:
            payload = run_search(args, config)
        except KeyboardInterrupt:
            print("Interrumpido.", file=sys.stderr)
            return 130

    print_table(payload)
    write_outputs(payload, args.json_out, args.csv_out)
    return 0


if __name__ == "__main__":
    sys.exit(main())
