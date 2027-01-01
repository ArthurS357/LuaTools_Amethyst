## LuaTools Amethyst v1.11.5

### 🇧🇷 Português
Release de manutenção: motor `AmethystTool v1.8.7`, três opções para o botão **X** da janela, BetterSteamTools Nightly aposentado e correções de compatibilidade com a Steam e de integridade de arquivos.

**Atualize o motor pela página Extensões**
- Atualizar o app **não substitui** o `AmethystTool` já instalado. Se você usa o motor, abra **Extensões** e atualize-o para a `v1.8.7`.

**Compatibilidade com a Steam**
- **BetterSteamTools Nightly aposentado:** a `dwmapi.dll` dele encaminha para si mesma, e a Steam `11.34.72.15` em diante para com *"Failed to load steamui.dll"*. Quem tem ele instalado continua vendo o cartão para **desinstalar**.
- **Steam e DLLs do System32:** se o LuaTools foi aberto com a preferência por DLLs do System32 (um instalador aberto pelo navegador pode passar isso adiante), a Steam herdava a preferência e ignorava as DLLs ao lado do `steam.exe`, e os jogos adicionados sumiam da biblioteca. Agora, nesse caso, os reinícios da Steam e os links `steam://` com a Steam fechada passam pelo shell da área de trabalho.
- **Remover DRM da Steam:** quando nenhum executável que a Steam abre tinha SteamStub, o restante da pasta do jogo também é verificado (o jogo real pode estar atrás de um launcher), sem seguir junctions. Um executável que não pode ser processado (preso ou que estoura o tempo) interrompe a operação.

**Nova escolha para o botão X**
- Em **Configurações → Inicialização → Ao fechar a janela**: **Minimizar para a bandeja do sistema** (padrão), **Fechar somente o LuaTools** ou **Fechar o LuaTools e a Steam**.
- Quem já tinha escolhido mantém o mesmo comportamento.
- Na terceira opção o app **pede** que a Steam saia e nunca a encerra à força. Só o seu clique no X faz isso: troca de idioma, guarda de inicialização e logoff do Windows não mexem na Steam.

**Robustez, acessibilidade, datas e textos**
- Registros de instalação do plugin e do `AmethystTool` e capas em cache são gravados por arquivo temporário: uma gravação que falha mantém o anterior.
- Na troca do loader, cada DLL `_real` é copiada antes do proxy, e uma Steam que estava aberta volta a abrir mesmo se uma cópia falhar.
- Remover um jogo pela página da loja agora guarda antes os `.lua` de build soltos, para que eles não tragam o jogo de volta.
- Leitores de tela passam a ler o rótulo do seletor de build e os nomes traduzidos nas listas de filtro, ordenação e tamanho de página.
- Uma data do catálogo sem fuso não vira mais o dia anterior (fusos `UTC+`) nem um ano budista (interface em tailandês), e os logs de falha e de desinstalação usam um formato de data único.
- A dica de **Nível de log do motor** agora avisa que ele só tem efeito em builds **Debug** do motor: o build Release que o app instala não grava arquivos de log.
- A descrição do AmethystTool, que estava em inglês em 28 idiomas, foi traduzida.

**Motor fixado: `AmethystTool v1.8.6` → `v1.8.7`**
- **`seteticketurl` só funciona dentro de `manifest.lua`.** Em outro `.lua` a chamada falha e, se o arquivo declara `local` no nível principal, as linhas seguintes podem deixar de rodar. A verificação de compatibilidade do sandbox, no app, agora aponta esses arquivos.
- **Limites no Lua:** `table.sort` recusa tabela com metatable, e `table.move`, `insert`, `remove` e `concat` têm limite de `2^20` elementos.
- A API de estatísticas começa **desligada** até o motor ler a configuração.
- Em builds Release, o aviso *Missing Signatures* mostra quando um hook crítico não foi encontrado.

**Segurança do fork (inalterada)**
- Sem telemetria, sem pacote NuGet novo, sem URL ou chamada de rede nova; `AppConfig.GithubReleasesRepos` continua vazio.
- O motor é o `AmethystTool v1.8.7`, fixado por SHA-256, e só instala quando o arquivo confere.
- O app continua `asInvoker` (sem pedir elevação).
- O `settings.json` ganha um campo opcional para a opção do botão X e segue compatível.

