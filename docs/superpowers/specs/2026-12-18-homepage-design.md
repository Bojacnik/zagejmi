# Úvodní stránka (Domů) – návrh

**Proč:** dnešní homepage má vlastní pastelové barvy mimo tmavý motiv webu, nevede k hledání a tlačítko pro hráče
vede na neexistující `/become-an-egirl`. Strategie (COMPETITIVE_STRATEGY.md 6.1): homepage má hlavně spustit hledání.

**Cíle:** tmavý motiv webu; hledání a rychlé volby her; doporučení hráči; krátce „jak to funguje“; výzva pro hráče.
**Ne-cíle:** dlouhý marketingový text, carousel, nové datové zdroje. **Anti-cíle:** falešný online status, sliby,
které objednávky neplní.

**Přístupy:** (a) homepage posílá na `/services` s parametry v adrese, Služby je převezmou – zvoleno, Služby už filtry
umí; (b) výsledky přímo na homepage – duplikovalo by Služby; (c) jen odkazy bez hledání – nespouští hledání.

**Návrh (schválený):**
1. Hero: „Najdi parťáka na další hru.“, podtitul, hledání (text + hra) → `/services?q=…&game=…`; čipy her
   (prvních několik z `GameCatalog` + „Všechny hry“) → `/services?game=<key>`.
2. „Doporučujeme“: stejná data jako dnes (4 hráči), karty ve stylu stránky Hráči, „Zobrazit vše“ → `/people`.
3. „Jak to funguje“: 1 vyber hráče nebo službu, 2 objednej za Goiny – drží se, dokud objednávku nepotvrdíš,
   3 hrajte; při problému rozhodne admin (odpovídá `OrderStatus`).
4. Výzva pro hráče: přihlášený → `/profile?create=Player`, nepřihlášený → `/register`.
5. Služby čtou `?q=` a `?game=` (neznámá hra se ignoruje). `?style=` se nepřidává: homepage ho nenabízí (YAGNI).

**Volby builderu:** přesný text, rozvržení, počet čipů.
