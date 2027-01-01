# Smazání účtu a zákaz účtu

**Stav:** návrh ke schválení, 2027-01-01. **Blueprint:** LEGAL-004, ORDER-001, ORDER-003. **Navazuje na:** výplaty (PR #63).

## Proč
Účet jde smazat jen přes API a zmizí při tom jen přihlášení. Profily, služby a fotky zůstanou uložené a fotky jdou dál
otevřít přes odkaz. Zákazník navíc přijde o koupené Goiny bez varování. Zákaz účtu (ban) v aplikaci chybí úplně.

## Zadání
- Kdo účet smaže dobrovolně, zmizí. Jeho recenze zůstanou hráčům bez jména.
- Kdo dostane zákaz, tomu se smaže všechno včetně recenzí.
- Zákaz jde udělit i dodatečně už smazanému účtu. Jeho recenze se pak smažou také.

## Co se s čím stane

| Data | Dobrovolné smazání | Zákaz |
|---|---|---|
| Přihlášení, e-mail, heslo | smaže se | smaže se |
| Jméno, popis, služby, fotky, odběry | smaže se | smaže se |
| Recenze a doporučení, které napsal | zůstanou, podpis „Smazaný účet“ | smažou se, průměr hráčů se přepočítá |
| Recenze, které dostal jako hráč | smažou se | smažou se |
| Vzkazy u uzavřených objednávek | smažou se | smažou se |
| Vzkazy u ukončených a nahlášených objednávek | zůstanou do uzavření, pak se smažou | stejně |
| Čekající a probíhající objednávky | zruší se, Goiny se vrátí zákazníkovi | stejně |
| Objednávky, pohyby Goinů, platby | zůstanou bez jména | zůstanou bez jména |
| Účet u odeslané výplaty | zůstane zašifrovaný jako doklad | stejně |
| Otisk e-mailu | zůstane kvůli bonusu z registrace | zůstane a brání nové registraci |

Objednávky a pohyby Goinů se nemažou ani při zákazu. Patří i druhé straně, drží účetnictví a stojí na nich její zůstatek.
Fotka zůstane, jen když stejný soubor používá i někdo jiný.

## Část 1: dobrovolné smazání

Dole v `/profile/settings`, s odkazem v bočním menu:

```
Smazat účet
Smazání nejde vrátit.
 • Zrušíme 2 otevřené objednávky a Goiny vrátíme zákazníkovi.
 • Přijdeš o 250 koupených Goinů a výdělek 900 Goinů.
 • Smažeme tvoje profily, služby a fotky. Recenze, které jsi napsal(a), zůstanou bez jména.
Heslo [........]
[ ] Rozumím, že o Goiny přijdu
[Smazat účet natrvalo]
```

- Maže se hned, bez čekací lhůty. Před omylem chrání heslo a souhrn.
- Souhrn ukáže jen řádky, které se uživatele týkají. Zaškrtávátko je vidět, jen když o nějaké Goiny přijde. Bonusové Goiny se
  vypíšou, ale samy potvrzení nevyžadují.
- Stejná pravidla platí v API. Koupené Goiny tam nově také vyžadují potvrzení.
- Otevřená výplata mazání zablokuje a stránka odkáže do peněženky.
- Po smazání se uživatel odhlásí a přijde mu potvrzovací e-mail. Přihlášení na ostatních zařízeních přestane platit.
- Účet, který smazání nestihl kvůli výpadku dokončit, dokončí úloha na pozadí.

## Část 2: zákaz účtu

- Administrátor ho udělí na nové stránce `/admin/users`: najde účet podle jména nebo e-mailu, smazaný účet podle jeho
  recenze nebo objednávky.
- Důvod je povinný. Uživateli přijde e-mailem, u smazaného účtu se žádný neposílá.
- Před potvrzením administrátor uvidí, co se smaže a kolik Goinů účet má. Zákaz nejde vrátit.
- Administrátor nesmí zakázat sebe ani jiného administrátora.
- Uloží se, kdo, kdy a proč zákaz udělil.
- Z e-mailu zakázaného účtu se nejde znovu registrovat. Formulář neprozradí důvod.
- Otevřená výplata, kterou nikdo nezačal posílat, se zruší. Rozpracovanou musí administrátor nejdřív dokončit nebo zamítnout.
- Goiny zakázaného účtu zůstanou zmrazené v účetnictví. Aplikace je nikomu nepřipíše. Případné vrácení peněz se řeší ručně.

## Přístupy
Kdy mazat:
1. **Hned – zvoleno.** Uživatel dostane, co čeká.
2. Po 30 dnech s možností návratu. Stav „čeká na smazání“ by musela respektovat celá aplikace.

Jak mazat profily:
1. **Vyprázdnit řádek profilu a nechat jeho ID – zvoleno.** Recenze a objednávky na něj odkazují a zákaz udělený později podle
   něj najde recenze.
2. Smazat řádek. Databáze by s ním smazala i recenze a dodatečný zákaz by neměl co hledat.

## Rozhodnutí při návrhu
- Obě cesty používají stejné mazání. Zákaz k němu přidá smazání napsaných recenzí a blokaci e-mailu.
- Otisk e-mailu je HMAC s tajným klíčem, ne čitelná adresa. Dosavadní řádky se převedou.
- Recenze, které hráč dostal, po smazání nikde nejsou vidět, proto se mažou.
- Část 1 a část 2 jsou dva samostatné plány a dva PR.

## Mimo rozsah
Dočasný zákaz, odvolání v aplikaci, nahlašování uživatelů, export dat a automatické vracení peněz.

## Před ostrým provozem
Právník musí potvrdit, jak dlouho držet doklady a otisk e-mailu, a co udělat s koupenými Goiny a výdělkem zakázaného účtu.
