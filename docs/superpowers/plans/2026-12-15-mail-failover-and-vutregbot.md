# Mail failover a vutregbot – plán dokončení větve `feat/mail-extra-domains`

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Dokončit, otestovat a nasadit rozpracované skripty, které hlídají vlastní mail server a při jeho výpadku přepnou zagejmi i vutregbot na záložní Brevo.

**Architecture:** Bash skripty v `deploy/mail/`. `check-mail.sh` běží jako systemd timer (root, 5 min), `switch-smtp.sh` a nový `switch-vutregbot-smtp.sh` mění jen SMTP řádky v env souborech a restartují službu. Návrat na vlastní server je vždy ruční, aby se přepínání nemohlo opakovat.

**Tech Stack:** bash, systemd, Docker Compose, Stalwart. V repu není shellcheck ani bats, testy jsou prosté bash skripty se stuby na `PATH`.

**Spec:** žádný samostatný dokument. Zadání je v necommitnutých změnách `deploy/MAIL.md`, `deploy/mail/*.sh` a v commitu `25808a7` (extra domény). Kontext je v `nexus/knowledge/ideas/product-and-gaming/zagejmi-current-implementation.md`.

## Global Constraints

- Skripty a hlášky jsou anglicky, dokumentace v `deploy/MAIL.md` česky.
- `set -euo pipefail` ve skriptech, které mění stav. `check-mail.sh` má záměrně `set -uo pipefail`, aby jedna selhaná kontrola nezastavila ostatní.
- Vutregbot používá port 587 (STARTTLS), ne 465, protože `System.Net.Mail` umí jen STARTTLS.
- Návrat z Brevo na vlastní server je jen ruční (`switch-smtp.sh own`, `switch-vutregbot-smtp.sh own`).
- Skripty se na server dostanou přes `scp deploy/mail` v `.github/workflows/deploy.yml` (řádek 117). Nový soubor v `deploy/mail/` se tedy kopíruje sám.
- Hesla se nikdy nevypisují.

## Review Focus

- Kontejner `mail` ve stavu `unhealthy`: `grep -q healthy` ho bere jako zdravý, takže failover nikdy nespustí. Očekává se výpadek.
- Mail server je ještě vypnutý (`COMPOSE_PROFILES` bez `mail`) a timer už běží: `install-host.sh` je krok 3, `setup-mail.sh` krok 4. Očekává se tiché `exit 0`, ne trvale failed unit a ne přepnutí.
- `.env.smtp-relay` nebo `/etc/vutregbot/smtp-relay.env` chybí: failover nesmí nic přepsat a musí hlasitě varovat.
- Server je dole, ale aplikace už je na Brevo: nesmí se přepínat znovu a čítač se nesmí zasekávat.
- Server se vrátí po 1 až 2 selháních: čítač se smaže a nepřepíná se.

---

## Zjištěné problémy v rozpracovaném kódu

1. `check-mail.sh`: `grep -q healthy` odpovídá i na `unhealthy`.
2. `check-mail.sh`: bez zapnutého mail profilu hlásí varování při každém běhu a unit je pořád failed. Timer se instaluje dřív, než se mail server nastaví.
3. `MAIL.md`: v řádku `switch-vutregbot-smtp.sh own|relay|status` je neescapovaný `|`, tabulka se rozbije (v řádku `switch-smtp.sh` je `\|`).
4. `MAIL.md` krok 3 („Skript:“) nezmiňuje timer `zagejmi-mail-check`, hlavička `install-host.sh` taky ne.
5. Nic z toho nemá test.

## Struktura souborů

| Soubor | Role |
|---|---|
| `deploy/mail/check-mail.sh` | oprava bodů 1 a 2 |
| `deploy/mail/install-host.sh` | hlavička: doplnit krok s timerem |
| `deploy/MAIL.md` | oprava tabulky, popis kroku 3, sekce o failoveru a vutregbotu |
| `deploy/mail/tests/run.sh` | spouští všechny `*.test.sh` |
| `deploy/mail/tests/lib.sh` | `make_sandbox`: dočasný `ZAGEJMI_DIR`, stuby `docker`, `logger`, `runuser`, `timeout` v `PATH` |
| `deploy/mail/tests/check-mail.test.sh` | scénáře failoveru |
| `deploy/mail/tests/switch-vutregbot-smtp.test.sh` | scénáře přepínače |

## Task 1: Testovací kostra a oprava `check-mail.sh`

