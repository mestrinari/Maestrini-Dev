# Maestrini Dev — Especificação de refatoração do instalador

**Documento:** instalador.md | **Versão:** 1.0 | **Data:** 09/12/2026  
**Natureza:** plano de engenharia e critérios de entrega (não constitui implementação homologada).  
**Arquitetura alvo:** WPF/XAML + MVVM + Inno Setup, distribuição offline por EXE assinado.

## 1. Objetivo e premissas

Substituir a interface padrão do Inno por um bootstrapper WPF moderno, mantendo o Inno como responsável pelas alterações de instalação. Preservar as quatro integrações existentes: atalho na área de trabalho, registro de tipos de arquivo, comando de menu de contexto e inicialização com Windows. Exibir o logotipo oficial em todas as telas controladas pelo WPF, inclusive erro, manutenção e conclusão. Aplicar animações funcionais, identidade escura e acessibilidade.

A imagem do instalador atual é a referência funcional disponível. Não foram fornecidos o repositório, o `.iss`, os arquivos XAML, o logo original, a versão .NET, a matriz de Windows nem as dependências reais. Os nomes de projetos, caminhos, tarefas e metas de desempenho abaixo são propostas; devem ser reconciliados na etapa 0. Não criar um novo AppId ou alterar a identidade de instalação existente sem um plano de migração. Não substituir a tecnologia WPF da aplicação.

### 1.1 Decisões de arquitetura

| ADR | Decisão | Justificativa |
|---|---|---|
| 001 | WPF é a interface; Inno é o motor | Evita duplicar regras de cópia, registro e desinstalação |
| 002 | Bootstrapper self-contained, por arquitetura | Inicialização sem depender do runtime da aplicação |
| 003 | Instalação por usuário como padrão proposto | Minimiza elevação; confirmar compatibilidade com instalação existente |
| 004 | Progresso real por protocolo versionado; logs separados | Não confundir eventos de diagnóstico com confirmação de sucesso |
| 005 | Sem cancelamento forçado durante mutações | Evita corromper uma instalação em andamento |
| 006 | Design System WPF compartilhado sem dependências da aplicação | Reuso visual sem carregar serviços de negócio |
| 007 | Artefatos offline e assinados; sem download de código em runtime | Reduz risco de supply chain |
| 008 | Manutenção nativa preservada inicialmente; wrapper WPF em fase posterior | Não quebrar o desinstalador registrado pelo Inno |

## 2. Arquitetura de referência

```mermaid
flowchart TD
  U[Usuário] --> W[Bootstrapper WPF]
  W --> V[MVVM e máquina de estados]
  V --> P[Preflight e plano imutável]
  V --> O[Orquestrador]
  O --> S[Verificação do pacote e staging]
  S --> E[Inno Setup Engine]
  E --> F[Arquivos, registro, atalhos e desinstalador]
  E --> B[Bridge de progresso]
  B --> O
  O --> L[Logs e relatório de execução]
  O --> H[Verificação pós-instalação]
```

### 2.1 Responsabilidades e dependências

| Módulo | Responsabilidade | Não deve fazer |
|---|---|---|
| Setup.UI | Views, estados visuais, acessibilidade | Escrever registro, copiar payload, executar shell arbitrário |
| Setup.Core | Contratos, validações, estado e casos de uso | Depender de WPF, I/O direto em regras puras |
| Setup.Infrastructure | Processos, arquivos, registro somente para leitura, assinatura, IPC | Decidir regras de negócio da UI |
| Setup.ProgressBridge | Adaptador restrito de eventos do Inno | Executar comandos recebidos ou armazenar credenciais |
| DesignSystem | Tokens, estilos, logo, animações | Referenciar aplicação principal ou infraestrutura |
| Inno | Instalação, atualização, registro, desinstalação | Exibir wizard normal quando iniciado pelo bootstrapper |

```text
src/
  Maestrini.Dev/                       # aplicação existente (nome a confirmar)
  Maestrini.DesignSystem/
    Tokens/ Colors.xaml Typography.xaml Spacing.xaml Motion.xaml
    Themes/ Dark.xaml HighContrast.xaml
    Controls/ Assets/ Animations/
installer/
  Maestrini.Setup/                    # WPF
    Views/ ViewModels/ Controls/ Resources/ App.xaml
  Maestrini.Setup.Core/
    Contracts/ Planning/ StateMachine/ Validation/
  Maestrini.Setup.Infrastructure/
    Processes/ Security/ Packages/ IPC/ Diagnostics/ Detection/
  Maestrini.Setup.ProgressBridge/      # PoC: DLL nativa ou adaptador compatível
  Inno/
    setup.iss
    includes/ identity.iss files.iss tasks.iss registry.iss icons.iss code.iss uninstall.iss
    assets/
  schemas/ install-plan.schema.json progress-event.schema.json result.schema.json
  tests/ Unit/ Integration/ UI/ Packaging/ Fixtures/
  build/ publish.ps1 build-engine.ps1 build-bootstrapper.ps1 sign.ps1 verify.ps1 test.ps1
  docs/ adr/ runbooks/ instalador.md
artifacts/                            # ignorar no Git
```

Referências permitidas: UI → Core e Infrastructure via composição; Infrastructure → Core; Core não referencia UI. DesignSystem independente. Usar DI no composition root e interfaces para relógio, filesystem, registro, launcher e verificador. Não usar service locator nem singletons mutáveis para estado da instalação.

## 3. Especificação visual

### 3.1 Conceito

Estética de ferramenta de desenvolvimento premium: fundo preto azulado, superfícies azul-marinho, roxo como ação principal e verde fluorescente como destaque de sucesso ou atividade. Evitar neon em texto longo e gradientes em todos os controles. O verde não substitui texto ou ícone de status. Não depender apenas de cor.

| Token semântico | Valor inicial | Aplicação |
|---|---|---|
| Background.Root | #090B14 | fundo geral |
| Background.Sidebar | #101426 | navegação |
| Surface.Default | #151B30 | cartões |
| Surface.Raised | #1D2540 | seleção, diálogo |
| Border.Default | #343D59 | limites decorativos |
| Border.Interactive | #7885A8 | limites essenciais de controles |
| Text.Primary | #F4F5FF | títulos e texto |
| Text.Secondary | #B8C2DE | descrições |
| Accent.Primary | #7045D6 | ação preenchida com texto branco (validar contraste) |
| Accent.Highlight | #B49AFF | foco e links |
| Accent.Blue | #64A8FF | informação |
| Status.Success | #43E88B | sucesso |
| Status.Active | #B8FF4D | indicador fluorescente |
| Status.Warning | #FFCA70 | aviso |
| Status.Error | #FF829A | falha |
| Focus.Ring | #C0A7FF | foco de teclado |

