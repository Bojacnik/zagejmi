# Nasazení na Hetzner

Produkce běží na jednom Hetzner Cloud serveru v Dockeru. Nasazuje se **pushem do větve `production`**:

```
push do production ─▶ testy ─▶ Docker image (ghcr.io/bojacnik/zagejmi:<sha>) ─▶ SSH na server ─▶ docker compose up ─▶ čeká na /healthz
```

Workflow: [`.github/workflows/deploy.yml`](../.github/workflows/deploy.yml). Když testy neprojdou, nic se nenasadí.

Server: Hetzner CAX (ARM64, Debian 13), `188.245.17.169`. Image se proto staví na ARM runneru GitHubu.

HTTPS dělá **Caddy nainstalovaný přímo na serveru** (systemd, `/etc/caddy/Caddyfile`), který obsluhuje i další weby
(např. `vutregbot.zagejmi.cz`). Pro Zagejmi v něm stačí:

```
zagejmi.cz, www.zagejmi.cz {
	reverse_proxy 127.0.0.1:3000
}
```

Přesměrování http → https tedy dělá Caddy; aplikace sama přesměrovává jen při vývoji s HTTPS adresou (profil `https`).
V produkci a při vývoji jen na HTTP by neměla kam přesměrovat a jen by do logu psala varování „Failed to determine the
https port for redirect“ (v produkci kvůli lokálním požadavkům bez Caddy, třeba health checku na `127.0.0.1:3000`).

V Dockeru (`/opt/zagejmi`) běží:

| Služba     | K čemu                                                    | Zvenku                                 |
|------------|-----------------------------------------------------------|----------------------------------------|
| `api`      | aplikace Zagejmi; migrace databáze pouští sama při startu | jen přes Caddy (`127.0.0.1:3000`)      |
| `postgres` | databáze                                                  | ne                                     |
| `minio`    | obrázky                                                   | ne                                     |
| `mail`     | vlastní mail server (Stalwart), **vypnutý**, dokud `.env` nemá `COMPOSE_PROFILES=mail`, viz [MAIL.md](MAIL.md) | porty 25, 465, 587, 993; web přes Caddy (`127.0.0.1:8090`) |

## Vydání nové verze

```bash
# z masteru do produkce (nebo PR master → production na GitHubu)
git push origin master:production
```

Průběh je v **Actions → Deploy**. Hotovo je, když krok „Wait until healthy“ projde.

- **Vrácení zpět:** Actions → Deploy → *Run workflow* a do `image_tag` dát celé SHA starší verze. Testy ani build se
  nepouští, nasadí se rovnou hotový image. Druhá možnost je `git revert` na větvi `production`.
- **Znovu nasadit to samé:** *Run workflow* s prázdným `image_tag`.

## První nastavení (jednou)

### 1. DNS

U registrátora domény nastavte záznamy na IP serveru:

```
zagejmi.cz.      A     <IP serveru>
www.zagejmi.cz.  A     <IP serveru>
```

(Volitelně i `AAAA` na IPv6 adresu serveru.) Caddy si certifikát vyžádá sám, DNS ale musí platit dřív.

### 2. Klíč pro GitHub Actions

Na svém počítači vytvořte samostatný klíč jen pro nasazování (bez hesla):

```bash
ssh-keygen -t ed25519 -N "" -C "github-deploy-zagejmi" -f ~/.ssh/zagejmi_deploy
```

### 3. Příprava serveru

Skript nainstaluje Docker, vytvoří uživatele `deploy` (přihlášení jen klíčem z kroku 2), složku `/opt/zagejmi`,
firewall (jen SSH, HTTP, HTTPS) a automatické bezpečnostní aktualizace. Caddy nechá být. Spustit jako root, jde to
i opakovaně:

```bash
ssh root@<IP serveru> "bash -s -- '$(cat ~/.ssh/zagejmi_deploy.pub)'" < deploy/setup-server.sh
```

### 4. Tajné hodnoty na serveru

```bash
scp deploy/.env.example root@<IP serveru>:/opt/zagejmi/.env
ssh root@<IP serveru>
  cd /opt/zagejmi && chown deploy:deploy .env && chmod 600 .env
  for v in POSTGRES_PASSWORD MINIO_ROOT_PASSWORD JWT_KEY PASSWORD_PEPPER; do
    sed -i "s/^$v=$/$v=$(openssl rand -hex 32)/" .env
  done
  nano .env   # zkontrolovat DOMAIN, doplnit SMTP a ADMIN_EMAIL
```

Vlastní mail server místo SMTP relay: [MAIL.md](MAIL.md).

`ADMIN_EMAIL` je e-mail (ověřeného) účtu, který na `/admin/orders` rozhoduje nahlášené objednávky: vrátí Goiny
zákazníkovi, nebo vyplatí hráče. Bez něj zůstanou nahlášené objednávky zmrazené. Další nastavení (poplatek, lhůty
objednávek, práh pro zobrazení hodnocení) mají rozumné výchozí hodnoty, viz „Nastavení aplikace“ v hlavním
[README](../README.md); pro změnu je potřeba přidat proměnnou do `environment` služby `api` v `compose.yaml`.

