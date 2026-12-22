## LuaTools Amethyst v1.11.2

### 🇧🇷 Português
Release de manutenção com tudo o que entrou depois da `v1.11.1`: integridade de arquivos, log, ponte com a loja, estabilidade e acessibilidade. Nenhum recurso novo e `settings.json` inalterado.

**Se você reaplicou uma correção Denuvo na 1.11.1 ou antes**
- Use **Verificar integridade dos arquivos do jogo** na Steam para recuperar os arquivos originais. O registro anterior já descartou essas entradas, então o *Reverter* não consegue restaurá-las. A verificação da Steam não apaga arquivos extras que a correção tenha adicionado.

**O que mudou**
- **Correções Denuvo:** reaplicar agora mantém o registro e os backups da aplicação anterior, e o *Reverter* continua restaurando os originais.
- **Arquivo em uso (mudança de comportamento):** `DenuvoFixService`, `LuaVault` (lua ativo), `UnlockerService` (`opensteamtool.toml`) e `PluginInstallerService` (`config.json` do Millennium) gravam por arquivo temporário, sem escrever por cima do destino (`inPlaceFallback: false`). Se outro programa estiver com o arquivo aberto, a operação falha, o arquivo fica intacto e o motivo vai para o log. Antes, a escrita direta podia passar.
- **Steamless:** o exe desempacotado entra com uma única renomeação, então um arquivo preso não deixa mais o jogo sem o exe.
- **Leitor de tela:** as linhas de Gerenciar, Depots, Correções, Downloads, backup de saves, opções de inicialização, todas as opções alteradas e depots de DLC anunciam o próprio texto, não um nome interno.
- **Ponte com a loja:** um prazo único de 10 s para conectar, enviar e receber; acentos deixam de ser corrompidos em respostas longas.
- **Estabilidade:** uma página que falha ao carregar registra o erro em vez de fechar o app.
- **Logs:** nomes de manifest de depot voltam a aparecer; chaves e tokens continuam mascarados.
- **Instalador:** o ícone do app e o nome *LuaTools Amethyst* voltam ao `Setup.exe` e ao `Update.exe`; a 1.11.1 saiu sem eles.
- Nenhuma requisição de rede nova.

**Segurança do fork (inalterada)**
- Sem telemetria, sem pacote NuGet novo, sem URL ou chamada de rede nova; `AppConfig.GithubReleasesRepos` continua vazio.
- O motor continua o `AmethystTool v1.8.4`, fixado por SHA-256, e só instala quando o arquivo confere.
- O app continua `asInvoker` (sem pedir elevação).

**Ressalva**
- Não foram exercitados ao vivo: correção em um jogo Denuvo real, o Steamless real e o botão *Tentar novamente* depois de uma falha parcial. A reaplicação e a troca do exe têm testes automatizados.
- Vindo da 1.11.0 ou anterior: atualize também o motor para a v1.8.4 na página **Extensões**; atualizar o app não troca o `AmethystTool` já instalado.
- O instalador não é assinado, então o Windows SmartScreen pode avisar.

### 🇺🇸 English
Maintenance release with everything since `v1.11.1`: file safety, logging, the store bridge, stability and accessibility. No new feature and `settings.json` is untouched.

**If you re-applied a Denuvo fix on 1.11.1 or earlier**
- Run **Verify integrity of game files** in Steam to get the original files back. The earlier record already dropped those entries, so *Revert* cannot restore them. Steam's check does not delete extra files the fix added.

**What changed**
- **Denuvo fixes:** applying a fix again now keeps the record and backups of the earlier apply, so *Revert* still restores the originals.
- **Files in use (behaviour change):** `DenuvoFixService`, `LuaVault` (live lua), `UnlockerService` (`opensteamtool.toml`) and `PluginInstallerService` (Millennium `config.json`) write through a temporary file, never over the destination (`inPlaceFallback: false`). If another program holds the file, the operation fails, the file stays intact and the reason is logged. Before, a direct write could get through.
- **Steamless:** the unpacked exe is swapped in with a single rename, so a held file no longer leaves a game without its exe.
- **Screen readers:** rows in Manage, Depots, Fixes, Downloads, save backups, launch options, launch overrides and DLC depots are announced by their own text, not an internal name.
- **Store bridge:** one 10 second limit covers connecting, sending and receiving; accented text is no longer garbled in long replies.
- **Stability:** a page that fails to load logs the error instead of closing the app.
- **Logs:** depot manifest file names show again; keys and tokens stay masked.
- **Installer:** the app icon and the *LuaTools Amethyst* name are back on `Setup.exe` and `Update.exe`; 1.11.1 shipped without them.
- No new network request.

**Fork security (unchanged)**
- No telemetry, no new NuGet package, no new URL or network call; `AppConfig.GithubReleasesRepos` stays empty.
- The engine stays `AmethystTool v1.8.4`, pinned by SHA-256, and installs only when the archive matches.
- The app stays `asInvoker` (no elevation prompt).

**Caveats**
- Not exercised live: a fix on a real Denuvo game, the real Steamless, and the *Retry* button after a partial failure. Re-applying and the exe swap have automated tests.
- Coming from 1.11.0 or earlier: also update the engine to v1.8.4 on the **Extensions** page; updating the app does not replace an installed `AmethystTool`.
- The installer is unsigned, so Windows SmartScreen may warn.