Valores candidatos, não homologados. Validar contraste de todos os pares em repouso, hover, pressed, disabled e foco. Meta: WCAG 2.2 AA como referência de qualidade (4,5:1 texto normal, 3:1 texto grande e elementos essenciais). Tema de alto contraste deve respeitar cores do sistema. Definir cores primitivas uma vez e mapear para brushes semânticos por `DynamicResource`. Não inserir hexadecimais em Views.

### 3.2 Layout e identidade

- Janela inicial proposta 1040 × 680 DIP, mínimo 800 × 560 DIP, redimensionável, ajustada à área útil do monitor; fallback compacto com scroll vertical e navegação reduzida. Testar 800×600 físicos e escalas de 100–200%, sem exigir que o mínimo lógico caiba em todos os cenários.
- Shell persistente: cabeçalho com logo oficial e nome; sidebar de 240 DIP em largura normal; conteúdo fluido; rodapé com versão, voltar, ação principal e cancelar. Em telas estreitas, substituir sidebar por indicador compacto de etapa.
- Logo oficial em todas as Views, incluindo estados de erro, cancelamento e reinício. Usar um único `BrandLogo` no shell; diálogos próprios têm versão compacta. Logo preserva proporção, área de respiro e legibilidade. Preferir DrawingImage/Geometry a partir do vetor oficial ou PNG transparente em alta resolução; não inventar logo nem redesenhar sem aprovação.
- Título 28–32 DIP, subtítulo 16, texto 14, metadados 12–13; fonte Segoe UI ou fonte corporativa devidamente licenciada e empacotada. Espaçamento 4/8/12/16/24/32/48 DIP; raio 8/12/16; altura mínima proposta de ação 44 DIP.
- Manter chrome nativo do Windows inicialmente. Se usar WindowChrome, preservar Alt+F4, menu do sistema, resize, snap, teclado, maximize e comportamento multi-monitor. UAC e janelas do sistema não são personalizáveis pelo WPF.
- Componentes: BrandLogo, SetupShell, StepNavigation, ActionButton, IconButton, OptionCard, StatusBadge, ProgressPanel, PathPicker, ErrorSummary, ConfirmationDialog, LogViewer, RestartBanner.
- Não aplicar sombras pesadas ou blur em toda a janela; usar contraste de superfície, borda discreta e no máximo um gradiente roxo/marinho decorativo.

### 3.3 Animações

| Evento | Técnica WPF | Duração proposta | Regra |
|---|---|---:|---|
| Entrada da etapa | Opacity + TranslateTransform Y 8→0 | 180 ms | interrompível; sem bloquear comandos |
| Troca de etapa | fade curto | 140 ms | foco transferido após navegação |
| Hover de botão/cartão | mudança de brush/opacity | 100 ms | sem deslocar layout |
| Seleção de opção | indicador e borda | 140 ms | checkbox acessível, estado imediato |
| Progresso determinado | interpolação visual limitada | 120 ms | nunca ultrapassar valor real recebido |
| Progresso indeterminado | pulso discreto | 1200 ms/ciclo | somente enquanto há operação |
| Sucesso | traçado/check ou fade | 240 ms | não atrasar ação de concluir |
| Erro | fade do painel | 120 ms | sem shake ou flash |

Centralizar durações e easing em Motion.xaml e IMotionPreferences. Respeitar `SystemParameters.ClientAreaAnimation` e preferência local de movimento reduzido; sem loop decorativo permanente. Em modo reduzido, mudar estados sem deslocamento e sem animação de progresso repetitiva, mantendo texto de atividade. Usar RenderTransform, não animar Width/Height de layouts complexos. Parar storyboards ao sair da View. Nenhuma animação define o estado do motor. Evitar GIFs grandes, vídeos de fundo e dependência obrigatória de GPU.

```xml
<!-- Exemplo parcial de tokens; integrar no dicionário real -->
<Color x:Key="Color.Background.Root">#090B14</Color>
<SolidColorBrush x:Key="Brush.Background.Root" Color="{StaticResource Color.Background.Root}" />
<Duration x:Key="Motion.PageEnter">0:0:0.180</Duration>
```

## 4. Fluxo de telas e experiência

| Tela | Conteúdo e ação | Condição de avanço |
|---|---|---|
| 01 Boas-vindas | logo, versão, descrição, iniciar | pacote inicializado; detectar instalação existente |
| 02 Requisitos | SO/arquitetura, espaço, dependências, arquivos em uso | nenhuma condição bloqueante |
| 03 Licença | termos do produto e avisos de terceiros, se aplicáveis | consentimento explícito quando exigido |
| 04 Destino | escopo, diretório, espaço estimado, seletor | caminho permitido e escopo compatível |
| 05 Integrações | quatro cartões de opções existentes | opções válidas para o escopo |
| 06 Revisão | versão, destino, escopo, mudanças, necessidade de UAC | confirmar plano imutável |
| 07 Instalação | fase real, progresso, detalhes expansíveis | motor finalizado e verificações realizadas |
| 08 Conclusão | sucesso, reinício pendente ou falha, logs, abrir app | ação compatível com resultado |
| Manutenção | atualizar, reparar, remover (conforme suporte) | plano específico confirmado |

Em todas as telas: logo, título único, descrição objetiva, etapa atual, teclado funcional e navegação previsível. Exibir erros próximos do campo e resumo acessível. Back preserva escolhas somente dentro da sessão. Fechar antes da execução descarta plano mediante confirmação se houve mudanças. Na execução, impedir fechamento que mate o processo e oferecer informação clara; não esconder janela indefinidamente. O usuário pode fechar após resultado terminal.

### 4.1 Integrações

| Identificador proposto | UI | Default nova instalação | Regra |
|---|---|---|---|
| desktopicon | Criar atalho | ligado | usar pasta de desktop apropriada ao escopo |
| fileassoc | Registrar tipos de arquivo | ligado | registrar opções de Abrir com, não tomar padrão do Windows |
| contextmenu | Editar no Maestrini Dev | ligado | comando com caminho do executável e argumento de arquivo corretamente entre aspas |
| autostart | Iniciar com Windows | desligado | consentimento explícito; não executar elevado |

