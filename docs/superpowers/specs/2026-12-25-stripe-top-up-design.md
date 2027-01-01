# Dobíjení Goinů přes Stripe (testovací režim)

**Stav:** schváleno 2026-12-25. **Blueprint:** PAY-001.

## Proč
Zákazník dnes utrácí jen bonus z registrace a odkaz „Doplnit peněženku“ nikam nevede. Cílem je umět koupit Goiny a celý
nákup vyzkoušet bez skutečných peněz.

## Co uvidí zákazník
- Stránka `/wallet/top-up`: balíčky 100, 250, 500 a 1 000 Goinů, cena v Kč a tlačítko Zaplatit. Vede na ni peněženka,
  její přehled v horní liště a okno objednávky.
- **1 Goin = 1 Kč**, bez slev a bonusů k dobití.
- U balíčku stojí, na kolik hodin hraní zhruba vystačí (medián hodinových cen v nabídce; jen když jsou aspoň 3 takové služby).
- Z objednávky: „Chybí ti 80 Goinů, dobít“. Předvybere se nejmenší balíček, který stačí, a po zaplacení vede tlačítko
  zpět k objednávce se stejným počtem kusů. Napsaný vzkaz se nepřenáší (nepatří do adresy).
- Goiny jdou vždy do zákaznické peněženky, ať je aktivní kterýkoli profil. V režimu ducha dobíjet nejde.

## Pravidla
- Částku určuje náš server podle balíčku. Před připsáním se zkontroluje částka, měna a testovací režim platby.
- Goiny se připíšou jednou, až když Stripe potvrdí zaplacení. Zpráva od Stripu (webhook) i návrat na web jsou jen podnět;
  stav se vždycky načte přímo ze Stripu. Nedokončené platby navíc pravidelně kontroluje úloha na pozadí.
- Vrácená nebo reklamovaná platba: odečte se odpovídající počet zaplacených Goinů. Co už v peněžence není, je dluh.
  S dluhem nejde vytvořit novou objednávku, administrátor dostane e-mail a dluh se strhne z dalších zaplacených Goinů.
  Vyhraná reklamace Goiny vrátí. Bonusové Goiny se na dluh nepoužívají.
- Nejvýš 10 zahájených dobití za hodinu na zákazníka.
- **Zapnuté jen v prostředí Development a jen s testovacím klíčem.** V produkci se klíč odmítne (chyba v logu, web běží dál)
  a stránka napíše, že dobíjení připravujeme. Ostrý klíč se odmítne všude.

## Přístupy
1. **Platební stránka u Stripu (Checkout) – zvoleno.** Údaje o kartě se k nám nedostanou, nejméně práce.
2. Formulář na našem webu: jednotnější vzhled, víc práce a odpovědnosti.
3. Hotové platební odkazy: špatně se pozná, komu Goiny připsat.

Rozhodnutí při stavbě: Stripe voláme přímo přes HTTP (čtyři jednoduchá volání, pevná verze API), bez další knihovny.

## Mimo rozsah
Ostré platby, výplaty hráčům, bonus k dobití, faktury, vracení peněz z našeho webu (dělá se ve Stripu).

## Před ostrým provozem
- Zeptat se Stripu: úschova peněz a kredity s peněžní hodnotou jsou mezi omezenými obory
  (https://stripe.com/legal/restricted-businesses).
- LEGAL-001, LEGAL-002, PAY-003; ukazování cen v Kč u Goinů.
- Zákazník, který smaže účet a přesto dokončí rozdělanou platbu: peníze vrátit ručně ve Stripu.