**Ressalvas**
- A `v1.8.7` foi confirmada funcionando ao vivo na Steam. Não foram exercitados ao vivo nesta release do app:
  - (a) o clique no X com a Steam aberta nas três opções, incluindo com um jogo aberto, com o app iniciado em `--tray-locked` ou com a Steam demorando mais de 3 s para sair;
  - (b) a atualização do motor de `v1.8.6` para `v1.8.7` pela página **Extensões**;
  - (c) o botão *Limpar Cache de Conteúdo (AppInfo)* contra a pasta real;
  - (d) o Steamless em um jogo real com launcher;
  - (e) o desvio dos links `steam://` a partir de um instalador aberto pelo navegador;
  - (f) o Narrador nas 11 listas e no seletor de build;
  - (g) as traduções dos 29 arquivos de idioma, sem revisão nativa.
- O instalador não é assinado, então o Windows SmartScreen pode avisar.

### 🇺🇸 English
Maintenance release: `AmethystTool v1.8.7` engine, three choices for the window's **X** button, the BetterSteamTools Nightly retired, and Steam compatibility and file integrity fixes.

**Update the engine on the Extensions page**
- Updating the app **does not replace** an installed `AmethystTool`. If you use the engine, open **Extensions** and update it to `v1.8.7`.

**Steam compatibility**
- **BetterSteamTools Nightly retired:** its `dwmapi.dll` forwards to itself, and Steam `11.34.72.15` and later stop with *"Failed to load steamui.dll"*. An existing install keeps its card so you can **uninstall** it.
- **Steam and System32 DLLs:** if LuaTools was started preferring System32 DLLs (a setup opened by a browser can pass that on), Steam inherited the preference and ignored the DLLs next to `steam.exe`, so added games were missing from the library. In that case restarts and `steam://` links sent while Steam is closed now go through the desktop shell.
- **Remove Steam DRM:** when no executable Steam launches had SteamStub, the rest of the game folder is checked too (the real game can sit behind a launcher), without following junctions. An executable that cannot be processed (locked or timed out) stops the run.

**A new choice for the X button**
- Under **Settings → Startup → When closing the window**: **Minimize to System Tray** (default), **Close LuaTools only** or **Close LuaTools and Steam**.
- If you had already chosen, the behaviour stays the same.
- With the third choice the app **asks** Steam to exit and never kills it. Only your click on the X does this: a language relaunch, the startup guard and Windows sign-out leave Steam alone.

**Robustness, accessibility, dates and wording**
- Plugin and `AmethystTool` install records and cached covers are written through a temporary file: a failed write keeps the old one.
- The loader swap copies each `_real` DLL before its proxy, and a Steam that was running comes back even when a copy fails.
- Removing a game from the store page now stores its loose build `.lua` files first, so they cannot bring it back.
- Screen readers read the build label in the build picker and translated names in the filter, sort and page size lists.
- A catalog date with no offset no longer turns into the day before (`UTC+` time zones) or a Buddhist year (Thai interface), and the crash and uninstall logs use one date format.
- The **Engine log level** hint now says it only has an effect on **Debug** builds of the engine: the Release build the app installs writes no log files.
- The AmethystTool description, still in English in 28 languages, is translated.

**Pinned engine: `AmethystTool v1.8.6` → `v1.8.7`**
- **`seteticketurl` works only inside `manifest.lua`.** In any other `.lua` the call fails and, if the file declares a top-level `local`, the lines after it may not run. The app's sandbox compatibility check now flags those files.
- **Lua limits:** `table.sort` refuses tables with a metatable, and `table.move`, `insert`, `remove` and `concat` are capped at `2^20` elements.
- The statistics API starts **off** until the engine has read its configuration.
- On Release builds, the *Missing Signatures* notice shows when a critical hook was not found.

**Fork security (unchanged)**
- No telemetry, no new NuGet package, no new URL or network call; `AppConfig.GithubReleasesRepos` stays empty.
- The engine is `AmethystTool v1.8.7`, pinned by SHA-256, and installs only when the archive matches.
- The app stays `asInvoker` (no elevation prompt).
- `settings.json` gains one optional field for the X button choice and stays compatible.

**Caveats**
- `v1.8.7` was confirmed working live in Steam. Not exercised live in this app release:
  - (a) clicking the X with Steam open under each of the three choices, including with a game running, with the app started `--tray-locked`, or with Steam taking more than 3 s to exit;
  - (b) the engine update from `v1.8.6` to `v1.8.7` on the **Extensions** page;
  - (c) the *Clear content cache (AppInfo)* button against a real folder;
  - (d) Steamless on a real game with a launcher;
  - (e) the `steam://` detour from a setup opened by a browser;
  - (f) Narrator on the 11 lists and the build picker;
  - (g) the translations in the 29 language files, with no native review.
- The installer is unsigned, so Windows SmartScreen may warn.