Os nomes devem mapear exatamente os IDs existentes em `[Tasks]`; o default de autostart é uma mudança deliberada proposta em relação à imagem atual. Em upgrade, preservar escolhas detectadas; não reaplicar defaults cegamente. Definir uma lista de extensões aprovada a partir do `.iss` atual; não associar indiscriminadamente todos os arquivos de texto e imagem. Registrar ProgIDs próprios e capabilities onde aplicável; nunca escrever `UserChoice` ou falsificar associação padrão. Menu moderno do Windows 11 não é garantido por verbos clássicos; documentar eventual exibição em “Mostrar mais opções”. Remover apenas chaves pertencentes ao produto e tratar desmarcação em upgrade com migração explícita, pois simplesmente omitir uma tarefa não remove registros antigos.

## 5. Motor de instalação e contrato

### 5.1 Máquina de estados

```mermaid
stateDiagram-v2
  [*] --> Initializing
  Initializing --> Preflight
  Preflight --> Configuring
  Configuring --> Ready
  Ready --> Staging
  Staging --> AwaitingElevation
  Staging --> Installing
  AwaitingElevation --> Installing
  Installing --> Verifying
  Verifying --> Succeeded
  Verifying --> RestartRequired
  Verifying --> Failed
  Preflight --> Failed
  Staging --> Failed
  AwaitingElevation --> Canceled
  Installing --> Failed
  Installing --> RecoveryRequired
  Configuring --> Canceled
```

Modelo conceitual; implementar também retorno entre telas de configuração, cancelamento pré-execução, falha de inicialização e recuperação. Estados terminais imutáveis. Um orquestrador por sessão, `SemaphoreSlim` ou gate equivalente e mutex do produto para concorrência entre sessões (considerar escopo e ACL). `CancellationToken` somente em operações efetivamente canceláveis. Nunca usar `Task.Run` para mascarar I/O bloqueante na UI; usar APIs assíncronas e Dispatcher somente para atualizar propriedades da ViewModel. Não usar `async void` salvo eventos de UI com tratamento centralizado.

### 5.2 Plano imutável

```json
{
  "schemaVersion": 1,
  "sessionId": "9b384884-525d-4554-a29a-9c6597585c27",
  "operation": "install",
  "productVersion": "1.0.0",
  "scope": "currentUser",
  "architecture": "x64",
  "destination": "C:\\Users\\Example\\AppData\\Local\\Programs\\Maestrini Dev",
  "tasks": ["desktopicon", "fileassoc", "contextmenu"],
  "launchAfterInstall": false
}
```

Validar schema, enum, tamanho, versão e allowlist de tarefas. Não permitir argumentos livres, scripts, executáveis ou URLs fornecidos pela UI. Resolver e normalizar caminho, rejeitar caminhos de dispositivo, UNC (na primeira versão), raiz de volume, diretórios do sistema e caminhos com reparse points não autorizados. Revalidar no motor; pré-validação não elimina TOCTOU. Para all-users, restringir a raiz protegida aprovada. Nunca interpolar texto em `cmd.exe` ou PowerShell. Proteger arquivo de plano por ACL; não tratá-lo como autorização para elevar privilégios.

### 5.3 Linha de comando

Exemplo conceitual com escopo atual e seleção explícita (ajustar IDs reais):

```powershell
Maestrini.Engine.exe /SP- /VERYSILENT /SUPPRESSMSGBOXES /NORESTART /RESTARTEXITCODE=3010 /CURRENTUSER '/DIR=C:\Users\Example\AppData\Local\Programs\Maestrini Dev' '/TASKS=desktopicon,fileassoc,contextmenu' '/LOG=C:\Temp\Maestrini.Install.log' /NOCLOSEAPPLICATIONS /NORESTARTAPPLICATIONS
```

Usar `ProcessStartInfo.ArgumentList` quando compatível com a API de lançamento; em caso de ShellExecute/runas, validar e testar a serialização de argumentos na versão .NET alvo. Caminho de log acima é apenas demonstrativo: produção usa pasta privada por sessão. `/CURRENTUSER` e `/ALLUSERS` só funcionam se `PrivilegesRequiredOverridesAllowed=commandline`. `/TASKS` especifica seleção completa; testar explicitamente a lista vazia e impedir que escolhas anteriores sejam reaplicadas. Configurar `UsePreviousTasks` conforme comportamento validado. Não usar `/MERGETASKS` para seleção determinística. Não executar `/?` como fluxo de instalação.

`/SUPPRESSMSGBOXES` não elimina todas as mensagens, inclusive algumas falhas anteriores à leitura dos parâmetros e diálogos personalizados. Auditar `[Code]` para evitar `MsgBox` não suprimível. UAC continua sob controle do Windows. Não prometer experiência absolutamente sem janelas externas.

### 5.4 Base do .iss (adaptar, não copiar sobre o existente)

```ini
[Setup]
AppId=<PRESERVAR-APPID-ATUAL>
AppName=Maestrini Dev
AppVersion={#ProductVersion}
DefaultDirName={autopf}\Maestrini Dev
PrivilegesRequired=lowest
; habilitar somente se all-users for homologado:
; PrivilegesRequiredOverridesAllowed=commandline
UsePreviousTasks=no
AllowCancelDuringInstall=no
CloseApplications=no
RestartApplications=no
ChangesAssociations=yes
Uninstallable=yes
SetupLogging=yes
OutputBaseFilename=Maestrini.Engine

[Tasks]
Name: "desktopicon"; Description: "Criar atalho"
Name: "fileassoc"; Description: "Registrar tipos de arquivo"
Name: "contextmenu"; Description: "Adicionar menu de contexto"
Name: "autostart"; Description: "Iniciar com Windows"; Flags: unchecked
```

Placeholder AppId é intencionalmente inválido para produção; copiar o literal do projeto, incluindo escaping Inno. O destino `{autopf}` é dependente do modo; reconciliar com o caminho histórico antes de mudar. `[Files]`, `[Registry]`, `[Icons]`, `[Run]`, `[UninstallDelete]` devem ser extraídos e auditados do script real. Remover ações pós-instalação que iniciam a aplicação pelo motor; bootstrapper inicia no contexto original não elevado quando permitido. Não usar `ignoreversion` indiscriminadamente para DLLs compartilhadas nem apagar diretórios amplos. Validar payload, permissões e ownership dos recursos.

### 5.5 Progresso real e comunicação entre processos