**Files:**
- Create: `deploy/mail/tests/lib.sh`, `deploy/mail/tests/run.sh`, `deploy/mail/tests/check-mail.test.sh`
- Modify: `deploy/mail/check-mail.sh`

**Interfaces:**
- Produces: `make_sandbox` nastaví `ZAGEJMI_DIR`, `VUTREGBOT_ENV`, `STATE_FILE`, `FAIL_LIMIT=3` a `PATH` se stuby. Stub `docker compose ps mail` vypíše obsah `$SANDBOX/docker_ps`. Stub `runuser`, `logger` a `systemctl` zapisují volání do `$SANDBOX/calls.log`. Stub `timeout` vrací 0 nebo 1 podle `$SANDBOX/ports_down`.

- [ ] **Step 1: Napsat failing testy v `check-mail.test.sh`**, každý jako funkce, která volá `check-mail.sh` v sandboxu a ověřuje exit kód a `calls.log`:
  - `test_unhealthy_counts_as_down`: `docker_ps` obsahuje `mail  Up 2 minutes (unhealthy)`, čítač je 2, očekává se volání `switch-smtp.sh relay` (3. selhání).
  - `test_mail_profile_disabled_is_silent`: `.env` bez `COMPOSE_PROFILES=mail`, očekává se exit 0 a prázdný `calls.log`.
  - `test_failover_needs_relay_file`: čítač 2, žádný `.env.smtp-relay`, očekává se varování „FAILED" nebo že se nepřepíná, a `.env` beze změny.
  - `test_no_second_switch_when_already_on_relay`: `SMTP_HOST` v `.env` je Brevo, server dole, čítač 5, očekává se žádné volání `runuser`.
  - `test_recovery_clears_counter`: čítač 2, server zdravý a porty OK, očekává se, že `STATE_FILE` zmizí a exit 0.
  - `test_failover_switches_vutregbot_too`: čítač 2, oba na vlastním serveru, očekává se `switch-vutregbot-smtp.sh relay` v `calls.log`.
- [ ] **Step 2: Spustit** `bash deploy/mail/tests/run.sh`. Očekává se FAIL u `unhealthy` a `profile_disabled`, ostatní scénáře mohou už procházet.
- [ ] **Step 3: Opravit `check-mail.sh`.** Zdraví kontejneru testovat přes `docker compose ps --format '{{.Health}}' mail` (výstup přesně `healthy`), ne přes `grep`. Hned po načtení `.env` skončit `exit 0`, pokud `COMPOSE_PROFILES` neobsahuje `mail`, a před tím smazat `STATE_FILE`.
- [ ] **Step 4: Spustit testy.** Očekává se samé PASS a `bash -n deploy/mail/check-mail.sh` bez výstupu.
- [ ] **Step 5: Commit** `fix(mail): treat unhealthy as down, stay quiet while mail profile is off`.

## Task 2: Testy `switch-vutregbot-smtp.sh`

**Files:**
- Create: `deploy/mail/tests/switch-vutregbot-smtp.test.sh`
- Modify (jen pokud testy odhalí chybu): `deploy/mail/switch-vutregbot-smtp.sh`

**Interfaces:**
- Consumes: `make_sandbox` z Tasku 1, rozšířený o vzorový `production.env` s řádky `Accounts__Smtp__*`.

- [ ] **Step 1: Napsat testy:**
  - `test_own_saves_relay_then_applies_own`: po `own` obsahuje `smtp-relay.env` původní Brevo hodnoty a `production.env` obsahuje `Host=mx…`, `Port=587`, `Username=noreply@vutregbot.<DOMAIN>`, `UseSsl=true`.
  - `test_own_twice_keeps_relay_file`: druhé `own` nepřepíše `smtp-relay.env` hodnotami vlastního serveru.
  - `test_relay_restores_values_and_restarts`: po `relay` jsou v `production.env` Brevo hodnoty, ostatní řádky souboru jsou netknuté a `calls.log` obsahuje `systemctl restart vutregbot`.
  - `test_relay_without_saved_file_fails_and_changes_nothing`: exit 1, `production.env` beze změny.
  - `test_own_without_password_fails`: chybí `MAIL_NOREPLY_PASSWORD_VUTREGBOT`, exit 1, soubor beze změny.
  - `test_file_mode_is_600`: `production.env` i `smtp-relay.env` mají po zápisu oprávnění 600 (skript má `umask 077`, ale `open(f, "w")` zachová původní soubor, tak to ověřit).