Po změně `.env` stačí `docker compose up -d` (s `IMAGE_TAG=$(cat .deployed-tag)`), viz „Na serveru“ níže.

> **`PASSWORD_PEPPER` po první registraci už nikdy neměňte**: je součástí každého hashe hesla a po změně by se nikdo
> nepřihlásil (rotace pepperu není podporovaná). Odvozuje se z něj i otisk schránek, které už dostaly bonus za
> registraci, a otisk zakázaných schránek, takže po změně by šel bonus vybrat znovu a zakázaní uživatelé by se mohli
> znovu registrovat. Bez něj, nebo se zástupnou hodnotou z `appsettings.json`, API
> v produkci vůbec nenaběhne. `.env` si zálohujte mimo server (třeba ve správci hesel).

### 5. GitHub

**Settings → Environments → New environment** `production`. Volitelně:

- *Deployment branches*: jen `production`;
- *Required reviewers*: pokud má každé nasazení někdo schválit.

Do prostředí `production` přidejte tyto **secrets**:

| Secret               | Hodnota                                                      |
|----------------------|--------------------------------------------------------------|
| `DEPLOY_HOST`        | IP serveru                                                   |
| `DEPLOY_USER`        | `deploy`                                                     |
| `DEPLOY_SSH_KEY`     | obsah `~/.ssh/zagejmi_deploy` (soukromý klíč, celý soubor)   |
| `DEPLOY_KNOWN_HOSTS` | výstup `ssh-keyscan <IP serveru>`                            |

Doporučeno je i **Settings → Branches → pravidlo pro `production`**: zakázat force-push a mazání větve.

### 6. První nasazení

```bash
git push origin master:production
```

Po prvním úspěšném nasazení bude image na **github.com/Bojacnik?tab=packages**. Server se přihlašuje při každém
nasazení dočasným tokenem, takže image může zůstat soukromý.

### 7. Zálohy

