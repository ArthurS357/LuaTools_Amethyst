## LuaTools Amethyst v1.11.4

### 🇧🇷 Português
Release de manutenção para a Steam `11.36.18.21`: motor atualizado, limpeza do cache AppInfo no layout novo da Steam e datas que não seguem mais o idioma da interface. Nenhum recurso novo e `settings.json` inalterado.

**Atualize o motor pela página Extensões**
- Atualizar o app **não substitui** o `AmethystTool` já instalado. Se você usa o motor, abra **Extensões** e atualize-o para a `v1.8.6`.

**Motor atualizado: `AmethystTool v1.8.4` → `v1.8.6`**
- **`v1.8.6`:** corrige jogos lua falhando com *"Invalid content configuration"* na Steam `11.36.18.21`. A assinatura de `OnAppInfoUpdated` deixou de casar nessa versão, o índice de posse não era reconstruído e os jogos adicionados ficavam sem posse. O **Bodycam (`AppID 2406770`)** voltou a funcionar na Steam `11.36.18.21` com a `AmethystTool.dll` Release da `v1.8.6` instalada manualmente; o download também foi validado com a DLL Debug.
- **`v1.8.5` (endurecimento, PR #16):** os logs Debug não registram mais chaves de depot, tokens, tickets, CD keys, links de resgate, códigos de request de manifest, linhas de comando dos jogos nem corpos HTTP (ficam tamanhos, contagens e status); o arquivo de padrões baixado é gravado por um temporário e renomeado; o `.lua` é fechado antes de o script rodar; a observação da configuração se recupera de estouro de buffer; a DLL ativa fica fixada na memória e não desfaz nada no detach; um `amethysttool.toml` que existe e não carrega no início deixa `shadow.auto_migrate`, `manifest.failover` e `remote.revalidate` desligados.

**Limpar Cache de Conteúdo (AppInfo) no layout novo da Steam**
- A Steam passou a guardar esse cache na pasta `appcache\appinfo\` (256 arquivos, de `appinfo_00.vdf` a `appinfo_ff.vdf`, magic `0x0756442A`). O botão agora move a pasta inteira para `appcache\luatools-backup\appinfo-<data>\`, e o `appinfo.vdf` antigo continua suportado.
- A poda guarda o backup mais novo de cada tipo (um arquivo e uma pasta) e ignora nomes sem carimbo de data.
- No formato novo, o editor de opções de inicialização avisa que o formato não é suportado, em vez de falhar em silêncio ou gravar. As opções já editadas seguem listadas, mas *Restaurar* informa formato não suportado.

**Datas e horas não seguem mais o idioma da interface**
- Nomes de backup e de diagnóstico, linhas do log e o filtro diário de downloads usam formato invariante.
- Com a interface em dinamarquês, finlandês ou indonésio, o log gravava a hora com `.` e a Central de Atividades não lia essas linhas. Agora grava com `:` e também lê as linhas antigas com ponto, sem reescrever o log.
- Com a interface em tailandês, o filtro diário de downloads consultava o ano `2569`.
- Pastas de backup já gravadas com `2569` ficam como estão: a limpeza de backups com mais de 30 dias não as remove sozinha.

**Segurança do fork (inalterada)**
- Sem telemetria, sem pacote NuGet novo, sem URL ou chamada de rede nova; `AppConfig.GithubReleasesRepos` continua vazio.
- O motor é o `AmethystTool v1.8.6`, fixado por SHA-256, e só instala quando o arquivo confere.
- O app continua `asInvoker` (sem pedir elevação).

**Ressalva**
- Não foram exercitados ao vivo nesta release do app: (a) o botão *Limpar Cache de Conteúdo (AppInfo)* contra uma pasta `appcache\appinfo\` real; (b) a atualização do motor de `v1.8.4` para `v1.8.6` pela página **Extensões** (a validação do Bodycam foi feita copiando a DLL manualmente); (c) os textos dos 30 arquivos de idioma, sem revisão nativa; e (d) a resposta do servidor ao filtro diário com a interface em tailandês.
- O instalador não é assinado, então o Windows SmartScreen pode avisar.

### 🇺🇸 English
Maintenance release for Steam `11.36.18.21`: updated engine, AppInfo cache cleanup on Steam's new layout and dates that no longer follow the interface language. No new feature and `settings.json` is untouched.

**Update the engine on the Extensions page**
- Updating the app **does not replace** an installed `AmethystTool`. If you use the engine, open **Extensions** and update it to `v1.8.6`.

**Engine update: `AmethystTool v1.8.4` → `v1.8.6`**
- **`v1.8.6`:** fixes lua games failing with *"Invalid content configuration"* on Steam `11.36.18.21`. The `OnAppInfoUpdated` signature stopped matching on that version, the ownership index was not rebuilt and the added games stayed unowned. **Bodycam (`AppID 2406770`)** works again on Steam `11.36.18.21` with the `v1.8.6` Release `AmethystTool.dll` installed by hand; the download was also validated with the Debug DLL.
- **`v1.8.5` (hardening, PR #16):** Debug logs no longer record depot keys, tokens, tickets, CD keys, redemption links, manifest request codes, game command lines or HTTP bodies (sizes, counts and status remain); the fetched pattern file is written through a temporary file and renamed; a `.lua` is closed before its script runs; the config watcher recovers from a buffer overflow; the active DLL is pinned in memory and does no teardown on detach; an `amethysttool.toml` that exists but cannot be loaded at startup leaves `shadow.auto_migrate`, `manifest.failover` and `remote.revalidate` off.

**Clear content cache (AppInfo) on Steam's new layout**
- Steam now keeps this cache in the `appcache\appinfo\` folder (256 files, `appinfo_00.vdf` to `appinfo_ff.vdf`, magic `0x0756442A`). The button now moves the whole folder to `appcache\luatools-backup\appinfo-<date>\`, and the older `appinfo.vdf` is still supported.
- Pruning keeps the newest backup of each kind (one file and one folder) and ignores names without a date stamp.
- On the new format the launch options editor says the format is not supported, instead of failing silently or writing. Options you had edited stay listed, but *Restore* reports the unsupported format.

**Dates and times no longer follow the interface language**
- Backup and diagnostic names, log lines and the daily download filter use an invariant format.
- With the interface in Danish, Finnish or Indonesian, the log wrote times with `.` and the Activity Center did not read those lines. It now writes `:` and also reads the older dotted lines, without rewriting the log.
- With the interface in Thai, the daily download filter asked for year `2569`.
- Backup folders already stamped `2569` are left as they are: the older-than-30-days cleanup does not remove them by itself.

**Fork security (unchanged)**
- No telemetry, no new NuGet package, no new URL or network call; `AppConfig.GithubReleasesRepos` stays empty.
- The engine is `AmethystTool v1.8.6`, pinned by SHA-256, and installs only when the archive matches.
- The app stays `asInvoker` (no elevation prompt).

**Caveats**
- Not exercised live in this app release: (a) the *Clear content cache (AppInfo)* button against a real `appcache\appinfo\` folder; (b) the engine update from `v1.8.4` to `v1.8.6` on the **Extensions** page (Bodycam was validated by copying the DLL by hand); (c) the wording in the 30 language files, with no native review; and (d) the server's answer to the daily filter with the interface in Thai.
- The installer is unsigned, so Windows SmartScreen may warn.