- [ ] **Step 2: Spustit** `bash deploy/mail/tests/run.sh`. Očekává se PASS. Kde selže, opravit skript a spustit znovu.
- [ ] **Step 3: Commit** `test(mail): cover vutregbot SMTP switch`.

## Task 3: Dokumentace

**Files:**
- Modify: `deploy/MAIL.md`, hlavička `deploy/mail/install-host.sh`

- [ ] **Step 1:** V tabulce skriptů změnit `own|relay|status` v řádku `switch-vutregbot-smtp.sh` na `own\|relay\|status`.
- [ ] **Step 2:** V kroku 3 („Skript:“) přidat bod: nainstaluje `zagejmi-mail-check.timer` (každých 5 minut). V hlavičce `install-host.sh` přidat stejný krok jako nový bod 3 a přečíslovat kontrolu Hetzneru na 4.
- [ ] **Step 3:** Přidat do `MAIL.md` sekci „Hlídání a záložní relay“ s těmito fakty a ničím navíc: co timer kontroluje (kontejner, porty 25, 465, 587, a kam posílají zagejmi a vutregbot), že varování jde do `journalctl -t zagejmi-mail` a unit pak svítí v `systemctl --failed`, že failover přijde po 3 selháních (asi 15 min), že zpět se vrací ručně oběma příkazy, a kde leží uložené nastavení Brevo (`.env.smtp-relay`, `/etc/vutregbot/smtp-relay.env`). Přidat řádek, že před prvním `switch-vutregbot-smtp.sh own` musí běžet `setup-mail.sh` s `vutregbot.zagejmi.cz` v `MAIL_EXTRA_DOMAINS`.
- [ ] **Step 4:** Ověřit, že se tabulka vykreslí: `grep -c '^|' deploy/MAIL.md` a ručně projít řádky tabulky skriptů, každý má stejný počet sloupců.
- [ ] **Step 5: Commit** `docs(mail): document failover check and vutregbot switch`.

## Task 4: Zkouška na lokální kopii

**Files:** žádné změny, jen ověření. Postup je v `MAIL.md` v části „Lokální zkouška“.

- [ ] **Step 1:** Zkopírovat repo do dočasné `/opt/zagejmi`-like složky s `COMPOSE_PROJECT_NAME` a `compose.override.yaml` s volnými porty, pustit `setup-mail.sh` a ověřit, že `check-mail.sh` skončí s kódem 0.
- [ ] **Step 2:** `docker compose stop mail`, třikrát spustit `check-mail.sh` s `FAIL_LIMIT=3`. Očekává se, že `.env` má po třetím běhu `SMTP_HOST` z `.env.smtp-relay` a že `check-mail.sh` hlásí exit 1.
- [ ] **Step 3:** `bash mail/switch-smtp.sh own`, `docker compose start mail`, `check-mail.sh` znovu. Očekává se exit 0.
- [ ] **Step 4:** Ověřit `systemd-analyze verify` pro dvě nové unity (`zagejmi-mail-check.service` a `.timer`) po vygenerování `install-host.sh` do dočasné složky, nebo to označit jako neověřené, pokud skript bez roota nejde pustit.

## Task 5: Nasazení

**Files:** žádné.

- [ ] **Step 1:** Spustit celé `bash deploy/mail/tests/run.sh` a `dotnet test` (CI to udělá stejně), potom push a PR do `master`.
- [ ] **Step 2:** Po merge a deployi na server: `ssh root@188.245.17.169 'cd /opt/zagejmi && bash mail/install-host.sh'`. Ověřit `systemctl list-timers zagejmi-mail-check.timer` a `journalctl -t zagejmi-mail --since -10min`.
- [ ] **Step 3:** Mail je v produkci zatím vypnutý (kroky 1 až 6 v `MAIL.md` nejsou dokončené). Dokud `COMPOSE_PROFILES=mail` v `.env` není, `systemctl start zagejmi-mail-check.service` musí skončit s kódem 0 bez varování.

## Self-review

- Pokrytí: tři rozpracované soubory, dva nové skripty a `MAIL.md` mají každý úkol. Extra domény z commitu `25808a7` se tu nemění.
- Konzistence názvů: `STATE_FILE`, `FAIL_LIMIT`, `VUTREGBOT_ENV`, `VUTREGBOT_RELAY_FILE`, `ZAGEJMI_DIR` odpovídají skriptům. Stub `systemctl` v Tasku 1 musí logovat, protože ho Task 2 čte.
- Mimo rozsah: přenos souborů mezi zařízeními (to řeší projekt spojka) a in-game overlay (později).