Po prvním nasazení (které na server nakopíruje `backup/`) zapněte denní zálohy databáze:
`cd /opt/zagejmi && bash backup/install-host.sh` jako root, viz [Zálohy](#zálohy).

## Na serveru

```bash
ssh deploy@<IP serveru>
cd /opt/zagejmi
export IMAGE_TAG=$(cat .deployed-tag)   # verze, která právě běží

docker compose ps                       # stav služeb
docker compose logs -f api              # logy aplikace
docker compose restart api
docker compose exec postgres psql -U zagejmi zagejmi
```

Zálohy databáze: viz [Zálohy](#zálohy) níže.

## Zálohy

Databáze se zálohuje **automaticky každý den kolem 03:30** (systemd timer `zagejmi-backup-db.timer`, skript
[`backup/backup-db.sh`](backup/backup-db.sh) nainstalovaný jako `/usr/local/sbin/zagejmi-backup-db`):

- `pg_dump -Fc` ze služby `postgres` do `/var/backups/zagejmi/daily/zagejmi-RRRR-MM-DD.dump`; před uložením se dump
  zkontroluje (`pg_restore --list`), takže rozbitý dump nikdy nepřepíše dobrý;
- první dump každého týdne se drží i jako `weekly/zagejmi-RRRR-Wtt.dump`;
- drží se **14 denních a 8 týdenních** dumpů (`KEEP_DAILY`, `KEEP_WEEKLY`), starší se mažou;
- adresář je jen pro roota (700), soubory 600;
- volitelně **kopie mimo server** přes [restic](https://restic.net) (šifrovaná), např. na Hetzner Storage Box; bere i
  `/opt/zagejmi/.env` (bez `PASSWORD_PEPPER` se po obnově nikdo nepřihlásí).

Selhání je vidět: služba `zagejmi-backup-db.service` skončí jako *failed* a do logu jde varování s tagem
`zagejmi-backup`.

```bash
systemctl list-timers zagejmi-backup-db.timer   # kdy poběží příště
systemctl status zagejmi-backup-db.service      # jak dopadla poslední záloha
journalctl -t zagejmi-backup -u zagejmi-backup-db -n 50
sudo systemctl start zagejmi-backup-db.service  # záloha hned teď
sudo ls -l /var/backups/zagejmi/daily /var/backups/zagejmi/weekly
```

### Instalace (jednou, jako root)

Skripty na server kopíruje každé nasazení do `/opt/zagejmi/backup`. Instalace (a znovu po každé změně v `backup/`):

```bash
ssh root@<IP serveru>
cd /opt/zagejmi && bash backup/install-host.sh
```

Nainstaluje `restic`, skripty do `/usr/local/sbin` (timer tak nikdy nespouští soubory z `/opt/zagejmi`, kam smí psát
uživatel `deploy`), vytvoří `/etc/zagejmi/backup.env` z [`backup/backup.env.example`](backup/backup.env.example),
zapne timer a hned udělá první zálohu.

### Kopie mimo server (Hetzner Storage Box)

Místní zálohy nepřežijí ztrátu serveru, proto je dobré je kopírovat jinam. Bez nastavení se kopie jen přeskočí
(v logu „off-server copy skipped“).

1. V Hetzner Console objednejte **Storage Box** (BX11 stačí), zapněte *SSH support* a vytvořte podúčet nebo použijte
   hlavní účet `uXXXXXX`.
2. Na serveru jako root vytvořte klíč a nahrajte ho do Storage Boxu:

   ```bash
   ssh-keygen -t ed25519 -N '' -f /root/.ssh/zagejmi_backup
   cat /root/.ssh/zagejmi_backup.pub | ssh -p 23 uXXXXXX@uXXXXXX.your-storagebox.de install-ssh-key
   cat >> /root/.ssh/config <<'EOF'
   Host storagebox
       HostName uXXXXXX.your-storagebox.de
       User uXXXXXX
       Port 23
       IdentityFile /root/.ssh/zagejmi_backup
   EOF
   ```

3. Šifrovací klíč repozitáře a inicializace (klíč si **uložte i mimo server**, třeba do správce hesel; bez něj kopii
   nikdo nepřečte):

   ```bash
   openssl rand -hex 32 > /etc/zagejmi/restic-password && chmod 600 /etc/zagejmi/restic-password
   RESTIC_PASSWORD_FILE=/etc/zagejmi/restic-password restic -r sftp:storagebox:zagejmi-restic init
   ```

4. V `/etc/zagejmi/backup.env` nastavte `RESTIC_REPOSITORY=sftp:storagebox:zagejmi-restic` a vyzkoušejte
   `systemctl start zagejmi-backup-db.service`. Restic drží mimo server 14 denních, 8 týdenních a 12 měsíčních snapshotů.

Přístupové údaje do repozitáře nikdy nepatří do gitu; `backup.env.example` má jen prázdná místa.

### Obnova

```bash
sudo zagejmi-restore-db /var/backups/zagejmi/daily/zagejmi-2026-12-15.dump         # jen zkontroluje dump
sudo zagejmi-restore-db /var/backups/zagejmi/daily/zagejmi-2026-12-15.dump --yes   # obnoví
```

Obnova ([`backup/restore-db.sh`](backup/restore-db.sh)) nejdřív nahraje dump do vedlejší databáze `zagejmi_restore`;
aplikace mezitím běží dál. Teprve když se to povede, zastaví `api`, přejmenuje současnou databázi na
`zagejmi_pre_restore_<čas>`, `zagejmi_restore` na `zagejmi` a `api` znovu spustí. Když cokoli selže, databáze zůstane,
jak byla. Starou databázi po kontrole smažte (příkaz vypíše skript), dokud tam je, zabírá místo.

Když si uživatel smaže účet, jeho údaje zůstanou ve starších dumpech až 8 týdnů. Obnova z takového dumpu účet vrátí,
proto ho po ní smažte znovu. Stejně tak zopakujte zákazy účtů (`/admin/users`), které přibyly až po vytvoření dumpu.

Z kopie mimo server (třeba na novém serveru, kde už běží `docker compose up -d` s původním `.env`):

```bash
export RESTIC_REPOSITORY=sftp:storagebox:zagejmi-restic RESTIC_PASSWORD_FILE=/etc/zagejmi/restic-password
restic snapshots
restic restore latest --target /root/restore     # dumpy + .env pod /root/restore/var/backups/zagejmi a /root/restore/opt/zagejmi
sudo zagejmi-restore-db /root/restore/var/backups/zagejmi/daily/zagejmi-RRRR-MM-DD.dump --yes
```

**Test obnovy** proti dočasnému kontejneru Postgresu (stejný image jako v produkci; produkce se nedotkne), na počítači
s Dockerem:

```bash
bash deploy/backup/tests/run.sh            # testy skriptů se stuby (bez Dockeru)
bash deploy/backup/tests/restore-real.sh   # skutečná záloha → poškození dat → obnova → kontrola, i přes restic
```

### Co se nezálohuje

- **Obrázky v MinIO** (`zagejmi_minio_data`) a **pošta** (`zagejmi_mail_data`, `zagejmi_mail_config`): Stalwart drží
  poštu i většinu nastavení (včetně DKIM klíčů) v RocksDB, kterou nejde spolehlivě zkopírovat za běhu, a obrázků může
  být hodně. Pro ně (a pro celý server) zapněte **Backups** v Hetzner Cloud Console (denní snapshoty disku, +20 % ceny
  serveru). Ruční záloha svazku s vypnutou službou, např. pošty:

  ```bash
  docker compose stop mail
  docker run --rm -v zagejmi_mail_data:/v:ro -v "$PWD":/out alpine tar czf /out/mail-data-$(date +%F).tar.gz -C /v .
  docker compose start mail
  ```

- `/etc/caddy/Caddyfile` a nastavení serveru: obnoví je `setup-server.sh` a tento návod.