O Inno não oferece um protocolo nativo de progresso para um bootstrapper externo. Implementar um spike obrigatório antes de fechar a tecnologia do bridge. Eventos Pascal Script relevantes: `InitializeSetup`, `PrepareToInstall`, `CurStepChanged`, `CurInstallProgressChanged`, `DeinitializeSetup`. Não pressupor que todos os eventos ocorram em falhas ou que `ssDone` sozinho prove sucesso. Evitar chamadas lentas dentro do callback de progresso.

Estratégia preferida: DLL nativa mínima, de arquitetura compatível com o processo do Inno efetivamente utilizado, assinada e empacotada pelo próprio motor, invocada por Pascal Script. DLL envia eventos por named pipe local para o bootstrapper. Não confundir arquitetura do payload com bitness do processo do motor. Validar ABI, calling convention, marshaling Unicode, lifetime e extração da DLL no spike. Alternativa se a DLL não for viável: arquivo de eventos JSONL por sessão, com escritor único, leitura incremental tolerante a linhas incompletas, ACL e diretório protegido. Não usar parsing do log textual para estimar percentual.

```json
{"schemaVersion":1,"sessionId":"9b384884-525d-4554-a29a-9c6597585c27","sequence":42,"timestampUtc":"2026-12-09T08:00:00Z","type":"progress","phase":"install","current":650,"maximum":1000}
```

- Pipe criado antes do motor, nome imprevisível por sessão, ACL explícita, apenas local, sem comandos remotos. Validar identidade e PID do processo quando tecnicamente possível; não usar nome aleatório ou nonce como única autenticação. Para UAC com credenciais de outra conta, projetar ACL para a identidade efetiva do motor sem conceder acesso amplo. Se não for possível garantir isso, bloquear modo all-users até homologação.
- Canal unidirecional do motor para UI; payload máximo proposto de 16 KiB/evento, framing explícito, UTF-8, campos allowlisted, sequência crescente. Erros de protocolo isolados, sem crash da UI. Nunca executar texto recebido. Bridge sem acesso a segredos.
- Eventos: `phaseChanged`, `progress`, `warning`, `heartbeat` (se suportado), `engineCompleted` (apenas informativo). Progressão interna do Inno pode reiniciar ou variar máximo; representar fase, não fabricar porcentagem global. `maximum <= 0` → indeterminado; limitar percentual ao intervalo 0–100; eventos fora de ordem descartados; coalescer a 10 Hz na UI.
- Falha de IPC não encerra motor: exibir modo indeterminado e aviso, aguardar resultado real. Distinguir ausência de eventos de travamento; sem heartbeat garantido não usar silêncio como prova de falha. Não matar processo por timeout durante instalação. Monitorar árvore e processo raiz, confirmar semântica de conclusão em testes reais.
- O motor não deve depender da disponibilidade do receptor para terminar. Limitar tempo de conexão e envio, buffer limitado e descarte de eventos não terminais quando saturado; logs continuam.
- Separar progresso da cópia e verificação final. Exibir 100% da fase de cópia somente se recebido; sucesso global apenas após saída e verificação. Não usar timer fictício para subir a barra.

### 5.6 Resultado e códigos de saída

| Código | Classificação | Ação da UI |
|---:|---|---|
| 0 | Motor finalizado | verificar arquivos, versão e registro antes de declarar sucesso |
| 1 | Inicialização falhou | diagnóstico e nova tentativa segura |
| 2 | Cancelamento pré-instalação | resultado cancelado |
| 3 | Falha de preparação | diagnóstico |
| 4 | Falha fatal durante instalação | verificar estado residual e recuperação |
| 5 | Cancelamento/abort durante instalação | não presumir rollback integral |
| 6 | Término forçado pelo debugger | tratar como falha/interrupção |
| 7 | Pré-condição bloqueante | apresentar causa e corrigir antes de tentar |
| 8 | Pré-condição exige reinício | reiniciar antes de tentar; não é instalação bem-sucedida |
| 3010 | Sucesso do motor com reinício pendente (configurado) | verificar o possível, impedir lançamento e orientar reinício |
| outro | desconhecido | falha controlada, preservar código original |

UAC recusado pode aparecer como falha de lançamento (ex.: erro Win32 1223), não como código do motor. Mapear separadamente. Nunca inferir sucesso apenas de mensagem do bridge. Verificação pós-instalação deve checar executável esperado, versão do produto (metadados definidos no manifesto), registro de desinstalação, recursos das tarefas selecionadas e ausência dos recursos desmarcados pertencentes ao produto. Diferenciar recursos pendentes de reinício de corrupção. Nenhuma abertura automática quando falhar ou houver reinício pendente.

## 6. Segurança, distribuição e ciclo de vida

### 6.1 Pacote e assinatura

- Publicar bootstrapper e aplicação com arquiteturas explicitamente suportadas. Baseline proposta x64; ARM64 somente se todos os binários, plugins e dependências forem homologados. x86 não entra automaticamente no escopo.
- Para WPF moderno em .NET, usar SDK suportado e fixado em `global.json`; avaliar runtime da aplicação e do bootstrapper separadamente. Se a aplicação estiver em .NET Framework, não supor migração obrigatória.
- Publicar bootstrapper self-contained; single-file é requisito de distribuição a validar, não garantia automática de ausência de extração interna. Trimming desabilitado para WPF. Verificar comportamento de DLLs nativas, assets e extração no ambiente alvo.
- Ordem: publicar aplicação → assinar binários próprios → compilar e assinar motor e desinstalador → gerar manifesto de hashes → incorporar motor e manifesto como recursos → publicar bootstrapper → assinar bootstrapper → validar assinaturas e hashes → testar artefato final. Não modificar executáveis após assinatura. Timestamp confiável e SHA-256. Chaves de assinatura em cofre/HSM ou serviço autorizado, nunca no repositório.
- Validar motor extraído com SHA-256 comparado a manifesto incorporado no bootstrapper assinado e verificação Authenticode via política WinVerifyTrust, incluindo identidade esperada do editor. Não aceitar qualquer assinatura válida. Definir estratégia de rotação de certificado, revogação e comportamento offline. A assinatura não garante ausência de SmartScreen.
- Staging único por sessão em diretório privado, não executar a partir de Downloads, pasta compartilhada ou TEMP global previsível. Para elevação, impedir substituição entre verificação e execução: preferir handoff por helper assinado e staging protegido por ACL administrativa, com revalidação no contexto elevado antes de executar o motor. Não confiar em caminhos de arquivos ou parâmetros manipuláveis por usuários menos privilegiados. Se o desenho não for homologado, publicar somente modo por usuário.
- Bootstrapper inicia com manifesto `asInvoker`; elevar somente a operação necessária. Não elevar toda a interface. Não iniciar a aplicação principal como administrador por consequência da instalação.
- Não armazenar segredos, telemetria oculta ou tokens em argumentos/logs. Dados locais do usuário e diretórios de projeto não pertencem ao instalador.

