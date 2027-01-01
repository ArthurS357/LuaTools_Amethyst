# Changelog

## 1.11.5 · 2027-01-01 (manutencao, release publica, `Latest`)

Release de manutencao: o motor fixado passa ao `AmethystTool v1.8.7`, o botao X da janela ganha tres opcoes, o BetterSteamTools Nightly e aposentado e entram correcoes de compatibilidade com a Steam e de integridade de arquivos. Nenhuma requisicao de rede nova, nenhum pacote NuGet novo. O `settings.json` ganha um campo opcional (`CloseSteamWithWindow`) e segue compativel.

### Motor (`AmethystTool v1.8.6` para `v1.8.7`)

- **`seteticketurl` so no `manifest.lua`:** fora dele a chamada deixa de existir. A verificacao de compatibilidade do sandbox (`LuaManifestValidator.ScreenForEngine`) sinaliza esses arquivos; a tela de instalacao nao muda.
- **Limites Lua:** `table.sort` recusa tabela com metatable; `table.move`, `insert`, `remove` e `concat` param em `2^20`.
- **Outras mudancas:** a API de estatisticas comeca desligada antes da leitura do config e o popup *Missing Signatures* mostra hooks criticos ausentes em builds Release.
- **Pin (`AppConfig`):** `AmethystTool-v1.8.7.zip`, SHA-256 `be169d4e...3b3d0ed3`. Atualizar o app nao troca o motor ja instalado: atualize pela pagina Extensoes.

### Botao X

- **Tres opcoes em Configuracoes:** minimizar para a bandeja (padrao), fechar somente o LuaTools ou fechar o LuaTools e a Steam. Quem ja tinha escolhido mantem o comportamento.
- So o X do usuario fecha a Steam, pedindo que ela saia (`allowKill: false`), nunca matando o processo. Troca de idioma, guard de inicializacao e logoff do Windows nao mexem nela.

### Compatibilidade com a Steam

- **BetterSteamTools Nightly aposentado:** o `dwmapi.dll` dele encaminha para si mesmo e a Steam `11.34.72.15` em diante falha com "Failed to load steamui.dll". Uma instalacao ativa mantem o cartao para desinstalar.
- **`PreferSystem32Images`:** se o LuaTools foi aberto com essa mitigacao, reinicios da Steam e links `steam://` com a Steam fechada passam pelo shell do desktop, para a Steam nao herdar a mitigacao e ignorar as DLLs ao lado do `steam.exe`.
- **Remover DRM:** se nada no `config.launch` tinha SteamStub, procura no resto da pasta do jogo sem seguir junctions, e para no primeiro exe que nao conseguir processar.

### Integridade, acessibilidade e datas

- Registros de instalacao (plugin e `AmethystTool`) e capas em cache passam por arquivo temporario; a troca do loader copia cada DLL `_real` antes do proxy e reabre a Steam mesmo quando uma copia falha.
- Remover um jogo pela pagina da loja guarda antes os luas de build soltos.
- Leitores de tela leem o rotulo do seletor de build e os nomes traduzidos nas listas de filtro, ordenacao e tamanho de pagina.
- Data de catalogo sem offset nao vira ano budista em `th` nem dia anterior em fusos `UTC+`; logs de crash e de desinstalacao gravam hora gregoriana com `:`.

### Textos

- A dica de *Nivel de log do motor* diz que so tem efeito em builds Debug do motor (o Release fixado nao grava log).
- `Amethyst_Description` traduzida nos 28 idiomas que ainda estavam em ingles.

### Testes

- A suite roda isolada do `%APPDATA%` real e sem rede; quatro testes intermitentes de UI e concorrencia estabilizados.

### Versao

- `<Version>` `1.11.4` para `1.11.5`; entrada `1.11.5` em `Changelog.cs` e `ChangelogTests`; `Latest` do `README.md` na `v1.11.5`.

## 1.11.4 · 2026-12-30 (manutencao, release publica)

Release de manutencao para a Steam `11.36.18.21`: o motor fixado passa ao `AmethystTool v1.8.6`, a limpeza do cache AppInfo entende o layout novo da Steam e as datas deixam de seguir o idioma da interface. Nenhum recurso novo, nenhuma requisicao de rede nova, nenhum pacote NuGet novo, `settings.json` inalterado.

### Motor (`AmethystTool v1.8.4` para `v1.8.6`)

- **`v1.8.6`, Steam `11.36.18.21`:** assinatura nova de `OnAppInfoUpdated`. A antiga nao casava nessa versao, o indice de posse nao era reconstruido e jogos lua falhavam com "Invalid content configuration". Confirmado ao vivo no Bodycam (`2406770`) com a `AmethystTool.dll` Release copiada a mao (download validado tambem com a DLL Debug).
- **`v1.8.5`, endurecimento (PR #16):** logs Debug sem chaves de depot, tokens, tickets, CD keys, links de resgate, codigos de request de manifesto, linhas de comando e corpos HTTP; TOML de padroes gravado por temporario; `.lua` fechado antes de o script rodar; watcher de config recupera estouro de buffer; DLL fixada na memoria, sem desmontagem no detach; `amethysttool.toml` que existe e nao carrega no inicio deixa `shadow.auto_migrate`, `manifest.failover` e `remote.revalidate` desligados.
- **Pin (`AppConfig`):** `AmethystTool-v1.8.6.zip`, SHA-256 `5D53C587...A9B6EA3C` (DLL dentro: `9958C9AB...9A58AFFC`). Atualizar o app nao troca o motor ja instalado: atualize pela pagina Extensoes.

### Cache AppInfo no layout novo (Steam 11.34+)

- **`LaunchOptionsService.ClearAppInfo`:** move a pasta `appcache\appinfo\` inteira (`appinfo_00.vdf` a `appinfo_ff.vdf`, magic `0x0756442A`) para `appcache\luatools-backup\appinfo-<data>\`; o `appinfo.vdf` antigo continua atendido. A poda guarda o mais novo de cada tipo (um `.vdf` e uma pasta) e ignora nomes sem carimbo.
- **Editor de opcoes de inicializacao:** no formato novo avisa que nao e suportado, em vez de falhar em silencio ou gravar. As opcoes ja editadas seguem listadas e *Restaurar* informa o formato nao suportado.

### Datas e horas invariantes (`CultureInfo.InvariantCulture`)

- Carimbos de backup e diagnostico (`LaunchOptionsService`, `AmethystToolPlan`, `PluginRemovalPlan`, `ActivityLog`), linhas do `AppLog` e o filtro diario de downloads (`LuaToolsApiClient`).
- Em `da`, `fi` e `id` a hora saia com `.` e a Central de Atividades nao lia a linha. O `ActivityLog` tambem le as linhas antigas com ponto, sem reescrever o log.
- Em `th` o filtro diario consultava o ano `2569`. Pastas de backup ja gravadas com `2569` ficam intactas: a limpeza de mais de 30 dias nao as remove.

### Versao

- `<Version>` `1.11.3` para `1.11.4`; entrada `1.11.4` em `Changelog.cs` e `ChangelogTests`; `Latest` do `README.md` na `v1.11.4`.

## 1.11.3 · 2026-12-22 (manutencao, release publica)

Release de manutencao com o que entrou depois da `v1.11.2`: o update do motor preserva a configuracao do usuario, o lua ativo preso e tentado de novo, e o log mascara mais do que o motor escreve. Nenhum recurso novo, nenhuma requisicao de rede nova, nenhum pacote NuGet novo, `settings.json` inalterado. O motor segue o `AmethystTool v1.8.4`.

### Config do motor (`amethysttool.toml`)

- **Chaves preservadas no update (`AmethystToolConfig.CarriedKeys`):** `[compatibility] denuvo_aliases`, `[shadow] record` e `auto_migrate`, `[log] level`, `[manifest] url`, `failover` e `url_template`, `[remote] url_template` e `[lua] paths`. So atravessa o valor fora do padrao e de tipo valido, e o valor nao vai para o log. Antes so `denuvo_aliases`, `record` e `auto_migrate` atravessavam. `[donate]`, `[stats]`, `timeouts`, `[cache]` e `[http]` seguem vindo do pacote novo.
- **`url = "opensteamtool"` (anterior a `v1.3.0` do motor):** passa a ser mantido. O template do motor avisa que esse servidor deixou de entregar manifestos de jogos que a conta nao possui; troque a mao para `wudrm` ou `steamrun`.
- **Sem tabela duplicada:** nomes entre aspas (`["secao"]`, `'chave'`) sao reconhecidos, um valor em varias linhas e trocado inteiro e `[[secao]]` e recusado. O `toml++` do motor rejeita o arquivo com tabela ou chave repetida.

### Lua ativo e log

- **`LuaVault.Apply` e `WriteLive`:** com o arquivo preso (`ERROR_ACCESS_DENIED` 5, sharing ou lock), tentam de novo apos 20, 50, 100 e 200 ms (ate 370 ms), sempre com `inPlaceFallback: false`. Se continuar preso, o arquivo antigo fica intacto e o erro vai para o log. O `LuaInstaller` continua com o fallback in-place.
- **`LogSanitizer`:** mascara dump hex do `spdlog` (com offset), token decimal, sequencias `\xAA`, CD keys (`4x4` e `5x5x5`), a chave da linha `LegacyKey` e URIs `amethysttool://` e `opensteamtool://`. Seguem legiveis nomes de manifest, SHA-256, GUID, AppID/DepotId, timestamps, contagens, URLs sem query sensivel e bytes sem offset (assinaturas do `PatternLoader`).

### Versao

- `<Version>` `1.11.2` para `1.11.3`; entrada `1.11.3` em `Changelog.cs` e `ChangelogTests`; `Latest` do `README.md` na `v1.11.3`.

## 1.11.2 · 2026-12-22 (manutencao, release publica)

Release de manutencao com tudo o que entrou depois da `v1.11.1`: integridade de arquivos, log, ponte com a loja, estabilidade e acessibilidade. Nenhum recurso novo, nenhuma requisicao de rede nova, nenhum pacote NuGet novo, `settings.json` inalterado.

### Integridade de arquivos

- **Reaplicar uma correcao Denuvo (`DenuvoFixService`):** a reaplicacao herda o registro anterior. Antes, uma entrada que falhava ou deixava de vir no pacote saia do registro, e o *Reverter* dizia ter concluido apagando a unica copia do original. O defeito existe desde pelo menos a `1.10.0`: quem reaplicou uma correcao deve usar *Verificar integridade dos arquivos do jogo* na Steam.
- **Sem escrita por cima (`inPlaceFallback: false`), mudanca de comportamento:** arquivos do jogo, registro e reversao em `DenuvoFixService`, lua ativo em `LuaVault`, `opensteamtool.toml` em `UnlockerService` e `config.json` do Millennium em `PluginInstallerService` passam por arquivo temporario. Um arquivo aberto por outro programa faz a operacao falhar com o arquivo intacto e uma linha no log.
- **`SteamlessService`:** o exe desempacotado entra com uma unica renomeacao, entao um arquivo preso nao deixa mais o jogo sem o exe; todo exe que falha vai para o log.
- **`opensteamtool.toml` com `paths` sem fechamento:** fica como esta, em vez de ter o array de outra chave editado.

### Log, ponte e estabilidade

- **Log (`LogSanitizer`):** nomes de manifest de depot (`<depot>_<gid>.manifest`) deixam de virar `[REDACTED]`. So esse nome de arquivo e excecao.
- **Ponte com a loja (`CefInjectorService`):** um prazo unico de 10 s para conectar, enviar e receber; respostas longas sao decodificadas por inteiro, sem corromper acentos.
- **Estabilidade:** `LuaVault.EnumerateLooseBuildLuas` trata a pasta `stplug-in` que some no meio da listagem como vazia, e as paginas que carregam em `async void` (Gerenciar, Depots, Correcoes, Modo, Plugin) registram a falha em vez de encerrar o app.

### Acessibilidade

- **Leitor de tela:** as linhas de Gerenciar, Depots, Correcoes, Downloads (fila e historico), backup de saves, opcoes de inicializacao, todas as opcoes alteradas e depots de DLC anunciam o proprio texto, nao o nome da classe.

### CI e empacotamento

- O workflow confere formatacao (`dotnet format --verify-no-changes`) e pacotes vulneraveis.
- `vpk pack` volta a receber `--packTitle "LuaTools Amethyst"`, `--packAuthors` e `--icon`: a `1.11.1` saiu sem o icone no `Setup.exe` e no `Update.exe` e com o titulo `LuaToolsAmethyst`.

### Versao

- `<Version>` `1.11.1` para `1.11.2`; entrada `1.11.2` em `Changelog.cs` e `ChangelogTests`; `Latest` do `README.md` na `v1.11.2`.

## 1.11.1 · 2026-12-17 (hotfix, release publica)

Hotfix de compatibilidade com a Steam `11.34.72.15`: so muda o pin do motor, de `AmethystTool v1.8.3` para `v1.8.4`. Nenhum recurso novo, nenhuma requisicao de rede nova, `settings.json` inalterado.

### Motor

- **Pin `AmethystTool v1.8.4`** (`AmethystTool-v1.8.4.zip`, SHA-256 `DBE24BE7122C85181076359E8D5C2C1B95B6BA13C23C8B4E8124E6BFAF4A3204`; `AmethystTool.dll` `CD41039FA929367EDFAE17D2FEBC0DB3BD681C712CDC01D79CFAADE78A2FAB5D`). So existe em `AppConfig.cs` (`AmethystToolPinnedTag`, `AmethystToolPinnedAssetName`, `AmethystToolPinnedSha256`); o digest do GitHub confere com o pin.
- **Causa do erro `Failed to load steamui.dll`:** o proxy `dwmapi.dll` da `v1.8.3` encaminhava os 103 exports para `DWMAPI.<nome>`, nome simples. `dwmapi` nao e KnownDLL, entao o Windows resolvia o nome para o proprio proxy na raiz da Steam e nenhum export resolvia (erro 193). A Steam `11.34.72.15` passou a importar `DwmSetWindowAttribute` no `steamui.dll`, e o carregamento falhava antes de qualquer `DllMain`. O motor `v1.8.4` encaminha para `C:\Windows\System32\dwmapi.<nome>`, com nomes e ordinais iguais. O codigo da `AmethystTool.dll` e o mesmo da `v1.8.3`.
- **Atualizar o motor** na pagina Extensoes: atualizar o app nao troca o `AmethystTool` ja instalado.

### Versao

- `<Version>` `1.11.0` para `1.11.1`; entrada `1.11.1` em `Changelog.cs` e `ChangelogTests`; `Latest` do `README.md` na `v1.11.1`.

## 1.11.0 · 2026-12-09 (release publica)

Release publica que sucede a `v1.10.5`: consolida as builds internas `1.10.6`, `1.10.7` e `1.10.8` (detalhadas abaixo), o motor `AmethystTool v1.8.3` e cinco recursos locais e offline: navegador do cofre, backup de saves em lote com snapshot opcional, Central de Atividades, comparador de Depots com ferramentas do motor e paleta de comandos `Ctrl+P`. Nenhuma request de rede nova, nenhuma URL nova, nenhum pacote NuGet novo, 90 chaves novas de idioma (30 `.resx` x 1.122 chaves, `PENDING_TRANSLATION = 0`).

### Modo de manutencao

A `v1.11.0` e a ultima atualizacao grande de recursos. Daqui em diante o projeto fica em manutencao e estabilizacao: so entram correcoes de bug, de seguranca ou de compatibilidade com a Steam. Ideias novas ficam num backlog congelado e so andam se houver necessidade real.

### Auditoria final (`/csharp-review`, 0 CRITICAL, 0 HIGH)

- **Lote de saves (`SaveBackupService.BackupManyAsync`):** uma `IOException`/`UnauthorizedAccessException` de um jogo (pasta de save sumindo no meio do lote) conta como falha daquele jogo e o lote segue. Antes, abortava o lote inteiro sem linha de resumo.
- **Central de Atividades (`ActivityLog`):** uma falha depois de um AppID (`save backup: 12345 failed`) e um lote com falhas (`2 failed`) caem em *Erros*; so o contador `0 failed` fica fora. O prefixo `vault browser` entra em *Instalacoes*, e a recusa de reinstalar pelo cofre deixa de sumir da linha do tempo.
- **Cofre (`VaultView`):** carrega no proprio `Loaded` quando visivel, como o Gerenciar. Antes, abrir o Cofre pela paleta com o hub ainda fora da tela mostrava "nao configurado" com o cofre ligado.
- **Nivel de log do motor (`EngineToolsViewModel`):** um nivel que o motor aceita e o seletor nao oferece (`warn`, `error`) aparece como esta no arquivo, sem nada selecionado, em vez de mostrar `info`.
- **`LuaInstaller.EnumerateInstalled` (pre-existente desde o fork):** uma `stplug-in` que some entre o `Directory.Exists` e a listagem conta como vazia. Antes, a `DirectoryNotFoundException` saia do `BuildsView.OnLoaded` (`async void`) e encerrava o processo; era o abort intermitente da suite de testes. Vale para Gerenciar, Depots, Correcoes, Cofre, limpeza e checagem sandbox.
- **Aberto (BAIXO):** um modal de pagina que abre por baixo da Paleta ou da Central (gate de sobrescrita do Adicionar) pode tomar o foco do teclado; o pior caso recusa a sobrescrita.

### Cofre (Jogos)

- **Quarta caixinha `Cofre` em `GamesHubView` (`VaultView` / `VaultBrowserViewModel`):** lista os pacotes do cofre de manifests (`ManifestBackupStore`) com busca por nome ou AppID, filtros *Todos*, *Arquivados*, *Completos* e *So .lua*, estado instalado/arquivado e data do ultimo salvamento. Cofre desligado ou vazio mostra o motivo.
- **Reinstalar em 1 clique:** usa a copia verificada do cofre e passa pelo mesmo gate de sobrescrita do Adicionar quando o `.lua` ja esta instalado.

### Saves e snapshot

- **Backup em lote (`SaveBackupService.BackupManyAsync`, `BackupToolsViewModel`):** em Gerenciar e em Configuracoes (`SettingsSafetySection`), com progresso, cancelamento e resumo (salvos, sem saves, ignorados por arquivo em uso, falhas). Backups concluidos ficam mesmo apos cancelar.
- **Ultimo backup de saves** no detalhe de Gerenciar (`Manage_LastSaveBackup`).
- **`SettingsService.SnapshotBeforeChanges` (padrao `false`):** antes de aplicar uma Correcao (`FixesViewModel`) ou trocar um preset em Depots (`BuildsViewModel`), faz backup dos saves e guarda uma copia do `.lua` atual em Depots (`ChangeSnapshot`). Falha no snapshot avisa e nao bloqueia a mudanca.

### Central de Atividades

- **Botao na barra de titulo e em Configuracoes (`ActivityCenterOverlay` / `ActivityCenterViewModel`):** linha do tempo lida do log local (`ActivityLog`, inclui o `.1` rotacionado) com filtro por categoria (*Backups*, *Instalacoes*, *Remocoes*, *Saude*, *Erros*). Instalacoes e remocoes passam a ser registradas no log (`LuaInstaller`).
- **Exportar diagnostico (`DiagnosticReport`):** `.txt` local em `diagnostics\` com as ultimas 2.000 linhas, caminhos do perfil, token da API local, chaves, bearer e cookies removidos (`LogSanitizer` ganhou a regra de cookie). Nada e enviado.
- **Teclado:** bloqueia os atalhos do shell enquanto aberto, `Esc` fecha e devolve o foco.

### Depots e motor

- **Comparador (`LuaCompare`, `BuildsCompareOverlay`):** compara o `.lua` ativo com o preset selecionado ou com a copia verificada do cofre (`ManifestBackupService.ReadBackupLua`) e lista depots, DLCs e manifests travados adicionados, removidos ou alterados. `Esc` fecha o comparador antes de sair do detalhe.
- **Nivel de log do motor (`ModeEngineToolsSection` / `EngineToolsViewModel`):** `info`, `debug` ou `trace`, gravado so em `[log] level` do `amethysttool.toml` (`AmethystToolConfig.SetLogLevel`, sob `ConfigWriteLock`, preservando bytes, BOM e CRLF). `SetBool` segue restrito a `compatibility`/`shadow`.
- **Checagem offline de compatibilidade sandbox (`SandboxCompatScan`):** passa cada `.lua` instalado pelo `LuaManifestValidator` (regras da `v1.8.3`) e lista os sinalizados, sem alterar nada.

### Paleta de comandos

- **`Ctrl+P` (`CommandPaletteOverlay` / `CommandPaletteViewModel`):** paginas, acoes rapidas (backup de manifests, verificar cofre, backup de saves em lote, scan de saude, Central de Atividades, reiniciar a Steam, ocultar cabecalho de Jogos) e jogos instalados (abrir em Gerenciar ou Depots), com busca sem acento, setas, `Enter` e `Esc`. Listada no `KeyboardShortcutsOverlay`.

### Testes

- 4.198 testes verdes (eram 4.101 na `1.10.8` e 4.189 antes da auditoria final, que somou 9 casos de regressao em `ActivityCenterTests`, `GamesHubPanelUiTests`, `SaveBatchAndSnapshotTests`, `EngineAndCompareTests` e `AmethystEngine180SandboxTests`): `VaultBrowserTests`, `SaveBatchAndSnapshotTests`, `ActivityCenterTests`, `EngineAndCompareTests`, `CommandPaletteTests`, `NewViews111Tests` (`CompiledBaml` em 760x560, WCAG AA nas 4 paletas), casos novos em `GamesHubPanelUiTests`, `GameCleanupAndDepotsUiTests`, `ShellShortcutsAndUpdateBadgesTests` e `ChangelogTests`, mais endurecimento pos-auditoria (prioridade de modais e `F1`/`Ctrl+P`, fechamento e guarda de corrida do comparador, `ModalFocus` no comparador, ciclo de Tab e guarda de clique na paleta, sanitizacao e versao de carga na Central de Atividades, guarda de restauracao no Cofre, reversao de falha no nivel de log e cancelamento seguro do lote de saves). `DesignFoundationTests` segue em `0 / 39 / 0`.

## 1.10.8 · 2026-12-09 (build interna, sem tag nem release)

Build interna sobre a `v1.10.5` publica (que segue como `Latest`; `1.10.6` e `1.10.7` tambem sao internas). Consolida as abas **Adicionar** (`DownloadView`), **Gerenciar** (`ManageView`) e **Downloads** (`DownloadsView`) na secao unificada **Jogos** (`GamesHubView` / `GamesHubViewModel`), no mesmo padrao visual de **Extensoes** (`ExtensionsView`), e da aos dois hubs um cabecalho que pode ser ocultado. Nenhuma request de rede nova, nenhuma URL nova, nenhum pacote NuGet novo, 4 chaves novas de idioma (`Nav_Games`, `Games_Subtitle`, `Hub_Header_Hide` e `Hub_Header_Show`, 30 `.resx` x 1.032 chaves, mais `Shortcuts_Desc_NavTabs` atualizado de 8 para 6).

### Navegacao unificada (Jogos)

- **Barra lateral mais limpa (`MainWindow.xaml`):** os 3 itens separados (`Adicionar`, `Downloads`, `Gerenciar`) passam a formar o item unico **Jogos** (`GamesNavItem`, com atalho `Ctrl+2`), reduzindo a sidebar principal para 6 itens (`Ctrl+1..6`, com `Ctrl+,` mantido em Configuracoes e `KeyboardShortcutsOverlay` atualizado).
- **Hub segmentado (`GamesHubView` / `GamesHubViewModel`):** barra superior no padrao `TabBarContainerStyle` / `TabBarItemStyle` com as 3 caixinhas **Adicionar**, **Gerenciar** e **Downloads**, nessa ordem (enum `GamesTab`, ordem visual e de `Tab`), preservando os sub-paineis em memoria (`AddHost`, `ManageHost`, `DownloadsHost`) para manter busca, filtros, pagina atual e fila intactos ao alternar. A caixinha **Downloads**, agora a terceira, exibe badge/contador dinamico (`DownloadsCountBadge`, limite `99+`) ligado a `DownloadQueue.ActiveCount`.
- **Deep links, atalhos e overlays preservados:** `MainWindow.NavigateToAdd()`, `NavigateToDownloads()` e `NavigateToManage()` selecionam a caixinha correta dentro de `GamesHubView`, mantendo os redirecionamentos da Home, links de fila em Adicionar, `BuildsDetailPane` (*Gerenciar* com abertura de detalhe e *Downloads*), *Atualizar* em Gerenciar, links `luatools://` e atualizacao automatica de `WireRemovedRefresh`. `ManageViewModel.LoadAsync()` passa a coalescer varreduras concorrentes via `_inFlightLoad` para evitar corrida entre `IsVisibleChanged` e `OpenDetailForAppIdAsync`; uma chamada que chega durante a varredura (`Installed`, `Removed`, deep link) pede mais uma passada (`_reloadRequested`), porque a varredura em curso pode ter listado `stplug-in` antes da mudanca, e quem aguarda recebe a biblioteca ja com ela. `Ctrl+K`, `F5`/`Ctrl+R`, `Ctrl+V` e `Esc` (incluindo foco na barra de abas e deteccao via `HasAnyOpenInPageOverlay`) continuam operando integralmente.
- **Tetos `DesignFoundationTests`:** `0 / 39 / 0` (era `0 / 40 / 0`, apos remover a margem literal do cabecalho de `ManageView`).

### Cabecalho ocultavel (Jogos e Extensoes)

- **Mesmo padrao nos dois hubs:** um botao discreto no canto superior direito do cabecalho (`HeaderToggleButton`, estilo `HubHeaderToggleButtonStyle` sobre `IconButtonStyle`) oculta titulo, subtitulo e caixinhas. No lugar fica uma faixa de uma linha (`HubHeaderCompactTitleStyle`, ex.: *Jogos · Gerenciar*) com o mesmo botao para mostrar de novo em 1 clique, sem sobrepor os sub-paineis. A faixa (`HubHeaderHostStyle`, margem `SpaceX16Y4`) devolve mais de 80 px de altura util em `760x560`.
- **Acessibilidade:** o nome acessivel e o `ToolTip` do botao dizem o que o clique faz (`Hub_Header_Hide` / `Hub_Header_Show`, 30 idiomas), o botao fica no mesmo lugar nos dois estados (o foco de teclado sobrevive a troca) e o texto da faixa e o glifo passam de 4,5:1 nas 4 paletas.
- **Persistencia:** `SettingsService.GamesHeaderCollapsed` e `ExtensionsHeaderCollapsed`, independentes, padrao `false` (gravados como `null` quando desligados, como `SidebarCollapsed`).

### Gerenciar

- **Uma linha a menos:** *Substituicoes de inicializacao* e *Atualizar* saem da linha propria (vazia a esquerda desde que o titulo foi para o hub) e entram na mesma linha da busca e dos filtros, que ja desce sob a busca abaixo de 720 px (`SettingsRowActionsStyle`).
- **Recarga por troca de aba, nao por visibilidade (`/csharp-review`, MEDIUM):** `ManageView` e `DownloadView` deixam de recarregar em `IsVisibleChanged`, que tambem dispara quando a janela volta da bandeja (o padrao e minimizar para a bandeja) e fazia Gerenciar perder selecao e pagina. `GamesHubView` chama `ShowAsTabAsync` / `ShowAsTab` so quando a caixinha muda; o primeiro show segue pelo `Loaded` de cada sub-painel. Mostrar a pagina usa `LoadAsync(rescanIfRunning: false)` e entra na varredura em curso sem pedir outra passada.
- **Falha de leitura de `stplug-in` (`/csharp-review`, LOW):** `IOException` / `UnauthorizedAccessException` durante a varredura (`ScanTilesAsync`) vai ao log e mantem a biblioteca atual, em vez de lancar para todos os chamadores que entraram na mesma carga.
- **Downloads com o cabecalho oculto (`/csharp-review`, MEDIUM):** a faixa compacta nomeia os downloads ativos em qualquer caixinha (*Jogos · Gerenciar · Downloads · 3*), ja que o badge some junto com as caixinhas.

### Testes

- 4.101 testes verdes (+19 em relacao aos 4.082 da `1.10.7`): nova suite `GamesHubPanelUiTests` (ordem *Adicionar, Gerenciar, Downloads* e cabecalho ocultavel com ganho de altura e persistencia, junto de `ExtensionsPanelUiTests` via `HubHeaderAssert`) (`CompiledBaml`, contraste WCAG AA nas 4 paletas, preservacao de estado, badge dinamico, redirecionamentos, `Ctrl+K`, `F5`/`Ctrl+R`, overlays e `Esc`), mais atualizacao de `DownloadsPageTests`, `SidebarCollapseTests`, `ShellShortcutsAndUpdateBadgesTests`, `AmethystHealthScanTests`, `ViewLoadSmokeTests`, `ViewSplitTests`, `HomeAddAndPanelsUiTests`, `DesignFoundationTests` (`0 / 39 / 0`) e `ChangelogTests`.

## 1.10.7 · 2026-12-09 (build interna, sem tag nem release)

Build interna sobre a `v1.10.5` publica (que segue como `Latest`; a `1.10.6` tambem e interna). Fecha os achados de uma auditoria funcional somente leitura de 10 frentes: 2 MEDIUM e 3 LOW corrigidos, mais 2 itens que a auditoria deixou abertos. Nenhuma request de rede nova, nenhuma URL nova, nenhum pacote NuGet novo, 1 chave nova de idioma (`Plugin_Err_OperationInProgress`, 30 `.resx` x 1.028 chaves).

### Aba Adicionar

- **Gate de sobrescrita serializado (MEDIUM):** a fila nao tem limite de downloads, entao duas atualizacoes de jogos ja instalados chegavam juntas ao dialogo de confirmacao. O segundo sobrescrevia o `TaskCompletionSource` pendente do primeiro, que ficava para sempre em *Aguardando confirmacao*, e o titulo usava o jogo aberto na pagina, nao o do download. Agora `DownloadViewModel._confirmTurn` (`SemaphoreSlim`) da um turno por vez ao overlay, o titulo usa o nome capturado ao enfileirar, cancelar um download so fecha o overlay dele e um download cancelado enquanto espera e recusado. O `.lua` instalado e relido depois da espera.

### Plugin

- **Lock exclusivo de instalacao (MEDIUM):** Inicio, pagina Plugin e o auto-update ao abrir a Steam tem cada um a sua flag de ocupado, entao instalar, trocar a fonte e desinstalar podiam gravar ao mesmo tempo o mesmo slot do loader e a mesma pasta de frontend. `PluginInstallerService.RunExclusiveAsync` recusa a segunda operacao com a chave dedicada `Plugin_Err_OperationInProgress` (30 idiomas) em vez de enfileirar. `AutoUpdateAsync` desiste antes de checar status ou mostrar o toast quando ha operacao em curso; a proxima abertura da Steam tenta de novo.

### Ponte e interface

- **Ruido no log (LOW):** a coleta de pedidos da ponte CEF le `(window.Millennium||{})._pending`, entao uma aba da loja recarregando (ainda sem o polyfill) deixa de gravar "CEF bridge: drain pass failed" a cada ciclo (192 linhas em tres dias).
- **`/remove` atualiza a UI (LOW):** `LuaInstaller.Removed` e disparado pela rota; o `App` recarrega Gerenciar e Inicio.
- **Remover jogo em Depots (item aberto da auditoria):** `BuildsViewModel.RemoveGame` dispara o mesmo `Removed` quando o `.lua` ao vivo foi apagado (inclusive em falha parcial), entao Inicio e Gerenciar atualizam sem `F5`. Recebe o `LuaInstaller` por parametro opcional do construtor.
- **Iniciar com Windows (LOW + item aberto):** se o Windows recusa a gravacao no `Run`, o botao volta e um toast diz por que (a configuracao nao e salva como ligada); a chave `Run` ausente passa a ser criada. Na inicializacao, um `StartWithWindows` salvo como ligado com a entrada `LuaTools` ausente e registrado de novo em segundo plano, so adicionando (nunca remove) e engolindo qualquer excecao do registro.

### Motor AmethystTool v1.8.3

- **Pin:** `AppConfig.AmethystToolPinnedTag = "v1.8.3"`, `AmethystToolPinnedAssetName = "AmethystTool-v1.8.3.zip"` e `AmethystToolPinnedSha256 = 9d50836a...6b368bb467` (oficial `9D50836A2B9B05D9ED3A5EB423C978B8EE697C9966339C3A9B4FFC6B368BB467`, conferido no zip local e no digest que o GitHub publica para a tag `v1.8.3`, commit `93d36c4`). O `AmethystTool.dll` dentro do zip (`C507FD8DAD07C5776F29F16E212188B9A642859B7F5C5524985A18DE50312DC6`) fica coberto pelo pin do zip; a GUI nao tem pin proprio da DLL nem checa exports (o export unico `TokeerUri`, ordinal 1, e verificado no release do motor). A `v1.8.1` deixa de ser o pin: vinda de mirror, agora e recusada como qualquer release nao pinada.
- **Sandbox Lua 5.5.0:** `LuaManifestValidator` recusa `xpcall` (agora tambem sem parenteses), `__gc` e `__close` alem de `collectgarbage` e `setmetatable`, que ja recusava. Um `addappid(id, n, "chave")` cuja chave nao tem exatamente 64 digitos hex conta como linha nao reconhecida (vai ao log, nao recusa), porque a `v1.8.3` adiciona o depot sem a chave. O `LuaCodeValidator` (backend de plugin, que roda no Lua do Millennium e nao no sandbox do motor) fica como estava.
- **TOML:** a GUI continua escrevendo so `[compatibility]` e `[shadow]`; `SetBool` recusa tambem `update`, `http` e `lua`. A `v1.8.3` compila `[cloud]` e `[[inject]]` fora, nao le `[update]` e limita os timeouts sozinha; o guard de `src/` passa a reprovar tambem o literal `[update]`.
- Textos: descricao do Scan de Saude nos 30 `.resx` (3 valores cada, nenhuma chave nova), README e changelog do app.

### Testes

- 4.031 testes na `1.10.6`, 4.056 na `1.10.7` antes do motor e 4.082 com a sincronizacao `AmethystTool v1.8.3` (+26 em `AmethystEngine170Tests`, `AmethystEngine180SandboxTests` e `ChangelogTests`). Antes do motor: `OverwriteConfirmGateTests`, `PluginOperationGateTests`, `StartWithWindowsTests` (inclui a reconciliacao, com o registro substituido por fakes), `Audit1107UiTests` (`CompiledBaml` cobrindo fila de overlays de sobrescrita no Adicionar e atualizacao automatica de Inicio/Gerenciar apos remocao em Depots), casos novos em `CefInjectorPairingTests` (Node real), `HttpServerRoutesTests`, `PluginAutoUpdateGateTests`, `GameCleanupAndDepotsUiTests` e `ChangelogTests`.

## 1.10.6 · 2026-12-08 (build interna, sem tag nem release)

Build interna sobre a `v1.10.5` publica (que segue como `Latest`). Corrige a falta de retorno do backup de manifests e recupera backups perdidos. Nenhuma request de rede nova, nenhuma URL nova, nenhum pacote NuGet novo.

### Backup de manifests

- **Aviso de sucesso apos instalar:** um toast confirma o backup quando o jogo e novo ou mudou no cofre. Jogo inalterado fica mudo; falha continua com o toast de erro. Chave nova `ManifestBackup_Toast_Saved` (30 idiomas).
- **Recuperacao em segundo plano:** uma passada de backup geral roda na inicializacao (depois do fluxo inicial da Steam e do primeiro uso) e quando o drive de destino volta apos ficar offline (checagem a cada 1 minuto). Toast so quando ha novos ou atualizados; drive offline no inicio vai so para o log.
- **Efeito a conhecer:** um `.lua` editado ou trocado na aba Builds passa a ir para o cofre na proxima inicializacao, como o botao *Fazer backup* ja fazia.
- **Log:** todo backup geral grava uma linha com novos, atualizados, inalterados, falhas e jogos sem manifest, mais uma linha por jogo que falhou.
- O backup geral agora espera uma instalacao em andamento terminar antes de ler a `stplug-in`.
- **Falso positivo na verificacao do cofre:** o `228980` (*Steamworks Common Redistributables*) nao conta mais como jogo instalado sem backup nem entra no *gerar faltantes*. Quando ha jogos de fato sem backup, os AppIDs vao para o log.

## 1.10.5 · 2026-12-07 (release publica)

Release publica que sucede a `v1.10.0`: consolida as builds internas `1.10.1`, `1.10.2` e `1.10.3` (detalhadas abaixo). Nao existe `1.10.4`. Nenhuma request de rede nova, nenhum pacote NuGet novo; a unica URL de download que muda e a do pacote oficial do `AmethystTool v1.8.1`.

### Destaques consolidados

- **Motor:** `AmethystTool v1.8.1` pinado por SHA-256 compilado (`79B47DE9...2A368ADB`). O sandbox Lua do motor nao tem `os`, `io`, `package`, `debug`, `require`, `load`, `dofile` nem `loadfile`; `http_get`, `http_post` e `fetch_manifest_code(_ex)` existem so no `manifest.lua` do usuario (1.10.1).
- **Triagem de manifests:** `LuaManifestValidator` recusa essas quatro funcoes e o acesso a `os`, `io`, `package`, `debug`, `load`/`loadstring`, `_G`, `_ENV`, `getfenv` e `setfenv`, mesmo escondido por comentario, string ou chamada quebrada em linhas. E uma lista de recusa, nao um sandbox (1.10.1, 1.10.2).
- **Aba Adicionar:** spotlight dos mais vendidos, paginadores, busca com modo detectado e selos `Instalado` / `No cofre offline` (1.10.1).
- **Configuracoes:** redesign de Geral, Instalacao e Rede e Backup e Manutencao (1.10.2).
- **FastFetch estritamente manual:** o onboarding nao o liga, e um link `luatools://install` baixa so aquela instalacao sem gravar a configuracao (1.10.2). Quem ja o tinha ligado por uma versao anterior continua com ele ligado ate desligar nas Configuracoes.
- **Scan de saude local:** verificacao offline de Steam, arquivos do `AmethystTool` e logs do motor, no inicio e sob demanda (1.10.2).
- **Auditoria de seguranca, performance e acessibilidade:** ondas A, B e C (1.10.2) e gaps finais (1.10.3).
- **Visual:** tetos `DesignFoundationTests` em `0 / 40 / 0`, cartoes em grade padronizados em Gerenciar, Depots e Correcoes, cabecalho do jogo no detalhe de Depots reorganizado e travessoes removidos dos textos de usuario (1.10.3).
- **Upstream:** a Steam nao mantem mais a pasta do app aberta e uma verificacao de update que falha avisa a falha (1.10.1).

### Atualizando a partir da 1.10.0

- O motor instalado so muda quando o usuario atualiza o `AmethystTool` na pagina Extensoes.
- O FastFetch gravado como ligado pela `1.10.0` (onboarding recomendado ou link `luatools://`) nao e desfeito: confira nas Configuracoes.
- Scripts proprios em `stplug-in` que usem as APIs removidas pelo sandbox da `v1.8.1` deixam de funcionar no motor. Global de outro arquivo so via `_G.nome`; extensao de `string` so como `string.x(s)`. O `_G.nome` vale so para arquivos colocados a mao em `stplug-in`: a triagem do app recusa `_G` na instalacao, no backup e na restauracao.

## 1.10.3 · 2026-12-07 (build interna, sem tag nem release)

Build interna sobre a `v1.10.0` publica (que segue como `Latest`). Fecha os ultimos gaps da auditoria de seguranca, performance e acessibilidade e limpa a pontuacao dos textos voltados ao usuario. Nenhuma request de rede nova, nenhuma URL nova, nenhum pacote NuGet novo.

### Seguranca

- URL ACL: quando o fallback elevado precisa recriar a reserva do SID atual, uma reserva legada aberta a `Everyone` e removida antes (`IsEveryoneReservation`, `UrlAclRemoval`, `netsh` do System32). Limite conhecido: com a reserva antiga presente, o listener sobe sem erro e o reparo nao roda, para nao pedir UAC num inicio saudavel.
- `ProtocolService.Parse`: o AppID de um link `luatools://` so e aceito com digitos, maior que zero e ate `uint.MaxValue`.
- `LogSanitizer`: mascara o perfil do usuario tambem com `/` e com `\\`, e os campos `X-LuaTools-Token` e `DecryptionKey`; o `crash.log` e o diagnostico passam pelo `SanitizePath`.
- `explorer.exe` e `cmd.exe` sao iniciados pelo caminho completo do Windows, com `WorkingDirectory`.
- `KnownDirectiveRegex` reconhece `addtoken` e `seteticketurl`.

### Performance

- Selos de Builds so calculam o hash do lua ativo quando o jogo tem variantes salvas (`ProbeActiveLua`, `LuaVault.HasActiveLua`).
- Scan de saude: SHA-256 so quando ha digest esperado, sem segundo hash depois de "Confirmar build atual", e leitura da cauda do log sem copia.
- `CancellationTokenSource` antigos descartados em Download, Fixes e Manage; `ManifestBackupService.Dispose` libera o semaforo; esperas registradas e o handler de `StaticPropertyChanged` sao removidos no encerramento.
- "Limpar filtros" em Gerenciar filtra a lista uma vez.

### Visual, UX e acessibilidade

- Manage usa `LoadingStateStyle` e `EmptyStateStyle`; as capas viram `ImageBrush` em bordas arredondadas (nos cartoes de Manage e Fixes a capa passa a ficar recuada dentro do cartao).
- Janelas estreitas: toolbar do Manage, cabecalho de depots, fontes do Add, linhas de download e colunas da lista de backups.
- `Ctrl+K` no detalhe de Builds foca a busca de depots (`Esc` limpa o texto antes de voltar a lista); a pagina Extensoes responde a `F5` / `Ctrl+R`.
- Nomes de acessibilidade nos campos que faltavam; versao na Home e fonte ativa no Plugin usam `HelpText` para o valor continuar sendo lido.
- Cartoes em grade padronizados no modelo de Fixes: em Manage e Builds o cartao passa a preencher o bloco inteiro (antes encolhia ate a largura do titulo, deixando uma faixa vazia no hover e na selecao e colunas irregulares), e os botoes Selecionar e Remover ficam dentro da capa. Largura 248 e capa 108 nas tres telas. Em Builds, a contagem de presets passa para os selos da capa, o aviso de builds salvos quebra em duas linhas e o cartao anuncia o nome do jogo ao leitor de tela. O botao Remover de Builds aparece com o foco de teclado em qualquer ponto do cartao, como em Manage.
- Cabecalho do jogo no detalhe de Builds: a linha que quebra comeca rente ao titulo (antes recuava 8 px) e tem folga vertical; a pilula "Build mais recente no Steam" passa para uma linha propria abaixo dos botoes, em qualquer largura, devolvendo a coluna central.
- Tetos `DesignFoundationTests`: `0 / 40 / 0` (antes `1 / 52 / 2`).

### Textos

- Travessoes substituidos por pontuacao natural nos 30 `.resx`, no changelog do app, neste arquivo e no README (2.505 antes; restam 3 neste arquivo, onde o proprio caractere e o assunto, no relato do incidente de encoding).

## 1.10.2 · 2026-12-06 (build interna, sem tag nem release)

Build interna sobre a `v1.10.0` publica (que segue como `Latest`). Redesenha as abas Geral, Instalacao e Rede e Backup e Manutencao das Configuracoes e fecha o vazamento que ligava o FastFetch sozinho. Nenhuma request de rede nova, nenhuma URL nova, nenhum pacote NuGet novo; os fluxos de login Discord e de chave Hubcap sao os mesmos.

### Scan de saude local (`AmethystTool` × Steam)

- `AmethystHealthScanService` (100% offline, zero rede, leitura compartilhada `FileShare.ReadWrite | FileShare.Delete`, zero escrita na pasta da Steam):
  - **Build da Steam:** inspeciona `steam.exe` e `steamclient64.dll` (`FileVersionInfo` + SHA-256 + tamanho + mtime) comparando ao ultimo estado bom salvo atomicamente em `health-baseline.json` (gravado no primeiro scan saudavel e atualizavel via "Confirmar build atual" apenas quando motor/logs nao estao criticos); alteracoes apos updates da Valve classificam como `SteamUpdated` exibindo versao anterior → atual, e arquivos bloqueados em uso pela Steam classificam como `Warning` (`Attention`) em vez de `Missing`.
  - **Integridade do `AmethystTool v1.8.1`:** valida os 4 arquivos de payload na raiz da Steam (incluindo UTF-8 de `amethysttool.toml` e SHA-256 contra o `InstallManifestService`) e os utilitarios de `tools/` (`version_pin.exe`, `pattern_migrate.exe`); instala limpo sem o motor (`ActiveBackend.None` sem restos/registro) ou com outro backend ativo no slot (`Mode`/`Custom`) reporta `Healthy` (inativo/nao instalado) sem alertas falsos.
  - **Logs recentes do motor:** analisa a sessao mais recente dos arquivos `*.log` do `AmethystTool` (`AmethystHealthLogAnalyzer` com timeouts de 250ms, parsing estrito do nivel spdlog no cabecalho, corte temporal dos logs auxiliares `platform.log`/`misc.log`/`ipc.log` pelo `Log::Init()` do `main.log`, e suporte a Lua 5.1/LuaJIT + `MH_CreateHook`/`failed to hook`).
- **Startup + Sob demanda (`HealthScanViewModel`, `HealthScanOverlay`, `SettingsHealthScanSection`):** dispara em segundo plano apos `RunStartupSteamFlowAsync` estabilizar (e apos o onboarding em primeiro uso, sem sobrepor Startup Guard, atalhos ou modais de pagina); restaura foco ao botao de disparo via `ScanStarting` e respeita Z-order do `Esc`; abre o modal escuro automaticamente em alerta (ou sempre com `HealthScanShowPopupWhenHealthy` em **Configuracoes → Backup e Manutencao**) e sempre em **Verificar saúde agora**.
- **i18n e UI:** 53 chaves `Health_*` traduzidas nos 30 `.resx` (1.026 por arquivo, `PENDING_TRANSLATION = 0`); views usam exclusivamente tokens do Design System (tetos `DesignFoundationTests` mantidos em `1 / 52 / 2`).

### Configuracoes: Geral

- Card Hubcap (`SettingsHubcapSection`): pilula de status `Ativa` / `Expirando em breve` / `Expirada` / `Sem chave configurada` (`HubcapKeyState`, cor por `ResourceKeyToBrush`), selo de dias restantes, data exata de validade e cota diaria usado/limite com barra de progresso. Acoes Atualizar / Trocar chave / Limpar; "Trocar chave" abre a caixa de chave sem apagar a atual e Cancelar a fecha. Salvar uma chave nova limpa o cache de status, para o card nao mostrar a validade da chave antiga. O aviso de expiracao continua.
- Card Discord (`SettingsAccountSection`): avatar com anel de destaque, indicador de sessao, selo "Discord / Conectado" e Sair; desconectado, so o CTA e a caixa de codigo.
- Idioma: icone de globo, codigo ativo em selo (`PT-BR`, `LanguageOption.Code`) e itens com nome nativo + codigo; a nota de reinicio continua. Iniciar com o Windows e Minimizar para a bandeja ganham icone (`RowIconTileStyle`) e `RowDividerStyle`.

### Configuracoes: Instalacao e Rede

- Linhas de instalacao com icone e pilula de estado (`StatusPillStyle`); o FastFetch mostra "Desligado por padrao".
- DNS de fallback vira um seletor de cards (`DnsModePicker`, `SelectDnsMode`) no lugar do ComboBox; o valor salvo e o mesmo.
- Steam e Saves em cards separados. O caminho da Steam ganha selo de deteccao automatica ou manual e fica numa linha propria acima dos botoes (um `WrapPanel` em coluna `Auto` nao quebra e espremia a caixa em 560 px).
- Pastas de save personalizadas viram cards de linha: pilula de App ID, caminho cortado com tooltip do caminho inteiro, botao Remover e barra de adicionar; sem pastas, uma linha de estado vazio (`HasNoCustomSaveFolders`).
- `SettingsView.xaml` fica com as secoes extraidas (`SettingsAccountSection`, `SettingsHubcapSection`, `SettingsNetworkSection`, `SettingsSteamSection` reescrita); a regiao Hubcap do `SettingsViewModel` vai para o parcial `SettingsViewModel.Hubcap.cs`. `RowIconTileStyle` e `StatusPillStyle` em `Controls.xaml`; tetos `DesignFoundationTests` seguem 1 / 52 / 2. 17 chaves novas nos 30 `.resx` (973 por arquivo, 0 pendentes).

### Configuracoes: Backup e Manutencao

- `SettingsHealthScanSection` segue intacta no topo da aba.
- Backup de manifests (`SettingsManifestBackupSection`): cabecalho com icone de cofre (`Vault24`) e pilula do modo ativo (`VaultModePill`, lida de `SelectedMode` em memoria, sem acesso a disco); o ComboBox de modo vira o seletor de cards do DNS (`VaultModePicker`, `SelectModeCommand`, mesmo valor salvo). A pasta do cofre e a fonte customizada (BYOS) viram linhas com caminho cortado em uma linha e o caminho inteiro no tooltip, mais Procurar / Abrir (`OpenPathCommand`: Explorer via `SteamService.ShellOpenStartInfo`, `Directory.Exists` so no clique, nunca no `CanExecute`) / Limpar.
- Backup da biblioteca, Auditoria do cofre e Indice e importacao viram linhas `[icone][titulo + descricao][acoes]`. `SettingsRowActionsStyle` (`Controls.xaml`) + `WidthAtLeastConverter`: com a secao a partir de 720 px as acoes ficam a direita do texto; abaixo disso descem para baixo do texto, que mantem a largura da linha (a auditoria de 1.10.0 viu a descricao espremida a ~150 px em 560 px). So XAML, entao o `CompiledBaml` exercita os dois modos.
- Manutencao (`SettingsBackupsSection`): um card so. **Limpar Cache de Conteudo (AppInfo)** abre o card (icone de vassoura em `WarningBrush`, botao `Caution` com o mesmo nome acessivel, tooltip e comando); Backups acumulados ganha a linha de titulo com Atualizar a direita, a lista virtualizada (240 px) na largura toda e Apagar selecionadas / Apagar com mais de 30 dias (`Danger`) alinhados a direita.
- Nenhuma chave `.resx` nova (Abrir reaproveita `Settings_Open`); tetos `DesignFoundationTests` seguem 1 / 52 / 2.

### FastFetch desligado por padrao

- O padrao ja era `false` em `Settings`; o que ligava o FastFetch era `DownloadViewModel.ProtocolInstall` (instalacao via `luatools://`), que gravava `FastFetch = true` nas configuracoes. Agora a instalacao por protocolo busca o manifest so naquela chamada (`_autoFetchOnce`) e nao persiste nada; uma escolha salva pelo usuario (ligado ou desligado) e respeitada.
- Onboarding: "Aplicar configuracoes recomendadas" (marcado por padrao) instalava o AmethystTool e gravava `FastFetch = true`. Agora so instala o AmethystTool; o FastFetch fica desligado ate o usuario ligar o toggle. `Onboarding_Recommended_Detail` perde o trecho "FastFetch ligado" nos 30 `.resx` (mesma chave, sem chave nova). Guarda em `PersistenceTests.Onboarding_recommended_settings_never_turn_FastFetch_on` (le o fonte: o caminho real para e reinicia a Steam).

### Auditoria pre-release (ondas A, B e C)

Zero chave `.resx` nova (30 × 1.026, `PENDING_TRANSLATION = 0`), zero URL ou request nova, zero pacote NuGet novo.

- **Seguranca (onda A):**
  - SEC-H1: a reserva `urlacl` do `HttpServerService` roda `%SystemRoot%\System32\netsh.exe` (caminho qualificado, `WorkingDirectory` no System32, processo em `using`) com o SID da conta atual, validado por `^S-1(-\d+)+$`, no lugar do nome de usuario.
  - SEC-H2: `CefInjectorService.IsLoopbackCdpWebSocketUrl` so aceita `ws://` em `127.0.0.1`, `[::1]` ou `localhost` na porta 8080, tanto na descoberta quanto ao abrir o socket.
  - SEC-H3: `LuaManifestValidator.Strip` trata `\` + quebra de linha (`\r\n`, `\n\r`) e `\z` dentro de string; carga dinamica e APIs removidas sao checadas no texto inteiro (uma chamada quebrada em linhas nao escapa); `os`, `io`, `package`, `debug` e `load` soltos sao recusados (`(?<![\w.:])`). `LuaCodeValidator` reusa o `Strip`.
  - SEC-H4: no `GithubProxy` um 404 do acesso direto e final (`AssetNotFoundException`, sem mirror). `SteamlessService` aplica a regra `CameFromMirror` ao digest; `PluginInstallerService` e `UnlockerService` marcam `GithubRelease.ServedByMirror` (init-only, `WithServedByMirror`) e, com metadado de mirror, baixam so direto (`allowMirrors: false`).
  - SEC-M1: `AppUpdateSources` recusa `%` em owner/repo. SEC-M2: a migracao da chave Hubcap regrava (ou apaga) `settings.json.bak`, que guardava a chave em texto puro. SEC-M3: `FixAnalyzer` recusa entrada com `:` (ADS) ou modo `S_IFLNK`, e `FixAnalyzer`/`ManifestFile.Unwrap` leem com `ReadBounded`. SEC-M4: corpo de POST acima de 64 KB → 413, JSON invalido em `/download` → 400, escrita da resposta protegida. SEC-M7: `SaveBackupService` extrai com `inPlaceFallback: false`.
- **Desempenho (onda B):** `SteamService.RestartSteamAsync` (`Task.Run` + guarda de reentrada) nos 3 view models; os 11 `ProgressRing` estaticos ligam `IsIndeterminate` a `IsVisible` (a auditoria contou 12; o fonte tinha 11 estaticos); `SteamAppListCache` com `Lock` e `volatile IReadOnlyDictionary`; o `ApplyAccentPalette` repetido e pulado quando a paleta e Amethyst; `IsInstalledLocally` confere os 4 arquivos com `File.Exists`; `CefInjectorService` reusa o buffer de 64 KB e um `MethodMap` estatico.
- **UX e acessibilidade (onda C):**
  - UX-C1: o tile da grade do Gerenciar vira `Button` focavel (nome UIA = jogo); Selecionar e Remover saem de dentro do tile, ganham `AutomationProperties.Name` (`Manage_Select`, `Manage_RemoveGame`) e aparecem com `IsKeyboardFocusWithin`.
  - UX-C2: `ModalFocus.IsModal` (novo, `Views/ModalFocus.cs`) aplica Tab/setas/Ctrl+Tab em ciclo, foca o primeiro controle ao abrir e devolve o foco ao fechar em Onboarding, ManageDetailFlyout, FixesDetailFlyout (+ confirmacao de reverter), AddOverwriteOverlay, ConfirmOverlay, ModeView e BuildsDepotPicker; o picker escurece a pagina com `ScrimBrush`.
  - UX-H1: texto com 4,5:1 sobre a superficie real nas 4 paletas: rotulos Dim/Disabled → Dim/Muted/Secondary conforme o fundo, erro do Plugin em `TextPrimary`, e o hover dos tiles da Home passa de `SurfaceElevated` para `SurfaceCardHover` (Muted no hover lia 4,37:1).
  - UX-H2: paginador e "Resultados por pagina" em colunas `*`/`Auto` no Gerenciar, Depots e Fixes.
  - UX-H3: tags do Fixes num `DockPanel` (o `StackPanel` horizontal impedia a quebra), `PageHeaderStyle` quebra o titulo, e About, aviso de login, nome do jogo no Adicionar e DropZone deixam de medir texto com largura infinita.
  - UX-H4: os 5 dialogos com `WindowBackdropType="None"` + `SurfaceBaseBrush`, um botao `IsCancel` cada (Esc fecha), lista de pastas do SaveBackup com `ScrollViewer`, `LiveSetting` no texto (nao na borda) no GameCleanup e em 4 textos de erro + o status do onboarding (a auditoria citou 7; o fonte tinha 5 sem e 1 no lugar errado).
  - UX-H5: o Instalar do card Plugin da Home deixa de ser botao dentro de botao; Esc cancela a confirmacao de sobrescrita na Home; o onboarding rola em janela baixa.

### Testes

- `PersistenceTests.FastFetch_is_off_unless_the_user_saved_it_on`, `HomeAddAndPanelsUiTests.AddVm_ProtocolInstall_never_persists_FastFetch`, `SettingsPanelUiTests` (card Hubcap nos 5 estados e em 560 / 1068 px, card Discord, codigo do idioma, aba Instalacao e Rede em 560 / 1068 px com a caixa da Steam acima de 60% da largura, e `CompiledBaml` das 5 views nas 2 larguras) e `The_1_10_2_entry_names_what_that_release_was_about`; `ViewSplitTests` e `ViewLoadSmokeTests` cobrem as 3 secoes novas e `HubcapKeyInputMarkupTests` le `SettingsHubcapSection.xaml`. Total 3.808 (3.769 + 39).
- `/csharp-review` do redesign: 0 CRITICAL/HIGH. 5 MEDIAS corrigidas: Cancelar ou Limpar durante a validacao cancelam o comando e a resposta atrasada nao salva mais a chave; um refresh que volta depois de Limpar ou Trocar nao pinta os numeros da chave antiga (confere se a chave salva ainda e a mesma); `_autoFetchOnce` e armado logo antes do fetch e consumido na primeira linha de `FetchAsync`, entao um Fetch manual durante `GetDetailsAsync` ou dois links `luatools://` seguidos nao herdam a flag; `LanguageOption.ToString()` devolve o nome do idioma (leitor de tela e busca por digitacao no seletor com `ItemTemplate`); a linha de status da chave Hubcap sai da area de entrada e aparece com a chave salva, mostrando chave recusada ou offline quando o refresh falha sem numeros na tela (e o aviso de DPAPI). BAIXAS corrigidas: o refresh renotifica os rotulos que dependem do relogio e `LiveSetting` passa da borda para o texto da pilula de status. Mantidas: chaves `Settings_HubcapKeyOk`/`Settings_HubcapKeyOkExpiry` sem uso (remove-las mexe nos 30 `.resx` sem ganho), guarda de `UnsetValue` no `EqualityMulti` (pre-existente, sem caminho que o dispare) e o selo de sessao do Discord, que reflete `IsRealUser` como antes. Novos: `HubcapCardRaceTests` (6) e `AddVm_ProtocolInstall_auto_downloads_that_install_only`. Total 3.815 (3.808 + 7); 3.816 com a guarda do onboarding.
- `/csharp-review` do Scan de Saude Local (revisor independente): 3 CRITICAL, 5 HIGH, 6 MEDIUM e 6 LOW identificados e tratados antes do fechamento; estado sem instalacao / outro backend ativo (`Mode`/`Custom`) deixa de disparar falso `Critical` no startup e silencia logs dormentes; binarios bloqueados por processo (`FileShare`) passam a reportar `Warning` (`Attention`) em vez de `Missing`; parser de cabecalho spdlog + corte por timestamp de `Log::Init()` em logs auxiliares eliminam falsos positivos (`RemoteToml(`/ `Http.cpp`/ `optional pattern cache`); `CanAcceptSteamBaseline` bloqueia confirmacao enquanto motor/logs estiverem criticos; scan automatico aguarda `RunStartupSteamFlowAsync` e onboarding; foco e Z-order de `Esc` preservados em `HealthScanOverlay` / `MainWindow`; timeouts de regex de 250 ms e `IDisposable` adicionados. Testes adicionados (`AmethystHealthScanTests` em `32` execucoes de fato/teoria, alem de casos extras em `PersistenceTests`, `SettingsPanelUiTests`, `ViewSplitTests`, `ViewLoadSmokeTests`, `ChangelogTests`): total **`3.863 / 3.863`** (`3.816 + 47`), `DesignFoundationTests` mantido em **`1 / 52 / 2`**, `check-i18n.py` com **30 `.resx` × 1.026 chaves (`PENDING_TRANSLATION = 0`)**.
- Backup e Manutencao: `SettingsPanelUiTests.Backup_and_maintenance_tab_mode_cards_folder_rows_and_horizontal_action_rows` (560 / 1068 px: cards de modo, pilula, caminhos cortados com tooltip, `OpenPathCommand` recusando caminho relativo e pasta ausente, cada linha de acao ao lado do texto no modo largo e abaixo dele no estreito, contrato do Limpar Cache AppInfo) e `CompiledBaml` das 2 secoes nas 2 larguras; o contrato de 80% de `HomeAddAndPanelsUiTests` passa a 45% no modo largo (>= 720 px) e segue 80% no estreito. `/csharp-review`: 0 CRITICAL/HIGH; 1 MEDIA corrigida (o `AutomationProperties.Name` fixo tirava o caminho do leitor de tela e o caminho inteiro so aparecia no mouse: o nome volta a ser o texto e o botao Abrir, focavel, leva o caminho em `ToolTip` e `HelpText`); BAIXAS corrigidas: `OpenPath` exige `Path.IsPathFullyQualified` e captura `Win32Exception`, acoes no modo estreito alinham com o texto (token `SpaceLeft12Top8`), teste localiza o card pelo modo, `Name` sem efeito removido da pilula. Mantida: Abrir com a pasta ausente (disco desmontado) nao abre nada e nao avisa, para nao criar chave `.resx`. Total **`3.870 / 3.870`** (`3.863 + 7`).
- Auditoria pre-release: `AuditHardening1102Tests` (ondas A e B: netsh/SID, CDP loopback, `\`+CRLF, `\z`, chamada quebrada em linhas, alias e comentario de bloco colado ao token, 404 sem mirror, digest de mirror, `%`, `.bak` da chave Hubcap, ADS, symlink, `ReadBounded`, 413/400 em `/download`, restart fora da UI com portao unico, save em uso detectado antes de escrever, cache da lista de apps carregado uma vez) e `AuditWaveC1102UiTests` (`CompiledBaml`: tile do Gerenciar como botao com acoes irmas reveladas no foco, `ModalFocus` nos 7 modais com ciclo/entrada/retorno de foco, 6 pares de contraste nas 4 paletas, paginador em colunas a 760 px, titulo e banners quebrando, 5 dialogos com superficie solida e `IsCancel`, `LiveSetting` so em texto, nenhum botao dentro de botao, nenhum `ProgressRing` estatico); `ApiModelImmutabilityTests` passou a cobrir `ServedByMirror` (init-only) e `The_1_10_2_entry_names_what_that_release_was_about` cobre o texto da auditoria. O teste de contraste achou mais um par (Muted sobre o hover `SurfaceElevated` da Home, 4,37:1), corrigido. `/csharp-review`: 0 CRITICAL/HIGH; 3 MEDIAS corrigidas (comentario de bloco removido sem espaco colava o nome ao token anterior e furava a denylist do `Strip`; a ponte `/restart-steam` e o restart pos-instalacao do Fixes passavam ao lado da trava de reentrada, agora dentro de `RestartSteam()`; sem o fallback in-place um save aberto pelo jogo deixava a restauracao pela metade, agora `IsHeldOpen` recusa antes de escrever); 2 BAIXAS corrigidas (`"source"` nao string em `/download` vira 400; teste de guarda por reflection para `WithServedByMirror`). Total **`3.979 / 3.979`**; `dotnet format` limpo; `DesignFoundationTests` em **`1 / 52 / 2`**; 30 `.resx` × 1.026 chaves, `PENDING_TRANSLATION = 0`.

## 1.10.1 · 2026-12-06 (build interna, sem tag nem release)

Build interna sobre a `v1.10.0` publica (que segue como `Latest`). Pareia com o motor `AmethystTool v1.8.1` e traz os 2 fixes do upstream triados em 2026-12-05. Nenhuma request de rede nova, nenhuma URL nova alem da release oficial `v1.8.1` do `AmethystTool`, nenhum pacote NuGet novo.

### AmethystTool v1.8.1

- `AppConfig.AmethystToolPinnedTag = "v1.8.1"`, `AmethystToolPinnedAssetName = "AmethystTool-v1.8.1.zip"` e `AmethystToolPinnedSha256 = 79b47de9...2a368adb` (oficial `79B47DE93F7D783EC6904B29AB8B05D0A2F55E350E0954A3ADB7B9C92A368ADB`, conferido no digest da release via `gh api` e recalculado sobre o `.zip` baixado). URL: `https://github.com/ArthurS357/BetterSteamTools-Amethyst/releases/download/v1.8.1/AmethystTool-v1.8.1.zip` (1.360.792 bytes, publicada em 2026-12-06). Mesmo layout da `v1.8.0` (`AmethystTool.dll`, `dwmapi.dll`, `xinput1_4.dll`, `amethysttool.toml`, `tools/version_pin.exe`, `tools/pattern_migrate.exe` + documentacao). `ResolveExpectedDigest`, `GithubProxy.CameFromMirror` e a troca atomica de `tools/` inalterados; a `v1.8.0` deixa de ser pin (vinda de mirror, agora e recusada).
- Mudancas de runtime da `v1.8.1`: `http_get`, `http_post`, `fetch_manifest_code` e `fetch_manifest_code_ex` existem so no `_ENV` privado de `<Steam>/config/stplug-in/manifest.lua` (`95bb9a2`); packs `<appid>.lua` veem `nil`. `manifest.lua` le um snapshot imutavel das bibliotecas, cada pack tem sua copia de `string` e `getmetatable("")` devolve `"locked"` (`974a525`). Quebras: global de outro arquivo so via `_G.nome`; extensao de `string` so como `string.x(s)`, nao `s:x()`.
- `manifest.lua` nao vem no `.zip` (e arquivo do usuario em `stplug-in`), entao nao ha o que extrair nem template para sobrescrever. Auditado: todo caminho de escrita da GUI monta `<appid>.lua` a partir do appid numerico (`LuaInstaller`, `LuaVault`, `ManifestBackupStore`, `DepotDownloaderService`, `GameCleanupService`) e toda varredura pula nomes nao numericos (`LuaInstaller.EnumerateInstalled`, `AppIdFromFileName`, Home), entao `manifest.lua` nunca e listado, copiado para backup, substituido nem apagado; a instalacao do motor so escreve os 4 arquivos do payload na raiz da Steam e `tools/` na pasta de estado.
- Sandbox e quebras de script: o unico gerador continua sendo `SteamLocalPackageExporter.BuildLua` (cabecalho `--`, `addappid`, `setManifestid`); `LuaInstaller` e `LuaEditor` so comentam/descomentam linhas. Nenhum `s:x()`, `_G.` ou `setmetatable`/`getmetatable` gerado. Os 85 `.lua` reais de `stplug-in` (somente leitura) usam so `addappid` (1.088), `setManifestid` (486), `addtoken` (53) e `seteticketurl` (1): nenhuma chamada de metodo, global de outro arquivo, `_G`, metatable ou `fetch_manifest_code*`; nao existe `manifest.lua` nesta maquina.
- `[cloud]` e `[[inject]]`: o `amethysttool.toml` da `v1.8.1` traz `[cloud] enabled = false` e nenhum `[[inject]]`; a GUI so edita `[compatibility] denuvo_aliases` e `[shadow] record`/`auto_migrate` (`AmethystToolConfig.SetBool` recusa qualquer outra secao). Botao "Limpar Cache de Conteudo (AppInfo)" intacto.

### Triagem do manifest (`LuaManifestValidator`)

- O motor `v1.8.0` expunha `http_get(url)` e `http_post(url, body)` a todo `.lua` que roda dentro do `steam.exe`, com qualquer URL; so o `manifest.lua` do usuario os usa (a `v1.8.1` restringe a ele). A triagem contava essas chamadas como "linha nao reconhecida" e instalava o arquivo. `http_get` e `http_post` entram na lista de recusa (identificador inteiro, sem diferenciar maiusculas), entao `myhttp_get_cache(1)` e comentarios `--` continuam aceitos. Com a `v1.8.1`, `fetch_manifest_code` e `fetch_manifest_code_ex` entram na mesma lista: o motor so os honra em `manifest.lua`, e um pack que os declara ou chama e recusado (`my_fetch_manifest_code_cache(1)`, `fetch_manifest_codes(1)`, comentarios e `addtoken`/`seteticketurl` seguem aceitos). Remedido com o validador da `v1.8.1` (`LuaManifestValidator` real, via reflexao, so leitura): 204 `.lua` (85 do `stplug-in` e 119 dos zips do cofre de backup), 0 recusados.
- Qualquer indexacao de `os`, `io`, `package` ou `debug` (`os.time`, `io.close`, `package.loaded`, `os["x"]`) e as chamadas sem parenteses a `load`/`loadstring` (`load[[...]]`, `load"..."`) tambem sao recusadas, como o sandbox da `v1.8.0` ja faria no motor. Vale para instalacao, backup e restauracao (`LuaInstaller.WriteLua`, `ManifestBackupPolicy`, `FixAnalyzer`). Antes de checar os identificadores a triagem le o texto como o interpretador (`Blank`): remove comentarios `--` e `--[==[ ]==]` e esvazia o conteudo de `"..."`, `'...'` e `[[...]]`. O corte no primeiro `--` deixava passar `--[[x]] http_get(u)` e `local s = "--" http_get(u)`, e rejeitava URLs como `https://io.example.com`. `_ENV`, `getfenv` e `setfenv` entram na lista (`_ENV["http_".."get"]`). E uma lista de recusa, nao um sandbox: nomes montados em tempo de execucao continuam sendo do motor. Medido de verdade (`LuaManifestValidator` real, via reflexao, so leitura): 202 `.lua` (84 do `stplug-in` e os dos zips do cofre de backup), 0 recusados. Nenhuma chave nova nos 30 `.resx`.

### Fixes do upstream (`madoiscool/LuaTools` `e2f3c79`)

- `WorkingDirectory`: `SteamService.SteamStartInfo` inicia o `steam.exe` na pasta da Steam e `ShellOpenStartInfo` abre URLs/pastas com `Environment.SystemDirectory`; antes o filho herdava a pasta de instalacao do Velopack e a Steam a mantinha aberta, travando update e desinstalacao.
- `UpdateCheckResult` (`NotInstalled`/`UpToDate`/`Ready`/`Failed`): `UpdateService.CheckAndStageAsync` devolve o resultado e o About mostra `About_Check_Failed` quando nenhum repositorio respondeu, em vez de "voce esta na versao mais recente".

### Aba Adicionar (redesign)

- Spotlight: `AddSpotlightCard` mostra o mais vendido #1 com capa, selo `Top #N`, App ID copiavel, selo de status local e o CTA "Selecionar este jogo"; `‹`/`›` circulam pelos 5 primeiros (`SpotlightCount`). As faixas Mais vendidos e Lancamentos perdem a barra horizontal (`Hidden`) e ganham `‹`/`›` no cabecalho, que rolam uma pagina com `DoubleAnimation` de 240 ms (salto direto com animacoes reduzidas) e se desabilitam nas pontas. Os cards ganham selo de status, chip de App ID e borda de destaque com foco de teclado.
- Status local: `LuaInstaller.InstalledAppIds` (listagem do `stplug-in`) e `ManifestBackupService.LocalPackageAppIds` (so os pacotes do proprio cofre, cache de 60 s; os da fonte custom seguem com o selo de origem "Custom") viram dois `HashSet<long>` em memoria, recarregados ao abrir a pagina e apos carregar as vitrines; cada `LuaInstaller.Installed` marca o appid como instalado na hora, e uma instalacao que cai durante uma releitura nao e apagada por ela. Selos `Instalado` / `No cofre offline` nos cards, nos resultados e no card de resolucao direta (que mostra `Novo` quando nao ha nenhum dos dois). Nenhum dado sai da maquina.
- Busca unificada: o `×` e o chip do modo detectado (`App ID` para 5+ digitos, `Link Steam` para `/app/<id>`, `Nome do jogo` no resto) ficam dentro da borda da caixa, que reserva o padding a direita; o modo vai para o `HelpText` de acessibilidade. Linhas de resultado com capa, selo, pilula de App ID (copia com toast, e avisa se a area de transferencia estiver ocupada), loja (`steam://store/<id>`, o mesmo esquema da aba Gerenciar) e selecionar. Busca por nome sem resultado mostra o estado vazio com a sugestao de importar `.zip`/`.lua` ou colar com `Ctrl+V`, e a dropzone volta.
- Pacotes offline: miniatura do cache local de capas (sem buscar na rede) ou icone de arquivo, selo explicito `completo (lua + manifests)` / `so .lua` (zip solto de fonte custom, cujo tipo nao se sabe sem abrir, fica sem selo: `LocalPackageHit.KindKnown`), e margem a direita para o Instalar nao encostar na barra de rolagem.
- Dropzone: inalterada (badge unico `Ctrl+V` e "Procurar arquivos..."); aparece so sem busca ou selecao ativa e entra com fade/slide ao voltar.
- `DownloadView.xaml` ficou em 693 linhas com a extracao de `AddSpotlightCard`, `AddSourcesSection` e `AddResultBanners`. Tokens novos so em `Spacing.xaml` (`SpaceRight4`, `SpaceWrapGap8`) e estilos `BadgePillStyle`, `OwnershipBadgeStyle` e `AppIdPillStyle`; tetos `DesignFoundationTests` seguem 1 / 52 / 2. 11 chaves novas nos 30 `.resx` (956 por arquivo, 0 pendentes).

### Testes

- `/csharp-review`: Approve (0 CRITICAL/HIGH). MEDIA corrigida na causa: `AmethystToolConfig.SetBool` lanca `ArgumentOutOfRangeException` para qualquer secao alem de `compatibility`/`shadow` (a varredura de texto nao pegava `[{section}]` montado em runtime). BAIXAS corrigidas: caso de backup so `.lua` com linhas carregadas, regex do sandbox pega `_G.os`, `require "x"` e `load[[...]]`, e `SteamService.RevealInExplorer` tambem usa `WorkingDirectory = Environment.SystemDirectory` (saiu da lista de excecoes). Mantidas: `NotInstalled` exibido como atualizado no About (a string `About_Check_Disabled` fala de `AppUpdateRepos` e nao serve para build de `dotnet run`/zip; pede chave nova nos 30 `.resx`) e o sentinela `index < 0` de `StageFirstAsync`.
- `/csharp-review` do bloqueio de `http_get`/`http_post`: 0 CRITICAL. ALTA corrigida: o corte no primeiro `--` deixava passar `--[[x]] http_get(u)` e `"--" http_get(u)` (leitor lexico `Strip`). MEDIAS corrigidas: falso positivo em URLs/prosa (a regex de bibliotecas le a visao com strings esvaziadas), `_ENV`/`getfenv`/`setfenv` na lista, e teste de nao-falso-positivo que so exercitava comentarios (agora linhas vivas). BAIXA corrigida: regex sem `loadstring` redundante e texto do changelog sem promessa nao medida. Uma regressao pegou o `FixAnalyzerTests.ObfuscationBlock_ExplainsThatItWasHidden`: o desofuscador junta `"os" .. ".execute"` num literal, entao a lista de nomes continua vendo o conteudo das strings; so a regex de bibliotecas usa a visao esvaziada.
- Novos: `AmethystEngine180SandboxTests` (guarda do regex de APIs removidas, saida de `BuildLua` so com chamadas do motor, linhas carregadas preservadas, `SetBool` recusando `cloud`/`inject`, nenhum `[cloud]`/`[[inject]]` em `src/`), `UpstreamPortTests` e `The_1_10_1_entry_names_what_that_release_was_about`. Total 3.718 (3.682 antes do bloqueio de `http_get`/`http_post`; +36 casos em `LuaManifestValidatorTests`, incluindo os contornos por comentario e string). Testes de pin em `AmethystEngine170Tests` movidos para `v1.8.1` (release futura de exemplo segue `v1.9.0`; `v1.8.0` vinda de mirror passa a ser recusada).
- `AmethystTool v1.8.1`: `LuaManifestValidatorTests` ganha `Rejects_manifest_code_callbacks_that_v181_honours_only_in_manifest_lua` (6 casos) e o teste de nao-falso-positivo de `fetch_manifest_code*`; `AmethystEngine180SandboxTests` ganha `Manifest_lua_the_v181_engine_trusts_is_never_parsed_or_listed_as_a_game`; `InstallZipTests` ganha `A_manifest_lua_inside_a_pack_zip_never_reaches_stplug_in`; o teste de instalacao de `AmethystEngine170Tests` leva `manifest.lua` plantado na raiz e em `config/stplug-in/` do zip e confere que o `manifest.lua` do usuario sai byte a byte igual. Total 3.728 (3.718 + 10).
- `/csharp-review` do upgrade `v1.8.1`: Approve (0 CRITICAL/HIGH). MEDIA corrigida: o teste de preservacao usava um zip sem `manifest.lua` e nao travava a allowlist `PayloadFiles` (agora o zip planta dois). BAIXAS corrigidas: o caminho de escrita (`InstallZip`) ganhou teste proprio para `manifest.lua`, nome do teste de varredura ajustado ao que cobre, e o doc da regex de bibliotecas fala do sandbox "v1.8.0 e posteriores". Mantida (pre-existente, fora do diff): `EnumerateInstalled` usa `long.TryParse` e `AppIdFromFileName` usa regex estrita, entao `"+480.lua"` e listado como 480; nao afeta `manifest.lua`.
- Redesign da aba Adicionar: `HomeAddAndPanelsUiTests.Discovery.cs` (classificacao App ID / link / nome, `PageTarget` dos pagers, status local que acompanha uma instalacao nova, ciclo do spotlight, copia de App ID com toast e area de transferencia ocupada, estado sem resultados e volta da dropzone, spotlight e pagers em 548 e 1068 px via `CompiledBaml`, caixa unificada com `×` e chip dentro da borda e linhas enriquecidas na `DownloadView` real, selos completo / so .lua) e `ManifestPackageExchangeTests.The_in_vault_badge_counts_only_the_users_own_vault_not_the_custom_source`; `ViewSplitTests` e `ViewLoadSmokeTests` cobrem os 3 controles extraidos. Total 3.769 (3.728 + 41). Tetos `DesignFoundationTests` 1 / 52 / 2 inalterados.
- `/csharp-review` do redesign: Approve (0 CRITICAL/HIGH/MEDIUM). 4 BAIXAS corrigidas: instalacao concluida durante a releitura do status nao e mais sobrescrita (`_installedDuringScan`), o pager com foco de teclado passa o foco ao irmao antes de se desabilitar na ponta, o selo "No cofre offline" conta so o cofre do usuario (a fonte custom segue com o selo "Custom") e o texto do changelog sobre quando o status e relido.

## 1.10.0 · 2026-12-04 (release publica)

Release publica que sucede a `v1.9.0`: consolida as builds internas `1.9.1`–`1.9.5` e fecha a auditoria pre-release do redesign do painel de detalhes, do backup de manifests e da aba Adicionar. Nenhuma request de rede nova, nenhuma URL nova, nenhum pacote NuGet novo.

### Destaques consolidados (1.9.1–1.9.5)

- Aparencia: paletas como swatches clicaveis, texto sobre acento escuro em contraste WCAG AA nas quatro paletas e selo Instalado legivel sobre qualquer capa (1.9.1).
- Atalhos: `Ctrl+1..8`, `Ctrl+,`, `Ctrl+K`, `F5`/`Ctrl+R`, `Ctrl+V` (colar `.zip`/`.lua`/`.manifest` na aba Adicionar), `Esc` e o guia `F1`, todos bloqueados sob modal (1.9.1, 1.9.2, 1.9.4).
- Gerenciar, Depots e Correcoes: ordenacao estavel, botao `x` de limpar busca, contador `filtrados / total`, Copiar AppID e Abrir pasta do jogo; guia "Faca seu fix" em Correcoes (1.9.1, 1.9.2).
- `AmethystTool v1.7.0` pinado por SHA-256 compilado (digest de mirror fora do pin recusado), chaves `[shadow]` e pasta `tools` preservadas no upgrade (1.9.3).
- Gerador local da Steam ("Gerar pacote local"), promocao de backup so `.lua`, fallback de chave do `stplug-in` (1.9.4).
- Indice consolidado `manifest-index.json`, Fonte Customizada (BYOS, somente leitura), importacao em lote, cobertura "sem backup" + "Gerar faltantes" e busca/instalacao offline na aba Adicionar (1.9.5).
- Redesign do painel de detalhes (barra de 4 icones + `Expander` de ferramentas), das linhas do backup de manifests e dos cards de pacotes offline (1.9.5).

### Polimento final (1.10.0)

- Barra de titulo: o botao de atalhos (`ShortcutsHelpButton`) ficava 9,5 px abaixo dos botoes de legenda (barra de 48 px com `VerticalAlignment="Center"`, legenda 44x30 presa ao topo) e encostado no Minimizar, em janela normal e maximizada. Agora usa a altura (30 px) e o topo dos botoes de legenda e um respiro de 12 px (`SpaceRight12`, token novo em `Spacing.xaml`); `WM_NCHITTEST` segue `HTCLIENT` no botao e `HTCAPTION` na barra nos dois estados.
- Adicionar: botao `x` (`Common_ClearSearch`, `ClearButtonEnabled="False"`) igual a Gerenciar/Depots/Correcoes; a area "Ja tem os arquivos?" se recolhe enquanto a busca mostra resultados online ou offline e volta ao limpar a busca (ou quando um `Ctrl+V` tem resultado a mostrar); a dica solta de `Ctrl+V` abaixo da area virou um unico badge `Ctrl+V` ao lado de "Procurar arquivos..." (tooltip com a frase completa); "Pacotes offline" ganhou cabecalho com icone e contagem, separado 12 px da lista online.
- Carrosseis "Mais vendidos"/"Lancamentos": o primeiro card ficava em 0,0 do viewport e o anel de foco do teclado (desenhado no `AdornerLayer` recortado do `ScrollContentPresenter`) era cortado a esquerda e no topo; painel com `SpaceAll4` e cabecalho alinhado aos cards.
- Guia `F1`: nova linha `Ctrl+V` (`Shortcuts_Desc_Paste`, 30 `.resx`).
- Auditoria do lote do AGY: as linhas do backup de manifests punham os botoes num `WrapPanel` dentro de coluna `Auto` (largura infinita, nunca quebra) e espremiam a descricao a ~150 px em 560 px (de/ru com 5 linhas); agora texto em cima e acoes quebrando embaixo. A capa do painel de detalhes virou `ImageBrush` arredondado (o `Image` com `ClipToBounds` vazava os cantos do `RadiusLarge`).

### Testes

- Novos: `ShortcutsHelpButton_aligns_with_the_caption_buttons_keeps_a_gap_and_hit_tests_in_normal_and_maximized`, `KeyboardShortcutsOverlay_lists_the_localized_CtrlV_paste_shortcut` (en, pt-BR), `DownloadView_ClearSearch_HidesDropZoneDuringSearch_AndShowsCtrlVOnceInsideTheZone` (560/900, BAML compilado), `DownloadView_FeaturedStrip_LeavesRoomForTheFocusRing_AndAlignsHeaderWithCards` (548/1708) e `The_1_10_0_entry_is_the_public_release_that_consolidates_1_9_1_to_1_9_5`. Ampliado: largura das descricoes do backup de manifests (+ `de` a 560 px). Tetos do `DesignFoundationTests` mantidos em `1 / 52 / 2`.

## 1.9.5 · 2026-12-04 (build interna, sem tag nem release)

Build interna sobre a `v1.9.0` publica (que segue como `Latest`). Fecha o segundo pilar pos-Hubcap: trocar pacotes entre cofres e instalar sem rede, com pasta em nuvem segura. Nenhuma request de rede nova, nenhuma URL nova, nenhum pacote NuGet novo.

### Backup de manifests: exportar indice e sincronizacao automatica

- Botao "Exportar indice" grava `manifest-index.json` na raiz do cofre (`AtomicFile.WriteAllBytes`, `inPlaceFallback: false`): `schemaVersion` 1, `generatedAtUtc` e `entries` ordenadas por AppID com `appId`, `gameName`, `kind` (`complete`/`lua-only`), `depotCount`, `zipFileName` (`<id>/<id>.zip`), `zipSizeBytes`, `zipSha256` e `updatedAtUtc`. Cada zip passa pelo gate do restore (`ManifestBackupStore.ArchiveProblem`, SHA-256 do `metadata.json`) antes de entrar; o que nao verifica fica fora e e contado como recusado. Nunca leva `DecryptionKey`, `addtoken` nem texto do lua. Roda fora da UI, serializado com as outras passadas do backup, com retorno inline (`LiveSetting=Polite`).
- Quando `manifest-index.json` ja existe no cofre, qualquer gravacao bem-sucedida no cofre (`BackupOne`, `BackupGenerated`, `SteamLocalPackageExporter`, `ImportFolder`, `GenerateMissing` e `BackupAll`, que tambem poda pastas removidas) atualiza atomicamente o indice por metadados (sem hidratar zips em nuvem e sem criar o arquivo se ainda nao foi exportado); se o arquivo estiver bloqueado no momento, a operacao principal segue integra, o indice existente e preservado e um `WARN` limpo vai ao log.

### Fonte customizada (somente leitura)

- Configuracoes › Backup de manifests ganha "Fonte customizada" (Procurar…/Limpar com `CanExecute` reativo, `CustomSourceDirectory` em `settings.json`). Aceita so caminho absoluto existente, que nao seja link e que nao se sobreponha a pasta do backup (validacao bidirecional em `TrySetFolder` e `TrySetCustomSource`). Layout de cofre (`<id>\<id>.zip` + `metadata.json`) ou zips soltos `<appid>.zip`; `manifest-index.json`, quando existe, manda (indice ilegivel, link, `kind`/`depotCount`/`zipSizeBytes` invalidos ou entrada ausente = recusa fail-closed na listagem e na instalacao).
- A busca da aba Adicionar lista, ao lado dos resultados online e nunca no lugar deles, os pacotes do Backup Local e da Fonte Customizada por nome ou AppID, com selo de origem, tooltip e botao Instalar (limpa matches offline ao selecionar/semear jogo; status de falha em `DangerBrush`). Funciona com Hubcap fora do ar ou sem chave. Catalogo em cache de 60 s, lido fora da UI e invalidado apos escrita/exportacao/troca de modo ou pasta.
- Instalar copia o zip para o staging, fixa a copia (`AssetIntegrity.OpenPinned`), valida a pasta/fonte fora da thread de UI (`Task.Run`) e so chama o `LuaInstaller` se a copia bater com o SHA-256 do indice/`metadata.json`, passar no gate do cofre e no `LuaInstaller.DroppedZipProblem`. Qualquer divergencia nao instala nada; a pasta de origem nunca e escrita. Backup Local reusa o restore verificado existente.

### Importar pasta e cobertura

- "Importar pasta…" valida `manifest-index.json` (se presente e corrompido/link, recusa o lote inteiro fail-closed), exige `metadata.json` valido em subpastas `<appid>\<appid>.zip`, exige acordo entre layout e `zipFileName` do indice, fixa a copia via `AssetIntegrity.OpenPinned`, valida SHA-256 + `DroppedZipProblem` + gate do cofre e grava pelo `ManifestBackupStore.BackupGenerated`: jogo novo e importado, backup so-lua e promovido quando o pacote traz manifests dos depots que ele declara, backup com manifests e mantido. Resultado inline: "X importados, Y promovidos, Z ja existentes, W recusados". Importar o cofre nele mesmo (ou pasta que o contem) e recusado.
- Verificar agora tambem cruza os jogos instalados (`appmanifest` com `StateFlags` instalado) com o cofre fora da thread de UI e informa "N sem backup"; o botao "Gerar faltantes" gera os pacotes com o `SteamLocalPackageExporter`, jogo a jogo, sem chave no log. Controles em `SettingsManifestBackupSection` usam `WrapPanel` + `SpaceAll4` + `HelpText` sem corte a 560 px.

### Testes

- Novo: `ManifestPackageExchangeTests` (indice ordenado com SHA exato e tipos, zip rasgado fora do indice, sem chave nem lua no indice, cofre ausente, `zipFileName` nao canonico / `kind` / contagens invalidos invalidam o indice inteiro, auto-sync de `manifest-index.json` em `BackupOne`/`BackupGenerated`/promocao/`ImportFolder`/`BackupAll` sem criar quando ausente e preservado sob lock com `WARN` no log, recusa fail-closed de indice corrompido em `ImportFolder` e `ListCustomSource`, recusa sem `metadata.json` e layout divergente, busca por nome/AppID com origem, zips soltos, staging verificado, digest adulterado, zip trocado depois do indice, payload `.exe`, instalacao pela fonte sem escrever nela, pacote adulterado sem instalar nada, sobreposicao bidirecional de pastas, `ClearCustomSourceCommand.CanExecute`, invalidacao do catalogo offline, totais da importacao, `metadata.json` divergente, so-lua sobre so-lua mantido, auto-importacao recusada, cobertura e geracao dos faltantes sem chave no log). Ampliados: `HomeAddAndPanelsUiTests` (busca/instalacao offline, limpeza em `SeedSearch`, `DangerBrush` em falha e wrap sem corte a 560 px), `ViewSplitTests`, `ChangelogTests`. Controles criticos provados por mutacao (auto-sync `manifest-index.json`, recusa de indice corrompido na importacao, guarda bidirecional de sobreposicao).

## 1.9.4 · 2026-12-04 (build interna, sem tag nem release)

Build interna sobre a `v1.9.0` publica (que segue como `Latest`). O criador do Hubcap anunciou que para de adicionar jogos/DLCs em 2027-01-01 (API legada segue no ar): a integracao Hubcap fica intacta e o app ganha caminhos que nao dependem dela. Nenhuma request de rede nova, nenhum pacote NuGet novo.

### Adicionar: colar pacote com Ctrl+V

- `Ctrl+V` na aba Adicionar encaminha a lista de arquivos da area de transferencia (`FileDropList`) ao mesmo fluxo do arrastar-e-soltar. Modificador exato, sem repeticao, bloqueado sob modal/overlay (`ComponentDispatcher.IsThreadModal` + `MainWindow.HasOpenOverlay`). Texto puro nunca e interceptado: colar na busca continua igual. Dica discreta abaixo da area de soltar.
- Zips entregues pelo usuario (soltar, Procurar, `Ctrl+V`) passam por `LuaInstaller.DroppedZipProblem`: `.exe`/`.dll`/`.bat`, caminho absoluto ou que escapa da raiz e entrada symlink Unix recusam o zip inteiro (`Drop_Err_ZipRefused`). Pasta-raiz embrulhando e `.txt`/`.md`/`.url` extras (pacotes do Discord) seguem aceitos. Funciona com AppID fora do Hubcap; o backup de manifests continua recebendo o zip quando ligado.

### Gerenciar: Gerar pacote local

- Botao "Gerar pacote local" no detalhe do jogo. `SteamLocalPackageExporter` le, so leitura e sem rede, `appmanifest_<AppID>.acf` (`InstalledDepots`), `depotcache\<depot>_<gid>.manifest` (`ManifestFile.IsIntact`) e a `DecryptionKey` de `config\config.vdf` (parser existente `SteamConfigVdf`). Fail-closed: depot malformado, manifest ausente/danificado ou chave ausente nao grava nada e diz qual depot falta.
- Saida no formato do backup de manifests (`ManifestBackupStore.BackupGenerated`): `<AppID>.zip` + `metadata.json` atomicos, aceitos pelo mesmo gate SHA-256 do restore (`StageVerifiedRestore`). Backup desligado = mensagem clara, nada gravado.
- O store reconfere cada manifest fixado ANTES de escrever (a Steam pode trocar o manifest entre a checagem e a escrita): pacote parcial nunca e commitado. `config.vdf` ilegivel = `SteamNotFound`, nao "chave ausente". O motivo de uma falha de escrita vai para o log (texto fixo ou I/O, nunca o lua). Em Ctrl+V dentro de um campo de texto, se a area de transferencia tem texto alem dos arquivos, o texto vence.
- Fallback de chave: jogo instalado por lua nao tem a chave no `config.vdf`. Para depot sem chave la, o gerador le `config\stplug-in\<AppID>.lua` (caminho montado do AppID numerico, symlink recusado) e aproveita so `addappid(depot, 1, "<64 hex>")` ativos (`LuaFileParser` + `SteamConfigVdf.IsValidPair`): linha comentada com `--`, chave curta ou nao-hex nao conta. `config.vdf` continua vencendo; sem chave nas duas fontes = `MissingKey`, nada gravado.
- Promocao de backup so-lua: se o cofre tem um backup sem `.manifest` (`ManifestBackupStore.ReadLuaOnlyBackup`, que exige o gate SHA-256), o pacote completo o substitui atomicamente e copia, literalmente, toda linha desse lua que nao fala de um id que o pacote declara (DLCs, `addtoken`, chaves e pins de depots que o PC nao instalou, linhas desligadas), sob `-- Kept from the earlier lua-only backup`; linhas sobre depots instalados (mesmo com sintaxe que o parser nao casa, como `;` no fim) sao substituidas pela chave e pelo pin deste PC. Linha que mistura id declarado e outro, backup que ja tem manifests ou backup que nao verifica = mantido (`ExistingBackup`). Pacote identico segue aceito, inclusive reexportar sobre a propria promocao.
- Chaves de depot nunca vao para o log nem para mensagens. Ressalva: pasta de backup em nuvem sincronizada sobe o zip com as chaves (mesma exposicao dos backups de lua do Hubcap, decisao M5).

### Gerenciar: acoes do detalhe sem corte

- As quatro acoes rapidas do detalhe do jogo (loja, Steam, pasta, copiar AppID) saem da grade 2x2 e viram botoes de largura total: na largura de 380 px do painel, "Abrir pagina da loja" (pt-BR) e rotulos mais longos (bg, ru...) eram cortados. Teto de margem/padding do `DesignFoundationTests` cai de 58 para 54.

### Testes

- Novo: `SteamLocalPackageExporterTests` (pacote aceito pelo gate do restore, indice, manifest ausente/danificado, manifest que some antes da escrita, backup existente mantido, backup so-lua completado mantendo DLCs, `addtoken`, chaves e pins extras e linhas desligadas e reexportado sem conflito, backup so-lua com linha mista ou adulterado mantido, chave vinda do lua do `stplug-in` com `config.vdf` vencendo, chave comentada/curta/nao-hex ignorada, chave ausente, `config.vdf` ilegivel, ACF malformado, Steam so leitura, log e mensagens sem chave, backup desligado, mensagens localizadas). Ampliados: `DropInstallTests` (zip do Discord, `.exe`/`.dll`/`.bat`/`../`/`C:/`, symlink, guarda do `Ctrl+V`), `ChangelogTests`, `GameCleanupAndDepotsUiTests` (rotulos das acoes do detalhe sem corte de layout nas 30 culturas). Suite: 3.599 testes; controles novos provados por mutacao.

## 1.9.3 · 2026-12-02 (build interna, sem tag nem release)

Build interna sobre a `v1.9.0` publica (que segue como `Latest`), pareada com o motor `AmethystTool v1.7.0`. Nenhuma request de rede nova, nenhum pacote NuGet novo.

### AmethystTool v1.7.0: pin SHA-256 fail-closed

- `AppConfig.AmethystToolPinnedTag = "v1.7.0"`, `AmethystToolPinnedAssetName = "AmethystTool-v1.7.0.zip"` e `AmethystToolPinnedSha256 = d6bce991...7adaa8b` (oficial `D6BCE9919682AA2AEFDFF2A64C9FC2AB7287DED607399093BD4AC899D7ADAA8B`).
- `AmethystToolService.ResolveExpectedDigest`: para a tag `v1.7.0` (comparada sem o prefixo `v`, entao `1.7.0`/`V1.7.0` tambem) ou o asset `AmethystTool-v1.7.0.zip` (case-insensitive), o hash esperado e SEMPRE o pin compilado, mesmo com `digest` vazio ou adulterado no JSON. Releases futuras seguem exigindo `digest` publicado bem-formado (`AssetIntegrity.ParseDigest`, fail-closed).
- `InstallAsync` verifica os bytes do stream fixado (`AssetIntegrity.OpenPinned` + `MatchesStream`, agora `[NotNullWhen(true)]`) e extrai DESSE stream; mismatch aborta antes de qualquer extracao e o temp e removido.
- `GetStatusAsync` compara tags sem o prefixo `v`: um mirror que reporta `1.7.0` nao marca `v1.7.0` como desatualizada para sempre.
- Protecao contra mirror de API: `GithubProxy.SendAsync` marca respostas vindas de mirror (`GithubProxy.CameFromMirror`) e `AmethystToolService` recusa antes do download qualquer release fora do pin `v1.7.0`/`1.7.0` cujo JSON tenha vindo de mirror (quem depende de mirror permanece na `v1.7.0` ate o pin subir).

### Switches `[shadow] record` e `auto_migrate`

- Escrita cirurgica e atomica no `amethysttool.toml` (comentarios, espacos e outras secoes preservados); `CarriedSettings` carrega `denuvo_aliases`, `record` e `auto_migrate` atraves de upgrade `v1.6.0` -> `v1.7.0` e reinstalacao.

### Pasta `tools/` (`version_pin.exe`, `pattern_migrate.exe`)

- Extracao so da allow-list, com `/` e `\` tratados igual, rejeicao de entradas symlink Unix (`S_IFLNK`), reparse points no staging e contencao via `FixAnalyzer.IsContained`.
- Upgrade troca o conjunto inteiro: o novo e montado em `tools.new` e entra por rename, o antigo sai por rename para `tools.old`. Um CLI ainda em execucao faz o rename falhar por inteiro e o conjunto anterior fica intacto (antes, `Directory.Delete` parava no meio e deixava uma mistura das duas versoes). CLIs que a release nova nao traz somem com a pasta aposentada. Um crash entre os dois renames e recuperado na execucao seguinte (`tools.old` volta antes de qualquer limpeza) e `tools.old` nunca e apagada enquanto for a unica copia.

### Limpar Cache

- O botao "Limpar Cache de Conteudo (AppInfo)" de Configuracoes -> Backups segue presente e ganhou `AutomationProperties.Name`. O `ModeView` nao tem (e nunca teve) botao proprio de cache do motor.

### Testes

- Novo: `AmethystEngine170Tests` (pin `v1.7.0`/`1.7.0`, protecao `GithubProxy.CameFromMirror` e recusa pre-download fora do pin, mismatch com digest forjado, badge `HasModeUpdate`, botao AppInfo, switches `[shadow]` ao vivo + upgrade, extracao de `tools/` com `/` e `\`, zip-slip, symlink, upgrade com CLI bloqueado). Ampliado: `ChangelogTests`.

## 1.9.2 · 2026-12-02 (build interna, sem tag nem release)

Build interna sobre a `v1.9.0` publica (que segue como `Latest`). Nenhuma request de rede nova, nenhum pacote NuGet novo.

### Correcoes: ordenacao, limpar busca e contador

- Seletor de ordenacao na barra de busca (Instalados primeiro, Nome A-Z/Z-A, App ID), mesmas opcoes de `ManageViewModel`. `FixesViewModel.SortGames` e puro: so campos em memoria do card, desempate `ParsedAppId` + `AppId`, zero I/O.
- Botao `x` (`Common_ClearSearch`) ao lado da busca, visivel so com texto; contador `filtrados / total` (`FilterCountBadge`, `LiveSetting=Polite`) visivel so com busca, tag ou "meus jogos" ativos, atualizado ao filtrar, ao concluir um fix (`OnFixJobFinished`) e ao reverter.

### Gerenciar e Depots: Copiar App ID e Abrir pasta do jogo

- Copiar App ID em 1 clique com confirmacao inline (`QuickActionFeedback`, `LiveSetting=Polite`); area de transferencia ocupada (`ExternalException`) vira aviso, nunca crash.
- Abrir pasta do jogo: `GameFolderPolicy` fail-closed aceita so pasta existente dentro de `steamapps\common\<InstallDir>` (nunca a propria `common`, nem `common2`), rejeita relativo, `..`/`.`, UNC/`\\?\`, URL, ADS (`:`), aspas, curingas, `<>`, ponto/espaco final e nomes reservados (`CON`, `NUL`, `COM1`, `LPT9`...). Revalida antes de abrir e chama `explorer.exe` com `UseShellExecute=false` + `ArgumentList`. Botao desabilitado com tooltip (`ShowOnDisabled`) quando a pasta nao existe; resolucao assincrona com token contra troca rapida de jogo em Depots.

### Atalhos: F5 / Ctrl+R e guia F1

- `F5` / `Ctrl+R` (modificador exato, sem repeticao) atualizam a aba ativa via `IRefreshableView` (Inicio, Downloads, Gerenciar, Depots, Correcoes) so quando o `RefreshCommand` pode executar; bloqueados sob modal, onboarding ou overlay.
- `F1` ou o botao de teclado na barra de titulo abre `KeyboardShortcutsOverlay` (modal escuro, `TabNavigation=Cycle`); fecha por `Esc`, `F1`, clique no fundo ou Fechar e devolve o foco. Teste com `WM_NCHITTEST` real: o botao em `TitleBar.TrailingContent` responde `HTCLIENT` (o WPF-UI 4.3 ja o exclui do `HTCAPTION`), o resto da barra segue arrastando a janela.

### Testes

- Novos/ampliados: `GameFolderPolicyTests`, `ShellShortcutsAndUpdateBadgesTests`, `FixesAndDownloadsUiTests`, `GameCleanupAndDepotsUiTests`, `ViewSplitTests`, `ViewLoadSmokeTests`, `ChangelogTests`.

## 1.9.1 · 2026-12-02 (build interna, sem tag nem release)

Build interna sobre a `v1.9.0` publica (que segue como `Latest`). Nenhuma request de rede nova, nenhum pacote NuGet novo.

### Aparencia: swatches de paleta e contraste WCAG AA

- `Configuracoes -> Aparencia`: o `ComboBox` + botao Aplicar vira um `ItemsControl` de cards (`AccentSwatchCardStyle`, `RadioButton` em `WrapPanel`) com miniatura da janela, do card, do preenchimento 600 e do destaque 400 de cada paleta (`ResourceKeyToBrushConverter` aceita chave de `Color`). Um clique aplica ao vivo e persiste (`SelectAccentCommand` -> `SelectedAccent`, sem disparo duplo); foco `DefaultControlFocusVisualStyle`, `AutomationProperties.Name` por card. Chave `Settings_Accent_Apply` removida dos 30 `.resx` (orfa).
- `TextOnAccentBrush` passa a usar o neutro mais profundo de cada paleta (`AccentPalette.OnAccentKey => Neutrals.DeepKey`, `*975Color`): branco sobre os 400 ficava entre 1,9:1 e 2,7:1; o 975 da 7,45:1 (Amethyst), 10,54:1 (Green), 7,52:1 (Red) e 9,48:1 (Charcoal). Usado so sobre `AccentBrush` (pills de Correcoes, flyout, `ViewModeToggle`).
- `SuccessScrimBrush` (selo "Instalado" em Gerenciar/Correcoes): `#CC16A34A` -> `#E6166534` (green-800 a 90%); texto branco >= 5,67:1 ate sobre capa branca.

### Atalhos

- `Ctrl+1..8` (linha de cima ou NumPad) navegam para os 8 itens da sidebar na ordem do menu (Inicio, Adicionar, Downloads, Gerenciar, Depots, Correcoes, Extensoes, Sobre); `Ctrl+,` abre Configuracoes. `Ctrl` exato, sem repeticao, bloqueados como `Ctrl+B`/`Ctrl+K` (modal, onboarding, overlay com `ScrimBrush`/`ScrimSoftBrush`).
- `Esc` (`ISearchFocusable.TryClearFocusedSearch`) limpa a busca focada e preenchida em Adicionar, Gerenciar, Depots e Correcoes, depois que overlays, flyouts e o dropdown de resultados ja tiveram prioridade; busca vazia ou foco fora dela deixa o `Esc` passar.

### Gerenciar e Depots: ordenacao, limpar busca e contador

- Ordenacao na barra de busca: Gerenciar ganha Nome (Z-A) e App ID (o seletor sai do painel de filtros); Depots ganha Nome (A-Z/Z-A), App ID e Adicionados recentemente. Desempate `.ThenBy(AppId)` em toda ordenacao, so com campos em memoria (zero I/O novo).
- Botao `x` (`Common_ClearSearch`) ao lado da busca, visivel so com texto; `ClearButtonEnabled="False"` no `ui:TextBox`.
- Contador `filtrados / total` (`PagedListViewModel.FilteredCount`) visivel so com busca ou filtro ativo, atualizado ao filtrar, limpar, recarregar e remover.

### Correcoes: guia "Faca seu fix"

- Botao no cabecalho abre `FixesMakeFixOverlay` (`ScrimBrush`, bloqueia os atalhos do shell): como o fix funciona, estrutura do `.zip` + `Get-FileHash`, validacao local com aviso de anti-cheat e envio para `ArthurS357/LuaTools-Catalog`. Fecha por `Esc` (prioridade sobre reverter, detalhe e busca), clique no fundo ou Fechar; o foco entra no guia ao abrir (`TabNavigation=Cycle`) e volta para o botao ao fechar.
- "Copiar modelo de envio" copia um modelo Markdown sem URL nem request; falha de area de transferencia (`ExternalException`) vira aviso, anunciado por `LiveSetting=Polite`.

### Testes

- `ThemeHost` aplica Amethyst ao subir e os testes de tema voltam a Amethyst em `finally`/`Dispose`: resultado independente da ordem.
- Novos/ampliados: `ShellShortcutsAndUpdateBadgesTests`, `FixesAndDownloadsUiTests`, `GameCleanupAndDepotsUiTests`, `ManageViewModelTests`, `SettingsPanelUiTests`, `AccentPaletteTests`, `ChangelogTests`.

## 1.9.0 · 2026-12-02

Release publica que consolida as builds internas 1.8.3-1.8.13 (ultima publica: 1.8.2), com destaque para o ciclo 1.8.10-1.8.13 (todos os paineis modernizados, `Extensoes` unificado, Configuracoes em 4 abas, sidebar recolhivel) e fecha o polimento do shell: botao de recolher expandido, atalhos `Ctrl+B`/`Ctrl+K` e pontos de atualizacao disponivel.

### Sidebar: botao de recolher expandido

- Recolhida (64 px): o botao de expandir segue identico, caixa 40 x 36 com `PanelLeftExpand24` centrado em 25 DIP (teste exige largura 40, altura 36, sem rotulo nem dica).
- Expandida (212 px): o `SidebarToggleButton` ocupa a linha (`Width=Auto`, `Stretch`, `SidebarToggleExpandedMargin` / `SidebarToggleExpandedPadding` em `Themes/Controls.xaml`): `PanelLeftContract24` na mesma celula de 40 px (dx <= 1 px entre estados), rotulo `Nav_Sidebar_Collapse` na coluna de texto dos `NavigationViewItem` (x = 45 DIP, dx <= 1 px) e dica `Ctrl+B` em pilula `ShortcutHintStyle` (`TextMutedBrush`, `SurfaceGhostBrush`, `RadiusSmall`). Hover `SurfaceTintBrush`, press `SurfaceActiveBrush`, foco `DefaultControlFocusVisualStyle`, `ToolTip` e `AutomationProperties.Name` preservados; rodape clicavel a 560 px.
- O template do `SidebarToggleButtonStyle` passa a respeitar `HorizontalContentAlignment`/`Padding`; os valores do estilo base nao mudaram.

### Atalhos globais

- `MainWindow.HandleShellShortcut` (via `PreviewKeyDown`, ignorando repeticao de tecla): so `Ctrl` exato + `B`/`K`; `Ctrl+C`/`V`/`A`/`X`/`Z` e qualquer outra combinacao passam intactos, e `e.Handled` so e marcado quando o atalho rodou.
- `Ctrl+B` executa `ToggleSidebarCommand` (persistido em `SettingsService.SidebarCollapsed`).
- `Ctrl+K`: nas paginas com busca (`ISearchFocusable` em `DownloadView`, `ManageView`, `BuildsView`, `FixesView`; caixa `SearchBox`) foca e seleciona o texto; nas demais navega para Adicionar e foca a busca quando a pagina termina de carregar (`ISearchFocusable.Focus` espera o `Loaded`). O shell so conhece a interface.
- Bloqueio: janela modal (`ComponentDispatcher.IsThreadModal`: `RemoveGameDialog`, `MessageBox`), onboarding aberto ou overlay de confirmacao visivel na pagina atual (`HasOpenOverlay`: camada visivel pintada com `ScrimBrush`, usado so por `ConfirmOverlay`, `AddOverwriteOverlay`, o overlay do Modo e o de reverter Correcoes, ou `ScrimSoftBrush`, usado so pelos flyouts de detalhe de Gerenciar e Correcoes).

### Pontos de atualizacao disponivel

- `AmethystToolService` e `PluginInstallerService` ganham `UpdateAvailabilityChanged`, disparado ao fim de cada `GetStatusAsync` (Home, pagina Plugin, card AmethystTool, auto-update ao abrir a Steam). Offline ou fonte ativa quebrada = `false`: nunca falso positivo.
- `ExtensionsViewModel` (`HasModeUpdate`, `HasPluginUpdate`, `HasAnyUpdate`, rotulos acessiveis) marshala para a UI; `MainViewModel` expoe `Extensions`, `HasAppUpdate` (via `UpdateService.UpdateReady`, so com update da GUI baixado e preparado), `ExtensionsNavLabel` e `AboutNavLabel`.
- Sidebar: slot `InfoBadge` nativo do `NavigationViewItem` com `NavUpdateBadgeStyle` (em `App.xaml` por ser `BasedOn` de `DotInfoBadgeStyle`, que o mantem fora do Tab (`Focusable`/`IsTabStop` falsos); a posicao vem do slot `PART_InfoBadge` e do gatilho em `IsPaneOpen`; template proprio = `Ellipse` 6 x 6 pintada por `Background` = `{DynamicResource AccentBrush}`): no canto do icone recolhido, centrado a direita expandido; icones sem deslocamento nos dois estados. Abas `Modo`/`Plugin`: `UpdateDotStyle` (`Ellipse` 8 x 8). `ToolTip` e `AutomationProperties.Name` viram "<item> · Update available" reaproveitando `Plugin_Badge_UpdateAvailable` (zero chave nova).
- Limpeza automatica: o refresh forcado que a instalacao/atualizacao ja faz republica `false`; o auto-update sem pagina (`AutoUpdateAsync`, Steam aberta ou `/check-updates`) publica `false` ao instalar com sucesso. `OnUi` sempre enfileira, entao os reports chegam a UI na ordem em que foram feitos.
- **Request nova (declarada):** uma consulta da release do AmethystTool no startup, so quando ele esta instalado; o card do Modo reaproveita o cache depois. O ponto do Sobre nao faz request propria: com `AppUpdateRepos` vazio (padrao do fork) nunca aparece. Nao existe ajuste `AutoCheckUpdates`.

### Quarta paleta: Preto acinzentado (`Charcoal`)

- `AccentPalette.Charcoal` (id persistido `"Charcoal"`, retrocompativel: `settings.json` antigo ou id desconhecido segue caindo em Amethyst). Superficies `Graphite*` (matiz 220, saturacao 8%, luminancia casada degrau a degrau com `Plum*`, como `Moss`/`Wine`): janela `#0C0C0E`, card `#141618`, overlay `#1B1D20`, inset `#25272B`, texto primario `#F0F1F2` (17,3:1).
- Destaque `Steel*` (prata-ardosia fria, matiz 214, sem roxo/verde/vermelho): 300 `#C4D0DF` (12,5:1 na janela), 400 `#A3B3C7` (9,2:1), 500 `#74859B` (5,2:1; 5,6:1 com texto preto do botao Primary do WPF-UI), 600 `#566881` (5,7:1 com branco).
- `TextOnAccentBrush` deixa de ser branco congelado (`{DynamicResource PureWhiteColor}`) e entra no repaint (`AccentPalette.OnAccentKey`): branco nas 3 paletas antigas, `Graphite975` (9,5:1) sobre o 400 prata do Charcoal, que nenhum 400 consegue servir com branco e ainda passar 4,5:1 na janela. O selo "Instalado" de Correcoes, que usava esse token sobre o verde de sucesso, passa a `White` como em Gerenciar.
- Configuracoes -> Aparencia: quarta opcao no seletor (`Settings_Accent_Charcoal`, 30 `.resx`; "Preto acinzentado" em pt-BR/pt-PT, "Charcoal" em ingles), aplicada ao vivo pelo botao Aplicar. Vidro: texto do shell segue AA sobre o pior fundo Acrylic (`#989898`) com `ShellAlpha` inalterado.
- Pills de Correcoes (toggle "Meus jogos", tags e tags do flyout): o gatilho `IsMouseOver` passa para ANTES do selecionado (como em `ViewModeToggle`), entao um pill selecionado sob o mouse continua preenchido com o destaque; antes o hover o trocava por `AccentTintStrongBrush` e, no Charcoal, o texto escuro ficava a ~1,3:1 (achado ALTO do `/csharp-review`).
- Testes: `AccentPaletteTests` (4 paletas, texto sobre destaque, matiz frio, distincao RGB, round-trip `settings.json` + arquivo legado, nenhum gatilho repinta o fundo depois do texto sobre destaque), `ThemeLiveSwitchTests` (Amethyst -> Charcoal -> Amethyst sem residuo; botao Primary e `ToggleSwitch` AA nos pinceis vivos), `WpfUiDerivedAccentTests`, `CompiledAppResourcesTests` (ponto de atualizacao >= 3:1 em toda paleta), `ExtensionsPanelUiTests`, `SettingsPanelUiTests`, `AccentApplyButtonTests`; helper `Wcag.Contrast` compartilhado.

### Testes

- `ShellShortcutsAndUpdateBadgesTests` (novo): status real do AmethystTool publica `true` e offline `false`; pontos seguem os servicos de qualquer thread e os rotulos dizem isso; atualizacao limpa os pontos (pela pagina e pelo `AutoUpdateAsync`); as 4 paginas com busca expoem `ISearchFocusable` e as 5 sem nao; `Ctrl+B`/`Ctrl+K` em qualquer pagina e bloqueados sob overlay/onboarding; overlay (`ScrimBrush` ou `ScrimSoftBrush`) so conta enquanto visivel.
- `SidebarCollapseTests`: botao recolhido 40 x 36 sem rotulo, expandido > 150 px com rotulo na coluna do texto e dica dentro do botao, pontos visiveis em `AccentBrush` dentro do item sem mover icones (64 e 212 px).
- `ChangelogTests`: `AppVersion.Current == "1.9.0"` e entrada 1.9.0.
- **Crash de startup corrigido antes da publicacao:** o primeiro pacote local da 1.9.0 nao abria (`XamlParseException`: `Style.Resources` -> `InvalidCastException` em `MainWindow.InitializeComponent`). O alias `<StaticResource>` do pincel de severidade dentro de `<Style.Resources>` vira o VALOR da propriedade no BAML compilado (no parser de texto vira item do dicionario), e no topo do dicionario diferido desloca a tabela de chaves. Trocado por template proprio sem alias.
- `CompiledBaml` (em testes) passa a carregar o `app.baml` no `ThemeHost` e as views no `ViewLoadSmokeTests`/`GameCleanupAndDepotsUiTests` via `Baml2006Reader` + loader do WPF, substituindo `XamlReader.Parse` do fonte (que deixava os 3.415 testes passarem com o app quebrado). `CompiledAppResourcesTests` materializa todo recurso do `App.xaml` e dos `Themes/*.xaml` e verifica o ponto em `AccentBrush` (vermelho com o XAML antigo, verde com o novo).
- 3.457 / 3.457 verdes (3.417 + 40 da paleta Charcoal); `DesignFoundationTests` segue em `1 / 59 / 2`; 30 `.resx` x 870 chaves, `PENDING_TRANSLATION = 0`.
## 1.8.13 · 2026-11-29 (build interna, sem tag nem release)

Toggle da sidebar com icone de painel alinhado ao trilho e painel Adicionar modernizado: `DropZone` compacta inline, capas de ponta a ponta com cantos realmente arredondados e cards elevados. So existe na `main` e em pacote local; a proxima versao publica e a 1.9.0.

### Sidebar recolhivel

- `SidebarToggleIcon` troca `Navigation24` por `PanelLeftContract24` (expandida) / `PanelLeftExpand24` (recolhida) via `DataTrigger` em `IsSidebarCollapsed`.
- `SidebarToggleButtonStyle` ganha `Margin="1,4,0,4"` e o `PaneHeader` perde margens proprias: centro do icone em 25 DIP, o mesmo do icone do `NavigationViewItem`, em 64 px e 212 px (medido dx = 0,00; teste exige dx <= 1 px e nenhum salto entre larguras). Sem borda, hover `SurfaceTintBrush`, press `SurfaceActiveBrush`, anel `DefaultControlFocusVisualStyle`.

### Adicionar

- **`DropZone.IsCompact`** (`DependencyProperty`, padrao `false`): barra horizontal inline (icone, titulo, dica de link, `Procurar arquivos...`) logo abaixo da busca, dentro do mesmo card; a Home segue com a caixa vertical. Os gatilhos usam `AncestorType={x:Type local:DropZone}` em vez de `UserControl`, e so a linha de resultado da caixa visivel e live region (`StandardResultTextStyle` / `CompactResultTextStyle`): a caixa recolhida tambem recebe `Loaded`, e o leitor de tela ouviria cada resultado duas vezes. Arrastar e soltar, realce de arraste, botao de procurar e `AutomationProperties.Name` cobertos nos dois modos.
- **Capas de ponta a ponta** em *Mais vendidos* e *Lancamentos*: `CardTopCoverStyle` / `CardTopCoverArtStyle` desenham a arte como `ImageBrush` (`UniformToFill`) num `Border` com cantos superiores de 11 px (= `RadiusLarge` 12 - traco de 1 px). `Border.CornerRadius` nao recorta um `<Image>` filho no WPF e `ClipToBounds` e retangular, por isso o `ClipToBounds` inocuo saiu.
- **Capa de Detalhes e miniaturas da busca:** a arte tambem e `ImageBrush` num `Border` arredondado (`RadiusMedium` / `RadiusSmall`); na capa de Detalhes o traco de 1 px e desenhado por cima com o mesmo raio.
- Detalhes + `FastFetch` + botao Buscar num unico card; fontes de manifesto, `AddDlcSection` (cabecalho com icone, divisores) e erro (banner com icone) elevados. Virtualizacao (`SearchResultsList`, `TopSellersList`, `NewReleasesList`, `DlcDepotList` com `MaxHeight="240"`), hover suave, guarda `press + release`, `Escape` e `CoverCache` intactos.
- **`AddOverwriteOverlay`:** o dialogo passa de 480 para ate 520 px com `MaxWidth="520"` + `Stretch` (nao `Width` fixo); na largura minima com a sidebar aberta (760 - 212 = 548 px) ele encolhe para 500 px e continua cabendo com as margens de 24 px. `OpenSteamDbCommand` via `ElementName=Root` resolve dentro do `DataTemplate` (coberto por teste).

### Testes

- Novos: alinhamento do toggle com dx <= 1 px, `DropZone` nos dois modos (uma caixa visivel, botao focavel, realce de arraste, um unico anuncio de resultado), capas e miniaturas sem `<Image>` cru e com raio aninhado, dialogo de sobrescrita a 548 px e 1000 px.
- `DesignFoundationTests` segue em `1 / 59 / 2`.

## 1.8.12 · 2026-11-29 (build interna, sem tag nem release)

Inicio enxuto com recentes em destaque, sidebar recolhivel limpa, barra de abas compartilhada de alto contraste em Configuracoes e painel unificado `Extensoes` reunindo Modo e Plugin repaginados. So existe na `main` e em pacote local; a proxima versao publica e a 1.9.0.

### Inicio

- **Sem a grade 3x3 de Acoes rapidas:** botao discreto `+ Adicionar` ao lado de `Atualizar` e *Adicionados recentemente* logo abaixo do card de ambiente, antes da zona de arrastar e soltar.
- Comandos mortos removidos (`OpenBuilds`, `OpenFixes` e os ganchos `NavigateToBuilds`/`NavigateToFixes` da Home), junto das 9 chaves de texto da grade (`Home_QuickActions`, `Home_Action_*`, `Mode_Title`, `Plugin_Title`).

### Sidebar recolhivel

- Sem logo nem titulo duplicados no `PaneHeader` e sem a bolinha verde no rodape recolhido; um unico `SidebarToggleButtonStyle` (`Navigation24`, sem borda, anel de foco do WPF-UI) alinhado a coluna dos icones em 212 px e 64 px, com `ToolTip` e `AutomationProperties.Name` dinamicos.
- `MainViewModel.IsRealUser`, que so alimentava a bolinha, foi removido.

### Configuracoes

- `TabBarContainerStyle` + `TabBarItemStyle` reutilizaveis em `Themes/Controls.xaml`: texto e `SymbolIcon` em `TextPrimaryBrush` (aba ativa, com sublinhado do acento) e `TextSecondaryBrush` (inativa) nas 3 paletas e apos troca de acento ao vivo; `ShowLoginRequired` continua forcando a aba Geral.

### Extensoes (Modo + Plugin)

- `ExtensionsView` hospeda `ModeView` e `PluginView` (singletons) em duas abas (`GroupName` proprio); `ExtensionsNavItem` substitui os dois itens antigos (8 itens principais) e os atalhos da Home abrem a aba certa.
- A aba oculta nao toca a rede; trocar de aba repetidamente junta a carga ja em voo (`PluginViewModel.LoadAsync`, `ModeViewModel.LoadPageAsync`) em vez de empilhar chamadas concorrentes ao GitHub; uma carga antiga que termina depois do refresh de uma acao (instalar, remover, trocar fonte) e descartada em vez de repintar o estado anterior.
- 2 chaves novas (`Nav_Extensions`, `Extensions_Subtitle`) nos 30 `.resx`, BOM preservado.

## 1.8.11 · 2026-11-29 (build interna, sem tag nem release)

Capas do Adicionar em memoria e cards sem rosa solido, Configuracoes em 4 abas, novo Sobre com Hero + grade de 2 colunas, descricao do AmethystTool em pt-BR e sidebar recolhivel inteligente. So existe na `main` e em pacote local; a proxima versao publica e a 1.9.0.

### Adicionar

- **Capas transitorias em memoria:** arte de busca e de destaque e baixada uma vez (`CoverCache.GetOrFetchTransientAsync`, LRU de 200 por URL, teto de 2 MB, so `https` com redirect checado, decodificada na largura do card para o DPI) e nunca gravada em `covers\` nem marca o appid como sem capa; o header local e reaproveitado quando o jogo ja esta no cache em disco.
- **Header dos Detalhes:** quando o appid ja esta marcado sem capa ou o `EnsureAsync` falha, o header ainda aparece pelo mesmo caminho transitorio em memoria (como na 1.8.10), sem gravar em disco.
- **Busca que falha nao fica presa:** a entrada em voo usa `Lazy` + remocao condicional apos o termino, entao um 404 rapido nao reaparece como `null` pelo resto da sessao e dois chamadores simultaneos dividem um unico download.
- **Cards:** selecao com tint de 8% + contorno do acento (sem fundo solido), anel de foco preservado e respiro na faixa horizontal (`170 px`); estilo da busca herda do estilo dos destaques.

### Configuracoes

- **4 abas:** Geral, Instalacao e Rede, Backup e Manutencao, Aparencia; secao Steam e pastas de save extraida em `SettingsSteamSection`.
- **Roteamento:** cards de backup e de Steam no Inicio abrem a aba certa (`BackupMaintenance` / `InstallNetwork`), a conta abre Geral; redirecionamento de login (banner, inclusive repetido com a mesma mensagem) e foco do codigo `/login` sempre caem em Geral.

### Sobre e i18n

- **Hero + grade de 2 colunas** que vira 1 coluna abaixo de 680 px; changelog recolhivel preservado; icone via `pack://application:,,,/LuaTools;component/icon.ico`.
- `Amethyst_Description` traduzida para pt-BR; 6 chaves novas (`Settings_Tab_*`, `Nav_Sidebar_*`) nos 30 `.resx`, BOM original preservado.

### Sidebar recolhivel

- Trilho de icones de 64 px (expandida 212 px) com botao de recolher no topo, `ToolTip` e `AutomationProperties.Name` em todos os itens; `Reiniciar Steam` e `Configuracoes` sempre visiveis e clicaveis; rodape compacto com indicador de status.
- `SidebarCollapsed` persistido (default `false`, omitido do `settings.json` quando `false`); o `NavigationView` do WPF-UI 4.3.0 nao recolhe sozinho ao redimensionar, entao nada e gravado sem clique.

## 1.8.10 · 2026-11-29 (build interna, sem tag nem release)

Todas as paginas no mesmo layout moderno (Correcoes, Downloads, Inicio, Adicionar, Plugin, Sobre, Modo e Configuracoes), capas que nao se corrompem entre paginas, toggles `[shadow]` do AmethystTool preservados em atualizacao e um helper unico de arvore visual. So existe na `main` e em pacote local; a proxima versao publica e a 1.9.0.

### AmethystTool, Depots, cofre e CEF

- **`[shadow]` preservado:** `record` e `auto_migrate` escolhidos pelo usuario sobrevivem a atualizacao do motor (v1.6.0); o card do AmethystTool no Modo expoe os dois toggles (com dica de `record`) ao lado de `denuvo_aliases`.
- **Depots "Remover jogo":** trava de ocupado contra clique duplo; lote informa o motivo de cada falha.
- **`LuaVault`:** o `.bak` fica em sincronia com o arquivo do cofre.
- **`CefInjectorService`:** chamada que expira e casada pelo `callId`, com `_timedOut` nao enumeravel no objeto de resposta.

### Modernizacao das paginas

- **Correcoes e Downloads:** modo lista virtualizado, `CoverCache` e `Motion`.
- **Inicio:** downloads ativos, cartao de backup que segue o gate real (`ManifestBackupService.IsConfigured`: pasta recusada pela politica aparece desligada), 6 recentes, acoes rapidas e instalacao do plugin via `ConfirmRequest` fail-closed.
- **Adicionar:** busca, faixas de destaque e lista de DLC virtualizadas; `AddDlcSection` e `AddOverwriteOverlay` extraidos. Arte de busca (`capsule_sm_120`) e de destaque (`large_capsule`) nunca e gravada em `covers\<appid>.jpg` nem marca o appid como sem capa (so o header dos detalhes persiste); resposta atrasada nunca pinta a capa do jogo anterior; a roda do mouse volta para a pagina na borda da faixa; selecao so quando o clique comeca e termina na mesma linha; capa resolvida uma vez por realizacao (`Loaded` + `DataContextChanged`).
- **Plugin, Sobre e Modo:** `MessageBox` nativo trocado por `ConfirmRequest`; `Motion` na entrada; nomes de automacao e `LiveSetting`.
- **Configuracoes:** coluna de 960 px (Adicionar, Plugin, Sobre e Modo tambem; Inicio 1120 px; Correcoes e Downloads em largura total) com `Motion` na entrada, avatar em `Ellipse`, tokens `SpaceBottom8`/`SpaceBottom12`/`SpaceNone` (grade de 4), `LiveSetting` nos status e erros, lista de backups virtualizada, e "Excluir backups"/"Limpar AppInfo" pelo dialogo escuro `ConfirmRequest` (hook ausente = recusado). Backup de manifests (fazer todos, verificar, cancelar) e Limpar AppInfo intactos.

### Higiene

- `VisualTreeHelpers.FindDescendant<T>`/`FindAncestor<T>` substituem 7 + 4 copias privadas; a do Gerenciar subia so pela arvore visual e lancava excecao num `Run` (agora sobe pela arvore logica a partir de `ContentElement`).
- Tetos de literais em `DesignFoundationTests`: `1 / 126 / 6` (1.8.9) → `1 / 59 / 2`.
- **Leitor de tela de verdade:** no WPF, `AutomationProperties.LiveSetting` e so metadado; nada era anunciado. `Themes/LiveRegion` dispara `LiveRegionChanged` quando o texto de qualquer `TextBlock` com `LiveSetting` muda (25 linhas de status/erro em todas as paginas), ligado so enquanto o elemento esta carregado.

## 1.8.9 · 2026-11-28 (build interna, sem tag nem release)

Bibliotecas em Blocos/Lista estilo Steam no Gerenciar e no Depots, modais escuros no lugar de todo `MessageBox` restante dessas paginas, limpeza que avisa antes e recusa durante download/backup, e anti-downgrade por `creation_time`. So existe na `main` e em pacote local; a proxima versao publica e a 1.9.0.

### Modo Blocos / Lista + desempenho

- **Alternancia por pagina:** `ManageViewMode` e `DepotsViewMode` persistidos de forma independente (padrao Blocos; valor desconhecido volta para Blocos). `ViewModeToggle` usa `RadioButton` estilizado: UI Automation expoe `SelectionItem.IsSelected`, grupo por pai (as duas paginas nunca se desmarcam).
- **Lista estilo Steam:** `ManageListView` / `BuildsListView` virtualizadas (`Recycling`, rolagem por pixel), miniatura 36x20 do mesmo bitmap, menu de contexto, `Enter`/`Space` na linha com foco (via `PreviewKeyDown`: o `ListBox` engolia `Space`), clique em CheckBox/Remover nunca abre o detalhe.
- **`Motion`:** entrada e hover so por opacidade e `TranslateTransform`; hover ressincronizado no `Loaded`/`Unloaded` (troca de aba deixava card aceso); transform do chamador nunca substituido; respeita animacoes desligadas do Windows.
- **`CoverCache`:** bitmap decodificado uma vez (LRU forte + cache fraco sob um lock), largura conforme o DPI do sistema (248-460 px) com o LRU encolhendo para manter ~23 MB, e `IgnoreImageCache` (o cache por URI do WPF devolvia a capa antiga apos regravar o arquivo).
- **Detalhe do Gerenciar:** `OpenDetailCommand` concorrente; abrir outro jogo enquanto o anterior carrega troca na hora (antes o clique era ignorado) e a abertura abandonada nao gasta fetch com limite de taxa.

### Modais escuros e limpeza

- **Sem `MessageBox` branco no Gerenciar/Depots:** excluir predefinicao, reiniciar a Steam, Steamless e remocao em lote usam o mesmo dialogo escuro (`RemoveGameDialog` parametrizado por `ConfirmRequest`), foco inicial e `Esc` em Cancelar, trava contra duplo clique; hook ausente = recusado (fail-closed). Falhas viram toast.
- **Pasta compartilhada avisada na abertura:** `InspectAsync` roda a mesma pre-checagem de arquivos do jogo que `CleanAsync` (pasta compartilhada, caminho inseguro, link, sobreposicao com o cofre); o dialogo desabilita "So arquivos do jogo" e "Tudo" e explica o motivo. `CleanAsync` continua revalidando.
- **Texto honesto:** "Remover somente .lua" agora diz que `{appid}.lua.disabled` tambem sai.
- **Guarda de concorrencia:** `CleanAsync` recusa (`OperationInProgress`) quando a `DownloadQueue` tem item ativo do app ou o `ManifestBackupService` restaura, tem backup pos-instalacao pendente ou roda "Fazer backup de todos". Sonda que falha conta como ocupado.

### Backup de manifests

- **Cancelar** em "Fazer backup de todos" e "Verificar integridade": usa o cancelamento nativo do `AsyncRelayCommand` (sem CTS proprio); o lote para entre jogos e o `finally` ressincroniza o `index.json`; status "Cancelado" sem erro falso.
- **Anti-downgrade por `creation_time`:** `ManifestFile` le o campo 3 da metadata protobuf (limites fixos 2003-2100, nunca falha sem o campo); `BackedUpManifest.CreationTimeUtc` e gravado a partir dos bytes armazenados e decide a ordem quando os dois lados o tem. Entrada antiga (sem o campo) usa `LastWriteUtc` como antes. `schemaVersion` continua 1.

### Higiene

- 20 chaves sem nenhuma referencia removidas dos 30 `.resx` e do `Strings.Designer.cs`; 2 novas (863 por idioma). `BuildDeleteConfirmBody` (so usado em teste) removido; leitor de texto compartilhado unico (`SteamLibraryService.ReadSharedText`) no lugar da copia em `GameCleanupService`.

## 1.8.8 · 2026-11-27 (build interna, sem tag nem release)

Servico unico de limpeza (`GameCleanupService`) para Gerenciar e Depots, exclusao consolidada de 4 escopos no Gerenciar e redesign em largura total do Depots com remocao granular de 3 escopos. So existe na `main` e em pacote local; a proxima versao publica e a 1.9.0.

### Limpeza unificada (`GameCleanupService` + `GameCleanupPolicy`)

- **Um caminho so:** exclusao unitaria e em lote do Gerenciar e "Remover arquivos…" do Depots passam pelo mesmo servico. Politica pura (sem I/O) separada do adaptador de disco.
- **Gerenciar > Remover jogo…:** dialogo com 4 escopos (so arquivos do jogo, so `.lua`, `.lua` + manifests, tudo), tamanho estimado pelo `SizeOnDisk` do ACF, trava `IsRemoving` contra clique duplo, `Esc` e fechar a janela.
- **Caminho de instalacao fail-closed:** `installdir` precisa resolver dentro de `steamapps\common` (sem `..`, raiz, caminho absoluto, `:`, segmento vazio ou terminado em ponto/espaco, nem a propria `common`); junction/symlink no caminho bloqueia; jogo em execucao bloqueia a desinstalacao; pasta igual, contida ou que contem o `installdir` de outro app da mesma biblioteca bloqueia (HL2, episodios e Lost Coast usam `Half-Life 2`).
- **ACF so sai com a pasta:** se algum arquivo do jogo nao pode ser apagado (em uso), o `appmanifest` fica, para a Steam continuar rastreando a pasta.
- **Links dentro da pasta do jogo:** removidos sem recursao (o destino externo nunca e tocado), inclusive junction pendente e qualquer reparse point de diretorio.
- **Depots compartilhados:** manifest so e apagado se nenhum outro `.lua` (ativo ou `.lua.disabled`), build guardada no `LuaVault` ou `appmanifest_*.acf` usa o depot. Lua, indice do cofre, ACF, `libraryfolders.vdf` ilegivel ou biblioteca listada fora do disco bloqueia a operacao.
- **Sem ressurreicao:** antes de apagar o `.lua`, builds soltas `<appid>_<buildid>.lua` ainda nao adotadas entram no cofre, entao abrir o jogo no Depots nao recria o `.lua`.
- **Cofre de Backup de manifests intocado:** todo caminho apagado e conferido contra `ManifestBackupFolder` (sobreposicao bloqueia).

### Depots em largura total

- Grade de cards com filtros rapidos locais (Todos, Com builds guardadas, Sem `.lua` ativo) e Estado 2 (Detalhe) em largura total; `Esc` volta para a grade; deep-link Gerenciar ↔ Depots limpa busca/filtro e abre o detalhe.
- "Remover arquivos…" com 3 escopos (`.lua`, manifests, `.lua` + manifests). Apos apagar, o jogo continua no detalhe se ainda tiver builds guardadas ou volta para a grade; abrir o jogo nao ressuscita o `.lua` apagado (`AdoptLooseBuildLuasAndReport` so aplica build solta nova).
- Paginacao 12/24/48/Todos; tamanhos antigos 10/17/25/50 viram 24 sem regravar a configuracao.

### Auditoria independente (achados corrigidos)

- **HIGH:** dialogo de limpeza nao fechava apos sucesso (`CloseWith` rodava com `IsRemoving` ainda ligado e o `Closing` cancelava), e o resultado era descartado.
- **HIGH:** ACF de outro jogo ilegivel (ou falha ao listar biblioteca) era ignorado, podendo apagar manifest compartilhado; agora bloqueia.
- **MEDIUM:** `.lua.disabled` de outro jogo nao protegia seus depots; `IsLink` nao reconhecia junction pendente nem reparse point de diretorio; excecao de I/O na enumeracao derrubava o app (agora bloqueia com erro generico, nada apagado).
- **Revisao `csharp-reviewer`:** CRITICAL pasta `installdir` compartilhada apagada inteira; HIGH ACF apagado com pasta pela metade; MEDIUM biblioteca desconectada/`vdf` ilegivel, cofre de outro jogo ilegivel e `.lua` ressuscitado por build solta; LOW excecao pos-remocao reportada como bloqueio e detalhe aberto apos exclusao em lote. Decisao mantida: escopos com manifests tambem apagam os manifests das builds guardadas do proprio jogo.
- 39 chaves novas nos 30 `.resx` (878 por idioma), revisao do pt-BR; testes novos em `GameCleanupTests` e `GameCleanupAndDepotsUiTests`.

## 1.8.7 · 2026-11-26 (build interna, sem tag nem release)

Lote L5: validador estrutural de manifests (`ManifestFile.IsIntact`), auditoria somente leitura do cofre ("Verificar integridade" / `VerifyVaultAsync`), escrita estritamente atomica no `AtomicFile` e fechamento dos 8 achados LOW da revisao. So existe na `main` e em pacote local; a proxima versao publica e a 1.9.0.

### L5: Validador extra e hardening do cofre

- **Manifest so entra inteiro:** `ManifestFile.IsIntact` (fail-closed) exige secao payload primeiro, todo comprimento dentro do arquivo, marcador de fim alcancado e depot/gid da metadata iguais ao nome (layout conferido em 184 manifests reais, zero falso positivo). Arquivo do `depotcache` vazio, truncado ou com nome trocado e tratado como ausente, entao a copia guardada e carregada em vez de ser substituida; os bytes sao conferidos de novo no momento da escrita.
- **Lua so entra se o instalador aceitaria:** mesma triagem do `LuaManifestValidator`; lua recusado nunca substitui o guardado. Sem regra de UTF-8 nem de "declarar o proprio appid" (comentarios GBK/Shift-JIS e luas de DLC sao legitimos). Tetos de 16 MiB (lua) e 256 MiB (manifest) contra zip bomb.
- **Restauracao fail-closed mais forte:** alem de SHA-256 do zip e whitelist, cada entrada confere com o `metadata.json` (SHA-256 por arquivo, mesmo conjunto) e passa pela validacao estrutural.
- **Escrita estritamente atomica no cofre:** `zip` e `metadata.json` nunca caem para escrita in-place quando o rename e recusado (Drive/antivirus segurando o arquivo): o passe falha e o arquivo fica inteiro.
- **"Verificar integridade"** em Configuracoes: auditoria somente leitura do cofre inteiro (saudaveis, so `.lua`, corrompidos, ilegiveis; deriva do `index.json`; `.tmp` orfaos) em segundo plano, cancelavel; so roda quando pedida (hidrata os zips da nuvem), o skip-check do backup continua sem ler zip.
- **Resiliencia:** `games:[null]`/`manifests:[null]` viram metadata/catalogo inutilizavel em vez de NRE; lote cancelado ainda atualiza o `index.json`; unidade desmontada falha uma vez no inicio; nenhum `ObjectDisposedException` apos o shutdown; `CanExecute` e o gancho pos-instalacao sem I/O de disco; `/backup/install` junta restauracoes simultaneas do mesmo jogo, responde 409 com download do mesmo jogo na fila ou Steam nao localizada; o fallback aparece como "via Backup de manifests".
- **Revisao `csharp-reviewer`:** overflow no parser protobuf (comprimento hostil) agora limitado antes de somar; anti-downgrade nao cai mais por lua reprovado hoje nem por leitura interrompida (falha o passe); copia legada com hash certo mas manifest quebrado e descartada (o jogo volta a restaurar); hash do zip calculado no temporario antes do rename e `metadata.json` com 3 tentativas; verificacao com unidade offline falha em vez de "tudo limpo"; trava do passe por jogo na verificacao; pasta `0570` ignorada; nome de entrada canonico; entrada legada quebrada num depot nao derruba o anti-downgrade de outro.
- 5 chaves novas nos 30 `.resx` (839 por idioma); 32 testes novos (`ManifestBackupHardeningTests`).

## 1.8.6 · 2026-11-26 (build interna, sem tag nem release)

Lote L3: backup local de manifests (com hardening, protecao anti-downgrade e decisao M5 documentada); Lote L4 (backend + bridge CDP): catalogo index.json na raiz, rotas locais autenticadas para "Adicionar via Backup" e mapeamento nao-bloqueante na ponte CEF. So existe na `main` e em pacote local; a proxima versao publica e a 1.9.0.

### L3: Backup de manifests (cofre local)

- **Configuracoes > Backup de manifests**, **desativado por padrao** (`settings.json` antigo le como desativado; valor
  desconhecido tambem). Modo "Pasta local / nuvem sincronizada" com seletor de pasta: recusa raiz de disco, Windows,
  Program Files e qualquer pasta dentro do Steam; junction/symlink recusados, placeholder do OneDrive/Drive aceito.
- **Formato:** `<destino>\<appid>\<appid>.zip` plano (`<appid>.lua` + `<depot>_<manifest>.manifest`), o mesmo que a area
  de soltar e o `InstallZip` aceitam, mais `metadata.json` (`luaSha256`, `zipSha256`, manifests com SHA-256). Escrita
  atomica (`.tmp` → move), `metadata.json` por ultimo.
- **Selecao:** manifest mais recente por depot no `depotcache` (por data de gravacao; id de manifest nao e monotonico) e
  o manifest de `setManifestid` (ativo ou comentado pelo Auto Update) quando diferente. Steam so e lida.
- **Sem reenvio desnecessario:** lua igual (hash) e mesmo conjunto (depot, manifest) = nada regravado.
- **Automatico:** apos qualquer instalacao (API, area de soltar, plugin, Correcao) o jogo e copiado em segundo plano,
  depois que a instalacao termina; falha vira log + toast de aviso e nunca desfaz a instalacao.
- **Botao "Fazer backup dos jogos existentes"** com progresso e resumo (novos, atualizados, inalterados, falhas, sem
  manifest local).
- **Fallback:** quando uma fonte de download falha (nao cancelamento), uma copia verificada do backup e instalada:
  SHA-256 do zip igual ao `metadata.json`, so entradas `<appid>.lua` e manifests na raiz, nenhuma entrada symlink; a
  copia verificada em `%TEMP%` e a que vai para o instalador.
- **Parser de lua:** `LuaFileParser.ParseText` (puro) e aspas simples em `addappid`/`setManifestid`.
- **Hardening e decisao M5:**
  - **M5 aceito (sem HMAC no `metadata.json`):** decidido manter apenas `zipSha256` em `metadata.json` para preservar portabilidade entre PCs via Google Drive/OneDrive e compartilhamento de `<appid>.zip`. O SHA-256 prova integridade, **nao autoria**: quem grava na pasta (inclusive qualquer conta com quem a pasta de nuvem esteja compartilhada) pode trocar `.zip` e `metadata.json` juntos. O que limita um zip assim: whitelist de entradas, zero symlinks e a triagem de lua do instalador; a copia travada em `%TEMP%` garante que o verificado e o instalado sao os mesmos bytes.
  - **Manifest guardado nao some junto com o `depotcache`:** se ele nao tem mais o manifest de um depot ainda declarado no lua (ou o do pin), a copia guardada no zip e reaproveitada apos conferir o SHA-256. Sao falha do jogo, com o zip intocado: zip ausente, ilegivel ou divergente do `metadata.json`; `metadata.json` inutilizavel quando o zip tem a unica copia (apagar a pasta do jogo reconstroi); e lua que nao declara nada.
  - **Anti-downgrade e limites:** sem pin ativo (`setManifestid`), um depot nao regride para um manifest local mais antigo quando a copia no backup verificado e estritamente mais nova (tolerancia de 2 s da epoca DOS ZIP); pin ativo sempre vence, e depot retirado do lua sai do backup.
  - Cancelamento que chega enquanto a copia do fallback e preparada descarta a copia e nao instala.
  - **`index.json` e derivado:** falha ao grava-lo (arquivo aberto por leitor ou cliente de nuvem) vira log, nao derruba o backup; o catalogo velho e removido quando possivel.
  - Entrada de `.manifest` sem data no zip (epoca DOS 1980) e instalada com a data atual.
  - Skip-check do lote valida `luaSha256`, conjunto de manifests e tamanho esperado do `.zip` (`zipSizeBytes`) sem re-hashear nem hidratar arquivos em nuvem streaming; `WaitForInstallsToSettle(ct)` e `ManifestBackupService` cancelam no shutdown; `InstallZip` preserva `LastWriteTimeUtc` original dos `.manifest`; bloqueio de junction/symlink no seletor e em `ActiveFolder`; UI com `IsRunning`/`ProgressRing` e guarda contra callback atrasado de `Progress<T>`.
- 15 chaves novas nos 30 `.resx`; 59 testes novos no conjunto L3+L4 (`ManifestBackupTests` + `HttpBackupRoutesTests` + `ViewSplitTests` + `ViewLoadSmokeTests`).

### L4 (backend e bridge CDP): Descoberta e restauracao explicita ("Adicionar via Backup")

- **Catalogo `index.json` na raiz:** atualizado atomicamente ao fim de `BackupAll` e `BackupOne` com `appId`, `name`, `updatedAtUtc`, `manifestCount`, `hasManifests` (`manifestCount > 0`), `zipFile` e `zipSha256`, mantendo retrocompatibilidade na leitura de `metadata.json` do L3.
- **Rotas locais autenticadas (`HttpServerService`):** `GET /backup/index`, `GET /backup/status?appid=<id>` e `POST /backup/install`, todas atras de `Authorize` (`127.0.0.1`/loopback + `X-LuaTools-Token`, sem CORS), validacao estrita de `appid` inteiro positivo e restauracao fail-closed via `ManifestBackupService.RestoreAsync`.
- **Ponte CDP (`CefInjectorService`):** expoe `GetBackupIndex`, `GetBackupStatus` e `InstallFromBackup` (timeout de 30 s no polyfill para `InstallFromBackup`, 5 s nos demais) e desacopla o dreno HTTP do loop de injecao para que uma restauracao lenta nao derrube chamadas concorrentes.

## 1.8.5 · 2026-11-24 (build interna, sem tag nem release)

Lotes K6 e K7: divida LOW da triagem da 1.8.4; Lotes L1 e L2: estabilidade, infraestrutura Windows e icone da ponte. So existe na `main` e em pacote local; a proxima versao publica e a 1.9.0.

### K6

- **Log do `exec` multilinha (`PluginInstallerService`):** a linha pulada e registrada uma vez por instancia
  (`ConcurrentDictionary` no singleton, sem estado estatico), e so fora de `ensure_backend_running()`, onde o
  `if true then return end` ja a torna inofensiva. Antes, cada status/poke do Steam gravava a mesma linha.
- **`LaunchModStore`, I/O x corrupcao:** `IOException`/`UnauthorizedAccessException` na leitura deixam o arquivo onde esta
  (sem `.corrupt.<ts>`); `Save` lanca `IOException` (falha fechada) e `TrySnapshot` devolve `false` ate a releitura dar certo.
  JSON invalido segue indo para quarentena. A tela de opcoes de inicializacao mostra o erro num toast.
- **`.bak.<ts>` com teto:** no maximo 5 geracoes, ordenadas pelo carimbo UTC do nome (nao pelo `LastWriteTime`, que o
  `File.Copy` herda); a poda e best-effort com log.

### K7

- **`UninstallCleanup`:** pasta de dados que e juncao perde so o link (`DirectoryJunction.Remove`); a remocao normal usa
  `BackupService.DeleteTree`, que nunca entra em link. Comando de protocolo sem aspas e lido ate o `.exe`.
- **Pasta GUID orfa em `%TEMP%`:** `SaveResponseAsync` apaga a pasta por download que criou quando o corpo falha.
- **`launchmods.json.pre-restore`:** o snapshot anterior vira geracao `.pre-restore.<ts>` (teto 5).
- **Aba Correcao:** resposta atrasada de um jogo cujo painel ja fechou e descartada (contador de geracao); `_trackedFixes`
  (copia de `_allFixes`) removido.
- **Editor TOML:** `amethysttool.toml` com byte nao UTF-8 e recusado em vez de regravado com U+FFFD.
- **Diagnostico:** versao da engine instalada no log de startup; `catch {}` do cache da lista de apps agora loga.
- **Testes:** o teste de altura curta do `ManageDetailFlyout` passou a provar a rolagem; `_detectionAttempted` deixou de ser
  marcado no Modo Custom.

### L1

- **Reinicio automatico do Steam com jogo aberto:** o reinicio apos instalar manifest na aba Correcao e pulado quando
  `HKCU\Software\Valve\Steam\RunningAppID` > 0 e o `steam.exe` esta vivo (valor obsoleto de crash nao bloqueia). O
  fallback do `-shutdown` e `Kill(entireProcessTree)`, que derrubava o jogo. O toast pede o reinicio manual.
- **Auto-update do plugin com jogo aberto:** a troca da DLL do loader (que para o Steam) e adiada para o proximo
  Steam-open quando ha jogo rodando; decidido antes de qualquer escrita, so no fluxo automatico (`AutoUpdateAsync`).
- **Opcoes de inicializacao sem travar a janela:** salvar e restaurar o `appinfo.vdf` rodam fora da UI thread, com
  `IsApplying` bloqueando duplo clique, Salvar/Restaurar simultaneos, Cancelar e o fechamento da janela; anel de
  progresso enquanto grava.
- **Injetor CEF ocioso:** sem aba da loja o laco dorme ate a proxima descoberta (~1 s) em vez de acordar a cada 150 ms;
  falhas seguidas (Steam fechado) recuam 1 s → 3 s → 5 s (com aba conhecida, no maximo 1 s).
- **Steamless:** o processo filho morre (arvore inteira, com espera pelo fim) no cancelamento e apos 5 min; o timeout
  conta o exe como inalterado, vai para o log e segue. `.unpacked.exe` de execucao morta e apagado antes de rodar.
- **Estados de add da loja:** no maximo 256, podando os mais antigos ja encerrados (mesma regra de `_downloads`).
- **Miudos:** `Process[]` vazado em `PluginInstallerService` agora e descartado; capa do painel da aba Correcao
  decodificada a no maximo 460 px.

### L2

- **Icone da loja (`GET /icon`):** `HttpServerService.HandleIcon` le `icon.ico` direto do container de recursos compilado
  (`LuaTools.g.resources`) quando nao ha arquivo solto na pasta de saida (caso real do publish `win-x64`) e faz cache em
  memoria thread-safe do JSON Base64 na primeira leitura.
- **Ajustes da revisao do L1:** `CefInjectorService` descarta abas lembradas da loja e fecha sockets apos 2 falhas
  seguidas no CDP, permitindo que o backoff de 3 s → 5 s entre em vigor quando o Steam fecha com a loja aberta;
  `PluginInstallerService` avalia `ShouldDeferDllSwap` antes do `DownloadNotice`, evitando o toast de 6 s em auto-update
  adiado com jogo em execucao.
- **Suite sem corrida (`CatalogFallbackTests`):** `LuaToolsApiClient.StagingDirectory` isola o staging por teste em vez
  de dividir `%TEMP%\LuaToolsGui\downloads` com outras classes paralelas do xUnit.
- **Handoff AmethystTool v1.5.4 conferido:** URL/asset (`AmethystTool-*.zip` em `releases/latest` com digest SHA-256
  fail-closed), botao Limpar Cache de Conteudo (AppInfo), chaves `[manifest] failover` / `[shadow] record` e preservacao
  de `tools\version_pin.exe` e `tools\pattern_migrate.exe` ja atendidos sem mudanca no instalador.

### Cortado (registrado no vault)

TOCTOU do `DeleteTree` (exige P/Invoke por handle), `TimeProvider` no `SaveResponseAsync`, array aninhado no editor TOML,
aliases do Modo Denuvo, teste do A-02, membros `...ForTest`, B2-B5 e `AnalysisLevel`.

## 1.8.4 · 2026-11-23 (build interna, sem tag nem release)

Lote J1: leitura de detalhes fora da thread de UI, teste de ponta a ponta da lista de apps e fechamento de duas pendencias
tecnicas. So existe na `main` e em pacote local; a proxima versao publica e a 1.9.0.

### Correcoes e testes

- **M2 (`SteamAppInfoCache`):** `GetCachedAsync` e `PreloadAsync` leem o blob de `details\<appid>.json` na thread pool e
  memoizam no mesmo `ConcurrentDictionary`; `GetCached` segue sincrono para quem ja roda em `Task.Run`. `ManageViewModel`
  (capa e nome) usa `GetCachedAsync`; `BuildsViewModel`, `DownloadViewModel` e `DropInstallViewModel` aquecem o cache com
  `PreloadAsync` antes de montar as linhas. `GetFullDetails` (sem nenhum chamador) foi removido.
- **M3 (`SteamAppListCache`):** construtor `internal (cacheFile, handler)` e testes de ponta a ponta de `LoadAsync` (cache
  fresco, vencido, corrompido, Morrenus -> Steam, falha dupla com e sem cache velho, carga unica).
  Achado do revisor: uma linha sem `name`/`appid` valido agora e pulada em vez de abortar a carga com a lista pela metade (o que
  tambem desligava o fallback do cache velho). `GetCached` memoiza com `GetOrAdd`, para uma leitura atrasada nao sobrescrever o
  que o `ResolveAsync` acabou de gravar.
- Teste do card Amethyst (`The_card_draws_no_progress_bar_of_its_own`): cortava no primeiro `</Border>` (o do selo
  "Recommended", ~17% do card); agora cobre o card inteiro e tem teste de regressao.

### Decisao registrada

- **Polyfill CEF (timeout):** mantido `{success:true}`. O `luatools.js` e do upstream (`madoiscool/LTSP`, sem pin) e o poll de
  status distingue o timeout da ponte pela forma (`Object.keys(st).length <= 1`), tolerando 5 seguidos; um `success:false`
  com `error` tem 2 chaves e escapa dessa guarda. Comentario em `CefInjectorService.BuildInlinePolyfill`.

### Residuo

- `GetFilterData`, `GetOverview` e `GetGameDetails` seguem lendo o blob de forma sincrona (fora do escopo do M2).
- `SteamAppInfoCacheAsyncTests` gravam em `%AppData%\...\details` com appids ficticios (9.999.999.801-808); tornar o diretorio
  injetavel deixaria a suite hermetica.
- `DisplayName`/`ToDiffRow`/`BuildRows` continuam usando o `GetCached` sincrono; o `PreloadAsync` antes deles evita o disco na UI.

## 1.8.3 · 2026-11-23 (build interna, sem tag nem release)

Redesign visual com design system, acessibilidade e fechamento de pendencias. So existe na `main` e em pacote local; a proxima
versao publica e a 1.9.0.

### Novidades

- **Design system:** `Themes/Typography.xaml` (6 tamanhos, piso 11), `Spacing.xaml` (grade de 4 e 3 raios) e `Controls.xaml`
  (card, cabecalho de pagina e de secao, divisor, estados vazio/erro/carregando); estilos derivados do WPF-UI no topo do
  `App.xaml` (`IconButtonStyle`, `ListItemStyle`, `PagerTemplate`). Todas as telas e dialogos migrados. `ManageView` e
  `BuildsView` divididas em `UserControl`s. Catraca de literais (`DesignFoundationTests`) de 396/705/102 para 2/149/7.
- **Vidro:** `ShellAlpha` 0xA6 -> 0xC9; texto do shell com contraste AA (>= 4,5:1) nas 3 paletas sobre desktop claro.
- **Acessibilidade:** nome acessivel e `ToolTip` nos botoes so-glifo e no paginador; anel de foco de teclado; `Appearance="Danger"`
  nas acoes destrutivas.
- **Estados:** vazio/carregando em Downloads e Add; o banner de jogos instalados sem fix virou `ui:InfoBar` dispensavel, com a
  escolha gravada em `settings.json`.

### Seguranca e correcoes

- **Chave Hubcap (M1):** se o DPAPI nao conseguir criptografar, a chave fica so em memoria na sessao, nunca em texto puro no
  disco, e Configuracoes avisa (`Settings_HubcapKeySessionOnly`).
- `AppLog` passa pelo `SanitizePath`; respostas 2xx do `LuaToolsApiClient` agora sao descartadas com `using`; voltar o DNS para
  `Auto` chama `DnsFallbackHttpHandler.Reset()`.
- **Corrigido:** a aba Correcao lancava excecao ao carregar (`ui:InfoBar.Message` e string e recebia um `ScrollViewer`).
- Pacotes: VirtualizingWrapPanel 2.5.4, AwesomeAssertions 9.6.0, xunit 2.9.3, Microsoft.NET.Test.Sdk 18.12.0.
- Removido `DangerButtonStyle` (nenhuma tela o usava).

### Implementacao

- Testes novos, entre outros: `DesignFoundationTests`, `ViewSplitTests`, `AccessibilityDangerTests`, `StateComponentsViewTests` e
  `ViewLoadSmokeTests` (carrega as telas migradas contra os recursos do app). 2.702 -> 2.803.
- 29 idiomas x 809 chaves; 19 chaves seguem so em ingles (`PENDING_TRANSLATION`).

## 1.8.2 · 2026-11-21

Catalogo independente (espelho `ArthurS357/LuaTools-Catalog`), correcoes orfas com SHA-256 fail-closed e o endurecimento da
auditoria de seguranca pos-F2.

### Novidades

- **Catalogo independente:** `GetDenuvoListingsAsync` le o `catalog.json` do espelho no GitHub (15 s), depois o `lua.tools` e
  por fim a copia em disco, guardada por fonte; serve a copia utilizavel mais nova, entao uma resposta do `lua.tools` nunca
  apaga uma copia com correcoes orfas.
- **Correcoes orfas (`source: "merged"`):** `OrphanFixCatalog` le o `fixes[]` do catalogo e so aceita links https publicos com
  SHA-256 valido. `GetDenuvoFixesAsync` lista as oficiais e depois as orfas (id repetido fica com a oficial).
  `DownloadDenuvoAsync` baixa a orfa pelo link do catalogo e descarta, fail-closed, se o SHA-256 diferir; o arquivo fica
  travado (`OpenPinned`) do hash ate a aplicacao.

### Seguranca (auditoria pos-F2, lotes 1 a 3)

- `SteamlessService`: digest sempre o compilado no app, repo fixo `atom0s/Steamless`, arquivo triado (`FixAnalyzer`) antes de
  extrair, executaveis de lancamento so dentro da pasta de instalacao.
- `CefInjectorService`: injeta so em `https://store.steampowered.com` (host parseado, nao substring).
- Nomes de staging fixos (`AmethystToolService`, `UnlockerService`, `HubcapService`): nome remoto nunca vira caminho.
- `GithubProxy`: redirecionamento manual com validacao por salto (https, host nomeado publico, limite); espelhos sem IP,
  loopback, `*.local` ou rotulo unico. `CoverCache`: https publico, salto a salto, 2 MB e prazo de leitura.
- `DnsFallbackHttpHandler`: sem cookies por padrao. Links de descricao de fix: so `http(s)` absoluto.
- Log e UI: `ForLog` neutraliza CR/LF e trunca; `auth.dat` loga so o tipo da excecao; a pasta do perfil e mascarada em toasts;
  `installdir` do appmanifest precisa ficar em `steamapps\common`.

### Implementacao

- Testes novos: `CatalogFallbackTests` (23), `TrustBoundaryHardeningTests` (37), `DownloadHardeningTests` (50),
  `HygieneHardeningTests` (51). `ChangelogTests` ganhou ancoras da 1.8.2 e o teste da 1.8.1.
- Sem pacote novo.

## 1.8.1 · 2026-11-20

Seletor do modo de DNS em Configuracoes > Rede (o `DnsMode` da 1.8.0 so mudava editando o `settings.json`) e catalogo da aba
Correcao em cache offline.

### Novidades

- **Cache offline do catalogo (aba Correcao):** `LuaToolsApiClient.GetDenuvoListingsAsync` tenta a rede primeiro e, a cada
  resposta boa, grava o corpo JSON em `%AppData%\LuaToolsAmethyst\cache\denuvo_listings.json` (`DenuvoListingsCache`, escrita
  atomica, so quando o catalogo tem jogos: um `games: []` nao sobrescreve uma copia boa). Em qualquer falha (excecao, status
  nao-2xx como 503, corpo que nao le) devolve a copia se ela tiver ate 24 h (TTL pela data de modificacao do arquivo), num
  `DenuvoListingsResult` com `CachedAt` preenchido. Sem copia utilizavel, o comportamento antigo continua: `null` para status
  ruim, a excecao original para falha de rede. Cancelamento nunca le o cache. Nao ha requisicao nova nem mudanca no
  `HttpClient`/`DnsFallbackHttpHandler`; a camada atua na resposta.
- **Aviso na aba:** `FixesViewModel.OfflineBannerText` (`Fixes_OfflineMode`, en e pt-BR) mostra "Modo offline: exibindo
  catalogo salvo em {data}" so enquanto a grade e a copia; some no Atualizar seguinte que alcanca a rede. A aba nao tenta a
  rede sozinha ao ser reaberta enquanto esta offline: so no Atualizar.

- **Configuracoes > Rede:** `ComboBox` com `Auto` (padrao, so apos falha de resolucao de nome), `Always` (Cloudflare DoH
  sempre) e `Never` (nunca DNS externo). `SettingsViewModel.SelectedDnsMode` le o valor salvo ao abrir (sem regravar) e, ao
  trocar, chama `SettingsService.DnsMode`, que grava o `settings.json` e publica em `DnsFallbackSession.Shared`. O
  `DnsFallbackHttpHandler` le o modo a cada requisicao, entao vale na hora, sem reiniciar. Nenhuma mudanca no handler.
- **Textos:** seis chaves novas (`Settings_Section_Network`, `Settings_Dns`, `Settings_Dns_Auto|Always|Never|Hint`) em ingles e
  pt-BR. As outras 27 linguas caem para o ingles; as chaves estao em `PENDING_TRANSLATION` do `check-i18n.py`.
- A nota da 1.8.0 deixou de dizer que o modo so se edita no `settings.json`: agora diz que, naquela versao, era so por la.

### Implementacao

- `DenuvoListingsOfflineTests` (11): resposta boa grava a copia; falha de rede e 503 devolvem a copia como offline; sem copia
  a falha continua igual; copia com mais de 24 h, corrompida ou de catalogo vazio nao e usada nem sobrescreve; cancelamento nao
  le o cache; o aviso aparece so enquanto a grade e a copia e some no Atualizar com rede. Mutacao: sem a gravacao do cache 6
  testes falham; sem o aviso o teste da aba falha.
- Testes novos: `DnsModeSettingTests` (abre em Auto sem gravar; Always e Never persistem e sobrevivem a recarga) e
  `The_1_8_0_entry_still_names_what_that_release_was_about` no `ChangelogTests`, que ganhou ancoras da 1.8.1.
- Sem pacote novo e sem requisicao de rede nova.

## 1.8.0 · 2026-11-19

Fechamento da 1.8.0: engine AmethystTool v1.5.3, dados do app em `%AppData%\LuaToolsAmethyst`, fallback DNS-over-HTTPS e as
correcoes da auditoria do AGY (5 medios e 2 baixos aplicados; B-02 recusado).

### Novidades

- **Engine v1.5.3, sem mudanca de codigo:** o instalador resolve o `releases/latest` do repositorio e so aceita o asset
  `AmethystTool-*.zip` (`AppConfig.AmethystToolAssetPrefix`). O release v1.5.3 publica `AmethystTool-v1.5.3.zip` com digest
  sha256, que a verificacao fail-closed exige. A correcao do bug de inicializacao e da tag de familia e da engine C++.
- **Pasta de dados propria:** `AppDataMigrator` COPIA `%AppData%\LuaToolsGui` para `%AppData%\LuaToolsAmethyst` na primeira
  abertura (staging `.migrating`, promovido por um unico rename). A pasta legada continua intacta para o upstream. Se a copia
  nao fecha, o app usa a pasta legada na sessao (`ApplyFallback`) e tenta de novo na proxima abertura. Roda so depois do mutex
  de instancia unica.
- **Vacina `DonateKeys`:** na migracao, o `settings.json` LEGADO recebe `"DonateKeys": false` (unica escrita na pasta
  legada, uma vez so). `SettingsService.DonateKeys` e get-only `=> false`.
- **Fallback Cloudflare DoH:** `DnsFallbackHttpHandler` + `CloudflareDohResolver`. Requisicao nova: GET
  `https://1.1.1.1/dns-query?name=<host>&type=A` (JSON, so IPv4), so para os hosts de `AppConfig.DohFallbackHosts` e so em
  HTTPS. `DnsMode` Auto (padrao: so apos falha de resolucao de nome), Always e Never, lido do `settings.json`; sem UI nesta
  versao (o seletor chega na 1.8.1, em Configuracoes > Rede).
  SNI e validacao de certificado ficam intactos (o `ConnectCallback` disca o IP; o TLS autentica o nome original).
- **Botao Limpar Cache de Conteudo (AppInfo):** o texto de apoio (`Settings_ClearAppInfo_Tooltip`, en e pt-BR) agora diz
  que e tambem o fallback definitivo se uma atualizacao da Steam mudar a assinatura que o motor (v1.5.1+) intercepta.

### Correcoes (auditoria AGY)

- **M-01:** `CopyTree` para no primeiro arquivo que falha (e nao entra nas subpastas seguintes). O chamador ja aborta a
  migracao inteira, entao copiar o resto era I/O jogado fora.
- **M-02:** o teste da ordem mutex -> migracao ignora linhas de comentario e exige que o `return;` da segunda instancia fique
  antes do `MigrateIfNeeded()`.
- **M-03:** `ParseDohJson` descarta respostas RFC 1918 (`10/8`, `172.16/12`, `192.168/16`) e link-local (`169.254/16`);
  `CanUseDohForUri` aceita so `https://`.
- **M-04:** promocao atomica quando a pasta nova existe sem estado: o log vai para o `.migrating` (o log atual vence o
  legado), a pasta vazia e apagada sem recursao e um unico `Directory.Move(staging, currentFull)` promove tudo. Antes, um
  merge arquivo a arquivo podia deixar a pasta meio preenchida, que passava por "ja migrada".
- **M-05:** documentado em `MarkDnsFailed()` que o estado de falha do DNS persiste ate o app fechar e afeta todos os hosts da
  allowlist.
- **B-01:** `</summary>` duplicado e docs cruzados de `CurrentDirectory`, `DeleteTree` e `CopyTree` em `AppDataMigrator`.
- **B-03:** comentarios que ainda citavam `%AppData%\LuaToolsGui` agora citam `LuaToolsAmethyst` (alem de `SettingsService`,
  `AppLog` e `Program`, tambem `CacheService`, `GithubMirrors`, `InstallManifest`, `LuaVault`, `PluginInstallerService`,
  `SteamlessService` e `UninstallCleanup`). So texto; o codigo ja usava `AppDataMigrator.CurrentDirectory`.
- **B-02 recusado:** `IsInstalledLocally` nao exige `tools\*.exe`. Instalacoes anteriores a v1.5.1 nao tem as CLIs e
  deixariam de contar como instaladas.

### Implementacao

- Testes novos: `ConfigGuardTests` (copia para na primeira falha, na raiz e em subpasta; promocao tudo-ou-nada com log
  travado; ordem do mutex sem comentarios) e `DnsFallbackHttpHandlerTests` (RFC 1918 e bordas 172.15/172.32, `CanUseDohForUri`
  so https, host da allowlist em http nunca usa DoH). Ancoras do `ChangelogTests` movidas para a 1.8.0, com um teste para a
  1.7.13.5.
- Sem pacote novo.

## 1.7.13.5 · 2026-11-19

Integracao da engine AmethystTool v1.5.1 e revalidacao de redirect nos downloads de fix (F-09). A 1.7.13.4 nao foi
publicada; o F-09 entra aqui.

### Novidades

- **Limpar Cache de Conteudo (AppInfo):** botao em Configuracoes > Manutencao (`BackupCleanupViewModel.ClearAppInfoCommand`)
  para o erro "Configuracao de Conteudo Invalida". `LaunchOptionsService.ClearAppInfo` fecha a Steam, recusa se ela
  continuar aberta, MOVE `appcache\appinfo.vdf` para `appcache\luatools-backup\appinfo-<data>.vdf` (backup e remocao num
  rename so, sem copia de ~373 MB) e reabre a Steam, que reconstroi o arquivo via PICS. Pede confirmacao antes.
- **CLIs da engine preservadas:** o zip v1.5.1 traz `tools\version_pin.exe` e `tools\pattern_migrate.exe`. O plano so
  copiava os 4 arquivos do allow-list e o temp era apagado, entao `tools\` se perdia. `AmethystToolService.InstallTools`
  copia esses dois nomes (allow-list `AmethystToolPlan.ToolFiles`), do zip ja verificado e triado, para
  `%AppData%\LuaToolsGui\amethysttool\tools`, nunca para a raiz da Steam. Release sem `tools\` nao falha. O uninstall
  apaga a pasta. Sem UI para executa-las ainda.
- **Config v1.5.1:** `AmethystToolConfig.ReadManifestFailover` (default `true`) e `ReadShadowRecord` (default `false`)
  sobre um `ReadBool` generico; `ReadDenuvoAliases` delega a ele. A edicao continua por linha, entao `[manifest] failover`
  e `[shadow] record` sobrevivem ao toggle do Modo Denuvo byte a byte.

### Correcoes

- **F-09, redirect revalidado:** downloads de fix assinados seguem redirect a mao (`FixDownloadHttp`, sem auto-redirect e
  sem cookies); cada hop passa por `ValidateRedirectHop` (https, nome DNS, sem loopback/IP literal, sem `localhost.` nem
  `*.localhost`), com limite de 5 hops e um orcamento de tempo unico para a cadeia.
- **Rotacao de backup do appinfo por nome:** `Backup()` ordenava por `CreationTimeUtc`; um arquivo movido mantem a data de
  criacao antiga e seria apagado como o mais velho. Agora ordena pelo timestamp do nome.
- **Flatten do zip com pasta envelope** tambem sobe subpastas, para `tools\` nao ficar para tras.

### Implementacao

- Retry manual de `wudrm` no C#: nao existia. A unica espera da GUI (`SteamGameLauncher.StartSteamAndWaitAsync`) aguarda o
  processo da Steam, nao o motor; o failover e todo da engine.
- 5 chaves novas (`Settings_Btn_ClearAppInfo`, `Settings_ClearAppInfo_*`) em ingles e pt-BR, em `PENDING_TRANSLATION`.
- Testes: `AmethystEngine151Tests` (17), `SignedDownloadRedirectTests`, ancoras do `ChangelogTests`. Mutacao manual:
  default do failover, delete sem backup e flatten sem subpasta, todos mortos. Sem pacote novo.

## 1.7.13.3 · 2026-11-08

Aba Fixes: catalogo completo do `lua.tools` com badge "Installed" e jogos instalados primeiro.

### Novidades

- **Catalogo completo com badge:** `FixesViewModel` junta o catalogo (`/api/denuvo/listings`) com os jogos instalados na
  biblioteca Steam (`SteamLibraryService.ScanFullyInstalled`, mesma fonte do badge da Manage). Ordem fixa: instalados
  primeiro, A-Z dentro de cada grupo (`InstalledFixes.JoinCatalogWithInstalled`). O badge e o markup do `ManageView.xaml`.
- **Banner de instalados sem fix:** `InstalledFixes.FindInstalledWithoutFix` lista os instalados que o catalogo nao tem;
  o banner (`Expander`, recolhido) mostra a contagem e, aberto, os nomes.
- **Matriz de 4 estados (`InstalledFixes.Resolve`):** catalogo falhou suprime lista, badges e banner (`Fixes_Err_Load`);
  biblioteca falhou mantem a lista sem badge nem banner e mostra `Fixes_Warn_LibraryFailed`; catalogo vazio e
  `Fixes_Empty_None`. Falha da biblioteca = Steam nao achada, `libraryfolders.vdf` ausente ou scan que lancou.
- **`luatools://fix/<appid>` de jogo nao instalado** continua abrindo o painel (a busca e no catalogo inteiro).

### Correcoes

- **`LoadAsync` serializado:** `SemaphoreSlim(1,1)`. O handler do link e o `Loaded` da view carregam ao mesmo tempo; a
  segunda chamada espera a primeira em vez de correr nas mesmas variaveis. Sair da aba chama `CancelLoad()` (no `Unloaded`).
- **Biblioteca relida a cada visita:** o catalogo carrega uma vez por sessao, a biblioteca nao; um jogo instalado depois
  aparece sem reiniciar. O filtro de tag descarta tag selecionada que nao tem mais jogos.

### Implementacao

- `SteamLibraryService.ScanFullyInstalled()` devolve nomes (do `appmanifest`) e o flag de falha na mesma passada;
  `GetFullyInstalledAppIds()` delega a ele.
- 2 chaves novas (`Fixes_Warn_InstalledWithoutFix`, `Fixes_Warn_LibraryFailed`) so em ingles, em `PENDING_TRANSLATION`.
  `Fixes_Empty_NoneInstalled`, da versao descartada, nunca foi publicada.
- Testes: `InstalledFixesTests` (16), `SteamLibraryInstalledTests` (+1). Sem pacote novo e sem request de rede nova.
- A dependencia do `lua.tools` (lista publica, sem pin nem digest) continua; independencia e projeto separado.

## 1.7.13.2 · 2026-11-05

Launch options: lista de todos os jogos alterados, "Restore all" seguro e "Show in folder". Mecanismo do upstream v1.3.3
reimplementado a partir de `docs/parity-audit-v1.3.3-decompiled.md`, sem copiar codigo.

### Novidades

- **Manage → All launch overrides (`LaunchOverridesDialog`):** lista App ID, nome e o override atual de cada jogo em
  `launchmods.json`, com "Show in folder" por botao e menu de contexto.
- **Restore all (`LaunchOptionsService.Restore`/`RestoreAll`):** uma so gravacao de `appinfo.vdf`. Ordem: snapshot de
  `launchmods.json` em `launchmods.json.pre-restore`, substituicoes por jogo, backup obrigatorio de `appinfo.vdf`, temp +
  swap, e so entao remocao dos registros restaurados. Falha de backup, de escrita ou Steam que nao fecha: nada muda.
- **Falha por jogo:** jogo corrompido ou fora do cache vai para `RestoreResult.Failed`, mantem o registro e nao impede
  os demais. Jogo nunca editado nao entra no lote e segue byte a byte.
- **Show in folder na janela de launch options:** abre `steamapps\common\<pasta>` via `SteamService.OpenFolder`.

### Correcoes

- **Restore individual perdia o original:** `LaunchOptionsViewModel.Restore` apagava o registro mesmo com o `Apply` falho.
  Agora usa `Restore`, que so apaga apos a troca do arquivo.
- **`Rebase` gravava a propria edicao como original:** apos update do Steam + "Re-apply", abrir o editor tornava a edicao
  o "original", e restaurar nao voltava mais. `Apply` agora faz o rebase antes de escrever por cima, e `Rebase` nunca aceita
  entradas iguais ao `Desired`.
- **Restore nao desfazia campo de `config` novo:** `LaunchOption.ToTable` deixava `oslist`/`osarch`/`BetaKey`/`ownsdlc` numa
  entrada cujo original nao tinha `config`. Agora limpa essas chaves e preserva as nao modeladas.
- **Registro danificado por build antiga (`Original == Desired`):** se a edicao segue viva, o jogo vai para `Failed` e o
  registro fica, em vez de reportar "restaurado". Se a Steam ja reescreveu, nada e gravado.
- **`Apply` e `Restore` nao rodam ao mesmo tempo:** trava unica no servico, porque o Re-apply roda com a janela principal
  ativa.

### Limite conhecido

- Restore apos reordenar ou apagar entradas: as chaves nao modeladas (`vacmodulefilename`, `description_loc`) podem ficar
  na entrada errada ou se perder, porque `LaunchMod.Original` nao guarda a tabela crua. Anterior a esta versao; a Steam corrige
  ao reescrever o registro do app.
- `launchmods.json.pre-restore` guarda uma so geracao e a recuperacao e manual.

### Implementacao

- 11 chaves novas (`Launch_Overrides_*`, `Launch_RestoreAll*`, `Launch_Restore_BackupFailed`,
  `Launch_Restore_SteamStillRunning`, `Launch_Restore_Mismatch`) nos 29 idiomas, traducao assistida por IA;
  `check-i18n.py` OK.
- Testes: `LaunchRestoreTests`, `LaunchOverridesDialogTests`. Sem pacote novo e sem request de rede nova.

## 1.7.13.1 · 2026-11-03

Integracao com o "Denuvo Compatibility Mode" do AmethystTool v1.3.5.

### Novidades

- **Modo Denuvo (Aliases) no card do AmethystTool (aba Modo):** `ToggleSwitch` que liga/desliga
  `[compatibility] denuvo_aliases` em `%SteamPath%\amethysttool.toml`. Com a opcao ligada o AmethystTool cria os aliases
  `OpenSteamTool.dll` / `opensteamtool.toml` para o validador do Denuvo (TokeerDRM), mantendo o motor original privado.
  Desligado por padrao; vale a partir do proximo start da Steam.
- **Habilitacao:** o toggle so fica ativo com o AmethystTool instalado, o `amethysttool.toml` presente e a pagina livre
  (`ModeViewModel.CanToggleDenuvoAliases`); sem o arquivo ele fica desligado e desabilitado. O binding de `IsChecked` e
  one-way: o clique roda `ToggleDenuvoAliasesCommand` e so uma escrita bem-sucedida move o valor (falha = o toggle volta
  e um toast diz o motivo).
- **Install/update preserva a opcao:** o payload substitui o `amethysttool.toml`; se `denuvo_aliases` estava `true`,
  o valor e regravado logo apos o `ApplyPlan` (melhor esforco, antes de religar a Steam).

### Implementacao

- `AmethystToolConfig` (puro): edicao por linha, sem round trip de TOML. Altera so a linha da chave (mantendo
  indentacao e comentario), insere a chave no fim da secao existente (antes da linha em branco que a separa da proxima)
  ou anexa `[compatibility]` no fim do arquivo. Preserva CRLF/LF e BOM; ignora `[compatibility]` dentro de strings
  multilinha e `[[compatibility]]`; edita `compatibility.denuvo_aliases` na raiz; recusa (`FormatException`) tabela
  inline ou outras chaves pontilhadas `compatibility.*` na raiz, que tornariam o TOML invalido com um header novo.
- `AmethystToolService.SetDenuvoAliasesAsync(bool)` / `ReadDenuvoAliases()`: grava via `AtomicFile.WriteAllBytes`
  (temp + rename), nao cria o arquivo se ele nao existir e nao regrava quando o valor ja e o pedido.
- Strings novas (`Amethyst_Denuvo_*`, 6 chaves) nos 29 idiomas; `check-i18n.py` OK.
- Testes: `AmethystToolDenuvoAliasesTests` (edicao do TOML, arquivo em disco, card e bindings da `ModeView.xaml`).

## 1.7.13 · 2026-11-02

Maior atualizacao do fork ate hoje: vidro com Acrylic, backup de saves fora da Steam, badge "Instalado", auto-update so
pelo GitHub com SHA-256 fixado, CloudRedirect removido, app inteiro traduzido e build padronizado. Consolida as builds
locais 1.7.12.1 a 1.7.12.10 (nunca publicadas).

### Efeito vidro (Acrylic)

- **Mica trocado por Acrylic, shell a 65% (`0xA6`).** O Mica (1.7.12.8) estava ativo (DWM `SYSTEMBACKDROP_TYPE` = 2) mas
  era invisivel: em janela escura e uma cor lisa, sem desfoque (`#202020` sobre branco, preto e amarelo). Acrylic
  (`DWMSBT_TRANSIENTWINDOW`) desfoca o que esta atras e a cor do shell segue o fundo (`#2B2627` sobre branco, `#2C270A`
  sobre amarelo, `#191415` sobre preto; paginas constantes em `#231A1C`). A 80% (1.7.12.9) ainda parecia janela solida;
  65% foi escolha deliberada de visual sobre contraste: o texto do shell mantem 3:1 sobre o pior fundo (`#989898`,
  desktop claro) e AA (4,5:1) sobre desktop escuro (`#363636`). `GlassmorphismTests` reflete os dois patamares; o AA
  sobre desktop claro deixou de ser garantido. Gate inalterado: Windows 11 e sem alto contraste. Texto de ajuda
  (`Settings_Glass_Hint`) atualizado nos 30 idiomas.

### Novidades

- **Badge "Instalado" e ordenacao:** o card e o painel de detalhes do Gerenciar mostram um badge verde quando o manifest
  da Steam diz que o jogo esta inteiro no disco. Nova ordenacao padrao "Instalados primeiro" (instalados, depois o
  resto, cada grupo de A a Z), mantida em busca, Refresh e adicionar/remover.
- **Backup de saves multi-local:** a janela lista todos os lugares onde o jogo guarda saves (userdata da Steam,
  Documents, My Games, Saved Games, AppData Local/LocalLow/Roaming), com tamanho, e o usuario marca quais entram. Um zip
  so, com uma subpasta por local; Restaurar devolve cada uma ao seu lugar e zips antigos continuam restaurando. So
  nomes exatos sao verificados; "Adicionar pasta manualmente..." registra uma pasta por AppID (tambem em Configuracoes).
- **Backup de saves, pastas e importacao:** uma pasta por jogo dentro da pasta de backups (a primeira vez pergunta),
  pasta de backups configuravel (OneDrive, outro drive; "Resetar para auto" volta a `%AppData%\LuaToolsGui\SaveBackups`)
  e "Importar save (.zip)..." de qualquer lugar, com as mesmas checagens do restore (zip-slip, links, outros jogos,
  tamanho) e copia dos saves atuais antes.
- **Efeito vidro (Configuracoes > Geral, padrao ligado):** no Windows 11 a barra de titulo e o menu lateral ficam
  translucidos sobre o backdrop Acrylic (`GlassShellBrush` = cor da janela a 65%); as paginas continuam opacas
  (`NavigationViewContentBackground` do WPF-UI), entao o texto das paginas nao perde contraste. Troca ao vivo, sem
  reiniciar. Windows 10, alto contraste ou toggle desligado = janela solida como antes. Detalhes acima.
- **Aba Modo e onboarding:** o card volta a ser BetterSteamTools / BetterSteamTools Nightly (`madoiscool/BetterSteamTools`)
  com aviso de telemetria e DonateKeys; o onboarding instala so AmethystTool e o frontend Amethyst.

### Seguranca

- **CloudRedirect removido por completo:** repositorio e conta nao existem mais, e ele esta fora da politica de
  privacidade e confianca do fork. Sairam `CloudRedirectService` (baixava e executava `CloudRedirect.exe`), o modo e o
  fluxo CLI (`CloudRedirectCLI.exe /stfixer`), a deteccao por hash de `cloud_redirect.dll`, o add-on do Nightly
  (edicao de `[cloud]` no `opensteamtool.toml`), o botao "Manage", as constantes do `AppConfig` e 21 chaves de string
  nos 29 idiomas. `ModeKind.Cli` saiu junto: nenhum Mode executa mais binario baixado. `UnlockerMode.CloudRedirect`
  fica como tumulo (settings.json antigo continua parseando; `ActiveBackendPolicy` le o valor como "nenhum modo").
  Nao destrutivo: `cloud_redirect.dll` e o registro de instalacao antigos ficam no disco.
- **F-04, auto-update sem mirrors e com hash fixado:** `ProxiedFileDownloader` virou `OfficialGithubDownloader`. O feed
  e o `.nupkg` do proprio app deixam de passar pelos mirrors de terceiros (ghproxy, ghfast, ddlc, `lua.tools/api/gh`):
  so `github.com`/`api.github.com` por https, preso ao repo configurado (URL de outro repo, host, `http://` ou prefixo de
  mirror e recusada antes de qualquer requisicao). Antes de aceitar o pacote, o SHA-256 dele e comparado com o `digest`
  que a API do GitHub publica para aquele asset (`AssetIntegrity`, fail-closed): sem digest, API inacessivel, asset
  nao listado ou hash diferente = atualizacao recusada, arquivo apagado e linha `app-update: REFUSED ...` no `AppLog`.
  Falha de integridade encerra a checagem (nao tenta repo de backup); falha de rede ainda cai para o proximo repo.
- Os mirrors continuam valendo para manifests, plugin, unlockers e Steamless (cada um com seu proprio digest); so o
  auto-update do app mudou. Onde o github.com e bloqueado, atualizar a mao pela pagina de releases (aba Sobre).
- Testes: `OfficialGithubDownloaderTests` (mutacao validada: desligar a comparacao do hash derruba os testes).

### Strings

- **Traducao em massa (i18n):** as 272 chaves que estavam em `PENDING_TRANSLATION` (pagina Sobre, Downloads, Saves,
  erros do Hubcap, fonte do plugin, fluxo de inicializacao, avisos de consentimento, download de depots...) foram
  traduzidas nos 29 arquivos `Strings.*.resx` (as 159 que faltavam no pt-BR tambem; as 113 ja escritas pelo mantenedor
  ficaram intactas). Placeholders `{0}`/`{1}` e termos tecnicos (Hubcap, CloudRedirect, AmethystTool, SHA-256, `/login`,
  AppID, lua, manifest) preservados; "depot" segue o termo que cada idioma ja usa na pagina Depots.
  `PENDING_TRANSLATION` ficou vazio e `scripts/check-i18n.py` voltou a exigir paridade total (791 chaves em 29 arquivos).

### Performance

- Auditoria em `docs/performance-audit-2026-11-02.md` (o que foi corrigido e dividas D1-D5 com motivo).
- `SteamAppListCache`: lista de ~341k nomes lida/gravada por stream (antes: string do arquivo inteiro), gravacao
  atomica (.tmp + move). `SteamAppInfoCache`: blobs `details/<appid>.json` parseados direto do `FileStream`.
- `ImagePathToSourceConverter`: `DecodePixelWidth` por `ConverterParameter` + `Freeze()`; Downloads decodifica a
  184 px (era 460), tile do Fixes limitado a 460.
- `CefInjectorService`: script injetado composto uma vez por mudanca, nao mais a cada ~1 s.

### Build

- **F-17, build padronizado:** `global.json` fixa o SDK em `10.0.100` com `rollForward: latestFeature`; `.gitattributes`
  normaliza fins de linha (`* text=auto`, LF em `.sh/.py/.yml`, CRLF em `.sln/.ps1`, binarios explicitos); Central
  Package Management em `Directory.Packages.props` (versoes saem dos `.csproj`; pin exato do WPF-UI `[4.3.0]` mantido).
  Versoes resolvidas identicas.
- **CI:** `actions/checkout@v5`, `actions/setup-dotnet@v5` e `actions/setup-python@v6` (Node 24). O teste do checker de
  i18n deixou de depender de `PENDING_TRANSLATION` ter itens, e o harness node do `CefInjectorPairingTests` espera 30 s
  pela primeira resposta (cold start no runner tinha passado de 10 s).

### Correcoes

- **Diagnostico (auditoria):** 49 `catch` que engoliam excecao em caminhos funcionais (startup, protocolo `luatools://`,
  instalador de lua, DenuvoFix, servidor HTTP local, ponte CEF, LaunchModStore, PluginAdd/Installer, VMs de Download,
  Fixes, Home e Settings) passam a logar `contexto: Tipo: mensagem` no `AppLog`. Dois `.Result` apos `Task.WhenAll`
  viraram `await`. Sem mudanca de comportamento.
- **Limpeza de backups (Configuracoes > Manutencao):**
  - Backup com menos de 5 minutos (ou datado no futuro) recusa o lote inteiro: pode ser de uma instalacao em andamento.
    A idade e relida na hora (timestamp do nome da pasta, `LastWriteTime` do `.bak`).
  - Lote recusado ganha mensagem propria (`Settings_Backups_Err_BatchRefused`: nada foi apagado, e qual item) em vez de
    "N item(s) could not be deleted. Close Steam and try again."
  - O registro de instalacao do AmethystTool esquece a pasta de backup que foi apagada, e o card do Modo para de
    mostrar "Backup: <caminho>" inexistente (drive desconectado esconde sem esquecer).
  - TOCTOU residual do `DeleteTree` documentado (janela de microssegundos; fechar exigiria handle aberto no diretorio,
    como `AssetIntegrity.OpenPinned`).

### Testes

- `OfficialGithubDownloaderTests`, `AmethystToolBackupRecordTests`, novos casos em `BackupServiceTests` e
  `BackupCleanupViewModelTests`. Suite no CI (windows-latest): 2277/2277.

## 1.7.12 · 2026-11-01

Login cancelado tratado na hora, onboarding que para de voltar depois do login, e backup de saves que confere espaco e
Steam aberta. Consolida as builds locais 1.7.11.1 e 1.7.11.2, que nao foram publicadas.

### Novidades

- **Cancelar no Discord encerra o login na hora:** `WaitForCallbackAsync` trata `error=access_denied` (RFC 6749
  §4.1.2.1, so o parametro `error`, nao a palavra em `error_description`) como cancelamento explicito e lanca
  `SignInCancelledException` sem esperar o `ErrorGrace` de 30 s; o navegador recebe a pagina de falha. Os gates de
  `IsLocal`, verbo `GET`, caminho `/callback` e `Sec-Fetch-Dest` vem antes. O grace continua valendo para os demais
  erros (`server_error`, `temporarily_unavailable`...). Custo aceito: uma pagina local que navegue para
  `/callback?error=access_denied` cancela um login recem-iniciado tambem nos primeiros 30 s; custo de um clique.
- **Dialogo de login cancelado:** `AuthService.AskWhenSignInCancelled` (negacao ou timeout, `SignInCancelledException`)
  abre "Usar codigo manual" / "Tentar novamente" / Cancelar. Codigo manual fecha o overlay do onboarding, vai a
  Configuracoes e foca o campo do codigo (`SettingsViewModel.RequestCodeFocus`); Tentar novamente reinicia o fluxo
  depois de liberar a porta do listener. Vale para nav pane, Configuracoes e onboarding (todos passam por
  `AuthService.SignInAsync`). Fechar a janela do navegador nao e detectavel: continua sendo o timeout de 5 min.

### Correcoes

- **Onboarding:** `OnboardingComplete` passa a ser gravado quando um login tem sucesso (navegador ou codigo manual).
  "Usar codigo manual" sozinho continua sem marcar, entao desistir no meio mantem o onboarding.
- **Backup de saves, espaco:** criar backup exige tamanho bruto + 10% + 50 MB livres na unidade de `SaveBackups`
  (`RequiredFreeBytes`); sem espaco recusa antes de gravar (`SaveBackupOutcome.NoSpace`, toast com o valor). A copia de
  seguranca do restore herda a checagem. A conta do restore (soma exata) nao mudou.
- **Backup de saves, Steam aberta:** restaurar com a Steam rodando pergunta "Fechar Steam e continuar" / "Cancelar" e
  usa `StopSteamGraceful(allowKill: false)`; Steam que nao fecha deixa os saves intactos e avisa.

### Testes

- `OnboardingCompletionTests`, `SaveBackupViewModelTests`, novos casos em `SaveBackupServiceTests`,
  `AuthProviderDefenseTests` e `AuthCallbackTests`. Mutacao validada em cada item. Suite: 2107.

### Strings

- Novas chaves `Saves_*`, `Auth_SignInCancelled` e `Auth_TryAgain` so em en e pt-BR (`PENDING_TRANSLATION`).

## 1.7.11 · 2026-10-31

Startup Guard, backup de saves por jogo, aviso de lua sem manifestos e renomeacao do card do modo. Consolida as builds
locais 1.7.10.1 e 1.7.10.2, que nao foram publicadas.

### Novidades

- **Startup Guard:** `StartupGuard.RunAsync` (chamado em `App.RunStartupSteamFlowAsync` quando `plan.CloseSteam`)
  pergunta Reiniciar / Sair / Continuar mesmo assim. Esc/X = Sair. Continuar zera `CloseSteam` e `OfferReopen` e
  mostra aviso; Reiniciar religa a Steam sem oferecer o toast. O stop roda em `Task.Run` (UI nao trava). A escolha
  vai para o `AppLog` (`startup guard: Steam already running, user chose X`).
- **Backup de saves:** `SaveBackupService` zipa `userdata\<conta>\<appid>` (conta `0` ignorada, links ignorados) em
  `%AppData%\LuaToolsGui\SaveBackups\<appid>_<data>.zip` via `AtomicFile`, em `Task.Run`. Restaurar valida tudo antes
  (raiz/`:`/ADS, `FixAnalyzer.IsContained`, conta e appid, links no caminho, 4 GB), confere espaco livre no drive do
  `userdata` (falta de espaco = `Failed` antes de tocar em qualquer arquivo) e faz copia de seguranca dos saves atuais;
  se a copia falhar, a restauracao nao roda. Log de falha no meio cita a copia de seguranca.
- **Botao na aba Gerenciar:** `SaveBackupCommand` com `CanExecute` = `SaveBackupService.HasSavesOrBackups` (pasta de
  saves OU backup existente, para restaurar depois de apagar a pasta). Reavaliado ao fechar o dialogo.
- **Aviso de manifestos:** `ManifestJobFactory.InstallManifest` loga `WARN manifest-install` e mostra toast de 12 s
  quando `ManifestCount == 0` numa fonte buscada. Pula DLC (fonte nula) e toast quando a fonte e a Sadie. Um toast por
  job: o install roda uma vez por item e `Retry` so existe para Failed/Cancelled.

### Mudancas

- **Card do modo:** `DisplayName` passa de "BetterSteamTools" para "OpenSteamTool" (e Nightly), strings ajustadas em
  todos os idiomas. Ids de repo/dll/zip inalterados.
- **CheckSources:** cada retorno vazio de `LuaToolsApiClient.CheckSources` e logado com o motivo.
- `ToastService.Show` ganhou `duration` opcional.

### Testes

- `SaveBackupServiceTests`, `StartupGuardTests`, `NoManifestWarningTests`. Na RC: restauracao sem espaco nao toca nos
  saves nem cria copia de seguranca, `HasSavesOrBackups` com a pasta apagada, log da escolha do guard. Mutacao
  validada nos tres.

## 1.7.10 · 2026-10-23

Hotfix do card do AmethystTool na aba Modo quando o PC liga numa rede conectada mas sem internet.

### Correcoes

- **Card do AmethystTool:** `AmethystToolViewModel.RefreshAsync` pinta o estado local (`IsInstalledLocally`) antes
  de esperar `GetStatusAsync`. Antes, o card ficava nos valores iniciais ("Instalar", nao instalado) durante toda a
  consulta ao GitHub, que numa rede sem internet trava em vez de recusar (`GithubProxy` tenta direto e cada espelho,
  com `HttpClient.Timeout` de 5 min).
- **Timeout curto so no status:** `AmethystToolService.FetchLatestAsync` usa um `CancellationTokenSource` de 8 s
  (`StatusTimeout`). Estouro = "nao sei a ultima versao" (`Offline: true`); cancelamento do chamador continua
  propagando. O download do ZIP segue com o timeout de 5 min do `GithubProxy`.
- **Texto offline:** com `Offline && Installed` o card mostra "Versao local (Offline)" (nao mais "Em dia", que nada
  verificou) e o aviso "Sem conexao. Usando a versao instalada localmente." no lugar de "Nao foi possivel acessar o
  GitHub". Offline sem arquivos mantem a mensagem generica.
- **Instalar/atualizar sem rede:** `InstallAsync` devolve `Settings_AmethystTool_OfflineDownloadError` no lugar de
  `Plugin_Err_GithubUnreachable`; o `finally` do view model ja devolvia `IsBusy` para `false`.

### Testes

- `AmethystToolOfflineTests` (9): pre-pintura com rede pendurada, falso positivo sem arquivos, textos offline,
  regressao online, timeout de 8 s, cancelamento do chamador, erro de install offline e `IsBusy` apos falha.
  Mutacao: sem o `catch` do timeout e com a string antiga no install, os testes correspondentes falham; sem a
  pre-pintura, os dois testes de estado local falham.

### Strings

- Novas: `Settings_AmethystTool_OfflineStatus`, `Settings_AmethystTool_OfflineHint`,
  `Settings_AmethystTool_OfflineDownloadError` (en + pt-BR; as outras 28 linguas em `PENDING_TRANSLATION`).

## 1.7.9 · 2026-10-20

Correcao do pareamento de respostas do injetor CEF, regra de nome do manifest aplicada tambem ao arrastar e soltar,
mensagem honesta quando o CloudRedirect nao pode ser baixado, badges da aba Modo corrigidos, e defesas contra queda
do provider de login (Supabase).

Ressalva herdada da 1.7.7: o download de fix Denuvo (F-09) continua **sem** ter sido exercitado ao vivo (nao
ha jogo Denuvo instalado para o teste).

### Correcoes

- **Injetor CEF:** as respostas das chamadas da pagina da loja sao pareadas ao pedido por `id`, em vez de por
  ordem de chegada; uma resposta lenta ou perdida nao pode mais ser entregue a outro pedido. Timeout e `methodMap`
  miss agora vao para o log (`72778c7`).
- **`InstallManifestFile`:** `InstallManifestFileLocked` aplica `ManifestNameRegex` antes de escrever. Recusa
  `1234.manifest` e duplicatas do navegador (`123_456 (1).manifest`) com erro legivel. O caso legitimo
  (`<depot>_<gid>.manifest` montado pelo `DepotDownloaderService`) segue funcionando (`ea0459a`).

### Seguranca

- A regra de nome do manifest passa a valer tambem na entrada por arrastar e soltar: nada fora de
  `<depot>_<manifest>.manifest` e escrito no depotcache.

### UI

- **CloudRedirect:** quando o repositorio de origem esta indisponivel, a mensagem diz isso (chave
  `CloudRedirect_Err_RepoUnavailable`, EN e pt-BR) em vez de culpar o GitHub, e o painel add-on fica escondido
  (`ModeCatalog.CloudRedirectAddonAvailable`). A URL em `AppConfig` nao mudou (`e97282e`).
- **Badges da aba Modo:** AmethystTool RECOMENDADO, BetterSteamTools UPSTREAM, BetterSteamTools Nightly so
  EXPERIMENTAL (perde o selo de suporte a CloudRedirect) (`fbaa4b0`).

### Login e autenticacao

Motivo: queda do Supabase em 2026-10-20 (pico de usuarios).

- **Health check pre-login:** antes de abrir o navegador, `AuthService.IsProviderAvailableAsync` faz `GET
  /auth/v1/health` com `apikey` (timeout 3s, `AppConfig.SupabaseHealthUrl`). HEAD da 405 e sem `apikey` o Kong
  responde 401 sozinho. Se falhar: dialogo com *Tentar mesmo assim* / *Usar codigo manual* / *Cancelar*. Soft
  block: um falso negativo nunca impede o login.
- **Fallback manual visivel:** botao "Usar codigo manual" embaixo do erro de login na barra lateral (timeout de 5 min
  incluso) e no dialogo do health check. Leva ao campo do codigo `/login` em Configuracoes (fluxo existente).
- **Sessao preservada em falha transiente do refresh (5xx, timeout, rede).** So token revogado (400 com error_code
  conhecido) encerra a sessao. Antes, qualquer falha do refresh no startup apagava o `auth.dat`. O GoTrue sinaliza
  token invalido com 400 + `error_code` (`refresh_token_not_found`, `refresh_token_already_used`,
  `session_not_found`, `session_expired`, `validation_failed`); 401 vem do Kong. Codigo desconhecido, corpo nao-JSON
  ou 401 mantem a sessao. Backoff de 30s apos falha transiente evita martelar o servidor.
- **Refresh condicional no startup:** ja existia (folga de 2 min sobre `expires_at`); nao mexido.

### Testes

- Total: 1941, todos passando (1872 na 1.7.8). Testes novos para o regex do manifest, a mensagem do CloudRedirect, os
  badges (`ModeBadgeTests`) e as defesas de login (`AuthProviderDefenseTests`, 37 casos, mutacao verificada).

### Divida registrada para a 1.7.10

- `Mode_Badge_Upstream` sem traducao nos 28 idiomas (EN e pt-BR = "UPSTREAM"; os demais caem no ingles).
- Popups do BetterSteamTools Nightly na instalacao (`IPC spec not found`, `signature file not found`): bug do
  upstream (`OpenSteamTool` de julho/2026).
- CloudRedirect: trocar a fonte para um fork anonimo (decisao pendente).
- Polyfill: timeout virar falha explicita. **Decidido na 1.8.4: mantido `{success:true}`** (o `luatools.js` e do upstream `madoiscool/LTSP`, sem pin; o poll de status depende da forma `Object.keys(st).length <= 1`; ver `CefInjectorService.BuildInlinePolyfill`).
- `Verb = "runas"` em `HttpServerService` (decisao pendente).
- F-04 (auto-update por espelhos), F-09 (Denuvo sem teste ao vivo) e traducoes do F-10.
- Chaves `Auth_ProviderUnavailable`, `Auth_TryAnyway`, `Auth_UseManualCode`, `Auth_Cancel` sem traducao nos 28
  idiomas (so EN e pt-BR).
- Onboarding: o erro de login la nao tem o botao "Usar codigo manual" (o dialogo do health check vale ali tambem).

## 1.7.8 · 2026-10-09

Correcoes de travamento no Sair da bandeja, de tema e de instalacao por arrastar e soltar, mais o endurecimento
do log da ponte local e do callback de login, e as mensagens de erro dos servicos movidas para os arquivos de
idioma.

Ressalva herdada da 1.7.7: o download de fix Denuvo (F-09) continua **sem** ter sido exercitado ao vivo (nao
ha jogo Denuvo instalado para o teste).

### Sair da bandeja e cancelamento

- **Sair da bandeja deixava o processo vivo** (deadlock no `OnExit`). Corrigido.
- **O Steam so fecha no Sair quando foi o LuaTools quem o subiu** (PID rastreado), em vez de por nome.
- **`/cancel` alcanca adicoes feitas pelo `/add`** da loja, que antes seguiam ate o fim.

### Tema e toasts

- A cor de destaque e a rampa neutra acompanham o hot swap no conteudo central, inclusive a partir da segunda
  troca. A regressao do `SetCurrentValue` (`InvalidCastException` na pagina Depots) foi corrigida.
- Uma rajada de excecoes vira um unico toast de erro (limite de 10 s), em vez de uma fila.

### Instalacao por arrastar e soltar (F-07a, F-07b)

- Installs passam serializados pelo `LuaInstaller`; um drop durante um lote em andamento entra na fila do lote.
- O `.lua` escolhido num zip segue o mesmo criterio na previa e na instalacao (`SelectLuaEntry`), e
  `AppIdFromFileName` valida a forma `<appid>[_<build>].(lua|zip)`. `"3768760 (1).lua"` passou a ser recusado.
- `_installGate` redundante da fila removido.

### Login OAuth e ponte local (F-14, Option C, F-11, F-06)

- `SaveStored` nao dorme mais na thread de UI. O listener do callback so atende `GET /callback` local, como
  navegacao de documento; um codigo forjado nao derruba o login. Sem `state` proprio, porque o Supabase o
  rejeita.
- **Grace de 30 s:** um `error_description` nos primeiros 30 s do listener e ignorado. Ressalva: uma negacao
  legitima nesse intervalo tambem e descartada, e o botao espera o timeout de 5 min.
- `/log` neutraliza CR/LF (nao da mais para forjar linhas), o log passa a ter a data, e `ex.Message` nao e mais
  devolvido ao chamador em `/remove`, `/check-sources`, `/open-url` e `/check-updates` (vai sanitizado para o log).
- O `HttpListenerException 995` do shutdown deixou de aparecer no `crash.log`; outros erros do accept continuam
  reportados.

### Idiomas (F-10)

- 30 mensagens de erro em ingles dos servicos (`LuaInstaller`, `UnlockerService`, `AuthService`,
  `LuaToolsApiClient`, `App`) foram para `Strings.resx`, com traducao pt-BR. Os outros 28 idiomas mostram ingles
  nessas chaves ate a traducao (lista `PENDING_TRANSLATION` do `check-i18n.py`).

### Testes

- A suite deixou de escrever no `plugin-backend.log` real (log redirecionado para um diretorio temporario).
  Total: 1872, todos passando (o `ThemeRepaintTests.A_standalone_dictionary_...` e um flake conhecido).

### Divida registrada para a 1.7.9

- F-04: auto-update por espelhos de terceiros sem pin de origem (opt-in, desligado por padrao).
- Traducao das 30 chaves do F-10 para os outros 28 idiomas.
- 4 textos do HTML da pagina de resultado do login (`ResultPage`) ainda em ingles.

## 1.7.7 · 2026-10-08

Correcoes dos achados da sondagem de 2026-10-03: F-01, F-02, F-03 e F-05 (seguranca), F-08, F-09 e F-13
(recursos, higiene e recuperacao).

Verificacao ao vivo antes da publicacao, com o binario publicado e o plugin real: `/add` pela loja passou
pela ponte autenticada (tres jogos instalados). O download de fix Denuvo (F-09) **nao** foi exercitado contra
a API real: se o host R2 for recusado, ele aparece no `plugin-backend.log` como `Signed download refused`.

### O plugin da loja nao se atualiza mais sozinho sem opt-in (F-01)

`App.RunUpdateFlowAsync` chamava `GetStatusAsync`/`InstallAsync` direto. O gate `PluginAutoUpdate` vivia
so em `PluginInstallerService.AutoUpdateAsync`, que esse fluxo nunca chamava. Com o plugin instalado, a
cada abertura da Steam (`--tray-locked`) o app consultava o GitHub e, havendo release nova, trocava o
`winmm.dll` da raiz da Steam e a reiniciava, mesmo com `PluginAutoUpdate` desligado por padrao e o README
dizendo que nada na raiz muda sem o usuario apertar Install/Update.

- O fluxo agora passa por `AutoUpdateAsync` (novo callback opcional `beforeInstall` mantem o toast "Steam
  will restart"). Com o gate desligado nao ha nem a consulta ao GitHub.
- `GetStatusAsync`/`InstallAsync` viraram `virtual` para o teste contar chamadas.
- Origem: o fluxo inline veio do import do fork (`415cfc2`); o hardening `f32de88` pos o gate na camada
  errada. Verificado por leitura e por teste (inclusive com o gate removido de proposito); nao reproduzido
  contra uma release real do plugin.

### Ponte HTTP local exige token e verbo (F-02)

A ponte da porta 6767 servia sem token qualquer requisicao sem `Origin` (e qualquer origem Steam), sob a
premissa de que navegador sempre envia `Origin`. Nao envia: um `GET` por navegacao ou `<img>` nao tem. Alem
disso `MatchPost` era alias de `MatchGet`, entao `/add`, `/remove`, `/cancel`, `/open/fix` e as outras rotas
com efeito colateral tambem respondiam a `GET`. Qualquer pagina aberta no navegador podia apagar um lua ou
iniciar uma instalacao, as cegas.

- `LocalApiAccessPolicy.Evaluate(host, token, expectedToken)` devolve `bool`: `Host` de loopback literal **e**
  token correto. Saem a allow-list de origens, o eco de CORS (`SetCors`) e o atalho de `OPTIONS`: nenhum tinha
  chamador legitimo. `Host` continua sendo checado antes do token (anti DNS-rebinding).
- `MatchGet`/`MatchPost` exigem `GET`/`POST`.
- O plugin nao e afetado: todo RPC passa pelo `CefInjectorService`, cujo mapa usa os verbos exatos e anexa o
  token do lado C#. Conferido no `luatools.js` instalado (nenhum `fetch` direto para a 6767).
- Seam de teste: `HttpServerService.Port` (interno, padrao 6767) e `HandleRequest` interno.

### InstallZip so escreve manifests com nome `<depot>_<gid>.manifest` (F-03)

`InstallZip` gravava `Path.Combine(depotcache, entry.Name)` com `overwrite`. Um nome com letra de unidade
(`D:x.manifest`) faz `Path.Combine` devolver o segundo argumento: o arquivo escapava de `depotcache` e o
resultado ainda dizia "sucesso". O caminho principal de manifests (aba Add, plugin da loja, ponte, arrastar e
soltar) chama `InstallZip` sem passar pelo `FixAnalyzer`, que so roda na aba Fixes. `..\` **nao** escapa: o
.NET 10 normaliza `\` em `FullName`/`Name` (testado).

- Entrada `.manifest` so e extraida se casar `^[0-9]+_[0-9]+\.manifest\z`. O resto e pulado, listado em
  `InstallResult.Failed` e sinalizado em `InstallResult.Error`. `.lua` e manifests validos do mesmo zip seguem
  normalmente.
- Reproduzido de ponta a ponta contra o binario compilado antes da correcao; os testes novos falham no codigo
  antigo.
- O mesmo codigo existe no upstream v1.3.2.

### Escrita atomica (F-05)

`stplug-in\<appid>.lua`, manifests do `depotcache`, `details\<appid>.json` e `auth.dat` eram gravados no
lugar. Uma queda no meio deixava um arquivo truncado que o app passava a tratar como valido (manifest
truncado e pulado como "ja instalado"; blob de detalhes truncado conta como em cache para sempre, porque
`HasFullDetails` e so `File.Exists`).

- Novo `AtomicFile.Write`: arquivo temporario irmao + `File.Move(overwrite)`. Se a Steam mantiver o destino
  aberto sem `FILE_SHARE_DELETE` (o rename e recusado, a escrita no lugar nao seria), cai para a escrita no
  lugar: nunca pior que antes.
- Nao feito: validar o blob por parse em `HasFullDetails` (caminho quente; a escrita atomica remove a causa).
  `DenuvoFixService`, `SteamAppListCache` e `LuaVault.SaveIndex` ficam de fora.

### Download parcial em `%TEMP%` e travamento sem dados (F-08)

`LuaToolsApiClient.SaveResponseAsync` (unico ponto que grava downloads do lua.tools: fila, aba Fixes,
manifest de depot) nao apagava o parcial quando o corpo falhava ou era cancelado. A fila nunca recebia o
`DownloadedFile`, entao `DeleteStaged` nao via o caminho. Com `ResponseHeadersRead`, o `HttpClient.Timeout`
de 5 min so cobre ate os cabecalhos: um servidor que parava de mandar dados depois deles travava o download
ate o usuario cancelar.

- `try/catch` em volta da gravacao: falha, cancelamento ou stall apagam o parcial (streams ja fechados) e
  relancam.
- Prazo por leitura (`AppConfig.DownloadStallTimeout`, 60 s, via `CancelAfter` num CTS ligado). Limita
  silencio, nao duracao: link lento que segue mandando dados nunca dispara. Stall vira `ApiException` ("stopped
  sending data"), nao `OperationCanceledException`, para a fila nao mostrar como cancelamento do usuario.
- Nome do `Content-Disposition`: vazio, `.`/`..` e nome de dispositivo (`CON`, `NUL.zip`, `COM1`...) caem no
  nome de fallback. Separadores ja eram trocados por `_` (sem traversal).
- **Nao feito, de proposito:** prefixar o nome para evitar colisao. O nome staged e a identidade do build
  (`LuaInstaller.BuildIdFromFileName` le `<appid>_<buildid>.lua` do caminho staged), entao prefixar tiraria os
  pins. A dedupe `manifest:<appid>` da fila cobre o caso comum. Teto de tamanho tambem nao: nao ha dado do
  maior download legitimo (slot `fix` do Denuvo); com o parcial apagado, disco cheio limpa o que escreveu.

### URL assinada do fix Denuvo sem validacao (F-09)

`DownloadDenuvoAsync` seguia qualquer URL devolvida por `/api/denuvo/download`, e o zip e extraido na pasta
do jogo. `DownloadFromUrlAsync` agora recusa, antes de qualquer requisicao, URL que nao seja `https`, com host
IP literal (loopback, link-local, rede local) ou `localhost`, e outros esquemas (`file:`, `ftp:`). O host
recusado vai para o `plugin-backend.log` (so esquema + host, via `GithubProxy.Redact`; caminho e query levam a
assinatura).

- Sem allow-list de host: o link e R2 assinado, mas nada no repo fixa qual hostname, e
  `GithubProxy.IsTrustedDownloadUrl` e lista so de GitHub. Um host com nome que resolve para loopback por DNS
  nao e pego (exigiria resolver o nome; o ganho e so de higiene, ver a sondagem).

### `.bak` do indice do cofre de builds (F-13)

`LuaVault.SaveIndex` copiava `index.json` sobre `index.json.bak` a cada gravacao, inclusive com o
`index.json` corrompido: destruia a ultima copia boa. Lendo o codigo, a recuperacao que a sondagem supunha
tambem nao acontecia: `LoadIndex` lia o principal e o `.bak` dentro do MESMO `try`, entao um `index.json`
truncado (`JsonException`) caia direto num indice vazio sem tentar o `.bak`. Um JSON com `"Variants": null`
era aceito e estourava depois.

- `TryReadIndex` (ausente, nao-JSON ou sem lista de variantes -> `null`) usado pelos dois: `LoadIndex` cai
  para o `.bak` arquivo a arquivo, e `SaveIndex` so faz backup de um indice legivel. Corrigir so o
  `SaveIndex` compraria uma gravacao: a seguinte faria backup do indice quase vazio escrito sobre o corrompido.
- Indice valido e vazio (todas as builds apagadas) continua sendo legivel: nao ressuscita o `.bak`.

### Testes

+50 (1.682 -> 1.732) na primeira rodada: `PluginAutoUpdateGateTests`, `InstallZipTests` (primeiros testes
diretos de `InstallZip`), `HttpServerRoutesTests` (listener real em porta livre sobre o `HandleRequest` real),
`AtomicFileTests`, e `LocalApiAccessPolicyTests` reescrito.

+48 (1.732 -> 1.780) na segunda: `StagedDownloadTests` (corpo que falha, cancela, fica em silencio, e um lento
mas constante que nao pode ser confundido com stall; nomes aceitos e recusados), `SignedDownloadUrlTests`
(inclusive que a recusa acontece antes de qualquer conexao e loga o host sem a assinatura) e 8 em
`LuaVaultTests` (indice truncado, nao-JSON, `Variants: null`, `[]`, e indice vazio valido). Os testes novos do
cofre falham contra o `LuaVault.cs` anterior.

Cada correcao foi testada por mutacao (gate, verbo, token, regex, atomicidade, limpeza do parcial, prazo de
leitura, cada clausula da validacao de URL e do indice removidos de proposito: os testes falham).

### Fora do escopo (pendencias da sondagem)

F-04 (auto-update opt-in via espelhos de terceiros), F-06 (ruido `HttpListenerException 995` no
`crash.log`), F-07 (Drop/Fixes fora de `_installGate` e sincronos na UI), F-10 (~20 mensagens de erro em
ingles nos servicos; as novas de F-08/F-09 seguem o mesmo padrao), F-11 (`/log` sem neutralizar `\n`), F-14
(login OAuth derrubavel por qualquer pagina), F-17 (`global.json`/`Directory.Packages.props`/`.gitattributes`).
Do F-08: colisao de nome entre downloads simultaneos e teto de tamanho.

## 1.7.6 · 2026-09-25

### appdetails deixou de responder pela chave do appid pedido

`SteamAppInfoCache` fazia `doc.RootElement.GetProperty(appid.ToString())` em `ResolveAsync` e em
`EnsureFullDetailsAsync`. Desde ~set/2026 a Steam devolve a entrada de todo app que TEM app-filho (DLC,
trilha sonora) sob a chave **do filho**. Medido em 2026-09-25 com a URL exata do app
(`?appids=<id>&cc=us&l=english`), 21 jogos reais:

| Pedido | Chave devolvida | `data.steam_appid` |
|---|---|---|
| 730 (Counter-Strike 2) | `2678630` | 730 |
| 500 (Left 4 Dead) | `1660740` | 500 |
| 620 (Portal 2) | `323180` | 620 |
| 570 (Dota 2) | `2120612` | 570 |
| 1245620 (Elden Ring) | `2855530` | 1245620 |
| 1091500 (Cyberpunk 2077) | `2441600` | 1091500 |

16 dos 21 vieram sob chave de filho; 5 ainda sob o proprio id (10, 240, 4000, 271590, 1174180). Todo
`success:false` (app isolado 1660740, id inexistente) veio sob o id pedido. Em 100% dos casos
`data.steam_appid` ecoou o id pedido, e sempre houve exatamente uma entrada.

- **Sintoma:** `GetProperty` lancava `KeyNotFoundException` direto num `catch { return null; }`. Nome, capa
  (fallback `header_image`), filtros e sinopse do flyout ficavam vazios para jogos populares ainda nao
  cacheados, sem nenhuma linha de log. O backfill devolvia `false` e re-tentava a cada sessao, gastando vagas
  da janela de 190 req/200 s.
- **Correcao, portada do upstream v1.3.2 (commit `0485dec`):** `FindAppDetailsEntry` tenta a chave direta
  (recusada se o `data` dela nomear outro app) e depois varre as entradas procurando
  `data.steam_appid == appid`. **Sem prova, devolve nulo**: nao existe fallback "so ha uma entrada, pega",
  porque escrever os dados do jogo errado em `details\<appid>.json` e permanente e silencioso, enquanto
  nao resolver custa uma requisicao e se cura sozinho.
- **Nao-casamento nao grava o marcador `"{}"`** (ele e permanente: `HasFullDetails` ficaria verdadeiro para
  sempre). Loga uma linha por app por sessao via `AppLog`, que passa pelo `LogSanitizer`. So o appid vai ao
  log.
- Parsing defensivo: `success`, `data` e `name` via `TryGetProperty`; `success:true` sem objeto `data` e
  tratado como indisponivel, igual ao upstream.
- `FindAppDetailsEntry` e pura (sem I/O) e `internal`, testavel sem stub de HTTP.

### Divergencias deliberadas do upstream

- **`AppLog.Log` no lugar do `ILogger<SteamAppInfoCache>`** que o upstream injeta no construtor. Construtor
  e registro de DI ficam intocados.
- **URL em constante:** `AppConfig.SteamAppDetailsUrl`, ao lado de `SteamStoreSearchUrl`/`SteamFeaturedUrl`,
  e um helper `AppDetailsUrl(appid)` no lugar das duas copias da string interpolada.
- `TryGetSuccessfulData` junta a checagem `success`/`data` que o upstream repete nos dois metodos.
- **Nada mais da v1.3.2 foi portado.** Fallback de DNS pela Cloudflare (`DohResolver`, `AppHttp`,
  `DnsMode`), reescrita do `ProxiedFileDownloader`, BOMs acrescentados e os servicos que o fork nao tem
  ficaram de fora. Raciocinio na analise de portabilidade da v1.3.2.

### Cache existente

Nenhuma invalidacao. O codigo antigo lancava **antes** de gravar, entao nenhum app afetado recebeu `"{}"`
indevido; os blobs gravados antes da mudanca da Steam continuam validos. Conferido numa instalacao real:
16 blobs, todos com `steam_appid` igual ao nome do arquivo, zero marcadores vazios.

### Auto-update do app desligado por padrao

Decisao do mantenedor: quem usa o app nao queria que ele se substituisse sozinho a cada release publicada.
De 1.3.0 a 1.7.5 o padrao compilado apontava para o repositorio do fork; agora volta a ser vazio.

- **`AppConfig.GithubReleasesRepos = []`.** `UpdateService` resolve `settings.AppUpdateRepos ?? GithubReleasesRepos`;
  vazio da `IsDisabled`, nenhum `UpdateManager` e construido e `CheckAndStageAsync` retorna antes de qualquer
  requisicao. O caminho ja existia e ja era coberto (`Unconfigured_DisablesSelfUpdate`); so o valor mudou.
- **Opt-in intacto:** `"AppUpdateRepos": ["https://github.com/ArthurS357/LuaTools_Amethyst"]` no
  `settings.json` religa, com a mesma validacao (`AppUpdateSources`: so https + github.com, upstream recusado).
- **`AppConfig.ForkRepositoryUrl`**, separado do feed. O About caia em `GithubReleasesRepos.FirstOrDefault()`
  para o link do repositorio; com o feed vazio, o botao ficaria sem destino justamente quando o texto manda
  "atualizar manualmente pelo repositorio abaixo".
- **`VelopackApp.Build().SetAutoApplyOnStartup(false)`.** O padrao do Velopack e aplicar no start qualquer
  pacote mais novo ja baixado. Com update opt-in, um pacote que ficou no disco de quando o usuario tinha
  optado (e depois desligou) nao pode trocar o binario no proximo start. Update optado continua aplicando
  na saida (`UpdateService.ApplyOnExit`).
- **Transicao:** instalacoes 1.7.5 ainda tem o update ligado (codigo delas). Elas baixam e aplicam a 1.7.6
  sozinhas, uma ultima vez; a partir da 1.7.6 nada mais e buscado sem opt-in. Nao ha como mudar isso daqui.
- README (tabela, secao "Updating" reescrita, tabela de chaves) e CONTRIBUTING atualizados. A tabela do README
  dizia "Off by default" desde a base 1.3.0 e estava errada ate aqui; agora volta a ser verdade.

### Jogo adicionado na sessao so ganhava nome/capa depois de reiniciar

Pre-existente, tambem no upstream v1.3.2. `GetCached(appid)` memoiza `null` quando nao ha
`details\<appid>.json` no disco (para nao reler o disco a cada render da grade). Mas `ResolveAsync` comecava
com `if (_cache.TryGetValue(appid, out var cached)) return cached;` e devolvia esse `null` **sem ir a rede**,
e `EnsureFullDetailsAsync` so aquecia o indice em RAM com `!_cache.ContainsKey(appid)`, tambem falso com o
`null` memoizado.

- **Sintoma:** todo chamador no padrao `GetCached(id) ?? await ResolveAsync(id)` (capas e nomes do Manage,
  nomes de DLC no Builds, Download, DropInstall) nunca buscava um jogo sem blob no disco. O handler
  `luaInstaller.Installed` em `App.xaml.cs` baixava o blob e atualizava a Home de novo esperando a capa, mas a
  memoizacao escondia o resultado ate o app reiniciar.
- **Correcao:** `ResolveAsync` so aceita o `null` memoizado como resposta quando **ha** blob no disco (o
  marcador `"{}"` de deslistado, que continua sem ir a rede); sem blob, busca. `EnsureFullDetailsAsync`
  aquece a RAM quando o valor e `null`, nao so quando a chave falta. A memoizacao negativa do `GetCached`
  fica como estava.
- Construtor `internal SteamAppInfoCache(CacheService, HttpMessageHandler)` como seam de teste, no molde do
  `SteamDepotInfo`. Construtor publico e registro de DI intocados.

### Testes

- **+23 testes (total: 1682).**
- **+20** `SteamAppInfoCacheTests`: os 12 casos do upstream (formato filho, formato direto, `success:false`
  achado pela chave, entrada de outro app recusada, 6 payloads improvaveis, chave direta vence a varredura,
  chave direta com dados de outro app recusada) e 8 proprios com os formatos medidos ao vivo (CS2 sob
  `2678630` com o blob completo, id-filho que nao resolve para o pai, 6 pares medidos).
- **+1** `SteamAppInfoCacheNegativeMemoTests`: `GetCached` de um id sem blob, depois `ResolveAsync` tem de
  fazer uma requisicao (stub responde 500, nada gravado em `%AppData%`). Falha com a guarda antiga (0
  requisicoes).
- **+2** `AppUpdateSourcesTests`: o valor de opt-in documentado (`ForkRepositoryUrl`) e aceito; e guarda de
  fonte exigindo `.SetAutoApplyOnStartup(false)` no `Program.cs`. `CompiledInDefault_PointsAtThisForkAndIsAccepted`
  virou `CompiledInDefault_IsEmpty_SoSelfUpdateIsOff`; `ContentSourceIsolationTests` passa a checar o feed de
  opt-in, ja que o padrao vazio nao toca nada.
- Mutacao manual: desligar a varredura por `steam_appid` derruba os casos de chave-filho.
- `ChangelogTests`: versao `1.7.6` e ancoras rotacionadas (inclui "off by default").

### Politica

- **Uma mudanca, na direcao de menos rede:** o app nao busca nem instala versao nova sem opt-in.
- Nenhuma telemetria, elevacao UAC ou envio de chaves reintroduzido. `AssetIntegrity`, `LogSanitizer`, DPAPI e
  quarentena intocados. Formato do `settings.json` inalterado (`AppUpdateRepos` ja existia). Nenhuma
  dependencia nova, nenhuma requisicao de rede nova, nenhuma string de UI nova.

## 1.7.5 · 2026-09-14

### CI quebrado por encoding: era o csproj, nao um XAML

O build do GitHub Actions falhava com
`Microsoft.WinFX.targets(440,8): error : Invalid character in the given encoding. Line 19, position 64.`
A mensagem aponta para `LuaToolsGui.csproj`, e e ele: o commit `4d9a52f` (bump da 1.7.4) regravou o arquivo
em **Windows-1252 sem BOM**; o comportamento padrao do `Set-Content` do Windows PowerShell 5.1. Oito
caracteres de comentario viraram bytes unicos que nao sao UTF-8 valido:

| Linha:coluna | Era (UTF-8)            | Virou (1252) |
|--------------|------------------------|--------------|
| 19:64        | `·` `C2 B7`            | `B7`         |
| 19:66        | `…` `E2 80 A6`         | `85`         |
| 20, 74, 80   | `—` `E2 80 94`         | `97`         |
| 88 (duas)    | `—` `E2 80 94`         | `97`         |
| 32           | `…` `E2 80 A6`         | `85`         |
| 1            | BOM `EF BB BF`         | (removido)   |

- **Por que o build local passava:** a avaliacao do MSBuild tolera o arquivo; quem quebra e a task
  `GenerateTemporaryTargetAssembly` (linha 440 do WinFX.targets), que recarrega o csproj com um leitor XML
  estrito. Ela so roda no markup pass, que o build incremental pulava. `dotnet clean` + build reproduz o
  erro identico.
- **Correcao cirurgica:** os bytes foram decodificados como 1252 e regravados como UTF-8 com BOM. O arquivo
  e byte-a-byte igual ao de `54775ad`, exceto a linha do `<Version>`.
- **Nao era XAML e nao era BEL.** Varredura de todos os arquivos versionados: nenhum caractere de controle
  em lugar nenhum.

### O mesmo commit deixou mais dois estragos

- **`<Version>` ficou `1.7.3.1`.** O pacote publicado `LuaToolsAmethyst-1.7.4-full.nupkg` contem um
  `LuaTools.exe` que se identifica como `1.7.3.1+54775ad`. Por isso `ChangelogTests` falhava (2 testes)
  assim que o build voltava a compilar.
- **Este arquivo virou mojibake** no commit `1488b15`: lido como 1252 e regravado como UTF-8 (`—`, `E2 80 94`,
  virou tres caracteres, `C3 A2 E2 82 AC E2 80 9D`; 500 ocorrencias), com a entrada da 1.7.4 colada ACIMA do titulo. A conversao e reversivel; o
  conteudo abaixo e byte-a-byte o de `54775ad`, com a 1.7.4 reposicionada.

### Verificacao de encoding no CI

`scripts/check-encoding.py` roda no workflow `build` **antes** do restore, precedido pelos proprios testes
(`scripts/tests/test_check_encoding.py`): um checker quebrado reporta arvore limpa. Para cada arquivo de
texto versionado falha em: UTF-16/UTF-32 (com ou sem BOM, nomeado como tal); byte que nao e UTF-8 (um BOM
inicial permitido); BOM duplo ou `U+FEFF` no meio do arquivo; controle C0 alem de TAB/LF/CR, e DEL; controle
C1 (`U+0080`–`U+009F`, o rastro de cp1252 lido como Latin-1, que o detector de mojibake nao ve); `U+FFFD`; e
texto duplamente codificado via cp1252. Arquivo vazio e arquivo so com BOM passam. Stdlib apenas, sem
`pip install`, igual ao `check-i18n.py`. 27 testes; rodado contra as 29 linguas sem nenhum falso positivo.

- **Saida com `errors="backslashreplace"`.** O stdout em pipe do runner Windows e cp1252; um diagnostico que
  cita texto fora dele virava traceback no lugar do achado.
- **Os padroes nunca aparecem literais** no script nem nos testes (sao montados com `chr()`/`decode` em
  runtime), senao o checker reprovaria a si mesmo ao ser commitado.

### Aviso de manifests removido

O cartao da 1.7.3 mandava usar Sadie (Hubcap) ou Ryuu e **desligar** "Auto Update Apps (Don't Lock
Manifests)". Isso deixou de ser verdade: o modo BetterSteamTools do upstream agora obtem manifests por
crowd-sourcing (o servidor de manifests do LuaTools distribui os que faltam e recebe os que o cliente ja
tem), e a orientacao nova e **religar** a opcao e re-adicionar as luas. Um aviso que contradiz a orientacao
atual e pior do que nenhum.

- Removidos: `Views/ManifestSourceNotice.xaml` e `.xaml.cs`; as duas inclusoes (Add: `DownloadView`,
  Builds: `BuildsView`, incluindo o `StackPanel` que existia so para hospedar o cartao e o
  `xmlns:views` que so ele usava no `BuildsView`); `AppConfig.ShowManifestSourceNotice`; as quatro chaves
  `Notice_Manifests_*` do `Strings.resx`, do `Strings.Designer.cs` e do `PENDING_TRANSLATION`;
  `ManifestSourceNoticeTests`; a secao do README.
- **Nenhum aviso substituto, de proposito.** A orientacao ainda muda rapido e a aba Mode ja expoe o modo.
- **Nada da GUI mudou para isso.** O crowd-sourcing mora no motor do BetterSteamTools, que a aba Mode baixa;
  este app nao faz nenhuma requisicao nova.
- **Changelog in-app e release notes nao citam envio nem contribuicao de manifests.** Dizem so que o modo do
  upstream resolveu o problema. Um fork focado em privacidade nao promove, em texto proprio, funcionalidade
  de terceiro que envia dados do usuario. O registro tecnico acima fica aqui, no changelog de engenharia.
- Changelog in-app: a entrada 1.7.3 deixa de repetir a instrucao antiga, e ganha uma entrada 1.7.4 marcada
  como inserida retroativamente.
- A nota da release v1.7.4 no GitHub foi corrigida: o binario publicado reporta `1.7.3.1`, nao `1.7.4.0`.

### Testes

- **-6 testes (total: 1659).** Os 4 de `ManifestSourceNoticeTests` e os 2 casos que `ViewParseTests`
  gerava para o arquivo removido (a teoria enumera `Views/*.xaml`, nao precisou de edicao).
- **+27 testes Python** para o checker de encoding (total em `scripts/tests`: 44).
- `ChangelogTests`: versao `1.7.5` e ancoras rotacionadas para o que esta versao e.

### Sem mudanca de politica

- Nenhuma telemetria, auto-update, elevacao UAC ou envio de chaves reintroduzido. `AssetIntegrity`,
  `LogSanitizer`, DPAPI e quarentena intocados. `settings.json` inalterado. Nenhuma dependencia nova.

## 1.7.4 · 2026-09-09
- Corrige binário empacotado com versão antiga (1.7.2) na release 1.7.3.
- Nota (1.7.5): o `<Version>` do csproj ficou `1.7.3.1` neste commit, e o executavel publicado se
  identifica assim. Corrigido na 1.7.5.

## 1.7.3 · 2026-09-09

Porta os tres fixes da v1.3.1 do upstream. Dois eram bugs que o Amethyst herdou; o terceiro nunca existiu
aqui e foi implementado ja com as correcoes que o upstream levou uma versao para descobrir.

### Manifests eram escritos numa pasta que a Steam nao le

`SteamService.DepotCacheDir` apontava para `<Steam>\config\depotcache`. A Steam le `<Steam>\depotcache`:
irmao de `steamapps`, nao filho de `config`. A assimetria e real e nao e erro de digitacao: `stplug-in` fica
sob `config` porque e do SteamTools; `depotcache` e da propria Steam.

O efeito era silencioso e por isso sobreviveu tanto tempo: um manifest na pasta errada e invisivel para a
Steam, entao o depot pinado resolve para nada e o download nunca comeca, sem erro em lugar nenhum. O lado
de leitura estava igualmente errado, entao o app tinha cache hit em arquivos que a Steam nao enxerga e cache
miss em arquivos que ela ja tinha.

- Caminho de escrita corrigido; `LegacyDepotCacheDir` existe apenas como **fallback de leitura**, nunca de
  escrita, para que manifests ainda nao migrados continuem contando como cacheados.
- `DepotCacheMigrationService` move o que ficou preso, no startup. Silencioso, idempotente, nunca sobrescreve,
  e so move arquivo cujos bytes batem com o nome que ele mesmo carrega: um manifest truncado que chegasse ao
  depotcache real seria grudento, porque o instalador pula destino existente.
- Sete testes fixavam o caminho errado. Eles codificavam o bug e foram corrigidos junto.

### Fixes Denuvo podem ser desfeitos

O Amethyst aplicava um fix extraindo o zip e nao registrava nada, sem backup, sem record, sem botao. Agora
`DenuvoFixService` grava o que mudou, em quatro fases (planejar → gravar o record → aplicar → assentar os
fatos), e o record e o que faz o botao Revert aparecer.

- **Backup e chaveado pelo caminho relativo completo.** Zips de fix repetem o mesmo nome em pastas diferentes
  (`steam_api64.dll`, `config.ini`); chavear por nome colapsaria os dois num unico `.bak`.
- **Cada entrada guarda o SHA-256 do que o fix escreveu.** Se o arquivo em disco nao e mais aquele, o revert
  para em vez de sobrescrever: pega fix empilhado, update do jogo e edicao manual, que nenhuma regra de
  ordem pegaria.
- **Uma saida, um toast.** Revert parcial (caso comum: arquivo travado com o jogo aberto) mantem backups e
  record de proposito, para continuar re-tentavel.
- **Mais restrito que o upstream:** deletar um arquivo `added` exige hash. `FileHash.Matches` responde "true"
  para hash ausente ("nada a verificar"), o que num ramo que DELETA significa deletar sem verificar. Todo
  record deste app tem hash, entao exigir custa nada e fecha o caso do record plantado por um zip.

### Filtro "My games" na aba Fixes

Mostra so os jogos com lua em `stplug-in`. A contagem no tooltip e a **intersecao** com o listing, nao o total
da biblioteca: no upstream, 243 luas adicionadas anunciavam "243 jogos com fixes" enquanto a grade filtrada
mostrava uma duzia.

### Aviso sobre a mudanca da Steam

Numa manutencao de setembro de 2026 a Steam fechou o metodo que clientes tipo SteamTools usavam para obter
manifests de jogos **nao possuidos**. A saida e operacional, nao tecnica: usar fonte que entregue os
manifests (Sadie/Hubcap ou Ryuu), desligar "Auto Update Apps (Don't Lock Manifests)", e re-adicionar o que
tiver sido adicionado do jeito antigo. **O app nao consegue detectar nada disso**, entao ele fala.

`Views/ManifestSourceNotice.xaml`: cartao estatico, sem view model, sem comando, sem rede, sem estado
persistido. Aparece em duas telas: a Add, logo acima da lista de fontes (onde a escolha acontece), e o
painel de depots do Builds (onde um manifest que nao pode ser obtido vira a falha que o usuario ve).

- **Interruptor unico:** `AppConfig.ShowManifestSourceNotice`. Escrito como expressao condicional e nao
  como `if` porque a constante e de tempo de compilacao e o corpo do `if` seria provadamente inalcancavel:
  CS0162 e erro neste build.
- **Sem `{Binding}`.** As duas paginas hospedeiras tem DataContexts que nao tem nada em comum; um binding
  resolveria contra a pagina hospedeira e renderizaria vazio em pelo menos uma. Ha teste fixando isso.
- **Nao dispensavel, de proposito.** Dispensar exigiria um campo em `AppSettings`, e todo campo novo tem de
  entrar no predicado `empty` do `SaveCore`: ja apagou o `settings.json` duas vezes. Nao vale por um cartao.
- **Ingles apenas, deliberadamente.** As quatro chaves `Notice_Manifests_*` estao em `PENDING_TRANSLATION`:
  o texto e para ser deletado, e pagar 29 traducoes por algo efemero e a troca errada. Se continuar aqui em
  alguns releases, a premissa estava errada e ele deve ser traduzido.
- **Acessibilidade:** nao e focavel e nao contem nada focavel, entao nao insere tab stop antes dos controles
  que ele encima; o `Border` carrega `AutomationProperties.Name`; o icone e decorativo e recebe nome vazio
  em vez de ser anunciado sem rotulo; as cores saem de tokens de tema, entao segue o accent e as duas rampas.

**Lista de fontes nao mudou no codigo.** "Luie" e "Sushi" foram desabilitadas pelos criadores do lado do
servidor: `SourceMeta` aqui e so metadado de exibicao (nome, Discord, se exige chave), e a lista real vem
da API. Nada a alterar.

### Nao portado

- **`AppliedFixIndexService`**: na v1.3.1 e write-only: esta no DI e o `ManifestJobFactory` chama `Add`/
  `Remove`, mas nada chama `ListAsync`/`RebuildAsync`. Criaria `%AppData%\LuaToolsGui\applied-fixes.json`,
  um registro persistente de tudo que o usuario corrigiu, por zero beneficio atual. O record por jogo e
  autoritativo e basta.
- **Fixes na fila unificada**: o revert do upstream mora no `ManifestJobFactory` porque la o Denuvo ja passa
  pela fila. Aqui isso continua sendo a pendencia §1, uma migracao de agendamento e nao uma reescrita.

## 1.7.2 · 2026-09-02

### O accent chega aos controles do container central

1.7.1 corrigiu a metade errada do problema. `TextFillColorPrimaryBrush` era uma lacuna real e o texto
corrido passou a seguir a rampa, mas o que o usuario olha sao os controles pintados pelas NOVE brushes de
accent do WPF-UI, e essas nunca estavam sendo repintadas. Com Vermelho selecionado, a janela e a barra
de navegacao iam para wine enquanto os botoes primarios, os toggles e o texto de accent dentro da pagina
continuavam violeta.

- **`ApplicationAccentColorManager.Apply` nao muta essas brushes.** Ele constroi nove `SolidColorBrush`
  NOVAS e as atribui no topo de `Application.Resources`, onde o WPF as congela na chegada. Duas
  consequencias, e a segunda e o bug: elas ficam congeladas, entao nada consegue repinta-las depois; e o
  objeto que uma View resolveu via `{StaticResource}` no load e descartado e trocado por outro, entao a
  View continua segurando a brush antiga e continua pintando o accent antigo pelo resto da sessao.
- **Perguntar a cor ao dicionario sempre devolvia a resposta certa**: foi por isso que o bug sobreviveu a
  um teste baseado em cor e a um build limpo.

### A correcao segue o mecanismo que o resto da paleta ja usa

- **`Themes/Colors.xaml` declara as nove**, contra `{DynamicResource SystemAccentColor*}`. O
  `DynamicResource` e o que mantem um `Freezable` mutavel: mesma razao pela qual toda brush daquele
  arquivo e escrita assim. Ele nao carrega a cor.
- **`App.DropAccentBrushOverrides`** remove as copias congeladas de topo depois de cada `Apply`, para a
  resolucao cair nas nossas. E o espelho de `PromoteSurfaceOverrides`: cor e tipo de valor e precisa
  SUBIR para o topo; brush e referencia e precisa DESCER para nao ser substituida.
- **`AccentPalette.WpfUiAccentColors`** mapeia cada brush ao seu peso e o `ThemeRepaint` a move, depois do
  drop.
- O mapeamento brush → peso e o do proprio WPF-UI 4.3.0 sob o tema escuro, **medido** contra uma
  `Application` viva em vez de presumido: ele troca os pesos de texto no escuro.

### Testes

- **+28 testes (total: 1629).** Eles verificam **IDENTIDADE** da brush atraves de uma troca, nao so a cor:
  uma asserção de cor passava durante todo o bug. Tambem cobrem: brush nao congelada, cor efetivamente
  muda, e nenhuma copia de topo sobrando sombreando a paleta.
- `ThemeHost` virou **collection fixture**: o WPF permite uma unica `Application` por AppDomain, e uma
  segunda classe com `IClassFixture<ThemeHost>` aborta a execucao inteira.

### Sem mudanca de politica

- Nenhuma telemetria, auto-update, elevacao UAC, SAC ou envio de chaves reintroduzido. `settings.json`
  inalterado. Nenhuma dependencia NuGet nova. Pin `[4.3.0]` do WPF-UI mantido.

## 1.7.1 · 2026-09-02

### O accent para de morrer na borda do container central

- **`TextFillColorPrimaryBrush` tokenizada.** As dez Views definem `TextElement.Foreground` a partir dessa
  chave na raiz, entao ela e a cor de texto PADRAO de todo o container central. O WPF-UI a publica como
  branco puro (`#FFFFFFFF`) sem `Color` correspondente, e ela nao existia em `Themes/Colors.xaml`: era o
  unico token de texto que uma troca de accent nao conseguia mover. A barra de navegacao ia para Moss50
  enquanto cada pagina dentro dela continuava branca de fabrica; a costura que o usuario lia como "o accent
  parou de aplicar na area de conteudo".
- Declarada em `Themes/Colors.xaml` contra `Plum50Color` e repintada por `AccentPalette.ShellColors`, do
  mesmo jeito que `NavigationViewItemForeground` logo acima dela. Brush-only, como as outras duas.

### DLC entra na fila unificada

- **`GenerateDlcAsync` deixou de baixar e instalar inline.** Era o ultimo dos quatro caminhos de download
  fora da fila: um unlock de DLC nao aparecia na aba Downloads e podia rodar em paralelo com uma instalacao
  de manifesto gravando o mesmo `<appid>.lua`.
- **`ManifestJobFactory.CreateDlcJob`** monta o job. Ele compartilha o `ManifestKey` com um download de
  manifesto de proposito, e esse dedupe key que torna os dois mutuamente exclusivos, exatamente como ja
  acontecia entre duas fontes.
- Sem gate de confirmacao: um unlock de DLC so ADICIONA uma linha de entitlement, entao nao ha diff
  antes/depois em que valha parar. Bate com o caminho inline que ele substitui, que instalava em silencio.
- `InstallManifest` passou a aceitar `source` anulavel: um DLC e gerado para o appid, nao buscado numa das
  fontes nomeadas, entao nao ha "via X" para atribuir.
- `LuaToolsApiClient.GenerateDlcAsync` agora reporta `DownloadProgress` em vez de `double?`, como o resto
  da infraestrutura de fila.

### Barra redundante removida da aba Add

- **A `ProgressBar` por fonte saiu.** Ela ficou indeterminada no momento em que a fila assumiu os bytes, o
  que a tornou uma segunda copia, mais pobre, da barra real. A linha agora mostra "Queued" e um botao que
  abre a aba Downloads, onde estao tamanho, velocidade, pause e cancel de verdade.
- `App` conecta `DownloadViewModel.NavigateToDownloads`, igual ao aviso da aba Depots.
- `SourceRowViewModel` perdeu `Progress` e `IsProgressIndeterminate`; `IsDownloading` continua sendo o que
  esmaece a linha.

### Codigo morto removido

- `_fastFetchSource`, `ReportInstall` e `DeleteStaged` sairam junto com o caminho inline a que pertenciam.
  `_fastFetchSource` era atribuido e nunca mais lido depois que a fila assumiu: um `CS0414` esperando para
  quebrar o build sob `TreatWarningsAsErrors`.

### Testes

- +6 testes (total: 1601). Cobrem a chave de texto tokenizada em `AccentPaletteTests` e o comportamento
  "Queued" da linha de fonte em `DownloadsPageTests`.

### Sem mudanca de politica

- Nenhuma telemetria, auto-update, elevacao UAC, SAC ou envio de chaves reintroduzido. `settings.json`
  inalterado. Nenhuma dependencia NuGet nova.

## 1.7.0 · 2026-08-30

### Aba Downloads: uma fila unica para tudo que o app baixa

- **Nova aba Downloads na barra de navegacao.** Todo download que o app executa aparece nela com tamanho,
  velocidade e tempo restante, e pode ser cancelado ou repetido de um so lugar. Antes cada pagina desenhava
  a propria barra, e um download iniciado em uma pagina era invisivel de qualquer outra.
- **`Services/Downloads/`**: a infraestrutura da fila, portada do LuaTools v1.3.0 e adaptada:
  `DownloadQueue` (o escalonador, um `IHostedService`), `DownloadItem` (a linha viva, com a janela
  deslizante de amostras que deriva velocidade e ETA), `DownloadJob`/`DownloadProgress`/`ProgressRelay<T>`
  (o contrato) e `DownloadHistory` (o registro persistido).
- **`ManifestJobFactory`** e o unico lugar que sabe como um manifesto e buscado e instalado, e como uma
  selecao de depots e executada. Os tres caminhos de download que existiam (a pagina Add, o
  `PluginAddService` e a ponte HTTP) tinham cada um a sua copia da mesma sequencia, com o proprio sniff de
  zip, a propria limpeza do arquivo em staging e a propria redacao do resultado. Elas ja tinham divergido:
  o mesmo download relatava coisas diferentes conforme onde tivesse sido iniciado.

### Pausar, retomar e sobreviver a navegacao

- **Downloads de depot podem ser pausados e retomados.** Sao o unico tipo cujo trabalho parcial sobrevive a
  interrupcao, porque os bytes ja estao em disco: o Resume continua a partir do primeiro depot que nao
  terminou em vez de rebaixar dezenas de GB. `DownloadDepotsAsync` passou a reportar cada depot concluido
  assim que ele termina (`IProgress<long> depotCompleted`): o resultado so chega a quem recebe um
  `DepotJobResult`, e um cancelamento lanca em vez de retornar, exatamente quando essa lista mais importa.
- **Um download nao morre mais ao sair da pagina.** A aba Depots entrega a selecao para a fila e informa
  isso, em vez de segurar uma transferencia de horas dentro do comando da propria pagina.
- **Corrida corrigida no Resume.** Um `Resume` podia chegar antes de a execucao pausada observar o proprio
  cancelamento, e a execucao obsoleta entao encerrava o item: cancelando a que acabara de substitui-la.
  `RunItemAsync` compara a identidade do `CancellationTokenSource` que possui e fica em silencio quando foi
  substituida.

### Historico

- **Downloads concluidos ficam registrados e sobrevivem a um restart**, com limpeza individual e em massa.
  Guardado em `cache.json` (contabilidade do app), nunca em `settings.json`, cujo formato ja distribuido
  nao pode mudar. Um `cache.json` escrito antes desta versao simplesmente nao tem o campo e carrega com
  historico vazio.
- **Mensagens de falha passam por `LogSanitizer` antes de ir para o disco.** O texto de uma excecao pode ser
  montado a partir de um corpo HTTP (`AuthService` lanca `$"Token exchange failed ({code}): {body}"`), e
  `cache.json` e texto plano no perfil do usuario: o mesmo tratamento que o log de crash ja recebia.

### Deduplicacao

- **Iniciar o mesmo jogo duas vezes entra no download que ja esta rodando** em vez de disputar com ele. A
  chave e o appid, nao a fonte: duas fontes escrevem o mesmo `<appid>.lua` na mesma pasta, entao deixar as
  duas correrem disputaria o instalador. Essa verificacao era por pagina, de modo que a janela do app e o
  plugin da loja podiam cada um iniciar a sua.

### Nao portado, deliberadamente

- O botao do **SteamAutoCrack** que a aba Downloads original hospedava, junto de todo o `ManifestJobFactory`
  que o construia. Tambem seguem fora: telemetria, auto-update, envio de chaves, execucao elevada e
  `AssetHash`. Um teste (`DownloadsPageTests`) verifica que nada disso reaparece em `Services/Downloads/`.
- A fila **nao acrescenta permissao, so agendamento**: integridade, staging e quarentena continuam dentro
  dos servicos que os delegates chamam, e o pin do DepotDownloader nao foi tocado.

### i18n

- 36 chaves novas (`Nav_Downloads`, `Downloads_*`, `Builds_Depot_Queued`) em `Strings.resx` e
  `Strings.Designer.cs`, registradas em `PENDING_TRANSLATION` conforme o padrao: a pagina chegou inteira em
  um commit e a redacao ainda esta assentando.

## 1.6.3 · 2026-08-30

### Conflito de engines: instalar o AmethystTool sobre o BetterSteamTools deixava os dois carregados

- **`OpenSteamTool.dll` e `opensteamtool.toml` agora sao colocados em QUARENTENA no ato da instalacao.**
  O payload do AmethystTool sobrescreve `dwmapi.dll` e `xinput1_4.dll`, entao os proxies de um Mode param
  de ser carregados sozinhos. `OpenSteamTool.dll` era o unico que **nao** era sobrescrito, e o AmethystTool
  e um FORK do BetterSteamTools, cujo loader ainda encontra e carrega esse arquivo. Resultado: o steam.exe
  subia com dois engines fisgados nele, que e o estado por tras da falha de download reportada.
  `AmethystToolPlan.ConflictingFiles` nomeia os dois arquivos e `AmethystInstallPlan.Quarantine` diz para
  onde vao.
- **Sao MOVIDOS, nunca apagados.** Pertencem a outra ferramenta. Vao para a mesma pasta de backup por
  instalacao que um sobrescrito usa, e uma quarentena sozinha ja e motivo suficiente para criar essa pasta,
  antes ela so existia quando algum arquivo do payload seria sobrescrito. O card mostra o caminho
  (`Amethyst_Backup_Line`), entao quem quiser voltar sabe onde procurar.
- **A quarentena roda ANTES do payload,** nao depois: o ponto e que o Steam nunca volte com
  `OpenSteamTool.dll` e `AmethystTool.dll` juntos na raiz.
- **`cloud_redirect.dll` fica onde esta, de proposito.** Nada o carrega pelo nome: quem carrega e o
  OpenSteamTool. Com aquele DLL fora da raiz, este ja esta inerte, e mover o arquivo de um add-on separado
  seria fazer mais do que tirar o conflito do caminho. Coberto por teste.
- A entrada de manifesto do Mode continua reivindicando `OpenSteamTool.dll`. E deliberado: o arquivo foi
  movido, nao apagado, e a remocao o reporta como `Absent` e pula. Tirar a reivindicacao apagaria o unico
  registro de que o Mode colocou aquele arquivo ali.

### Falso positivo de "instalado" nos dois lados

- **O card do AmethystTool nao le mais "atualizado" enquanto um Mode segura os proxies.**
  `IsInstalledLocally()` respondia so por presenca de nome, e dois dos quatro nomes (`dwmapi.dll`,
  `xinput1_4.dll`) sao escritos por todo Mode. Instalar o BetterSteamTools sobre o AmethystTool troca
  exatamente esses dois e deixa `AmethystTool.dll` e `amethysttool.toml` para tras: os quatro nomes seguiam
  presentes, nenhum byte carregado era do AmethystTool, e o card anunciava "v1.1.0, atualizado" ao lado de um
  card de Mode com o selo ATIVO. Agora a checagem consulta tambem o slot unico de backend ativo.
  `ActiveBackend.None` continua contando como instalado: ninguem reivindicou o slot, entao os arquivos na
  raiz sao a melhor evidencia que existe.
- **Os cards de Mode nao leem mais como instalados enquanto o AmethystTool segura os DLLs.**
  `ModeStatusAsync` decidia "esse Mode esta instalado?" a partir dos mesmos dois arquivos:
  `OstMirrorStatusAsync` so reporta `NotInstalled` quando `dwmapi.dll` esta AUSENTE, e qualquer coisa que nao
  reconheca vira `UpdateAvailable`. O AmethystTool sempre deixa aquele arquivo presente, entao todo card de
  Mode lia como instalado ao lado dele, oferecendo um botao de Atualizar que devolveria o slot em silencio.
- O botao de **Desinstalar de cada Mode nao depende do status** e continua disponivel: ele e decidido pelo
  registro de instalacao (`ModeRemovalService.CanUninstall`), nao pelo `ModeStatus`.

### Deteccao de modo ativo abstem-se numa raiz do AmethystTool

- **`DetectActiveModeAsync` agora retorna `null` quando a raiz da Steam carrega `AmethystTool.dll` E
  `amethysttool.toml` e o slot esta vazio.** A guarda anterior so cobria um slot que ja NOMEAVA o
  AmethystTool. Um slot vazio (`settings.json` novo ou perdido) chegava ali com uma raiz do AmethystTool e
  casava com o BetterSteamTools por hash, porque os proxies do fork podem ser byte a byte identicos aos do
  projeto de que ele saiu. Adotar esse casamento poria o selo ATIVO no card errado e ofereceria um Atualizar
  que entregaria o slot.
- **Abster e nao reivindicar.** A guarda deliberadamente NAO seleciona o AmethystTool: presenca de arquivo e
  a mesma evidencia fraca de que `BackfillRecordIfMissing` ja se recusa a inferir propriedade. O slot fica em
  `ActiveBackend.None` e a decisao volta para o usuario.
- `AmethystToolPlan.ExclusiveFiles` guarda os dois nomes que nenhum Mode coloca, e um teste percorre
  `UnlockerService.AllModes` para falhar caso algum Mode passe a colocar um deles: a abstencao para de valer
  em silencio no dia em que essa propriedade deixar de ser verdade.
- **Raiz ilegivel falha aberto, nao fechado.** `SteamRootFileNames` devolve um conjunto vazio diante de
  `IOException`/`UnauthorizedAccessException`, o que faz o chamador cair nas checagens de hash que rodaria de
  qualquer forma. Um tropeco de permissao nunca desliga a deteccao.

### Correcoes de acompanhamento desta auditoria

- **`AmethystToolService.CanUninstall` volta a olhar presenca de arquivo direto**, e nao `IsInstalledLocally()`.
  As duas perguntas se separaram nesta versao: uma e "o card diz instalado?" (que um Mode no slot torna falsa
  de proposito), a outra e "sobrou alguma coisa para remover?". Compartilhar a checagem tirava o botao de
  Desinstalar exatamente de quem instalou o AmethystTool antes de existirem registros de instalacao e depois
  poe um Mode por cima: deixando `AmethystTool.dll` e `amethysttool.toml` orfaos na raiz, sem caminho de
  remocao dentro do app. Nada de inseguro e reivindicado: `BackfillRecordIfMissing` so registra arquivos do
  payload realmente encontrados, e a remocao continua pulando qualquer nome que outra instalacao viva
  reivindique.
- **As duas correcoes de falso positivo viraram uma politica pura, `ActiveBackendPolicy.StillOwnsItsFiles`.**
  Elas eram condicoes soltas dentro de metodos de servico com I/O, sem teste possivel, e as duas faziam a
  MESMA pergunta por caminhos diferentes, que e exatamente como o defeito original apareceu em dois lugares.
  `holder == None || holder == candidate`: o slot vazio nao rebaixa ninguem, e so um backend DIFERENTE
  segurando o slot responde nao. Os dois call sites agora chamam a mesma funcao, e a tabela verdade inteira
  (9 pares) esta fixada em teste, entao um quarto membro de `ActiveBackend` nao pode ser adicionado sem
  decidir o que ele significa aqui. +8 testes, sem mudanca de comportamento.
- **`release/` sai do controle de versao** (`git rm --cached`). O `.gitignore` de c7a72c8 passou a ignorar a
  pasta, mas isso nao destrackeia o que ja estava no indice: os ~266 MB de nupkg/Setup.exe/Portable.zip
  commitados em f859ab4 voltariam em todo commit futuro. Os arquivos continuam em disco; o historico
  anterior segue carregando-os.

### i18n

- **As 20 chaves da selecao manual de fonte do plugin entram em `PENDING_TRANSLATION`** (`Plugin_Row_Source`,
  `Plugin_Sources_*`, `Plugin_Source_*`, `Plugin_Btn_Activate`, `Plugin_Confirm_Switch*`,
  `Plugin_Toast_SourceSwitched`, `Plugin_Err_UnknownSource`, `Plugin_SourceErr_*`). Com isso
  `scripts/check-i18n.py` volta a passar: elas ficam isentas da paridade de chaves e sao listadas como
  pendencia a cada execucao, em vez de reprovar o CI.
- **pt-BR e a excecao declarada** ao "sem traducao nas 29 linguas": a funcionalidade nasceu com traducao
  pt-BR completa escrita pelo mantenedor, falante nativo. Ela fica. Os outros 28 arquivos caem para o ingles
  por chave em tempo de execucao, como sempre.
- **`Resources/README.md`** descreve os grupos pendentes atuais (107 chaves) e aponta a saida de
  `scripts/check-i18n.py` como a autoridade, nao a propria frase.


## 1.6.2 · 2026-08-27

### Pagina Plugin lista as fontes por criador, e voce escolhe a ativa

- **A fonte do plugin deixou de ser um par de constantes e virou um CATALOGO escolhivel.**
  `AppConfig.PluginSources` traz `ArthurS357/Front-end-Amethyst` (padrao) e `madoiscool/LTSP`. A ordem e
  ordem de exibicao e o padrao de instalacao nova, **nao** e mais uma cadeia de prioridade.
  `PluginReleasesOwner`/`PluginReleasesRepo` continuam apontando para upstream, agora como uma entrada do
  catalogo entre outras.
- **A pagina Plugin agora mostra um card por criador**, no mesmo formato dos cards da pagina Modos: mesma
  borda, mesmo selo `Ativo`, mesma coluna de acao a direita. As duas paginas fazem a mesma pergunta (qual
  de varias coisas mutuamente exclusivas deve ser a instalada) e responder a ela nao deveria parecer dois
  produtos diferentes. Cada card mostra o criador, a versao publicada, o status e, quando aplicavel, o
  motivo pelo qual aquela fonte nao pode ser instalada.
- **O FALLBACK AUTOMATICO FOI REMOVIDO.** Se a fonte ativa nao publica nada instalavel (sem release, sem
  tag, asset faltando, URL de asset apontando para fora do proprio repositorio, ou sem sha256 publicado)
  a pagina **mostra o erro** e a instalacao falha. Nada instala a build do outro criador no lugar.
  Cair para a proxima fonte parece resiliencia, mas significa que quem consegue derrubar a primeira
  (bloqueio, rate limit, outage) tambem decide o que cai ao lado do `steam.exe` no lugar dela. Isso valia
  tanto para falha de metadados quanto para falha de bytes; ambas agora param na fonte escolhida.
- **A escolha e do usuario e e persistida** em `settings.json` como `"PluginSource": "owner/repo"`,
  gravada pelo botao *Usar esta fonte*. A precedencia esta em `PluginSourceSelection.Resolve`, que e
  politica pura e testavel: escolha do usuario -> fonte da instalacao atual -> padrao do catalogo.
- **`settings.json` SELECIONA, nunca NOMEIA.** O slug persistido e validado contra o catalogo compilado no
  momento do uso, nao na escrita: o arquivo existente nunca passou por validacao nenhuma, e e justamente
  ele que alguem com acesso de usuario editaria. Um valor que nao casa com nenhuma fonte compilada e
  ignorado e o padrao vale. Assim o arquivo pode trocar entre fontes ja auditadas, mas nao pode introduzir
  uma nova.
- **Compatibilidade com instalacoes existentes.** Quem ja instalou de `madoiscool/LTSP` continua nele:
  sem escolha gravada, a fonte ativa e a que o manifesto registra. Manifesto antigo (sem `Source`) e lido
  como upstream: a unica coisa que ele poderia ter sido. O padrao ser o repositorio do fork nao migra
  ninguem numa atualizacao do app.
- **Trocar de fonte e uma instalacao completa, nao um atalho.** `InstallSourceAsync` e o mesmo caminho de
  Instalar/Atualizar: fonte tem que estar no catalogo, release tem que passar `PluginSourceResolver.Verify`
  inteiro, cada asset baixa do proprio repositorio da fonte e cada byte confere com o sha256 que ela
  publicou. **Nada e escrito e nenhuma preferencia e gravada antes disso tudo passar**: troca que falha
  deixa a instalacao anterior exatamente como estava, ainda ativa, ainda registrada. Troca que da certo
  apaga o diretorio do frontend inteiro, entao os arquivos do criador anterior nao sobrevivem embaixo dos
  novos.
- **`PluginSourceResolver` virou um portao de uma pergunta so.** Sem `Choose`, sem `Usable`, sem ordem:
  `Verify(fonte, release, assets)` responde "essa fonte da para instalar, sim ou nao, e se nao, por que".
  O portao em si nao mudou e continua fail-closed. O que sumiu foi a capacidade de responder "essa nao,
  mas aquela ali sim".
- **A lista de exclusao por falha de bytes (`_bytesFailedSources`) foi removida junto.** Ela existia so
  para o fallback assentar em vez de oscilar entre fontes; sem fallback, uma fonte que publica hash que
  nao bate com o proprio asset agora simplesmente falha e diz por que, toda vez, em vez de silenciosamente
  empurrar o usuario para outro repositorio.
- **Erros nao vazam metadado hostil.** `SourceProblemText` nomeia o que falhou e qual asset; a URL
  recusada e o digest ficam so no log (que ja passa por `LogSanitizer`). O caso `ForeignAssetUrl` e por
  definicao aquele em que os metadados sao controlados por outra pessoa: devolver a URL dela para a UI
  seria publicar exatamente o que o pin acabou de recusar.
- **i18n**: 20 chaves novas em `Strings.resx` e `Strings.pt-BR.resx` (rotulo da linha `Fonte`, cabecalho da
  secao, selos, status por fonte, confirmacao de troca e os cinco motivos de recusa). O selo ambar
  `reserva` foi removido: descrevia um comportamento que nao existe mais, e a verificacao disso agora
  varre os 30 arquivos `Strings*.resx`, nao so os dois editados a mao. As outras 28 linguas caem em ingles
  para essas chaves ate serem traduzidas, que e o comportamento padrao de satelite do .NET.

### Linha do loader nao afirma mais o que nao da para saber

- **Offline, ou fonte ativa quebrada, agora le como `Instalado` e nada mais.** Antes a pagina mostrava, no
  mesmo card, o erro dizendo que a fonte nao pode ser alcancada, a pilha verde `Atualizado` e o aviso
  ambar `Desatualizado`. Nenhuma das duas ultimas era verificavel, sem release para comparar, nao ha o
  que afirmar. O aviso ambar era o pior dos dois: mandava atualizar usando exatamente a fonte que acabou
  de falhar.

O registro completo da auditoria que acompanhou esta versao (o que foi verificado, o que foi achado e por
que cada correcao ficou como ficou) esta em
[`auditoria-fontes-plugin-2026-08-27.md`](auditoria-fontes-plugin-2026-08-27.md).

## 1.6.1 · 2026-08-27

### Absorcao de registro de instalacao agora e simetrica

- **Instalar um Mode sobre o AmethystTool deixava `dwmapi.dll` e `xinput1_4.dll` reivindicados pelos
  dois.** `UnlockerService.RecordModeInstall` so absorvia entradas com prefixo `mode-`: o registro
  `amethysttool` nao e um Mode, entao o fold nunca o alcancava e ele seguia reivindicando os dois proxies
  que o Mode acabara de sobrescrever. O sentido inverso ja estava certo desde 1.6.0
  (`AmethystToolService.InstallAsync` chama `AbsorbFiles`), entao o defeito era so a chamada que faltava
  de um lado.
- **A consequencia era pior do que "residuo".** Um nome reivindicado por duas entradas e um nome que
  **nenhuma** das duas consegue remover: cada uma le a reivindicacao da outra como "ainda usado por outra
  instalacao" (`FilesClaimedByOthers` -> `PluginRemovalPlan.SharedKept`). Depois de instalar um Mode sobre
  o AmethystTool, desinstalar qualquer um dos dois reportava os proxies como mantidos e os deixava na pasta
  da Steam.
- **`InstallManifest.RecordExclusive` e a operacao que faltava.** Gravar a entrada e tirar aqueles nomes
  das outras entradas passou a ser **uma** transformacao, nao duas chamadas em cada ponto de uso: o estado
  intermediario (gravado mas ainda nao absorvido) deixa de ser alcancavel, inclusive se a escrita falhar
  entre as duas metades. `InstallManifestService.RecordExclusive` aplica isso sob o mesmo `lock` e a mesma
  escrita atomica que o resto do arquivo.
- **Continua sendo trim, nunca fusao.** So os nomes que a instalacao realmente colocou saem da outra
  entrada. `AmethystTool.dll` e `amethysttool.toml` nao constam do `PlaceFiles` de nenhum Mode e nao podem
  entrar na cadeia de fold (que so le entradas `mode-`), entao nunca sao absorvidos; se sobrarem sozinhos,
  a entrada `amethysttool` e mantida reduzida a eles. Se nao sobrar nada, a entrada e removida em vez de
  ficar vazia. Um arquivo que a copia **nao** conseguiu escrever (bloqueado ou sem permissao) ja ficava de
  fora do conjunto gravado, entao a reivindicacao de quem o colocou sobrevive.
- **`store-page` passou pela mesma chamada, sem mudar de comportamento.** Ele reivindica apenas
  `winmm.dll` e `winmm_real.dll`, que nenhum Mode e nenhum payload do AmethystTool coloca: a absorcao nao
  encontra sobreposicao e a escrita sai identica. O ponto de uso (`PluginInstallerService.RecordSteamRootFiles`)
  foi migrado mesmo assim: os tres backends que escrevem na pasta da Steam passam a gravar pela mesma
  operacao, e acrescentar um slot novo deixa de poder reintroduzir o impasse por esquecimento.
- **Idempotente.** `AbsorbFiles` devolve a mesma instancia quando nada se sobrepoe, e o servico pula a
  escrita nesse caso. Repetir a operacao nao muda nada.
- Os dois fluxos (`UnlockerService.RecordModeInstall` e `AmethystToolService.InstallAsync`) passaram a usar
  a mesma chamada. `Record` e `AbsorbFiles` continuam publicos e inalterados.

### Pagina inicial

- **A pagina dizia "No mode selected" para quem estava com o AmethystTool ativo.** A linha de status lia
  `SelectedModeDisplayName`, que e `null` justamente quando o AmethystTool ocupa o slot dos proxies. Ha um
  slot so, entao ha uma pergunta so: a linha agora consulta o backend ativo e tem tres estados distintos;
  um Mode, AmethystTool, ou nenhum. O icone acende so quando alguem ocupa o slot.
- **O status do AmethystTool exige evidencia em disco**, pela mesma razao que o selo do cartao: usa
  `AmethystToolService.IsActive` (selecao **e** payload presente), nao a selecao sozinha.
- **A Steam agora aparece como aberta ou fechada**, nao so "detectada em tal caminho". E a informacao que
  decide se uma instalacao consegue escrever na pasta da Steam. O estado e dito em **texto**, nao apenas
  por cor.
- **A versao do build aparece na propria pagina**, lida por `AppVersion`: a mesma fonte do rodape da nav e
  do User-Agent, entao os tres nao podem divergir.
- **A postura do fork esta declarada na pagina**, nao so no Sobre: se o auto-update esta desligado, a
  pagina diz isso. Lido da resolucao **viva** do `UpdateService`, nao re-derivado do `settings.json`.
- **Botao Atualizar.** A Steam pode ser aberta ou fechada, e um Mode instalado, inteiramente fora do app;
  sem isso o painel envelhecia e continuava afirmando o estado antigo. Recarrega todos os status sob
  demanda; o comando gerado ja se desabilita enquanto roda.
- **Atalhos rapidos** para Modos, Plugin e Sobre. "Verificar atualizacoes" navega ate o Sobre, que ja e
  dono desse botao, em vez de abrir um segundo caminho ate o atualizador a partir da pagina inicial.
- **Foco de teclado visivel.** Os dois `ControlTemplate` proprios da pagina substituem o chrome que
  mostraria o foco, e o adorno pontilhado do WPF e quase invisivel nessas superficies; ambos ganharam
  gatilho de `IsKeyboardFocused`. Os botoes de status ganharam `AutomationProperties.Name`, ja que o
  conteudo deles e um `Grid` e nao um texto de onde o nome pudesse ser derivado.
- **A pagina continua leve**: nada nela faz rede ou I/O pesado no carregamento. O unico caminho que pode
  sair para a rede e o tile do plugin, que ja era disparado sem espera.

### Testes e ferramentas

- `InstallManifestTests` cobre a absorcao nos **dois** sentidos: trim dos proxies, preservacao de
  `AmethystTool.dll`/`amethysttool.toml`, remocao da entrada que ficou vazia, arquivo que falhou ao ser
  escrito, ausencia de efeito sobre `store-page`, idempotencia, e o invariante geral (nenhum arquivo
  reivindicado por duas entradas depois da operacao).
- Dois testes novos fixam que gravar o `store-page` de forma exclusiva **nao tira nada** de nenhum dos dois
  backends, e que o resultado e indistinguivel de um `Record` simples, e isso que torna a migracao do ponto
  de uso uma uniformizacao e nao uma mudanca de comportamento, e e o que falha primeiro se algum slot futuro
  passar a colidir. `InstallManifestWriteTests` cobre a mesma garantia no nivel do arquivo.
- `HomeDashboardBindingTests` (novo) checa a pagina pelos dois lados: todo `{Binding}` simples do XAML
  resolve num membro do view model, os comandos existem, nenhum texto visivel esta escrito direto na
  marcacao (`Text`/`Content`/`ToolTip`), os dois templates mostram foco de teclado, e os tres estados da
  linha de backend tem redacao distinta.
- `ViewParseTests` passou a validar **nomes de icone**. A propria classe documentava essa lacuna: um
  `Symbol="Foo24"` ou `{ui:SymbolIcon Foo24}` inexistente compila e so estoura quando a pagina e exibida;
  o mesmo modo de falha do token de tema que ela ja pegava. O filtro de tokens tambem passou a cobrir as
  cores de estado (`Success`/`Warning`/`Danger`/`Info`/`Alert`), que a pagina inicial usa.
- **Doze das dezoito chaves novas da pagina inicial foram traduzidas nos 29 idiomas** e saidas de
  `PENDING_TRANSLATION`, pelo mesmo metodo da passada de 1.5.2: cada valor foi derivado de uma traducao que o
  **proprio arquivo daquele idioma** ja usa para aquela palavra ("backend" do `Mode_Subtitle` dele, "Refresh"
  do `Settings_HubcapRefresh`, "Actions" do `Manage_ActionsHeader`, "plugin" do `Plugin_Title`, "active" do
  `Settings_HubcapActive`) em vez de inventada. Nenhuma das doze tem placeholder, entao nao havia
  interpolacao a preservar. O `check-i18n.py` agora exige paridade completa nelas: 559 chaves em cada um dos
  29 arquivos, e a lista de pendencias caiu de 99 para 87.
- **Seis ficaram pendentes, cada uma com o motivo registrado na propria lista.** `Home_Privacy_UpdatesOff`
  e `Home_Privacy_UpdatesOn` sao frases explicativas na voz editorial do app, o mesmo caso ja documentado
  para `Settings_Accent_Hint`. `Home_Action_Mode_Tip` e `Home_Action_Plugin_Tip` dependem de "proxy DLLs" e
  "store-page plugin", que nao aparecem em **nenhuma** string ja traduzida dos 29 arquivos, nao havia de
  onde derivar o termo. `Home_Action_Updates_Tip` cita a pagina Sobre, que e inglesa por decisao.
  `Home_Action_Plugin` vale "Plugin", gemea de `Nav_Plugin`: traduzir o atalho e nao o item da barra de
  navegacao para o qual ele aponta separaria um rotulo so em duas palavras.
- **`Settings_HubcapRefresh` estava sem diacriticos em `pl` e `ro`** ("Odswiez", "Reimprospatare"),
  ao contrario do resto dos mesmos dois arquivos. Corrigido para "Odswiez" -> "Odśwież" e
  "Reimprospatare" -> "Reîmprospătare"; o `Home_Refresh` novo de `ro` usa exatamente a mesma forma,
  ja que foi derivado dessa chave. Achado ao derivar as traduçoes acima, nao por varredura: uma folding
  ASCII so e distinguivel de uma palavra que naturalmente nao tem acento por revisao nativa.

## 1.6.0 · 2026-08-26

### Um modo ativo por vez, AmethystTool no topo, SteamTools aposentado

- **AmethystTool e um Mode nao aparecem mais os dois como ATIVO.** Os cartoes de Mode liam o estado ativo
  de `settings.SelectedMode`; o cartao do AmethystTool lia da simples presenca dos seus quatro arquivos na
  pasta da Steam. Como instalar o AmethystTool nunca mexia em `SelectedMode`, instalar o BetterSteamTools e
  depois o AmethystTool acendia o selo ATIVO nos dois. O contrario tambem falhava: instalar um Mode
  sobrescreve `dwmapi.dll` e `xinput1_4.dll` mas deixa `AmethystTool.dll` e `amethysttool.toml` no lugar,
  entao o cartao continuava se dizendo ativo. Agora existe **um unico slot**: quem ocupa os proxies e um
  valor so (`ActiveBackendPolicy`), entao instalar um demove o outro sem que nada precise percorrer a lista
  apagando selo. Dois nao podem estar ligados porque um nao pode estar ligado duas vezes.
- **O selo ATIVO do AmethystTool tambem exige evidencia em disco.** Ele agora pede selecao *e* payload
  presente, entao apagar os arquivos por fora do app nao deixa um cartao afirmando algo que nao e verdade.
- **Formato do `settings.json` inalterado.** O campo `SelectedMode` sempre foi uma string livre lida como
  nome de enum, e um valor que nao e membro sempre significou "nenhum Mode ativo". O AmethystTool grava
  nesse mesmo campo, com um token que nenhum Mode usa. Um arquivo escrito por uma versao anterior mantem o
  significado, e um escrito por esta e lido por uma anterior como "nenhum Mode", nunca como o Mode errado.
- **A deteccao automatica nao rouba mais o slot.** O AmethystTool e um fork, entao seus proxies podem
  bater com o hash do BetterSteamTools. A deteccao agora nao roda quando o AmethystTool esta ativo: do
  contrario ela readotaria o Mode e o duplo ATIVO voltaria por outro caminho.

- **O cartao do AmethystTool passou a ser o primeiro da pagina Modo.** Ele lidera a lista, acima do
  BetterSteamTools e do BST Nightly.

- **A descricao do AmethystTool agora diz o que ele e.** Antes era "um plugin nativo da Steam (um fork do
  BetterSteamTools)". Agora: fork independente do BetterSteamTools voltado a privacidade, com auto-update
  desativado e sem telemetria, injetando nativamente pela pasta da Steam. O texto ingles foi aplicado nos
  29 idiomas: a frase faz afirmacoes factuais sobre privacidade, e uma traducao velha dizendo outra coisa
  seria pior que ingles.

- **Instalar o AmethystTool absorve o registro de Mode que ficou obsoleto.** Antes desta correcao, um
  registro `mode-*` que ja tinha instalado `dwmapi.dll`/`xinput1_4.dll` continuava reivindicando os dois
  depois que o AmethystTool os sobrescrevia: a desinstalacao do AmethystTool relatava `SharedKept` para
  arquivos que, na pratica, ja eram dele, "guardados" por um registro que nao correspondia mais aos bytes
  em disco. Agora, ao terminar a instalacao, o AmethystTool remove essas duas reivindicacoes especificas do
  registro do Mode antigo (`InstallManifest.AbsorbFiles`, politica pura + `InstallManifestService` para a
  escrita). **So os nomes que o AmethystTool de fato acabou de gravar saem do registro antigo**: se aquele
  registro ainda listar um arquivo que o AmethystTool nunca toca (ex.: `OpenSteamTool.dll` do
  BetterSteamTools), ele fica exatamente como estava. Um registro que so tinha os dois proxies e removido
  por inteiro; um que tem mais alguma coisa e apenas reduzido. Idempotente: rodar a instalacao de novo nao
  muda nada na segunda vez, porque na primeira ja nao sobrou nada para absorver.

- **SteamTools saiu da pagina Modo.** O upstream parou de publicar atualizacoes, entao oferece-lo mandava
  o usuario para um backend que nao vai ser consertado. O cartao nao e mais mostrado e `InstallAsync`
  recusa o modo. **A definicao continua no app de proposito**: o membro do enum e uma chave persistida;
  nomeia o registro `mode-steamtools` que diz quais arquivos ele colocou na pasta da Steam, e e o que
  `PluginRemovalService.ClaimedByOthers` consulta para nao apagar os proxies de uma instalacao que ainda
  esta la. Apagar a definicao deixaria os dois orfaos. Quem ainda tiver SteamTools como Mode ativo continua
  vendo o cartao, porque ele e o unico caminho ate o botao Desinstalar; escolhe-lo de novo e impossivel.

### AmethystTool passou da aba Plugin para a aba Modo

- **O cartao do AmethystTool agora fica na aba Modo, junto aos outros modos.** Ele estava na aba Plugin,
  ao lado do plugin de store-page, com quem nao compartilha nada: fonte diferente, payload diferente,
  destino diferente. O que ele compartilha e com os Modes: dois dos quatro arquivos que instala,
  `dwmapi.dll` e `xinput1_4.dll`, sao exatamente os proxies que SteamTools, BetterSteamTools e BST Nightly
  colocam. Ter AmethystTool instalado e ter um Mode instalado e o mesmo slot, entao os dois passam a
  aparecer na mesma lista. A aba Plugin voltou a ser so o plugin de store-page.
- **Instalar e desinstalar passaram a usar o overlay da propria pagina.** O cartao levantava dois
  `MessageBox` proprios enquanto vivia na aba Plugin; os cartoes de Mode ja confirmavam pelo scrim in-page.
  Agora e um so, com o mesmo texto ("fechar Steam e continuar" na instalacao, "os arquivos vao para uma
  pasta de backup e a Steam fica fechada" na remocao).
- **Uma instalacao de Mode e uma do AmethystTool nao rodam mais ao mesmo tempo.** Nas duas paginas
  separadas, nada impedia iniciar as duas, e as duas param a Steam e escrevem os mesmos dois proxies. O
  botao do AmethystTool agora e regido pelo mesmo `IsBusy` da pagina que rege os cartoes de Mode, entao
  qualquer uma das operacoes desabilita a outra enquanto roda. O progresso vai para a barra unica no rodape
  da pagina, em vez de uma segunda barra dentro do cartao.
- **A terminologia da UI acompanhou.** Status, botoes, badge e o aviso de "sem registro de instalacao" do
  cartao passaram a usar a familia de recursos `Mode_*`, que ja existia, ja estava traduzida nos 30 idiomas
  e ja dizia "modo" em vez de "plugin". Nenhuma chave nova foi criada; `Removal_NoRecord_Hint`, que dizia
  "this plugin" e ficou sem uso, foi removida.
- **Nada mudou na instalacao, na remocao ou na verificacao.** `AmethystToolService`, `AmethystToolPlan`,
  `PluginRemovalService` e `InstallManifest` nao foram tocados: hash fail-closed, recusa de zip-slip, o
  handle pinado contra TOCTOU e a protecao de compartilhamento via `ClaimedByOthers` continuam iguais. O id
  de registro (`amethysttool`) tambem continua igual, entao instalacoes existentes seguem desinstalaveis.


### Desinstalacao de Modes

- **O cartao do Mode ativo ganhou botao Desinstalar.** A aba Modo so sabia sobrescrever: os arquivos de um
  Mode iam para a raiz da Steam e o unico vestigio era `settings.SelectedMode`. Agora instalar ou trocar de
  Mode grava uma entrada no `install-manifest.json` com os arquivos colocados, e desinstalar usa o MESMO
  registro, a MESMA politica de remocao e a MESMA pasta de backup que a aba Plugin.
- **Uma entrada de Mode por vez, com os restos carregados adiante.** Modes sao mutuamente exclusivos e
  sobrescrevem os nomes que compartilham. Uma entrada antiga sobrevivente continuaria reivindicando
  `dwmapi.dll`, e reivindicacao de "outra instalacao" e exatamente o que impede um arquivo de ser removido,
  o que deixaria tanto o Mode novo quanto o AmethystTool permanentemente indesinstalaveis. Ao instalar, as
  entradas de outros Modes sao dobradas na nova: os nomes que sobreviveram em disco (`OpenSteamTool.dll`,
  tipicamente) entram no registro do Mode atual, entao um desinstalar limpa a cadeia inteira em vez de
  abandonar um arquivo que ninguem assume.
- **O Mode ativo nao reivindica contra si mesmo.** `ClaimedByOthers` sempre somava os `PlaceFiles` do Mode
  ativo. Apontado para o proprio Mode ativo, isso marcaria cada arquivo dele como "ainda necessario a outra
  instalacao", removeria zero arquivos e reportaria sucesso: a falha que a regra de compartilhamento existe
  para evitar, virada para o alvo errado. A decisao virou funcao pura, `PluginRemoval.CombineClaims`.
- **Deteccao automatica nao grava registro.** Na primeira execucao sem Mode selecionado o app compara os
  hashes das DLLs com os releases publicados e adota o que casar. Isso prova o que os arquivos SAO, e nada
  sobre quem os colocou ali, entao nao ha registro, o botao fica desabilitado e o cartao explica o porque,
  em vez de remover por adivinhacao. Mesma doutrina do AmethystTool.
- **Tipo proprio para nao criar ciclo de DI.** `PluginRemovalService` ja depende de `UnlockerService` (para
  nao apagar as proxies do Mode ativo). Por isso a desinstalacao de Mode vive em `ModeRemovalService`, um
  orquestrador fino sobre os dois: o container rejeitaria o ciclo em `ValidateOnBuild`.
- **`SelectedMode` volta a "nenhum" so depois de os arquivos sairem.** Limpar antes deixaria um desinstalar
  falho reportando "sem Mode" com as DLLs ainda sendo carregadas pela `steam.exe`, e o registro que diz
  quais arquivos sao esses fora do alcance da UI. Nada muda no formato do `settings.json`: o campo sempre
  foi anulavel e o `null` sempre significou "nunca escolhido", sem migracao.

### Escrita atomica do registro de instalacao

- **`File.WriteAllText` trocado por gravar-e-trocar.** O registro vai para um temporario IRMAO (mesmo
  volume, porque mover entre volumes e copia, e copia nao e atomica) e so entao entra no lugar via
  `File.Replace`, ou `File.Move` na primeira gravacao, quando nao ha o que substituir. `WriteAllText`
  trunca antes e preenche depois: uma queda nessa janela deixa um arquivo que le como vazio, e "nada esta
  registrado" e justamente o que faz o Desinstalar se recusar a tocar em arquivos que continuam na raiz da
  Steam. A escrita atomica impede que um crash desarme o recurso em silencio.
- **Falha nao destroi o registro anterior** e nao deixa temporario para tras; o retorno continua sendo
  `false` em vez de excecao, porque a instalacao ja aconteceu quando isso roda.
- **Nome de temporario unico por chamada**: o lock e por instancia, o arquivo nao.
- **`InstallManifestService` ganhou seam de diretorio** (ctor `internal`, padrao do `SettingsService`), para
  o caminho de escrita ser testavel sem sujar o registro de quem roda os testes.

### Correcoes e limpeza

- **Desinstalar do AmethystTool passava por fora do proprio servico.** A view model chamava
  `PluginRemovalService.RemoveAsync` direto, entao nem o back-fill de registro (instalacoes anteriores ao
  manifest) nem a limpeza do manifest de versao rodavam: o botao ficava habilitado para esses usuarios e
  respondia "sem registro". Agora vai por `AmethystToolService.UninstallAsync`.
- **`DescribeRemoval` saiu da view model para `RemovalMessage`**, compartilhado entre a aba Plugin e a aba
  Modo. Duas descricoes escritas a mao para um mesmo desfecho e como "removido" e "mantido porque outra
  coisa precisa" acabam com texto diferente dependendo do botao apertado.
- **Chave i18n `Plugin_Toast_Removed` removida** dos 30 `.resx` e do `Strings.Designer.cs`. Ficou orfa
  quando o texto foi trocado pela variante que menciona a Steam; um accessor sem chave faz o `Strings.Get`
  devolver o NOME da chave e a UI exibir "Plugin_Toast_Removed".
- **Documentado que a Steam nao e reaberta apos desinstalar**: README ganhou secao propria explicando que
  isso vale para os tres caminhos de desinstalacao e por que difere do instalar. Comportamento inalterado.

### Desinstalacao de plugins, e registro de instalacao

- **Botao Desinstalar no cartao do AmethystTool, e remocao segura para os dois plugins.** A remocao trabalha
  a partir de um REGISTRO DE INSTALACAO, nao de uma lista de nomes compilada. O registro novo fica em
  `%AppData%\LuaToolsGui\install-manifest.json` e guarda, por plugin: versao, data e quais arquivos foram
  colocados na raiz da Steam (com hash). Nao mexe em `settings.json`.
- **Arquivo que outra instalacao ainda usa NAO e removido.** Esse e o motivo de todo o mecanismo:
  `dwmapi.dll` e `xinput1_4.dll` sao colocados pelo AmethystTool E por tres dos unlockers da aba Modo. Com
  um Modo ativo, desinstalar o AmethystTool deixa esses dois no lugar e avisa; so o registro sai. Remover
  deixaria a Steam carregando um proxy cujo par sumiu. As reivindicacoes vem do manifest E do
  `SelectedMode`: Modes nao mantem manifest proprio, entao so o manifest nao bastaria.
- **Nada e apagado, e movido.** Tudo removido vai para `Removal-backup-<timestamp>\<plugin>\` dentro da
  pasta da Steam. Um desinstalar do qual o usuario se arrepende vira mover arquivo de volta.
- **Sem registro, sem remocao.** Se nao ha o que provar, o botao fica desabilitado com texto explicando,
  nunca remocao por adivinhacao. Instalacoes anteriores ao registro continuam funcionando: ha um
  back-fill estreito, permitido so quando o app tem evidencia propria de que instalou (os nomes dos slots
  do plugin de store-page, que nada mais neste app coloca; ou o manifest local do AmethystTool).
- **A Steam e parada e NAO e reaberta.** Os arquivos ficam travados com ela rodando, entao precisa cair;
  reabrir sozinha um cliente que ha um instante carregava uma DLL que agora nao existe mais nao e decisao
  do desinstalador. Muda o comportamento do desinstalar do plugin de store-page, que antes reabria: o
  toast agora diz que a Steam foi fechada.

### TOCTOU no PluginInstallerService

- **Retroportado o endurecimento que so o AmethystTool tinha.** Verificar, triar e usar eram tres aberturas
  separadas do mesmo caminho; em cada intervalo outro processo rodando como o mesmo usuario podia trocar o
  arquivo, e os bytes que a `steam.exe` carrega nao seriam os bytes cujo digest foi conferido. Agora um
  handle e mantido aberto sobre toda a sequencia, para o zip E para cada DLL de slot, que tinha a mesma
  janela entre verificar e copiar para a raiz da Steam.
- **`FileShare.Read`, e a omissao importa mais que a inclusao.** Concede outros LEITORES (AssetIntegrity,
  FixAnalyzer e ZipFile abrem por caminho) e nega escrita e (por nao ter `FileShare.Delete`) exclusao e
  rename. O arquivo nao pode ser substituido, truncado nem movido por baixo do handle.
- **Centralizado em `AssetIntegrity.OpenPinned`**, usado pelos dois instaladores, com testes de regressao
  sobre o mecanismo em si.


### Instalacao automatica do AmethystTool

- **A aba Plugin ganhou um segundo cartao: AmethystTool.** E o fork do BetterSteamTools mantido junto
  deste app, e um plugin de injecao NATIVO: `dwmapi.dll` e `xinput1_4.dll` sao proxies que a `steam.exe`
  carrega pelo nome e que encaminham para `AmethystTool.dll`. Tudo vai para a RAIZ da Steam. O botao baixa
  o release, verifica, extrai e instala; a Steam e parada para a copia e reaberta depois, porque essas DLLs
  ficam travadas enquanto ela roda.
- **Quatro arquivos, nunca mais que isso.** O zip do release tambem traz `INSTALL.txt`, `README.md`,
  `RELEASE_NOTES.md` e `TESTING.md`. A lista instalada e uma ALLOW-LIST (`AmethystToolPlan.PayloadFiles`),
  entao documentacao nao chega na pasta da Steam e um arquivo que um release futuro venha a adicionar e
  ignorado por padrao, em vez de instalado por padrao.
- **Nada e sobrescrito sem copia antes.** Se `dwmapi.dll` ou `xinput1_4.dll` ja existir (outro tool e dono
  dele, ou e reinstalacao) o arquivo atual e MOVIDO para `AmethystTool-backup-<timestamp>\` dentro da
  pasta da Steam ANTES de a substituicao ser escrita, e o cartao diz para onde foi. Vale para o
  `amethysttool.toml` tambem: reinstalar troca a config, e a anterior fica na pasta de backup. Uma DLL
  proxy sobrescrita as cegas quebra a Steam de um jeito que o usuario nao desfaz.
- **Verificacao fail-closed, sem valvula de escape.** O SHA-256 que o GitHub publica para o asset e
  obrigatorio; digest ausente, malformado ou divergente PARA a instalacao. Diferente do Steamless, aqui nao
  ha hash pinado de fallback: o release ja publica digest, e um fallback so criaria um caminho em volta da
  checagem. A URL do asset e pinada em `ArthurS357/BetterSteamTools-Amethyst` via
  `GithubProxy.IsAssetUrlForRepo`, entao um mirror hostil da API nao pode apontar para o payload de outro
  repositorio e entregar o hash correspondente.
- **A decisao ficou separada da escrita.** `AmethystToolPlan` e politica pura sobre strings (o que copiar,
  para onde, o que precisa de backup) e `AmethystToolService` so executa. E o que torna as tres garantias
  acima testaveis com uma pasta temporaria, sem Steam e sem rede.


## 1.5.4 · 2026-08-22

Duas coisas nesta versao: um botao **Jogar** na aba Gerenciar, e a base do app migrada de **.NET 8 para
.NET 10 LTS**. Nao houve release 1.5.3: a numeracao pula de 1.5.2 para 1.5.4.

### Jogar / Instalar

- **Cada jogo na aba Gerenciar ganhou um botao de acao.** Ate aqui o app configurava manifests e lua para
  um jogo e depois deixava o usuario ir procurar esse mesmo jogo na Steam para abri-lo. O botao fecha esse
  vao: o jogo configurado e o jogo iniciado passam a ser a mesma linha da tela.
- **O rotulo diz o que vai acontecer.** Com os arquivos em disco le **Jogar** e dispara
  `steam://rungameid/<appid>`; sem os arquivos le **Instalar** e dispara `steam://install/<appid>`, que
  abre o download na Steam. Rotulo e acao saem da MESMA regra (`SteamLaunchPolicy.IntentFor`) de proposito:
  uma ViewModel que re-derivasse "diga Instalar quando nao instalado" por conta propria fica a uma
  edicao de prometer uma coisa e fazer outra.
- **Terceiro estado explicito: `Unknown`.** Quando a Steam nao e localizada, a biblioteca esta ILEGIVEL, e
  isso nao e sinonimo de "li e o jogo nao esta la". `Unknown` resolve para **Jogar**, nao para uma recusa:
  `steam://rungameid/` se autocorrige; a propria Steam responde com o prompt de instalacao se o jogo e
  possuido e ausente, e com a pagina da loja se nao e possuido. Recusar deixaria o usuario preso atras de
  um botao morto exatamente no caso em que quem esta em duvida e o app.
- **A Steam e iniciada antes, quando nao esta de pe.** Uma URL `steam://` enviada a um cliente morto e
  descartada em silencio, o que chega ao usuario como "o botao nao fez nada". O adaptador espera o processo
  aparecer (timeout de 45s, poll de 500ms) e ainda aguarda 3s de acomodacao: o processo existir nao e o
  mesmo que o cliente conseguir atender a URL, porque steam.exe registra o endpoint de IPC alguns segundos
  depois de subir. A espera so e paga quando a Steam precisou ser iniciada.
- **Politica pura separada do adaptador.** `SteamLaunchPolicy` decide (`SteamLaunchPlan`) sem tocar em
  processo, disco ou registro; `SteamGameLauncher` reune os dois fatos e executa. A decisao inteira e
  testavel sem Steam, sem WPF e sem I/O, e o que os testes novos de `SteamLaunchPolicyTests` cobrem.
- **`SteamProtocolUri` e a fronteira de seguranca do botao.** A URL chega em `Process.Start` com
  `UseShellExecute = true`, ou seja, o shell do Windows resolve o que estiver nela. Por isso o appid e
  validado como `long` numa faixa fechada (`0 < id < 2_000_000_000`) em vez de passar adiante como string:
  um `long` validado so consegue se renderizar como digitos, entao o resultado interpolado e comprovadamente
  uma URL `steam://` bem formada, nao existe string que sobreviva ao parse para numero e ainda carregue
  aspas, espaco, troca de esquema ou um segundo argumento. Appid invalido devolve `null`, e `null` significa
  **nao iniciar processo nenhum**; nunca ha fallback para string crua. O teto de 2 bilhoes casa com o guarda
  do `SteamLinkParser` e exclui os valores compostos de 64 bits que `rungameid` usa para atalhos non-Steam.
- **Falhas sao casos distintos, nao um bool.** `SteamLaunchOutcome` separa `SteamUnavailable`,
  `InvalidAppId` e `Failed`, porque "a Steam nao foi encontrada" e "esse id de jogo nao e valido" sao
  problemas diferentes com solucoes diferentes. Sete chaves novas em `Strings` cobrem os rotulos e avisos,
  presentes nos 30 arquivos de idioma.

### Migracao para .NET 10 LTS

- **TFM de `net8.0-windows` para `net10.0-windows`**, no app e no projeto de testes (o teste referencia o
  WinExe WPF, entao o TFM precisa casar). Motivo e suporte: o .NET 8 sai de suporte em **novembro de 2026**
  e para de receber correcao de seguranca; o .NET 10 e LTS ate **novembro de 2028**. Adiar a troca so
  encurta a janela em que ela pode ser feita com calma.
- **`System.Security.Cryptography.ProtectedData` saiu do csproj.** Sob `net10.0-windows` o tipo ja vem com
  o framework, e o NuGet levanta **NU1510** para a referencia redundante, que o `TreatWarningsAsErrors` do
  `Directory.Build.props` transforma em restore quebrado. Foi a unica alteracao que a migracao EXIGIU.
  O DPAPI (`AuthService`, `SettingsService`) nao muda: verificado que o tipo carrega de
  `shared\Microsoft.WindowsDesktop.App\10.0.11\` e que o round-trip funciona, e o blob continua no formato
  Win32 `CryptProtectData` padrao, ou seja, chave Hubcap e tokens gravados pelo build .NET 8 seguem
  legiveis, sem migracao de dado.
  **O detalhe que importa:** ele vem do framework do WINDOWS DESKTOP, nao do base. Um projeto
  `net10.0-windows` sem `UseWPF`/`UseWindowsForms` nem compila contra ele (CS1069, tipo encaminhado). Logo,
  tirar `UseWPF` ou `UseWindowsForms` deste projeto quebraria o armazenamento de credencial, e nao so a UI.
  Ficou registrado no comentario do csproj.
- **`Microsoft.Extensions.Hosting` 10.0.9 para 10.0.11**, alinhando com o runtime 10.0.11. Foi a UNICA
  subida de versao de pacote da migracao. `WPF-UI` continua pinado exato em `[4.3.0]` (o tema Amethyst
  depende de chaves internas de recurso dessa versao) e `Velopack 1.2.0` nao foi tocado para nao mexer no
  auto-update. `VirtualizingWrapPanel`, `xunit`, `AwesomeAssertions` e `Microsoft.NET.Test.Sdk` tem versoes
  mais novas disponiveis e foram deixados como estao: nenhum deles bloqueia o .NET 10, e um salto de major
  no meio de uma migracao de runtime junta duas causas de falha numa mudanca so.
- **`LangVersion` continua sem ser declarado, de proposito.** Nao existia antes e continua nao existindo: o
  default segue o TFM, entao a migracao ja levou o compilador de **C# 12 para C# 14** sem nenhuma linha
  nova. Declarar `14.0` explicitamente seria um pin sem beneficio hoje e uma trava a mais para remover na
  proxima migracao.
- **Zero mudanca de codigo exigida pela migracao.** Fora a remocao do `PackageReference`, nada precisou ser
  adaptado. O build passa com `TreatWarningsAsErrors=true` e **0 avisos**, e os testes existentes passam sem
  alteracao, inclusive os que pinam as invariantes de seguranca (`LocalApiAccessPolicy`, `AssetIntegrity`,
  `AuthService.StateMatches`, `GithubProxy`, `LuaManifestValidator`). `BinaryFormatter`, removido no
  .NET 9, nao era usado em lugar nenhum.
- **`RollForward=LatestMajor` mantido no projeto de testes** pelo mesmo motivo de sempre: nao custa nada e
  impede que um runtime ausente na maquina seja a razao pela qual a suite nem roda.
- **CI e script de release acompanharam.** `build.yml` instala `10.0.x`; o fallback de TFM em
  `build-release.ps1` e a mensagem de erro que aponta o download do SDK foram atualizados. O caminho de
  publicacao nao precisou de nada: o script ja lia `TargetFramework` do projeto em vez de fixar o valor.
  Nem o `packId` do Velopack nem o instalador publicado foram tocados.
- **PENDENTE, fora deste repo: o `vpk pack`.** O passo de empacotamento e manual e nao esta versionado
  aqui, entao nada nesta mudanca o atualiza. Um build Velopack framework-dependent nomeia o runtime que o
  setup provisiona numa maquina limpa, e esse argumento precisa ir do desktop runtime do .NET 8 para o do
  .NET 10 (`--framework net10.0-x64-desktop`): caso contrario o instalador entrega um runtime em que o
  binario 1.5.4 nao sobe. O `packId` continua o mesmo: ele e a chave de toda instalacao existente.
- **`xunit` 2.9.2 aparece como preterido** (`Legacy`, alternativa `xunit.v3`) no `dotnet list package
  --deprecated`. Nao foi migrado aqui de proposito: xunit v3 muda o modelo de execucao da suite inteira e
  nao tem relacao com o .NET 10; a suite roda nele sem alteracao. Fica registrado como trabalho proprio.

### Formatacao e assinatura de codigo

- **`.editorconfig` (novo) e `dotnet format --verify-no-changes` como portao.** O arquivo e deliberadamente
  minimo: toda regra nele ja casava com 100% da base antes de ser escrita, entao adiciona-lo nao gerou uma
  unica violacao nova. `end_of_line` NAO e definido de proposito: o repo tem uma divisao real por arquivo
  (CRLF na maioria dos `.cs`, LF nos `Resources/*.resx` e numa minoria de `.cs`), e forcar uma convencao
  marcaria como violacao todo arquivo do outro lado. O comportamento padrao do `dotnet format`, detectar e
  preservar o final de linha de cada arquivo, e o que ja deixa os dois coexistirem.
- **Quatro correcoes de formatacao** para deixar o verificador verde: espaco em `[assembly: ThemeInfo(`,
  `[JsonIgnore]` em linha propria em `ApiModels.cs`, alinhamento manual desfeito em `HomeViewModel.cs` e um
  inicializador de objeto quebrado por linha em `LaunchModStoreTests.cs`. Nenhuma delas muda comportamento.
- **Assinatura de codigo documentada e ligada.** `build-release.ps1` assina `LuaTools.exe` com `signtool`
  quando `CERTIFICATE_PATH`/`CERTIFICATE_PASSWORD` estao definidos, e avisa em vez de pular em silencio
  quando nao estao: releases continuam saindo sem assinatura por padrao, exatamente como antes. O
  certificado vem de variavel de ambiente e nao de parametro para que o valor nunca caia no historico do
  shell nem na invocacao registrada de um job de CI. Se o certificado ESTA configurado mas o `signtool` nao
  e encontrado, o script FALHA em vez de produzir um binario sem assinatura: cair para o artefato nao
  assinado entregaria em silencio exatamente aquilo que configurar o certificado existe para evitar. O
  README ganhou a secao "Code signing" com os requisitos reais, por que um certificado self-signed ou DV
  nao resolve o SmartScreen, e por que o fluxo `/f`+`/p` deste script nao cobre EV com token de hardware.

## 1.5.2 · 2026-08-19

Fechar a janela deixa de matar o app: o X manda para a bandeja e o bridge local do plugin continua
de pe. Mais os follow-ups de baixo risco que estavam registrados desde 1.5.1.

### Bandeja do sistema

- **Fechar a janela nao encerra mais o app.** O X passa a esconder a janela na bandeja e o processo
  continua vivo; a unica saida de verdade e o item **Sair** do menu da bandeja. Antes o comportamento
  existia mas atras da opcao "Minimizar para a bandeja", **desligada por padrao**, ou seja, para quase
  todo mundo o X matava o app e junto com ele o bridge HTTP local que o plugin da store consulta. A
  integracao com a pagina da Steam simplesmente parava de responder, sem nada na tela dizendo por que.
  O padrao virou LIGADO. Quem prefere o antigo desliga a opcao em Configuracoes e a escolha e persistida.
- **Icone da bandeja com identidade propria.** Tooltip e titulo do balao passam a usar
  `Strings.App_DisplayName` ("LuaTools Amethyst") em vez do literal "LuaTools", e o menu continua com
  **Abrir** e **Sair** (ja traduzidos nos 29 idiomas). Duplo clique restaura a janela.
- **A regra saiu do code-behind.** `TrayService` (novo) e dono do icone e da decisao fechar-vs-encerrar,
  contra duas interfaces (`ITrayIcon`, `ITrayWindow`); `NotifyIconTray` e o unico adaptador WinForms e nao
  guarda logica. `MainWindow` virou o `ITrayWindow` que o servico dirige. Antes eram tres condicoes
  embutidas no handler `Closing`, alcancaveis so com uma janela real: a regra com mais chance de irritar
  o usuario era a unica sem teste nenhum.
- **`Dispose` do `NotifyIcon` garantido e idempotente.** Icone nao descartado fica morto na area de
  notificacao ate o usuario passar o mouse por cima.
- **Instalacao silenciosa continua se auto-encerrando.** `luatools://install/silent/<id>` e disparavel por
  qualquer pagina web. Com o padrao invertido, a condicao antiga (`!MinimizeToTray`) nunca mais seria
  verdadeira e cada instalacao dessas deixaria um processo residente que o usuario nunca pediu. Entrou
  `SettingsService.WantsResidentTrayApp`, que pergunta o mais estreito: o usuario **escolheu** manter o app
  na bandeja? Sem escolha registrada, a instalacao silenciosa limpa a propria sujeira.

### Follow-ups executados

- **`Settings_HubcapKeyBad` mencionava `(smm_…)` nos 30 arquivos de idioma.** A validacao ja tinha sido
  afrouxada em 1.5.1 (prefixo opcional, corpo hex 16–256), mas a mensagem de recusa continuou anunciando um
  formato que o codigo nao exige mais. Mensagem mais estrita que a checagem e pior que mensagem vaga: manda
  o usuario cacar uma chave que nunca foi o problema. O parentese foi removido de todos os idiomas. O
  **placeholder** do campo (`Settings_HubcapKeyPlaceholder`) mantem o `smm_…` de proposito: e dica sobre o
  que colar num campo vazio, nao veredito sobre o que foi digitado.
- **`PluginLog` → `AppLog`.** Ha muito tempo nao era so o log do bridge: resolvedor de auto-update, tela de
  seguranca de fixes/manifestos, aviso de DPAPI indisponivel, aviso de privacidade do lookup em texto claro
  e a checagem manual de update do About escrevem ali. O nome dizia "log do plugin", que e como um mantenedor
  decide **nao** olhar nele atras de um problema de update. O **arquivo** continua `plugin-backend.log` de
  proposito, e o que o README e as respostas de suporte mandam enviar, e o que a geracao rotacionada `.1`
  ja se chama em disco.
- **DTOs de API viraram `init`-only** (`ApiModels.cs`, `FixModels.cs`, `ModeModels.cs`: 96 propriedades).
  Sao alvos de desserializacao: o `System.Text.Json` preenche uma vez e nada no app tem o que escrever
  depois. A conversao nao quebrou **nenhum** call site, que e justamente o argumento: a propriedade estava
  aberta a toa. `init` em `class`, deliberadamente **nao** `record`: `record` tambem trocaria igualdade de
  referencia por estrutural, e esses tipos vivem em caches e colecoes que nunca pediram semantica de valor.

### Primeira impressao

- **A primeira linha da primeira tela chamava o app pelo nome errado.** `Home_Welcome` dizia "Bem-vindo ao
  LuaTools" nos 30 idiomas, enquanto o titulo da janela, a aba About e o README dizem **LuaTools Amethyst**,
  e o README manda o usuario identificar o build por exatamente essas superficies ("Checking which build
  you are running"). A saudacao contradizia em silencio a propria checagem de identidade do fork. Agora
  nomeia o fork em todos os idiomas; "Amethyst" e nome de produto e nao se traduz, entao a frase traduzida
  segue intacta.
- **`Plugin` no menu lateral era literal em ingles.** Os outros oito itens do rail leem de `Strings`; esse
  estava fixo no `MainWindow.xaml`. Numa UI traduzida ficava exatamente uma palavra em ingles no primeiro
  elemento que o usuario olha. Virou `Nav_Plugin`, registrada em `PENDING_TRANSLATION`, sem traducao
  automatica, conforme a regra que vale para as outras 84 chaves.

Fora isso, a abertura foi avaliada e **nao** recebeu mudancas: a janela ja pinta o fundo da paleta antes do
primeiro frame (o `Backdrop=None` de 1.3.0), cada bloco do Home ja abre com estado provisorio proprio
("Verificando a Steam...", "Verificando...", "Nenhum modo selecionado") em vez de vazio, o strip de
"Adicionados recentemente" se esconde quando nao ha nada em vez de mostrar area vazia, e a sequencia de
startup ja narra o que faz por toast. Nao havia defeito concreto ali para justificar mexer.

### Follow-ups avaliados e nao implementados

- **`file_modified` para detectar manifesto desatualizado.** `FileModified` e `NeedsUpdate` ja sao lidos e
  guardados, e nada os consome: a pagina Manage ainda so sabe dizer "disponivel". A metade que falta e
  **local**: o app nao registra data de instalacao nem versao de origem de um manifesto, entao nao ha com o
  que comparar a data do HubCap. O `File.SetLastWriteTime` que o `LuaInstaller` carimba e a hora da
  **escrita**, nao do manifesto que o HubCap gerou, e e reescrito por qualquer reinstalacao: comparar
  aquilo reportaria "desatualizado" para copia atual e "atual" para copia velha. Fazer certo exige persistir
  o `file_modified` da origem junto de cada manifesto instalado, mais uma decisao de fuso sobre um valor que
  a API manda sem offset. E feature, nao limpeza; registrado no XML doc de `HubcapManifestStatus`.
- **Traducao das chaves `PENDING_TRANSLATION`.** 84 chaves seguem so em ingles por decisao, e nao foram
  traduzidas automaticamente. `check-i18n.py` continua listando todas a cada execucao.

### Testes

- Suite de **815 para 843**.
- `TrayServiceTests` (novo, 13): fechar comum esconde na bandeja e **nao** encerra; fechar encerra quando
  nada mantem o app residente; a opcao e lida a cada fechamento, nao capturada no construtor (ela muda em
  tempo de execucao, e `SessionTrayLock` chega por sinal de outra instancia); **Sair** encerra de verdade
  mesmo com fechar-para-bandeja ligado; `Dispose` acontece uma vez e so no caminho de encerramento; duplo
  clique e o item **Abrir** restauram pelo mesmo caminho; restaurar nao conta como pedido de saida; launch
  silencioso mostra o icone sem tocar na janela; e a tabela de decisao completa (4 combinacoes).
- `HubcapKeyMessageTests` (novo, 3): nenhum dos 30 RESX pode citar `smm` na recusa; todo idioma continua
  com um texto de recusa nao vazio (apagar o valor faria o app exibir o **nome da chave** e o
  `check-i18n.py`, que so compara conjuntos de chaves, ainda passaria); e o placeholder segue permitido.
- `ApiModelImmutabilityTests` (novo, 3): varredura por reflexao no namespace `Models`; nenhuma propriedade
  publica com `set` (distinguido de `init` pelo modificador `IsExternalInit`), a varredura de fato encontra
  os DTOs (senao um rename de namespace vira teste que aprova para sempre), e `init` continua permitindo a
  desserializacao.
- `PersistenceTests`: o default de `MinimizeToTray` passou a ser `true`, com `WantsResidentTrayApp` ainda
  `false`; quem nunca escolheu nada nao vira app residente numa instalacao silenciosa.
- `ShellIdentityTests` (novo, 5): a saudacao nomeia o fork nos 30 idiomas; o titulo da janela continua
  ligado a `App_DisplayName` em vez de literal; **nenhum** item do rail pode ter `Content=` literal (pega o
  proximo adicionado com pressa); o item Plugin le de `Nav_Plugin`; e a chave existe de fato, sem ela
  `Strings.Get` devolveria o **nome** da chave e o rail exibiria "Nav_Plugin".

## 1.5.1 · 2026-08-18

Correcao da troca de cor (que nunca chegou a funcionar) agora atras de um botao **Aplicar**, mais a
remocao de jogos dos Depots e os follow-ups de UX/seguranca do HubCap.

### Correcoes

- **Login com Discord nunca completava.** O app passava `&state=` para `/auth/v1/authorize` do Supabase.
  Esse parametro nao e do chamador: o Supabase **cunha** o proprio `state` e usa esse valor como chave da
  linha de flow-state, que e o que carrega o destino do redirect atraves da ida ao Discord e da volta.
  Mandar o nosso sobrescrevia essa chave. Sondado contra o endpoint ao vivo:

  ```
  com    &state=probe  ->  discord.com/...&state=probe
  sem    &state=       ->  discord.com/...&state=e4631a5c-2b82-4b95-8e5f-1729b53dbb65
  ```

  O Discord devolve ao Supabase apenas esse `state` e mais nada, entao sobrescreve-lo apaga o unico
  identificador do flow pendente. O redirect de volta para `http://localhost:53789/callback` nunca
  acontecia, o listener local esperava os 5 minutos inteiros e o usuario via "sign-in timed out": o
  "botao do Discord nao loga de verdade". Correcao: remover o parametro.

  O nonce nao levava protecao junto. Quem liga o resgate a este cliente e o PKCE: um code injetado no
  listener por outro processo foi emitido contra outro `code_challenge`, entao a troca apresenta o nosso
  verifier e o Supabase recusa; no servidor, que e o lugar certo para recusar. O guard `StateMatches`
  virou codigo morto e foi removido junto com seus testes; no lugar entrou um teste que exige a AUSENCIA
  do parametro, porque reintroduzi-lo parece endurecimento e derruba o recurso inteiro.
- **Mensagem de timeout do login** passou a nomear o caminho que funciona (`/login` no servidor, colar o
  codigo em Configuracoes) em vez de deixar o usuario num beco sem saida.


- **A troca de cor de destaque nao funcionava.** Dois defeitos independentes, ambos silenciosos: build
  limpo, nenhuma excecao, nenhum log.

  1. **Brushes congelados.** O WPF congela todo `Freezable` no momento em que o `ResourceDictionary` passa
     a ser propriedade de `Application.Resources`. `App.RepaintAccentBrushes` e `ThemeRepaint.Apply`
     mutam `brush.Color` e pulam o que estiver congelado (`!brush.IsFrozen`), ou seja, pulavam
     **tudo**. Medido: `SurfaceBaseBrush IsFrozen=True` com o dicionario anexado, `False` solto. Foi
     exatamente essa diferenca que fez os testes anteriores passarem contra um dicionario avulso enquanto
     o app nao trocava de cor. Correcao: em `Themes/Colors.xaml` cada brush da paleta declara a cor via
     `Color="{DynamicResource ...}"`; uma referencia dinamica torna o `Freezable` nao-congelavel, e a
     mutacao volta a valer. 49 brushes convertidos, com 23 chaves `Color` semente novas para os tokens
     translucidos. As cores de status ficam de fora de proposito, nao seguem o accent.
  2. **`PromoteSurfaceOverrides` recongelava.** Atribuir um `Freezable` dentro de `Application.Resources`
     tambem congela. A funcao promovia Colors **e** Brushes, entao a primeira troca funcionava e todas as
     seguintes nao mexiam mais nas superficies do WPF-UI. Correcao: promover **somente** chaves `Color`.
     Os brushes nao precisam de promocao: `Colors.xaml` e o ultimo merge e ja vence a resolucao.

### Mudancas

- **Fluxo de inicializacao virou sequencia declarada.** Antes nao havia sequencia: o Steam ficava aberto,
  o overlay de primeira execucao aparecia por cima, e o Steam era parado e reiniciado la dentro de
  qualquer instalador que rodasse. Quem ja tinha tudo instalado recebia prompts que nao levavam a lugar
  nenhum. Agora: **fecha o Steam -> roda o setup so se houver setup -> oferece o Steam de volta**. A
  decisao virou `StartupPlan.Decide`, testavel sem Application, sem instalador e sem Steam real.
  - Setup so aparece quando ha o que instalar. Quem ja passou por ele, ou simplesmente ja tem as
    ferramentas (reinstalacao, segunda maquina, maquina de dev), vai direto ao ponto.
  - Login **nao** entra nessa decisao: navegar como convidado e suportado no resto do app, entao exigir
    conta poria o instalador na frente de um convidado que ja tem tudo; o proprio incomodo removido.
  - `ShowSetup` e `OfferReopen` nunca vem juntos: o setup ja inicia o Steam ao terminar, e dois caminhos
    disputando o lancamento produzem o dialogo "Steam is already running".
- **Steam e pedido antes de ser forcado.** `StopSteam` era `Kill(entireProcessTree: true)` direto, em
  todo caminho: instalacao de plugin, troca de modo, onboarding. Terminar o cliente nega a ele a chance
  de gravar a config, que e o que produz o "Steam did not shut down correctly" no lancamento seguinte.
  Agora: `CloseMainWindow` com 10s de tolerancia, escalando so se autorizado. Na inicializacao a
  escalada **nao** e automatica: se o Steam nao fechar, o usuario decide. Os instaladores continuam
  com `allowKill: true`, porque para eles "o Steam esta parado" nao e negociavel.
  - O resultado e um enum (`NotRunning`/`ClosedGracefully`/`Killed`/`StillRunning`) e reporta o que e
    **verdade**, nao o que foi tentado: um kill pode falhar, e um chamador informado "Killed" iria
    reescrever arquivos que o Steam ainda mantem abertos.

### Desempenho

- **Deteccao do caminho do Steam memoizada.** `AutoDetectedPath` reabria ate tres chaves de registro mais
  um `File.Exists` a **cada leitura**, e `EffectivePath`/`StPlugInDir` sao lidos de 28 lugares, sendo os
  que importam por jogo. Atualizar a lista de Depots resolvia o caminho uma vez por titulo, entao uma
  biblioteca de 200 jogos fazia da ordem de 600 aberturas de registro para responder sempre a mesma
  coisa. O cache e revalidado (so e reusado enquanto ainda aponta para um `steam.exe` real) e `null`
  nunca e cacheado, para que uma instalacao que aparece depois seja notada.
- Varredura de async nao encontrou nada a corrigir: zero `.Result`, `.Wait()` ou
  `GetAwaiter().GetResult()` no codigo do app, `async void` so nos dois pontos ja documentados, e os
  `HttpClient` ja sao de vida longa. Nada foi mexido a toa.

- **Botao Aplicar para a cor de destaque.** Selecionar no combo passou a apenas *encenar* a escolha; nada
  e pintado nem gravado ate clicar em **Aplicar**. Se o usuario mudar de ideia e sair da tela, a cor
  anterior continua ativa e o `settings.json` fica intacto. O botao fica desabilitado quando o que esta
  selecionado ja e o que esta pintado, entao "nada a aplicar" se le no controle em vez de ser descoberto
  clicando. Evita a repintura acidental de encostar no dropdown.
- **Paleta tonal.** Escolher uma cor retinge o app inteiro (janela, cartoes, dialogos, bordas, textos
  auxiliares) e nao so os botoes. Cada paleta ganhou uma rampa neutra de 11 passos (`Plum`, `Moss`,
  `Wine`). As rampas alternativas sao derivadas por **luminancia relativa**, nao por lightness HSL: cada
  passo tem a mesma luminancia do passo Amethyst que substitui, entao todo contraste WCAG homologado
  transfere sem recalculo. Rotacao por lightness igual foi testada e descartada: verde no mesmo L e
  mais claro, e derrubava Danger sobre chip inset para 3,92:1 (reprova AA).
- **Remocao de jogo dos Depots.** A lista e a uniao de tres fontes em disco (lua vivo em `stplug-in`,
  build luas soltos, e a pasta do vault), e qualquer uma delas bastava para o jogo continuar aparecendo,
  por isso apagar pela pagina Manage nao resolvia: o vault devolvia o jogo. `LuaVault.ForgetGame`
  limpa as tres, com confirmacao modal e um icone discreto em cada linha (revelado no hover e tambem no
  foco de teclado). Persistencia e o proprio sistema de arquivos, entao a remocao sobrevive ao restart.
- **HubCap: aviso de expiracao da chave.** `api_key_expires_at` ja chegava e so aparecia como data no
  fim da linha de uso; agora vira aviso proprio quando faltam 7 dias ou menos. Descoberto no caminho: o
  campo vem **sem offset de fuso**, e era lido como hora local (ate 26h de erro entre usuarios). Passou a
  ser lido como UTC nos dois pontos que o consomem.
- **HubCap: campo da chave mascarado.** `ui:TextBox` trocado por `ui:PasswordBox`: a chave e uma
  credencial bearer e era digitada/colada em texto claro na tela.
- **HubCap: validacao de formato mais tolerante.** `^smm_[0-9a-f]{96}$` era uma aposta no formato atual
  de uma credencial de terceiro; se o HubCap rotacionasse o prefixo, o app recusaria localmente uma chave
  valida com uma mensagem indistinguivel de erro de digitacao. Agora aceita prefixo opcional e corpo hex
  de 16 a 256 caracteres, ancorado com `\A`/`\z` (em .NET `$` casa antes de `\n` final). `LogSanitizer`
  acompanhou o novo formato: chave que o app aceita enviar e chave que pode chegar num log.

### Testes

- Suite de **725 para 815**.
- `ThemeLiveSwitchTests` (novo): sobe uma `Application` real numa thread STA com os mesmos tres
  dicionarios do `App.xaml`. E o unico arranjo em que o congelamento existe: os testes antigos usavam
  dicionario avulso e por isso aprovavam um recurso inerte. Cobre: nenhum brush da paleta congelado,
  cores de status seguem congeladas, cada token repinta, **a segunda troca funciona como a primeira**,
  fundo da janela acompanha, e o slot de accent do WPF-UI acompanha.
- `SteamShutdownTests` / `StartupPlanTests` (novos): fecha antes de forcar; sem permissao um processo
  teimoso e **reportado**, nao forcado; kill que falha vira `StillRunning`; processo sem janela e
  escalado; todos sao pedidos antes de qualquer espera (a tolerancia e do usuario, nao por processo);
  e a matriz de decisao do launch, incluindo que setup e oferta-de-reabrir nunca coexistem.
- `AuthStateTests` (reescrito): a URL de authorize **nao** pode conter `state=`; PKCE e o redirect local
  continuam presentes; e a mensagem de timeout continua nomeando o caminho por codigo.
- `SteamPathResolutionTests` (novo): o override nunca e sombreado pelo cache, troca de override e vista
  na hora, limpar o override volta a deteccao, e leituras repetidas concordam.
- `AccentApplyButtonTests` (novo): selecionar nao pinta e nao grava; Aplicar pinta e grava; escolha
  aplicada sobrevive ao restart; botao desabilitado sem alteracao pendente; reabilita ao divergir;
  desabilita de novo apos aplicar; voltar para a cor ativa nao conta como pendente; `CanExecuteChanged`
  dispara (sem isso o botao nao redesenha); duas aplicacoes seguidas pintam duas vezes.

## 1.5.0 · 2026-08-18

Follow-ups da auditoria da integração HubCap, mais a primeira opção de personalização visual do fork.

### Novidades

- **Cor de destaque selecionável** em Configurações: Amethyst (roxo, padrão), Verde e Vermelho.
  A escolha é gravada em `settings.json` (`AccentColor`) e aplicada **sem reiniciar**: os brushes de
  accent são mutados no lugar, então as telas abertas repintam. As três rampas foram escolhidas por
  medição, não a olho: 300/400 acima de 4.5:1 sobre `SurfaceBase`, 500 acima de 3:1 (WCAG 1.4.11) e 600
  acima de 4.5:1 contra texto branco. O verde "óbvio" (`#16A34A`) alcançava só 3.3:1 com branco e foi
  descartado; o vermelho e o verde diretos colidiam com `SuccessText`/`Danger`, daí esmeralda e rosa.
- **Changelog dentro do app**, na aba Sobre. Embutido no binário, não lê `docs/CHANGELOG.md` nem busca
  na rede, então renderiza igual offline e não tem como falhar ao carregar.

### Melhorias

- **Mensagens de erro do HubCap traduzíveis.** As quatro strings que o usuário lê quando um download
  falha eram literais em inglês dentro do serviço; agora são chaves de recurso. As unidades de espera
  ("30 minutes") são chaves separadas, para idiomas que flexionam o substantivo por quantidade.
- **`HttpClient` do HubCap** passou a usar `SocketsHttpHandler` com `PooledConnectionLifetime` de 15
  minutos: uma conexão que nunca é reaberta nunca re-resolve DNS, e o HubCap fica atrás do Cloudflare.
  Toda requisição agora também se identifica com `User-Agent: LuaToolsAmethyst/<versão>`, derivado do
  assembly em vez de literal.
- A guarda de tema no startup passou a validar a rampa **ativa** em vez de assumir violeta, senão
  acusaria falha para quem escolhesse verde ou vermelho.

## 1.4.0 · 2026-08-16

Endurecimento pós-auditoria. Nenhuma funcionalidade nova; o tema desta versão é remover superfícies de
ataque que sobreviveram à 1.3.0 e tornar visível o que já era verificado em silêncio.

### ⚠️ Mudança de comportamento

- **`PluginAutoUpdate` agora vem DESLIGADO.** Antes, abrir o Steam com um plugin desatualizado baixava a
  nova release, **substituía `winmm.dll` na raiz do Steam** e reiniciava o Steam, sem prompt. É a ação
  mais poderosa do app e acontecia sem perguntar. A atualização continua alcançável pelo botão
  Install/Update na aba Plugin; ela deixou de ser silenciosa. Para o comportamento antigo:
  `"PluginAutoUpdate": true` em `settings.json`.

### Segurança

- **Injeção de comando eliminada nas junctions.** Três sítios montavam `cmd.exe /c mklink /j "{path}"` e
  `cmd.exe /c rmdir "{path}"` com o caminho interpolado na string de comando. Esse caminho deriva de
  `SteamPathOverride` no `settings.json` (arquivo que qualquer processo do usuário escreve) então uma
  aspa fechava o literal e o `cmd` executava o que viesse depois. O novo `DirectoryJunction` dirige o
  reparse point NTFS por `DeviceIoControl(FSCTL_SET_REPARSE_POINT)`: sem shell, sem string de comando,
  nada para escapar. A mitigação anterior (recusar caminho com aspa) foi removida por ter virado
  redundante.
  - Continua sendo **junction**, não symlink. Symlink de diretório exige admin ou Developer Mode; o app
    roda `asInvoker` e nunca eleva. `Directory.CreateSymbolicLink` teria quebrado o recurso para a maioria
    dos usuários.
  - A remoção usa `Directory.Delete(recursive: false)`, que corta o link sem descer no alvo. Coberto por
    teste com canário.
- **`plugin.zip` passa por triagem antes de extrair.** A checagem foi extraída para
  `PluginInstallerService.ScreenPluginArchive`, agora testável sem rede nem Steam.

### Transparência

- **Aviso antes de aplicar qualquer artefato de Modo ou Plugin**, mostrando origem (`owner/repo`), versão,
  SHA-256 e quais checagens passaram, com botão Cancelar e alguns segundos de carência. Cancelar não deixa
  meio-estado: nesse ponto tudo ainda está em pasta temporária.
  - O aviso é **advisory e falha aberto** por decisão explícita: os portões reais (pinagem, digest,
    triagem) já rodaram e já recusaram o que não puderam provar. Um toast quebrado não pode virar
    indisponibilidade funcional. Há teste fixando esse comportamento.

### Correções

- **`PluginAutoUpdate` não persistia.** A chave faltava no predicado `empty` de `SettingsService.SaveCore`,
  então um usuário cuja única alteração fosse ela teria o `settings.json` **apagado** e a escolha perdida
  no save seguinte. Introduzido na 1.3.0; encontrado pelo teste que fixa o novo default.
- **`plugin.zip` era recusado por usar `require`.** Instalar o BetterSteamTools falhava com
  `backend/main.lua: the lua contains 'require', which a Steam manifest never needs`. Erro de categoria: a
  triagem de `plugin.zip` aplicava as regras de **manifesto Steam** a código Lua de aplicação. Um manifesto
  é uma DSL minúscula (`addappid()`, `setManifestid()`), então a denylist dele proíbe `require`, `pcall`,
  `setmetatable`, `_G`, `rawget`/`rawset`, `collectgarbage`, `io.open`: tudo normal num programa Lua. Um
  plugin ficava impossível de instalar.

  `FixAnalyzer.AnalyzeArchive` passou a aceitar um `LuaScreeningProfile`. O padrão continua
  `SteamManifest`, então o fluxo de Correções não mudou em nada; o fluxo de Plugin usa `ApplicationCode`,
  cuja denylist é curta e só cobre execução: `os.execute`, `io.popen`, `package.loadlib`, `loadstring`,
  `load()` com argumento montado em tempo de execução, e `require`/`dofile`/`loadfile` apontando para URL.
  Ofuscação continua sendo detectada pela mesma passada de de-ofuscação.

  Escopo honesto, registrado no código: isso é defesa em profundidade, não fronteira de confiança. A mesma
  release entrega `winmm.dll`, que o steam.exe carrega: se a release for hostil, a DLL vence muito antes
  do Lua. Quem protege de fato é a pinagem de repositório e o digest fail-closed.

### Testes e ferramentas

- 442 → **536 testes xUnit**. Novos: `DirectoryJunctionTests` (16), `DownloadReviewTests` (17),
  `PluginArchiveScreeningTests` (22), `LuaCodeValidatorTests` (34), persistência de `PluginAutoUpdate` (2).
- **17 testes para `scripts/check-i18n.py`** (`unittest` da stdlib, sem dependência nova). O CI passou a
  rodá-los **antes** da validação de RESX: um checker quebrado reporta run limpo.
- Varredura confirmou zero literais de repositório fora do `AppConfig`.

### Documentação

- README: aviso pré-instalação, novo default de `PluginAutoUpdate`, procedimento de instalação manual
  quando uma verificação recusa, e duas pendências conhecidas registradas como tal; o último `cmd.exe`
  em `App.RelaunchApp` (não explorável: `Environment.ProcessPath` vem do SO e `"` não é caractere legal
  em caminho Windows) e a falha do `dotnet format` por ausência de `.editorconfig`.
- `docs/teste-manual-1.4.0.md`: roteiro de verificação em máquina real.

---

## 1.3.0: LuaTools Amethyst

### Nome e identidade

- Projeto renomeado para **LuaTools Amethyst**, publicado em
  <https://github.com/ArthurS357/LuaTools_Amethyst>. Título da janela, aba **About** e metadados do
  assembly (`AssemblyTitle`/`Product`) usam o nome novo; a tag temporária "privacy fork" saiu do rodapé.
- A identidade **técnica** foi mantida de propósito: `AssemblyName` continua `LuaTools`, assim como
  `%AppData%\LuaToolsGui`, o mutex de instância única e o protocolo `luatools://`. O loader DLL inicia
  `LuaTools.exe` pelo nome e o Velopack chaveia a instalação nele: renomear órfãozaria toda instalação
  existente.

### Nova aba "About"

- Descreve o que é o fork, mostra a versão, **a fonte de update efetivamente em uso** (lida do
  `UpdateService`, não do `settings.json`, para não anunciar um repositório que o validador está
  ignorando), botão de verificação manual de updates e o caminho do `settings.json`.

### Auto-update

- `AppUpdateRepos` agora tem padrão compilado apontando para o repositório do próprio fork. Continua
  sobrescrevível pelo `settings.json`, e um array vazio desliga o update por completo.
- A trava contra repositórios oficiais segue ativa e é testada.

### Análise de correções (`FixAnalyzer`)

- **Corrigido zip-slip real** em `FixesViewModel.ApplyFix`: a extração fazia
  `Path.Combine(installDir, entry.FullName)` sem verificação de contenção; entrada `C:\Windows\...`
  escrevia lá, e `..\..\` saía da pasta do jogo. Agora há verificação no analisador **e** por entrada na
  extração.
- Novo `FixAnalyzer` roda antes de qualquer escrita: zip-slip, caminhos absolutos/UNC, destinos
  duplicados, contagem/tamanho/razão de compressão (zip bomb), lua perigoso, inclusive **ofuscado**
  (escapes `\xNN`/`\NNN`, concatenação de literais, indexação por string). Reutiliza o denylist do
  `LuaManifestValidator` em vez de duplicá-lo.
- Executáveis, arquivos aninhados e diretivas lua desconhecidas são **registrados, não bloqueados**:
  bloquear quebraria correções legítimas.

### Verificação de identidade do build

- `BuildIdentity` confere no startup se o assembly se declara `LuaTools Amethyst`. Se não, grava
  `BUILD:` no `crash.log` e mostra aviso não-bloqueante. Marcador positivo em vez de caça a resíduos do
  upstream: esta última dispararia no próprio fork, cujo código documenta os recursos removidos.

## 1.3.0 (base) · 2026-08-16

### Tema visual: paleta "Amethyst"

- Nova paleta roxa centralizada em `src/LuaToolsGui/Themes/Colors.xaml`, em duas camadas
  (primitivas `*Color` → semânticas `*Brush`). Substituiu **364 literais hexadecimais** espalhados
  por 13 arquivos XAML: nenhuma view carrega mais `#RRGGBB`.
- Superfícies, textos, bordas, estados de hover/pressed, selos de status e scrims agora saem de
  tokens nomeados por função (`SurfaceCardBrush`, `TextMutedBrush`, `AccentTintBrush`, …).
- O acento roxo também é injetado nos controles do WPF-UI (`App.ApplyAccentPalette`), para que a
  barra de navegação, botões primários e toggles não continuem usando o acento azul do Windows.
- Cores que viviam em ViewModels (`PluginStatusColor`, `HubcapKeyStatusColor`) passaram a guardar
  **chaves de recurso** em vez de hex, resolvidas pelo novo `ResourceKeyToBrushConverter`.
- Backdrop Mica desligado na janela principal: o tom do Mica vem do papel de parede do usuário, o
  que impedia garantir o fundo roxo.

### Acessibilidade

- Todos os tokens de texto foram medidos (WCAG 2.1) contra as superfícies reais renderizadas e
  passam em AA; a maioria em AAA. Pior caso: `TextDim` sobre card, 4.65:1.
- **Correção real de contraste:** o cinza `#6b7280`, a cor mais usada do app (51 ocorrências),
  ficava em ~3.6:1 e reprovava em AA. Foi substituído por `TextDimBrush` `#978AB8` (6.17:1).

### Segurança / privacidade

- **DonateKeys permanece removido.** A reativação foi avaliada com sondagem TLS real do servidor e
  rejeitada por falta de suporte a HTTPS: ver `AppConfig.cs` e o relatório da entrega.
- **Fonte "Ryuu" em HTTP eliminada.** A URL `http://167.235.229.108/<appid>` era *dead data*: os campos
  `Url`/`SuccessCode` de `ApiSource` nunca eram lidos (o download resolve pelo NOME da fonte via proxy
  HTTPS do lua.tools). Os campos foram removidos, então a URL em claro deixou de existir no código.
- **Auto-update do app desligado por padrão.** `GithubReleasesRepos` apontava para o feed **oficial**:
  o fork acabaria baixando e instalando sozinho, em segundo plano, um build com telemetria e DonateKeys.
  Não há mais feed compilado: um build não configurado **não faz nenhuma requisição de update**. Para
  habilitar, defina `AppUpdateRepos` no `settings.json`. As entradas passam por `AppUpdateSources`, que
  exige `https://github.com/<owner>/<repo>`, **recusa `http://`** e **recusa os repositórios oficiais**
  em qualquer grafia (maiúsculas, barra final, `.git`, `www.`). Recusas vão para o `plugin-backend.log`
  com o motivo. Não afeta download de plugins/unlockers/manifests, que têm fontes próprias.
- **`check_apis` analisado e controlável.** É **somente metadados** (mapa nome-da-fonte → status); nunca
  transfere conteúdo: o download resolve a fonte pelo NOME e busca URL HTTPS assinada. Continua ligado
  por padrão porque **a lista de fontes que o usuário escolhe É a resposta dele**: desligar por padrão
  deixaria a maioria dos usuários sem fonte alguma. Agora há `"EnableSourceAvailabilityChecks": false`
  para não contatar o host, e `"InsecureMetadataNotice"` com `once` (padrão) / `always` / `off` para a
  frequência do aviso. Valor inválido cai para `once`, nunca para `off`.
- **Limpeza de desinstalação (`UninstallCleanup`)**, ligada ao hook `OnBeforeUninstall` do Velopack. O
  Velopack só apaga a pasta do app; ficavam para trás o *junction* do CDP (que mantinha o Steam abrindo
  a porta de depuração **não autenticada** 8080 para sempre), as DLLs loader na raiz do Steam, o
  registro do protocolo `luatools://` e o `%AppData%\LuaToolsGui` com o token e a chave de API.
- Nenhuma telemetria foi reintroduzida.

### Robustez do tema

- **WPF-UI fixado em `[4.3.0]`** (forma com colchetes: o NuGet recusa substituir a versão). O tema
  depende de nomes de recurso *internos* do WPF-UI, que não são contrato público.
- **Guarda de runtime no startup** (`App.VerifyAccentApplied`): confere se `SystemAccentColorPrimary`
  ficou com o roxo esperado. Se não, grava linha `THEME:` no `crash.log` e mostra aviso: a falha seria
  invisível de outro modo (nada lança, o app só volta ao cinza).
- Acento com **fonte única**: `ApplyAccentPalette` agora lê `Violet*Color` do dicionário em vez de
  repetir os hexadecimais.
- `Colors.xaml` enxuto: 6 tokens órfãos removidos; os demais documentados.

### Identificação do fork

- Rodapé e título da janela mostram `privacy fork` ao lado da versão, para distinguir do build oficial
  (instalar um release oficial por cima reintroduz telemetria e DonateKeys).

### Versão

- `1.2.8` → `1.3.0` em `LuaToolsGui.csproj` (`<Version>`), única fonte da versão: alimenta
  `AssemblyVersion`, `AssemblyFileVersion` e `AssemblyInformationalVersion`, que o
  `MainViewModel` lê para o rodapé do menu.
