# Výplaty hráčům ručním převodem

**Stav:** schváleno 2026-12-30. **Blueprint:** PAY-002. **Navazuje na:** dobíjení přes Stripe (PR #62).

## Proč
Hráč Goiny vydělá, ale nemá jak je dostat z platformy. Cílem je umět o výplatu požádat, poslat ji z banky a mít u každého
Goinu dohledatelné, kde skončil.

## Co uvidí hráč
Peněženka s aktivním profilem Hráč:

```
Výdělky 1 240   K výplatě 900   Čeká na uvolnění 340
Částka [900]  Jméno majitele účtu [...]  Číslo účtu [...]  Heslo [...]
[ ] Je mi aspoň 18 let
[Požádat o výplatu]
```

Otevřená žádost ukazuje částku, konec čísla účtu a stav. Dokud čeká, je u ní tlačítko Zrušit. Pod ní jsou starší výplaty.

## Co uvidí administrátor
Stránka `/admin/payouts`, odkaz v bočním menu vedle nahlášených objednávek:

```
Hráč X, 900 Kč, z toho kryto bonusem 45      [Začít vyplácet] [Zamítnout]
po kliknutí: jméno, účet, částka, variabilní symbol   [Odesláno] [Zamítnout]
```

## Pravidla
- **1 Goin = 1 Kč**, bez dalšího poplatku. Jen celé Goiny.
- Minimum 500 Goinů, nejvýš jedna otevřená žádost na hráče.
- Výdělek jde vybrat **14 dní** po dokončení objednávky. K výplatě = zůstatek minus výdělky z posledních 14 dní.
- Goiny odejdou z peněženky hned při žádosti. Zrušení i zamítnutí je vrátí celé.
- Hráč smí žádost zrušit, jen dokud administrátor nezačal vyplácet.
- Zamítnutí vyžaduje důvod, který hráč uvidí. Zamítnout jde i rozpracovanou výplatu.
- Administrátor nesmí vyřizovat vlastní žádost.
- Rozpracovanou výplatu dokončí nebo zamítne jen ten, kdo ji začal. Jiný administrátor vidí jeho jméno, ne účet, a může ji
  po potvrzení převzít.
- Vyplácí se i výdělek krytý bonusem. Administrátor u žádosti vidí, kolik to je. Počítá se od nejstarších výdělků a
  v rámci objednávky se bere bonusová část první, takže číslo je horní odhad.
- Žádost vyžaduje heslo (se stejným omezením pokusů jako přihlášení) a potvrzení věku. V režimu ducha požádat nejde.
- Jen české účty ve tvaru `předčíslí-číslo/kód banky`, kontroluje se kontrolní součet.
- Číslo účtu a jméno jsou v databázi šifrované. Hráč vidí poslední 4 číslice, administrátor celé číslo, až když začne
  vyplácet. U zrušené a zamítnuté žádosti se údaje smažou. U odeslané zůstanou jako doklad.
- E-maily: administrátorům nová žádost, hráči odesláno nebo zamítnuto. Číslo účtu v nich není.
- Účet s otevřenou žádostí nejde smazat. Účet s nevybraným výdělkem, nebo s dokončenou objednávkou, za
  kterou výdělek teprve přijde, jde smazat, jen když to volající výslovně potvrdí.
- **Zapnuté jen v prostředí Development**, stejně jako dobíjení. Jinde stránka napíše, že výplaty připravujeme.

## Přístupy
1. **Ruční převod schvalovaný administrátorem – zvoleno.** Nejméně práce a kontrola nad každou platbou. Stojí čas administrátora.
2. Stripe Connect: převody i ověření hráčů řeší Stripe. Víc práce a hráč musí projít registrací u Stripu.
3. Hromadný příkaz do banky ze souboru: vyplatí se až s desítkami výplat týdně. Jde přidat později nad stejná data.

Výdělek krytý bonusem: **vyplácet a ukázat administrátorovi – zvoleno**, protože hráč dostane, co mu objednávka slíbila.
Druhá možnost, nevyplácet ho, by hráči vzala část odměny za hotovou práci.

## Rozhodnutí při návrhu
- Variabilní symbol je pořadové číslo výplaty z databáze.
- E-maily posílá úloha na pozadí a u výplaty si pamatuje, o kterém stavu už napsala. Výpadek pošty tak nic nezdrží.
- Smazání účtu dnes nemá stránku, jen API, takže potvrzení ztráty výdělku je pole v požadavku.

## Mimo rozsah
Automatické převody, zahraniční účty, ověření dokladů, daňové výkazy, převod výdělků do zákaznické peněženky a platba,
kterou banka vrátí až po označení jako odeslaná (opraví se ručně).

## Před ostrým provozem
- LEGAL-001 až LEGAL-004, hlavně jak dlouho uchovávat údaje o účtu a zda platí oznamovací povinnost DAC7.
- Reklamace karty může přijít i po 14 dnech. Ztrátu pak nese platforma.
- Zálohy databáze i klíčů pro šifrování: bez klíčů nejde číslo účtu přečíst.