Exemplo de publicação (ajustar projeto e TFM efetivos):

```powershell
dotnet publish installer/Maestrini.Setup/Maestrini.Setup.csproj `
  -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:PublishTrimmed=false `
  -p:IncludeNativeLibrariesForSelfExtract=true `
  -o artifacts/bootstrapper/win-x64
```

### 6.2 Detecção e manutenção

Detectar instalações pelo AppId existente e chaves de desinstalação nas views de registro adequadas (HKCU/HKLM, 32/64 bits). Não confiar isoladamente em pasta ou nome de executável. Versionamento por contrato definido, não comparação lexicográfica. Operações:

| Cenário | Comportamento |
|---|---|
| Instalação nova | configurar, revisar, instalar |
| Mesma versão | oferecer reinstalação apenas se validada como reparo; não prometer MSI repair |
| Versão anterior | atualizar preservando preferências e dados; validar migrações |
| Versão posterior | bloquear downgrade por padrão |
| Escopo diferente | bloquear migração automática; procedimento específico aprovado |
| Instalação parcial | recuperação guiada, não apagar dados para tentar novamente |
| Aplicativo aberto | solicitar salvar trabalho e fechar; validar locks novamente no motor |

Não forçar encerramento de IDE, editor ou outros processos com trabalho não salvo. Se o aplicativo não fecha, bloquear ou orientar reinício. Definir migração de configurações e compatibilidade de dados com a equipe responsável. O Inno não é um mecanismo de rollback transacional universal, especialmente após finalizar o desinstalador ou executar ações externas. Não prometer restauração da versão anterior. Para upgrade crítico, especificar backup seletivo de configurações, recuperação da versão anterior quando suportada, e testar falha em cada ponto de mutação.

### 6.3 Desinstalação

Primeira entrega: manter entrada em Aplicativos Instalados do Windows e uninstaller Inno corretamente registrado, com ícone e identidade visual disponíveis nativamente. Personalização WPF completa do fluxo de remoção é fase posterior, porque exige launcher instalado, contrato de execução e integração segura com a entrada de desinstalação. Não apontar `UninstallString` para o bootstrapper temporário original. Não substituir `QuietUninstallString` sem testar automação corporativa.

Se implementada fase posterior: wrapper WPF instalado em caminho estável e protegido, detectar desinstalador pertencente ao produto e validar assinatura antes da execução; usar parâmetros documentados do uninstaller (não assumir os mesmos códigos do setup). Tratar auto-remoção do wrapper em execução e arquivos bloqueados. Preservar projetos, preferências e documentos por padrão; exclusão opcional de dados somente com consentimento explícito, escopo preciso e revisão de segurança. Limpar recursos próprios sem remover associações de outros aplicativos. Testar desinstalação após atualização e depois de reinício.

## 7. Diagnóstico e observabilidade

Estrutura proposta de logs por sessão: `%LOCALAPPDATA%\Maestrini Dev\Setup\Logs\<sessionId>\` para execução por usuário. Para etapas elevadas, usar staging/log protegido e transferir apenas diagnóstico sanitizado ao usuário original. Arquivos:

- `bootstrapper.jsonl`: estados, duração, eventos de execução, erros e correlação.
- `engine.log`: saída de `/LOG`, diagnóstico nativo do Inno; pode conter caminhos pessoais, não publicar automaticamente.
- `result.json`: contrato final com código original, resultado semântico, fases, verificação, reinício e avisos.
- `preflight.json`: requisitos, espaço estimado, arquitetura e verificações sem dados desnecessários.

```json
{
  "schemaVersion": 1,
  "sessionId": "9b384884-525d-4554-a29a-9c6597585c27",
  "operation": "install",
  "outcome": "succeeded",
  "engineExitCode": 0,
  "restartRequired": false,
  "verification": {"status":"passed","checks":[{"id":"app-executable","status":"passed"}]},
  "durationMs": 18200,
  "warnings": []
}
```

Relatório ilustrativo, não resultado de execução. Gravar resultado de forma atômica; se falhar gravação, preservar resultado em memória e avisar. Rotação proposta 30 dias ou 100 MiB por usuário, sem apagar logs ativos. Exibir “Copiar diagnóstico” e “Abrir pasta de logs”; sanitizar tokens, nomes pessoais e caminhos antes de exportação compartilhável. Não enviar logs sem consentimento. Incluir códigos estáveis `SETUP-PREFLIGHT-*`, `SETUP-SECURITY-*`, `SETUP-ENGINE-*`, `SETUP-VERIFY-*` com mensagem acionável.

## 8. Planejamento de implementação por etapas

Cada etapa deve ser uma entrega revisável. Nenhuma fase avança com critérios obrigatórios pendentes. Registrar evidências no PR e em `artifacts/reports/`. Não substituir código existente antes de inventariá-lo.

### Etapa 0 — Auditoria e baseline

**Arquivos-alvo:** solução `.sln`, `.csproj`, `.iss`, scripts de publish, logo, documentação de dependências, `docs/adr/`.

**Execução:** inventariar AppId, escopo, caminhos, versões, IDs das tarefas, extensões, ProgIDs, verbos, autorun, pré-requisitos, `[Run]`, ações de limpeza e desinstalação. Capturar instalação/desinstalação do produto atual em VM, snapshot de arquivos e registro pertencentes ao produto. Identificar toolchain, licenças do Inno e dependências de terceiros. Definir matriz de Windows suportados (Windows 11 em builds suportadas como baseline proposta; Windows 10 somente conforme política de suporte aplicável).

**Testes:** smoke test do instalador atual; snapshot inicial e final; instalação com todas e nenhuma das tarefas; upgrade de versão suportada.

**Aceite:** inventário aprovado; AppId registrado; lista de recursos existentes e comportamento de atualização documentados; baseline reproduzível; nenhuma mudança de produção ainda.

### Etapa 1 — Spike técnico do motor silencioso e IPC

**Arquivos-alvo:** `Inno/spike.iss`, `Setup.ProgressBridge/`, `Setup.Infrastructure/IPC/`, `tests/Integration/`.

**Execução:** criar payload descartável em VM; executar silenciosamente com tarefas e destino controlados; capturar códigos 0, erro, cancelamento prévio e reinício simulado; provar progresso pelos callbacks; medir bitness, ABI e latência; simular perda do receptor e falha de UAC se all-users for pretendido. Documentar escolha pipe ou JSONL em ADR.

**Aceite:** dados chegam sem parsing de log; perda do canal não trava motor; seleção vazia não herda tarefas; não há mensagens próprias inesperadas no fluxo nominal; resultados não são falsos positivos; escopo elevado bloqueado se handoff não aprovado.

### Etapa 2 — Fundação da solução e contratos

**Arquivos-alvo:** projetos Setup, Core, Infrastructure; `schemas/`; `Directory.Build.props`; `global.json`; testes unitários.

**Execução:** criar projetos, referências permitidas, DI, interfaces, enums, contratos versionados, máquina de estados e validação de plano. Configurar nullable, analyzers e política de warnings novos. Usar fake engine para desenvolvimento sem modificar máquina.

**Aceite:** build Release limpo; Core testável sem WPF; transições inválidas rejeitadas; schema inválido bloqueado; nenhuma execução dupla; nenhuma referência circular.

### Etapa 3 — Design System e protótipo visual

**Arquivos-alvo:** `DesignSystem/Tokens`, `Themes`, `Controls`, `Assets`, `Animations`; `Setup/Views/SetupShell.xaml`.

**Execução:** importar logo oficial, definir tokens, criar componentes, estados e templates; preparar mock de todas as telas em tamanho padrão e compacto. Implementar animações e preferência de movimento reduzido, foco e alto contraste. Revisar visual antes de ligar motor.

**Aceite:** logo em todas as telas próprias; nenhum hex literal nas Views fora de assets/tokens; controles com AutomationId e nomes acessíveis; contraste validado; sem clipping em matriz de DPI; navegação completa por teclado; redução de movimento funcional.

### Etapa 4 — Wizard e ViewModels

**Arquivos-alvo:** `Views/`, `ViewModels/`, `Navigation/`, `Core/Planning/`.

**Execução:** implementar fluxo da seção 4, navegação de volta, seleção de tarefas, revisão, estados de erro, confirmação e fechamento. Integrar fake engine com cenários previsíveis; bloquear comandos duplicados com CanExecute.

**Aceite:** todas as telas exercitadas com fake; plano final coincide com revisão; voltar preserva dados; autostart opt-in em instalação nova (se aprovado); cancelamento anterior ao motor não modifica sistema; erros recuperáveis não apagam escolhas.

### Etapa 5 — Preflight, detecção e segurança

**Arquivos-alvo:** `Infrastructure/Detection`, `Security`, `Packages`; `Core/Validation`; testes de caminhos/assinaturas.

**Execução:** implementar detecção, política de versões, validação de destino e disco (payload + staging + overhead, por volume), verificação de assinatura e manifesto, mutex, staging privado, auditoria de reparse points. Formalizar threat model STRIDE e revisar privilégios.

**Aceite:** pacote alterado ou editor errado bloqueado antes da execução; caminho perigoso rejeitado; disco insuficiente bloqueado; instalação existente detectada; tentativas concorrentes rejeitadas; nenhuma elevação não homologada.

### Etapa 6 — Refatoração do Inno de produção

**Arquivos-alvo:** `Inno/setup.iss`, `includes/*.iss`, `assets/`.

**Execução:** separar identidade, arquivos, tarefas, registro, atalhos e callbacks; manter AppId e regras existentes; revisar seleção determinística, remoção de integrações desmarcadas, parâmetros de escopo, associação de arquivos e ações pós-instalação. Implementar bridge aprovado. Preservar compatibilidade com instalação direta silenciosa para suporte quando necessário.

**Aceite:** paridade funcional com baseline exceto mudanças aprovadas; 16 combinações das quatro tarefas testadas por escopo suportado; tarefas não selecionadas não criam recursos; upgrade não duplica entrada de desinstalação; nenhuma alteração em dados de terceiros.

### Etapa 7 — Integração end-to-end WPF + motor

**Arquivos-alvo:** `Infrastructure/Processes`, `IPC`, `Diagnostics`, `Core/StateMachine`, `InstallationViewModel`.

**Execução:** implementar launcher com argumentos tipados, acompanhar processo assíncrono, eventos, logs, verificação e códigos de saída. Interceptar fechamento sem matar motor. Lidar com perda de IPC, falha de launch, saída desconhecida e reinício.

**Aceite:** instalação real via WPF; percentual baseado em eventos; UI responsiva; 0 só resulta em sucesso após verificação; 3010 tratado como reinício pendente; nenhum processo órfão gerado pelo fluxo nominal; falhas preservam diagnóstico.

### Etapa 8 — Atualização, manutenção e recuperação

**Arquivos-alvo:** `Detection/`, `Planning/`, `Inno/includes/uninstall.iss`, `docs/runbooks/`.

**Execução:** testar upgrade da versão em produção, reinstalação, bloqueio de downgrade, tarefas desmarcadas, arquivos em uso, interrupção por encerramento externo e reinício. Manter uninstaller Inno; wrapper WPF de remoção somente como subprojeto homologado após estabilização.

**Aceite:** configurações e projetos preservados; registro único; desinstalação válida; rollback/recovery documentados conforme comportamento demonstrado; nenhum anúncio de reparo que não tenha sido implementado.

### Etapa 9 — Build, assinatura e CI/CD

**Arquivos-alvo:** `build/*.ps1`, pipeline CI, manifesto, `artifacts/reports/`.

**Execução:** fixar SDK e compilador Inno; compilar em runner Windows; testar, assinar, incorporar, publicar e verificar artefato final conforme seção 6. Gerar checksums, inventário de componentes/SBOM e avisos de licença; proteger segredos; disponibilizar release anterior assinada conforme política.

**Aceite:** um comando de build produz artefato versionado; assinatura de todos os componentes exigidos válida; manifesto corresponde aos bytes finais do motor; nenhuma chave no log; build interrompido em falha de teste ou assinatura; execução offline em VM limpa sem runtime instalado.

### Etapa 10 — Homologação e liberação

**Arquivos-alvo:** `tests/UI`, `tests/Integration`, `docs/runbooks/release.md`, relatório final.

**Execução:** executar matriz completa, testar acessibilidade e desempenho, realizar revisão de segurança, validar instalação com usuário real, testar desinstalação e retenção de dados; publicar em canal piloto antes do geral. Registrar desvios e plano de mitigação.

**Aceite:** todos os gates da seção 10 aprovados; nenhum defeito crítico/alto aberto; evidências assinadas/revisadas; pacote final idêntico ao testado; procedimento de suporte e recuperação disponível.

## 9. Estratégia de testes automatizados

Usar framework existente se houver; caso contrário xUnit para Core/Infrastructure e FlaUI/UIA3 ou equivalente para UI Automation em desktop Windows interativo. Testes de motor e registro somente em VM descartável ou runner dedicado com isolamento. Não executar suites destrutivas na máquina de desenvolvimento. Testes visuais complementam, não substituem, asserts semânticos.

| ID | Tipo | Cenário | Resultado esperado |
|---|---|---|---|
| UT-01 | unitário | transições válidas/inválidas | estados inválidos rejeitados |
| UT-02 | unitário | tarefas vazias, todas, duplicadas, desconhecidas | seleção exata; inválidas bloqueadas |
| UT-03 | unitário | caminhos UNC, raiz, sistema, espaços e Unicode | política aplicada sem corrupção de argumentos |
| UT-04 | unitário | versões 1.9 vs 1.10, prerelease conforme contrato | comparação semântica correta |
| UT-05 | unitário | códigos 0–8, 3010, desconhecido, UAC recusado | mapeamento explícito |
| UT-06 | unitário | progress negativo, máximo zero, sequência repetida | estado seguro, sem NaN ou progresso falso |
| UT-07 | unitário | cancelamento, concorrência, reentrada | execução única |
| UT-08 | unitário | sucesso do motor + verificação falha | resultado não bem-sucedido |
| IT-01 | integração | pacote válido/adulterado/editor divergente | somente pacote permitido executa |
| IT-02 | integração | IPC fragmentado, desconexão, mensagem grande | recuperação sem bloqueio |
| IT-03 | integração | motor real, 16 combinações das tarefas | recursos esperados por combinação |
| IT-04 | integração | upgrade mantendo e desmarcando opções | estado final correto sem duplicação |
| IT-05 | integração | arquivo em uso, disco insuficiente | bloqueio seguro ou diagnóstico |
| IT-06 | integração | caminho Unicode e espaços | instalação e desinstalação corretas |
| IT-07 | integração | duas sessões simultâneas | apenas uma mutação ativa |
| IT-08 | integração | interrupção externa durante cópia | recuperação documentada, sem falso sucesso |
| IT-09 | integração | reinício necessário | não inicia app; pós-reboot validado |
| IT-10 | integração | desinstalar após upgrade | remove recursos próprios, preserva dados |
| IT-11 | integração | UAC negado e credenciais alternativas, se suportado | estado correto e dados no perfil certo |
| IT-12 | integração | log indisponível ou cheio | falha de diagnóstico controlada |
| UI-01 | UIA | todas as telas, fluxo voltar/avançar | logo, foco, comandos e textos corretos |
| UI-02 | UIA | teclado, Narrador, alto contraste | ações acessíveis, sem dependência de mouse |
| UI-03 | UIA | movimento reduzido e navegação rápida | sem animações bloqueantes ou vazamentos |
| UI-04 | UIA | clique duplo em Instalar, fechar durante execução | sem dupla execução ou morte do motor |
| UI-05 | UIA | resultado de falha e reinício | texto e ações apropriados |
| VIS-01 | visual | escalas 100/125/150/200%, tamanhos compactos | sem clipping/overlap; logo proporcional |
| PKG-01 | pacote | Windows limpo offline sem .NET instalado | bootstrapper inicializa |
| PKG-02 | pacote | assinatura/hashes/manifesto | integridade confirmada |
| PKG-03 | pacote | todos os binários exigidos e licenças | sem dependência ausente |
| SEC-01 | segurança | manipulação de staging e reparse points | nenhuma execução não autorizada |
| SEC-02 | segurança | cliente IPC não autorizado | rejeição sem afetar motor legítimo |

Cobertura proposta: ≥85% de linhas em Setup.Core e ≥90% de branches em validação e transições críticas; cobertura não substitui cenários obrigatórios. Medir baseline antes de tornar thresholds bloqueantes. Testes não determinísticos devem ser corrigidos, não ignorados silenciosamente.

### 9.1 Matriz Windows

| Dimensão | Valores mínimos propostos |
|---|---|
| Sistema | Windows 11 suportado, builds mínima/máxima homologadas; Windows 10 se aprovado |
| Arquitetura | x64; ARM64 somente se distribuído |
| Conta | padrão, administrador sem elevação, credenciais alternativas se all-users |
| Rede | offline, online, proxy corporativo (sem upload obrigatório) |
| DPI | 100%, 125%, 150%, 200%; monitor secundário com escala diferente |
| Resolução | 800×600 como stress, 1366×768, 1920×1080, 4K |
| Tema | padrão, alto contraste, animações desativadas |
| Estado | limpo, versão anterior, versão igual, versão superior, instalação parcial |
| Disco | normal, espaço insuficiente, destino não autorizado |

Executar todas as combinações de tarefas por escopo e arquitetura distribuídos em ambiente de referência. Aplicar pairwise nas demais dimensões, acrescido dos casos críticos explícitos. Restaurar snapshot entre cenários destrutivos. Teste de UI precisa de sessão interativa; não assumir funcionamento em serviço CI headless.

### 9.2 Relatórios de CI

Gerar `unit.trx`, `integration.trx`, `coverage.cobertura.xml`, `ui-report.json`, `visual-diffs/`, `security-report.json`, `package-report.json`, `install-matrix.json` e `summary.md`. Nomear por commit, versão, RID e run ID. Registrar casos executados, passed/failed/skipped, duração, motivo de skip, versão do Windows/SDK/Inno, hash do pacote e evidências. Nenhum teste obrigatório pode ser marcado como aprovado quando não executado.

Exemplo de comandos (adaptar à solução real):

```powershell
dotnet restore --locked-mode
dotnet build -c Release --no-restore
dotnet test -c Release --no-build --logger 'trx;LogFileName=unit.trx' --collect 'XPlat Code Coverage'
# Suites de integracao e UI executadas em runners Windows isolados, com filtros definidos no projeto.
```

`--locked-mode` exige lockfiles versionados previamente. Configurar arquivos de resultados exclusivos por projeto para não sobrescrever relatórios. Validar códigos de saída de cada comando no script PowerShell; falha encerra pipeline.

## 10. Gates de qualidade e requisitos não funcionais

| Gate | Meta / critério de aceite |
|---|---|
| G01 Funcional | todas as tarefas e operações homologadas passam; sem regressão não aprovada |
| G02 Integridade | hashes e assinaturas válidos; AppId preservado |
| G03 Segurança | nenhuma vulnerabilidade crítica/alta sem tratamento; threat model revisado |
| G04 Dados | nenhum projeto ou preferência apagado sem consentimento |
| G05 Acessibilidade | teclado completo, foco visível, nomes UIA, alto contraste e movimento reduzido |
| G06 Visual | logo em cada tela WPF; tokens consistentes; sem clipping nos ambientes homologados |
| G07 Confiabilidade | código de saída e verificações consistentes; nenhum sucesso simulado |
| G08 Testes | 100% dos casos obrigatórios executados e aprovados; cobertura crítica atendida |
| G09 Distribuição | pacote offline inicializa em VM limpa; uninstaller funcional |
| G10 Diagnóstico | erros rastreáveis por sessionId; relatórios disponíveis localmente |

Metas iniciais de desempenho a validar em VM de referência proposta (4 vCPU, 8 GB RAM, SSD): primeira tela interativa em até 5 s p95 em execução fria, navegação de tela até 250 ms p95 excluindo I/O, UI sem bloqueio perceptível durante cópia, atualização de progresso em até 500 ms p95 quando canal saudável, CPU ociosa do bootstrapper abaixo de 3% da capacidade total da VM após estabilização. Medir com pelo menos 20 execuções para p95 inicial; registrar hardware, antivírus, tamanho do pacote e metodologia. Não confundir tempo de instalação com tempo de resposta da UI. Limite de tamanho do EXE será definido após baseline do payload e runtime; evitar duplicação de dependências.

## 11. Regras de implementação e revisão

- Um PR por etapa ou fatia vertical revisável; mudanças de escopo e identidade exigem ADR.
- Não criar um segundo motor de cópia/registro em C#; exceções aprovadas apenas para staging, verificação e infraestrutura do bootstrapper.
- Não incluir ferramentas de desenvolvimento, chaves, backups, arquivos de teste ou logs no payload de produção.
- Não usar caminhos absolutos específicos da máquina no código, salvo testes isolados.
- Não usar cache persistente de detecção de versão, espaço ou locks entre sessões; revalidar imediatamente antes da execução.
- Não usar `Thread.Sleep` para simular progresso ou sincronizar operações; aguardar eventos/estado real.
- Não exibir stack trace bruto na tela; preservar detalhes sanitizados para suporte.
- Não alterar tarefa de associação, autorun, escopo ou política de retenção sem documentação de migração.
- Exigir revisão de engenharia e segurança para bridge nativo, elevação, assinatura e comandos de desinstalação.
- Manter compatibilidade de schema dentro da versão major, rejeitar versões incompatíveis com diagnóstico claro.

## 12. Riscos e decisões pendentes

| Risco | Mitigação / decisão necessária |
|---|---|
| AppId/escopo desconhecido | inventário obrigatório antes da refatoração |
| Logo oficial não fornecido | importar asset real; placeholder apenas em desenvolvimento |
| Runtime e dependências desconhecidos | definir SDK, RID e matriz após auditoria |
| Comunicação cross-elevation | spike e revisão de ACL/identidade; bloquear se não aprovado |
| Rollback parcial do Inno | recovery explícito e testes de interrupção |
| Atualização sobrescreve preferências | inventariar dados e testar migrações |
| Associação padrão do Windows | usar registro de capacidades; não forçar UserChoice |
| SmartScreen e confiança | assinatura, timestamp, política de distribuição; sem promessa de ausência de aviso |
| Aumento de tamanho por self-contained | medir, otimizar assets e avaliar trade-offs |
| DLL bridge incompatível | validar bitness/ABI; fallback JSONL seguro |
| Licenciamento | confirmar licença comercial Inno e avisos de bibliotecas/fontes antes da distribuição |

## 13. Definition of Done

- [ ] Inventário do instalador atual e ADRs aprovados.
- [ ] Shell WPF com logo oficial, tema moderno e animações acessíveis.
- [ ] Quatro tarefas existentes preservadas com defaults aprovados.
- [ ] Motor silencioso com seleção explícita, progresso real e logs correlacionados.
- [ ] Preflight, staging, assinatura e política de privilégios homologados.
- [ ] Instalação nova, atualização, cancelamento seguro, reinício e desinstalação validados.
- [ ] Testes automatizados e matriz de ambientes executados com evidências.
- [ ] EXE final assinado, manifesto e checksums publicados.
- [ ] Runbook de suporte, recuperação e release revisados.
- [ ] Nenhum gate obrigatório pendente.

## 14. Referências oficiais

Documentação a consultar na implementação; fixar versões efetivas na etapa 0. Referências Inno sobre argumentos, códigos e privilégios verificadas durante a elaboração.

- Inno Setup — [downloads e licenciamento](https://jrsoftware.org/inno-setup/downloads).
- Inno Setup — [parâmetros de linha de comando](https://jrsoftware.org/inno-setup/documentation/topic_setupcmdline.htm).
- Inno Setup — [códigos de saída](https://jrsoftware.org/inno-setup/documentation/topic_setupexitcodes.htm).
- Inno Setup — [event functions](https://jrsoftware.org/inno-setup/documentation/topic_scriptevents.htm).
- Inno Setup — [ordem de instalação](https://jrsoftware.org/inno-setup/documentation/topic_installorder.htm).
- Inno Setup — [modo administrativo e não administrativo](https://jrsoftware.org/inno-setup/documentation/topic_admininstallmode.htm).
- Inno Setup — [parâmetros do desinstalador](https://jrsoftware.org/inno-setup/documentation/topic_uninstcmdline.htm).
- Microsoft — [opções de publicação single-file](https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview).
- Microsoft — [visão geral de animações WPF](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/graphics-multimedia/animation-overview).
- Microsoft — [acessibilidade em WPF](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/advanced/accessibility).
- Microsoft — [SignTool](https://learn.microsoft.com/en-us/windows/win32/seccrypto/signtool).
- W3C — [WCAG 2.2](https://www.w3.org/TR/WCAG22/), referência de contraste e interação, não certificação automática de aplicativo desktop.

**Estado final deste documento:** planejamento elaborado; nenhum código do produto foi alterado, compilado ou testado. As metas, exemplos e contratos são especificações propostas e devem ser homologados nas etapas descritas.
