## LuaTools Amethyst v1.11.3

### 🇧🇷 Português
Release de manutenção com o que entrou depois da `v1.11.2`: o update do motor preserva a sua configuração, um `.lua` preso é tentado de novo e o log mascara mais do que o motor escreve. Nenhum recurso novo e `settings.json` inalterado.

**Se o seu `amethysttool.toml` ainda tem `url = "opensteamtool"`**
- É um valor de antes da `v1.3.0` do motor, e agora ele é mantido quando você atualiza o motor. O próprio template do motor avisa que esse servidor deixou de entregar manifestos de jogos que a conta não possui. Se você quer esse comportamento, troque manualmente para `wudrm` ou `steamrun` na seção `[manifest]` do `amethysttool.toml`.

**O que mudou**
- **Atualização do motor:** estas chaves do `amethysttool.toml` passam para o arquivo novo quando você as mudou: `[compatibility] denuvo_aliases`, `[shadow] record` e `auto_migrate`, `[log] level`, `[manifest] url`, `failover` e `url_template`, `[remote] url_template` e `[lua] paths`. Os valores de URL não vão para o log. `[donate]`, `[stats]`, `timeouts`, `[cache]` e `[http]` continuam não sendo transportados: valem os do pacote novo.
- **Sem tabela duplicada no TOML:** nomes de seção e de chave entre aspas (`["seção"]` ou `['seção']`) são reconhecidos, comentários como `# [seção]` seguem ignorados, um valor em várias linhas é trocado inteiro e `[[seção]]` é recusado. Isso evita que o app grave um arquivo que o `toml++` do motor rejeita com `parse_error`.
- **`.lua` preso:** ao trocar de build ou salvar no editor, o app tenta de novo após 20, 50, 100 e 200 ms (até 370 ms) em erro de compartilhamento, bloqueio ou `ERROR_ACCESS_DENIED` (5), sem escrever por cima do arquivo (`inPlaceFallback: false`). Se continuar preso, a operação falha, o motivo vai para o log e o arquivo antigo fica intacto. A instalação de um lua (`LuaInstaller`) continua com o fallback de escrita no próprio arquivo.
- **Logs:** agora também são mascarados dumps hexadecimais com offset (o formato que o motor usa para chaves), tokens decimais, sequências de bytes `\xAA`, CD keys (`4×4` e `5×5×5`), a chave da linha `LegacyKey` e URIs `amethysttool://`. Seguem legíveis nomes `<depot>_<gid>.manifest`, SHA-256, GUID, AppID/DepotId, timestamps, contagens, URLs sem query sensível e sequências de bytes sem offset, como assinaturas de padrões.
- Nenhuma requisição de rede nova.

**Segurança do fork (inalterada)**
- Sem telemetria, sem pacote NuGet novo, sem URL ou chamada de rede nova; `AppConfig.GithubReleasesRepos` continua vazio.
- O motor continua o `AmethystTool v1.8.4`, fixado por SHA-256, e só instala quando o arquivo confere.
- O app continua `asInvoker` (sem pedir elevação).

**Ressalva**
- Não foram exercitados ao vivo, com a Steam aberta: a nova tentativa em um `.lua` preso por uma versão anterior do motor, os logs Debug do `spdlog` em uma execução real e a atualização real do motor preservando um `amethysttool.toml` personalizado. Esses três casos têm testes automatizados.
- O endurecimento do próprio motor (PR #16) ainda não foi lançado.
- O instalador não é assinado, então o Windows SmartScreen pode avisar.

### 🇺🇸 English
Maintenance release with what landed after `v1.11.2`: updating the engine keeps your configuration, a held `.lua` is retried and the log masks more of what the engine writes. No new feature and `settings.json` is untouched.

**If your `amethysttool.toml` still has `url = "opensteamtool"`**
- That value dates from before engine `v1.3.0`, and it is now kept when you update the engine. The engine's own template warns that this server stopped serving manifests for games the account does not own. If you want that behaviour, change it by hand to `wudrm` or `steamrun` in the `[manifest]` section of `amethysttool.toml`.

**What changed**
- **Engine update:** these `amethysttool.toml` keys are copied into the new file when you changed them: `[compatibility] denuvo_aliases`, `[shadow] record` and `auto_migrate`, `[log] level`, `[manifest] url`, `failover` and `url_template`, `[remote] url_template` and `[lua] paths`. URL values are not written to the log. `[donate]`, `[stats]`, `timeouts`, `[cache]` and `[http]` are still not carried over: the new release's values apply.
- **No duplicated TOML table:** quoted section and key names (`["section"]` or `['section']`) are recognised, comments such as `# [section]` stay ignored, a value spread over several lines is replaced whole and `[[section]]` is refused. This keeps the app from writing a file that the engine's `toml++` rejects with `parse_error`.
- **Held `.lua`:** when you switch a build or save in the editor, the app retries after 20, 50, 100 and 200 ms (up to 370 ms) on a sharing, lock or `ERROR_ACCESS_DENIED` (5) error, never writing over the file (`inPlaceFallback: false`). If it is still held, the operation fails, the reason is logged and the old file stays intact. Installing a lua (`LuaInstaller`) keeps its in-place write fallback.
- **Logs:** also masked now are hex dumps with offsets (the form the engine uses for keys), decimal tokens, `\xAA` byte runs, CD keys (`4×4` and `5×5×5`), the key on the `LegacyKey` line and `amethysttool://` URIs. `<depot>_<gid>.manifest` names, SHA-256, GUIDs, AppID/DepotId, timestamps, counts, URLs without a sensitive query and byte runs without an offset, such as pattern signatures, stay readable.
- No new network request.

**Fork security (unchanged)**
- No telemetry, no new NuGet package, no new URL or network call; `AppConfig.GithubReleasesRepos` stays empty.
- The engine stays `AmethystTool v1.8.4`, pinned by SHA-256, and installs only when the archive matches.
- The app stays `asInvoker` (no elevation prompt).

**Caveats**
- Not exercised live, with Steam running: the retry on a `.lua` held by an earlier engine version, the engine's `spdlog` Debug log lines from a real run, and a real engine update keeping a customised `amethysttool.toml`. All three have automated tests.
- The engine's own hardening (PR #16) is not released yet.
- The installer is unsigned, so Windows SmartScreen may warn.
