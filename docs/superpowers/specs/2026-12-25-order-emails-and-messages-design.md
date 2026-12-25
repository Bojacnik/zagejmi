# E-maily a vzkazy u objednávky – návrh (schváleno 2026-12-25)

**Proč:** hráč se o objednávce dozví, jen když se sám podívá, a za 48 hodin mu propadne. Zákazník s hráčem se nemají
jak domluvit, kdy a kde budou hrát.

**Cíle:** o každé změně, na kterou druhá strana čeká, přijde e-mail; ke každé objednávce patří krátké vzkazy.
**Ne-cíle:** upozornění v prohlížeči, přílohy, kalendář, filtrování kontaktů, plný chat.
**Anti-cíle:** výpadek pošty nesmí zdržet ani ztratit objednávku; e-mail nesmí prozradit adresu druhé strany.

**Přístupy:** (a) vzkazy u objednávky – zvoleno, domluva zůstane na webu a při sporu ji administrátor uvidí;
(b) Discord zobrazený po přijetí – rychlejší, ale bez důkazu a svádí k domluvě mimo Zagejmi; (c) plný chat – zatím zbytečný.

## E-maily (první PR)

| Událost | Příjemce |
|---|---|
| Nová objednávka (služba, cena, lhůta, jestli je jen z bonusu) | hráč |
| Do konce lhůty na přijetí zbývá 12 hodin | hráč |
| Přijato, odmítnuto, propadlo | zákazník |
| Zákazník zrušil | hráč |
| Odehráno: potvrď, nebo nahlas problém | zákazník |
| Dokončeno | hráč |
| Nahlášený problém | hráč a administrátor |
| Rozhodnutí administrátora | oba |
| Zrušeno kvůli smazanému účtu | druhá strana |
| Nový vzkaz (druhé PR) | druhá strana, další až po přečtení |

1. Upozornění se uloží ve stejné databázové transakci jako změna objednávky a odešle se na pozadí. Neúspěch se opakuje
   s prodlužující se prodlevou; po posledním pokusu se zapíše jako neúspěšné.
2. Text vzniká až při odeslání. Co mezitím přestalo platit (objednávka už je přijatá), se neposílá.
3. V e-mailu je odkaz na objednávky, nikdy text vzkazu, popis problému ani e-mail druhé strany.
4. Vypnout nejdou: jde o peníze a lhůty.
5. Administrátor je ověřený účet z `Admin:Emails`; bez něj se upozornění neodešle a zapíše se varování.

## Vzkazy (druhé PR)

1. V okně objednávky je nepovinné pole „Kdy chceš hrát a kde tě hráč najde?“. Hráč ho vidí před přijetím.
2. Obě strany píšou od objednání do uzavření objednávky, potom jde vlákno jen číst. Vzkaz má nejvýš 1 000 znaků.
3. Vlákno vidí obě strany; administrátor jen u nahlášené objednávky. U pole to je napsané.
4. V režimu ducha se psát nedá.
