"""Pruebas unitarias sin red: python3 -m unittest discover -s src/python -v"""

import json
import sys
import unittest
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))

import secadoras_buscar as sb  # noqa: E402

DATA = Path(__file__).resolve().parent.parent.parent / "data"


class PriceTests(unittest.TestCase):
    def test_spanish_format(self):
        self.assertEqual(sb.parse_price("1.299,00 €", "es"), 1299.0)
        self.assertEqual(sb.parse_price("429,90 €", "es"), 429.9)
        self.assertEqual(sb.parse_price("desde 799 €", "es"), 799.0)

    def test_english_format(self):
        self.assertEqual(sb.parse_price("$1,299.00", "en"), 1299.0)
        self.assertEqual(sb.parse_price("£799.00", "en"), 799.0)
        self.assertEqual(sb.parse_price("From £499", "en"), 499.0)

    def test_no_price(self):
        self.assertIsNone(sb.parse_price("Consultar precio", "es"))


class HtmlTests(unittest.TestCase):
    HTML = """
    <html><body>
      <article class="product-card" data-id="1">
        <h3 class="title">Secadora test</h3>
        <span class="price">399,00 €</span>
        <a href="/p/1?utm_source=news">ver</a>
      </article>
      <div data-testid="product-card"><h3>Otra</h3><span class="price">500,00 €</span></div>
    </body></html>
    """

    def test_select_and_parse(self):
        store = {
            "name": "Tienda", "id": "tienda-test", "country": "ES", "currency": "EUR",
            "url": "https://example.com", "price_locale": "es",
        }
        defaults = {"max_results_per_store": 10, "selectors": sb.load_json(DATA / "stores.json")["defaults"]["selectors"]}
        products, status, _ = sb.parse_store(store, self.HTML, defaults, 60000)
        self.assertEqual(status, "ok")
        self.assertEqual(len(products), 2)
        self.assertEqual(products[0].price, 399.0)
        self.assertEqual(products[0].url, "https://example.com/p/1")

    def test_css_subset(self):
        root = sb.build_tree('<ul><li class="a" id="x"><b>Hola</b></li></ul>')
        self.assertEqual(len(sb.select(root, "li.a")), 1)
        self.assertEqual(len(sb.select(root, "#x b")), 1)
        self.assertEqual(sb.select(root, "[id=x] b")[0].text(), "Hola")
        self.assertEqual(len(sb.select(root, "[class*=a]")), 1)


class ConfigTests(unittest.TestCase):
    def test_stores_have_required_fields(self):
        config = sb.load_json(DATA / "stores.json")
        countries = set()
        ids = set()
        for s in config["stores"]:
            for key in ("id", "name", "country", "currency", "url", "search_url"):
                self.assertIn(key, s, "%s falta %s" % (s.get("id"), key))
            self.assertIn("{query}", s["search_url"], s["id"])
            self.assertNotIn(s["id"], ids, "ID duplicado: " + s["id"])
            ids.add(s["id"])
            countries.add(s["country"])
        self.assertEqual(countries, {"ES", "US", "UK"})
        self.assertGreaterEqual(len(config["stores"]), 20)

    def test_sample_results_valid_json(self):
        payload = sb.load_json(DATA / "sample_results.json")
        self.assertGreater(len(payload["results"]), 0)
        for r in payload["results"]:
            self.assertIn("price", r)
            self.assertIn("country", r)


class DemoTests(unittest.TestCase):
    def test_demo_currency_filter(self):
        args = sb.build_parser().parse_args(["--demo", "--currency", "EUR"])
        payload = sb.run_demo(args, DATA)
        self.assertTrue(all(r["currency"] == "EUR" for r in payload["results"]))
        self.assertEqual(payload["mode"], "demo")


if __name__ == "__main__":
    unittest.main()
