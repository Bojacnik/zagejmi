# Úvod jako katalog hráčů – návrh (schváleno 2026-12-24)

**Proč:** první obrazovka ukazovala nadpis, hledání a seznam her, ale žádného člověka. Zákazník má hned vidět, s kým
si může zahrát, a za kolik. Nahrazuje rozvržení z 2026-12-18-homepage-design.md.

**Cíle:** kartičky hráčů hned na úvodu; hra, rank a cena na kartičce; vysvětlování na stránce O nás.
**Ne-cíle:** změna stránky Služby, nové filtry (rank, styl). **Anti-cíle:** vymyšlené profily, falešný online status.

**Přístupy:** (a) úvod převezme stránku Hráči – zvoleno, jinak by dvě stránky ukazovaly totéž; (b) víc kartiček na
dnešním úvodu – duplicita zůstane; (c) `/` přesměruje na `/people` – horší adresa, nic navíc.

**Návrh:**
1. `/` a `/players/{id}` (popup) = katalog: řádek nadpisu + hledání přezdívky, hry jako odkazy (`?game=`), přepínač
   Všichni · Hráčky · Hráči · Ostatní (`?gender=`). Bez postranního panelu. `/people` trvale přesměruje na `/` a zachová skupinu.
2. Výchozí je společný seznam, ne rozdělený přehled: **mění MARKET-002** pro Hráče (Služby zůstávají).
3. Kartička: fotka, přezdívka, hodnocení (od 5 doporučení), hra · rank, cena. Hra je ta vyfiltrovaná, jinak ta, ve které
   má hráč nejvíc dostupných služeb (při shodě dřív přidaná). Rank je jeho nejvyšší v té hře. Cena je nejnižší v té hře i s jednotkou;
   „od“ jen když se ceny liší. Bez dostupné služby se ukáže popis.
4. Filtr hry ukáže hráče s aspoň jednou dostupnou službou v té hře; neznámá hra v adrese se ignoruje.
5. Do 8 hráčů přibude kartička „Tady můžeš být ty“ (ne pro toho, kdo už profil hráče má). Prázdný stav vede k registraci.
6. Navigace: Hráči · Služby · (Objednávky · Peněženka) · O nás. „Domů“ mizí, logo vede na úvod.
7. `/about`: co je Zagejmi, jak to funguje, ochrana objednávky, výzva pro hráče.
8. Řazení (doplněno 2026-12-24): hráči s dostupnou službou první, bez ní na konci; uvnitř platí RANK-001.
