# Planejamento de Integração com o Windows — Maestrini Dev

> **Status:** Planejamento aprovado (somente especificação; nenhuma alteração de código foi aplicada ainda).  
> **Escopo:** Integração nativa do **Maestrini Dev** (`Maestrini Dev.exe`) com o Windows 10/11 para abertura de arquivos de texto/código/notas, visualização e edição de imagens, captura de tela (Print Screen) com prévia flutuante, modo residente na bandeja e empacotamento via Inno Setup.

---

## 1. Visão Geral e Objetivos

O objetivo é fazer com que o Windows reconheça o **Maestrini Dev** como um aplicativo integrado do sistema operacional nos três fluxos principais:

1. **Editor de Texto, Código e Notas (`ConsoleWindow` / `TaskNoteWindow`):**
   - Aparecer no menu **"Abrir com"** e em **Configurações → Aplicativos → Aplicativos Padrão** para `.txt`, `.md`, `.rtf`, `.json`, `.cs`, `.js`, `.jsx`, `.ts`, `.tsx`, `.css` (e extensões auxiliares opcionais como `.log`, `.xml`, `.yaml`, `.yml`).
   - Ser o aplicativo padrão imediato da extensão proprietária `.manote` (Notas de Tarefa).
2. **Editor de Imagem (`Page1Window`):**
   - Aparecer em **"Abrir com"**, **Aplicativos Padrão** e menu de contexto para imagens (`.png`, `.jpg`, `.jpeg`, `.bmp`, `.gif`, `.tif`, `.tiff`, `.webp`).
   - Ser o aplicativo padrão imediato da extensão proprietária `.maimage` (Projeto Editável Maestrini).
3. **Captura de Tela / Print Screen e Prévia:**
   - Permitir captura própria (via atalho global `PrintScreen`, `Alt+PrintScreen`, atalho de região e gesto de mouse já existente) abrindo uma **prévia flutuante** no canto da tela ou enviando diretamente para a `Page1Window`.
   - Opcionalmente reagir a capturas feitas pelo próprio Windows (`Win + Shift + S` via área de transferência e `Win + PrintScreen` na pasta *Capturas de tela*).

### Princípios e Restrições do Windows 10/11

- **Respeito ao `UserChoice`:** No Windows 10/11, a escolha padrão do usuário por extensão é protegida por um hash interno do sistema (`UserChoice`). Um aplicativo nunca deve tentar sobrescrever `UserChoice` diretamente. O caminho oficial e suportado é registrar `ProgIDs`, `OpenWithProgids`, `Applications` e `Capabilities`/`RegisteredApplications`, deixando o usuário selecionar o **Maestrini Dev** pelo **"Abrir com → Escolher outro aplicativo"** ou por **Configurações → Aplicativos Padrão** (que o próprio app pode abrir via `ms-settings:defaultapps`).
- **Extensões proprietárias:** `.manote` e `.maimage` pertencem exclusivamente ao ecossistema Maestrini Dev e podem ser vinculadas diretamente já na instalação e no registro por usuário.
- **Compatibilidade sem elevação (`HKCU`) e com instalador (`HKLM`):** Toda integração de registro deve funcionar em `HKCU\Software\Classes` (acionável dentro do próprio aplicativo sem UAC) e ser espelhada no `installer.iss` para instalação limpa e desinstalação reversível.

---

## 2. Diagnóstico do Estado Atual do Projeto

Levantamento dos arquivos atuais que participam dessa integração:

| Componente | Arquivo Atual | Situação Atual | Lacuna para Integração Windows |
| :--- | :--- | :--- | :--- |
| Inicialização XAML | [`App.xaml`](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/App.xaml) | Usa `StartupUri="Windows/PetWindow.xaml"` fixo. | Impede decidir dinamicamente qual janela abrir quando acionado por linha de comando. |
| Ciclo de vida | [`App.xaml.cs`](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/App.xaml.cs) | `OnStartup` recupera proxy/certificado, inicia `ClipboardCacheService` e `MousePrintGestureService`, mas ignora `e.Args`. | Sem controle de instância única (`Mutex` + IPC) e sem roteamento de argumentos CLI. |
| Editor de Texto / Notas | [`Windows/ConsoleWindow.xaml.cs`](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Windows/ConsoleWindow.xaml.cs) | Suporta `.txt`, `.md`, `.rtf`, `.manote`, `.cs`, `.js`, `.jsx`, `.json`, `.ts`, `.tsx`, `.css` via `NoteFileStore.Read`, `SetDocument`, `NoteLanguages.FromPath` e `OpenTaskNoteFile`. | `OpenDocument()` hoje lê apenas via `OpenFileDialog`; falta um método público `OpenFileFromPath(string path)` para abertura direta por argumento/IPC. |
| Editor de Imagem | [`Windows/Page1Window.xaml.cs`](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Windows/Page1Window.xaml.cs) | Já possui `ImportFile(string path)`, `AddImage(BitmapSource, string)`, `LoadProject(string path, bool draft)` e `TriggerCapture()` / `Capture()` usando `DesktopImageCapture` + `CaptureRegionWindow`. | Métodos de abertura são privados; falta expor pontos de entrada públicos para imagem, `.maimage` e bitmap capturado. |
| Captura de Tela | `Windows/Editor/DesktopImageCapture.cs` e `CaptureRegionWindow.cs` | Captura desktop e seleção de região já implementadas no projeto. | Acionadas apenas por dentro da `Page1Window`, sem atalho global nem prévia flutuante. |
| Monitor de Clipboard | [`Services/ClipboardCacheService.cs`](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Services/ClipboardCacheService.cs) | Já monitora `WM_CLIPBOARDUPDATE` via `HwndSource`. | Não emite evento específico de nova imagem capturada por print (nem inspeciona origem/deduplicação para prévia). |
| Gesto de Mouse | [`Services/MousePrintGestureService.cs`](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Services/MousePrintGestureService.cs) | Detecta gesto nos 4 cantos via `WH_MOUSE_LL`, mas `TakeScreenshot()` apenas envia `Win + PrintScreen` via `SendInput`. | Deverá acionar o pipeline interno de captura/prévia quando configurado pelo usuário. |
| Instalador | [`installer.iss`](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/installer.iss) | Empacota `publish\*` em `{autopf}\Maestrini Dev` (`MaestriniDevSetup`). | Falta `ChangesAssociations=yes`, `[Tasks]` de integração e seção `[Registry]` completa. |

---

## 3. Arquitetura Alvo

```mermaid
flowchart TD
    WinOpen["Windows Explorer / Abrir com / Menu de Contexto"] -->|"Maestrini Dev.exe --open-text / --open-image / path"| Entry["App.OnStartup + SingleInstanceService"]
    WinBoot["Autostart HKCU Run"] -->|"Maestrini Dev.exe --background"| Entry
    Hotkey["Atalho Global PrtScr / Alt+PrtScr / Regiao"] --> CaptureSvc["ScreenshotCoordinatorService"]
    MouseGesture["MousePrintGestureService"] --> CaptureSvc
    WinClip["Win+Shift+S -> ClipboardCacheService"] --> CaptureSvc
    WinFolder["Win+PrtScr -> ScreenshotsFolderWatcher"] --> CaptureSvc

    Entry -->|"Ja existe instancia: envia args via NamedPipe"| PipeServer["Instancia Principal: NamedPipeServer"]
    Entry -->|"Instancia primaria"| Router["AppActivationRouter"]
    PipeServer --> Router

    Router -->|"Texto / Codigo / RTF"| ConsoleWin["ConsoleWindow.OpenFileFromPath"]
    Router -->|"Nota .manote"| TaskNoteWin["TaskNoteWindow.OpenFromFile"]
    Router -->|"Imagem / .maimage"| Page1Win["Page1Window.OpenImageFromPath / OpenProjectFromPath"]
    Router -->|"Sem args"| PetWin["PetWindow"]
    Router -->|"--background"| TraySvc["SystemTrayService"]

    CaptureSvc -->|"Usa DesktopImageCapture / CaptureRegionWindow"| PreviewOrEdit{"Preferencia do Usuario"}
    PreviewOrEdit -->|"Previa flutuante"| PreviewWin["ScreenshotPreviewWindow"]
    PreviewWin -->|"Botao Editar"| Page1Win
    PreviewOrEdit -->|"Abrir direto"| Page1Win
```

---

## 4. Fase 1 — Infraestrutura de Entrada, Instância Única e Roteamento CLI

### 4.1 Contrato de Linha de Comando (`AppActivationCommand`)

Suportar flags explícitas (usadas pelos registros do Windows e atalhos) e caminho posicional (fallback quando o usuário arrasta um arquivo para o `.exe` ou usa "Abrir com" genérico):

| Argumentos | Ação Esperada | Destino |
| :--- | :--- | :--- |
| *(sem argumentos)* | Inicialização padrão interativa | `PetWindow` (ou ativa instância existente se já aberta) |
| `--background` | Sobe residente na bandeja sem abrir janelas visíveis | `SystemTrayService` + serviços de background |
| `--open-text "<caminho>"` | Abre arquivo de texto/código/RTF no editor de notas | `ConsoleWindow.OpenFileFromPath` |
| `--open-tasknote "<caminho>"` | Abre arquivo `.manote` | `TaskNoteWindow.OpenFromFile` |
| `--open-image "<caminho>"` | Abre imagem como nova sessão ou camada | `Page1Window.OpenImageFromPath` |
| `--open-image-project "<caminho>"` | Abre projeto editável `.maimage` | `Page1Window.OpenProjectFromPath` |
| `--capture-region` | Dispara captura de região imediatamente | `ScreenshotCoordinatorService` |
| `--capture-fullscreen` | Dispara captura de tela inteira imediatamente | `ScreenshotCoordinatorService` |
| `"<caminho>"` *(posicional)* | Classifica automaticamente pela extensão (`NoteLanguages` vs imagem vs `.manote` vs `.maimage`) | Roteamento automático |

> **Regras de parsing:**
> - Sempre normalizar caminhos relativos usando `Path.GetFullPath(arg, workingDirectory)`.
> - Suportar múltiplos caminhos numa única chamada (ex.: usuário seleciona 3 imagens no Explorer e pressiona Enter).
> - Ignorar argumentos inválidos ou arquivos inexistentes exibindo notificação amigável sem derrubar a instância residente.

### 4.2 Serviço de Instância Única (`Services/SingleInstanceService.cs`)

Sem instância única, cada duplo clique no Explorer abriria um novo processo, duplicando o `ClipboardCacheService` e o hook global de mouse (`MousePrintGestureService`).

- **Mecanismo de bloqueio:** `Mutex` com nome `Local\MaestriniDev.SingleInstance` (escopo de sessão do usuário atual).
- **Canal IPC:** `NamedPipeServerStream` / `NamedPipeClientStream` com nome derivado do usuário/sessão (ex.: `MaestriniDev.ActivationPipe.<SID>` ou `PipeOptions.CurrentUserOnly`).
- **Payload JSON:**
  ```json
  {
    "Args": ["--open-text", "C:\\caminho\\arquivo.txt"],
    "WorkingDirectory": "C:\\caminho",
    "TimestampUtc": "2026-12-09T03:00:00Z"
  }
  ```
- **Fluxo da instância secundária:**
  1. Tenta criar o `Mutex`; se `createdNew == false`, conecta no `NamedPipeClientStream` com timeout curto (ex.: `1500 ms`).
  2. Envia o payload JSON delimitado por linha e aguarda confirmação curta (`ACK`) antes de encerrar (`Environment.Exit(0)`).
  3. **Race condition de subida simultânea:** se o cliente não encontrar o pipe imediatamente (instância principal ainda subindo), fazer 3–4 tentativas com intervalo curto (`100 ms`–`200 ms`) antes de desistir.
- **Fluxo da instância primária:**
  1. Mantém `Mutex` vivo durante todo o ciclo de vida do `App`.
  2. Inicia o loop assíncrono do `NamedPipeServerStream` em background (`CancellationToken` ligado ao `OnExit`).
  3. Ao receber payload, valida tamanho máximo (ex.: 64 KB) e despacha para o `Dispatcher` da UI acionar o `AppActivationRouter`.

### 4.3 Ajustes Planejados em `App.xaml` e `App.xaml.cs`

1. **`App.xaml`:** Remover `StartupUri="Windows/PetWindow.xaml"` para que `OnStartup` controle a criação da janela inicial.
2. **`ShutdownMode`:**
   - Usar `OnExplicitShutdown` quando o ícone de bandeja (modo residente) estiver habilitado — fechar a última janela do editor não mata os serviços de print/clipboard.
   - Usar `OnLastWindowClose` se o modo residente estiver desativado (garantindo que fechar uma `ConsoleWindow` ou `Page1Window` aberta pelo Explorer encerre o processo normalmente quando não houver `PetWindow` nem bandeja ativa).
3. **`App.xaml.cs`:**
   - Executar `SingleInstanceService` logo no início de `OnStartup`, antes de iniciar hooks globais ou `ClipboardCacheService` (evita trabalho duplicado em instâncias secundárias).
   - Manter a ordem atual de recuperação de `SystemProxyLease.RecoverOrphaned()` e `TemporaryRootTrust.RecoverOrphaned()`, seguida de `ClipboardCacheService`, `MousePrintGestureService` e dos novos serviços de captura/bandeja.
   - Chamar `AppActivationRouter.Handle(e.Args, Environment.CurrentDirectory)` para abrir a(s) janela(s) correspondente(s).

### 4.4 Pontos de Entrada nas Janelas Existentes

- **`ConsoleWindow` (`Windows/ConsoleWindow.xaml.cs`):**
  - Extrair o núcleo de `OpenDocument()` para um método público `public bool OpenFileFromPath(string path)`:
    - Se extensão == `.manote` → delegar para `OpenTaskNoteFile(path)`.
    - Se extensão == `.rtf` → carregar `FlowDocument` via `TextRange.Load(..., DataFormats.Rtf)` + `RichClipboardPaste.EnsureReadableContrast`, atualizar `_filePath`, `_fileVersion`, `_isRichTextMode = true`.
    - Caso contrário → ler via `NoteFileStore.Read(path)`, detectar encoding/BOM e chamar `SetDocument(text, path, encoding, snapshot.Version)` (que já seleciona a linguagem via `NoteLanguages.FromPath`).
  - **Política de reutilização:** ao abrir arquivo externo enquanto já existe uma `ConsoleWindow` vazia sem modificações (`!_modified && string.IsNullOrEmpty(_filePath) && _draftId == null`), reutilizar essa janela; caso contrário, abrir uma nova `ConsoleWindow` (ou focar se o mesmo `_filePath` já estiver aberto em `AvailableEditors`).
- **`Page1Window` (`Windows/Page1Window.xaml.cs`):**
  - Expor `public void OpenImageFromPath(string path)` chamando `ImportFile(path)` dentro de `Guard(...)`.
  - Expor `public void OpenProjectFromPath(string path)` chamando `LoadProject(path, draft: false)` dentro de `Guard(...)`.
  - Expor `public void OpenCapturedBitmap(BitmapSource image, string label)` chamando `AddImage(image, label)`.
  - **Política de reutilização:** decidir entre abrir nova instância de `Page1Window` quando a atual já tiver documento/alterações, ou focar a janela existente se o mesmo `.maimage` já estiver aberto.
- **Helper de ativação de janela (`WindowActivationHelper`):**
  - Se `window.WindowState == WindowState.Minimized` → restaurar para `Normal`.
  - Chamar `Show()`, `Activate()`, e aplicar breve pulso de `Topmost` (ligar/desligar se `Topmost` original for `false`) para contornar bloqueios de foco em segundo plano do Windows quando acionado pelo pipe.

---

## 5. Fase 2 — Associações de Arquivo e Registro no Windows

### 5.1 Catálogo de ProgIDs e Extensões

| ProgID | Descrição no Explorer | Extensões | Comando Associado | Padrão na Instalação? |
| :--- | :--- | :--- | :--- | :--- |
| `MaestriniDev.TextFile` | Documento de Texto / Código (Maestrini Dev) | `.txt`, `.md`, `.rtf`, `.json`, `.cs`, `.js`, `.jsx`, `.ts`, `.tsx`, `.css` *(+ opcionais: `.log`, `.xml`, `.yaml`, `.yml`)* | `"<exe>" --open-text "%1"` | Não (entra em "Abrir com" e "Aplicativos Padrão") |
| `MaestriniDev.TaskNote` | Nota de Tarefa Maestrini | `.manote` | `"<exe>" --open-tasknote "%1"` | **Sim** (extensão proprietária) |
| `MaestriniDev.ImageFile` | Imagem (Maestrini Dev) | `.png`, `.jpg`, `.jpeg`, `.bmp`, `.gif`, `.tif`, `.tiff`, `.webp` | `"<exe>" --open-image "%1"` | Não (entra em "Abrir com" e "Aplicativos Padrão") |
| `MaestriniDev.ImageProject` | Projeto de Imagem Maestrini | `.maimage` | `"<exe>" --open-image-project "%1"` | **Sim** (extensão proprietária) |

> **Nota sobre ícones:** Inicialmente todos os ProgIDs podem apontar para `"<exe>",0` (`assets\icon2.ico`). Opcionalmente, numa etapa visual posterior, adicionar ícones distintos em recurso Win32 para diferenciar `.manote` e `.maimage`.

### 5.2 Estrutura de Chaves do Registro do Windows

Em instalação por usuário (`HKCU`), a raiz é `HKEY_CURRENT_USER\Software`; no instalador por máquina (`HKLM`), a raiz é `HKEY_LOCAL_MACHINE\SOFTWARE`.

1. **Registro de ProgIDs (`Software\Classes\<ProgID>`):**
   - `Software\Classes\MaestriniDev.TextFile` → `(Default) = "Documento de Texto (Maestrini Dev)"`
     - `DefaultIcon` → `"<exe>",0`
     - `shell\open\command` → `"<exe>" --open-text "%1"`
   - `Software\Classes\MaestriniDev.ImageFile` → `(Default) = "Imagem (Maestrini Dev)"`
     - `DefaultIcon` → `"<exe>",0`
     - `shell\open\command` → `"<exe>" --open-image "%1"`
   - `Software\Classes\MaestriniDev.TaskNote` e `MaestriniDev.ImageProject` seguindo o mesmo padrão, além da chave da extensão apontando diretamente para o ProgID:
     - `Software\Classes\.manote` → `(Default) = "MaestriniDev.TaskNote"`
     - `Software\Classes\.maimage` → `(Default) = "MaestriniDev.ImageProject"`

2. **Entrada no Menu "Abrir com" (`OpenWithProgids`):**
   - Para cada extensão de texto: `Software\Classes\.<ext>\OpenWithProgids` → valor `REG_SZ` vazio com nome `MaestriniDev.TextFile`.
   - Para cada extensão de imagem: `Software\Classes\.<ext>\OpenWithProgids` → valor `REG_SZ` vazio com nome `MaestriniDev.ImageFile`.

3. **Entrada em `Applications` (fallback clássico do Explorer):**
   - `Software\Classes\Applications\Maestrini Dev.exe`
     - `FriendlyAppName = "Maestrini Dev"`
     - `SupportedTypes` → valores vazios para `.txt`, `.md`, `.rtf`, `.json`, `.cs`, `.js`, `.jsx`, `.ts`, `.tsx`, `.css`, `.manote`, `.png`, `.jpg`, `.jpeg`, `.bmp`, `.gif`, `.tif`, `.tiff`, `.webp`, `.maimage`
     - `shell\open\command` → `"<exe>" "%1"`

4. **Registro Oficial em "Aplicativos Padrão" (`RegisteredApplications` + `Capabilities`):**
   - `Software\MaestriniDev\Capabilities`
     - `ApplicationName = "Maestrini Dev"`
     - `ApplicationDescription = "Editor de notas, código, imagens e captura de tela."`
     - `FileAssociations`:
       - `.txt = "MaestriniDev.TextFile"`
       - `.md = "MaestriniDev.TextFile"`
       - ... *(todas as extensões de texto)*
       - `.manote = "MaestriniDev.TaskNote"`
       - `.png = "MaestriniDev.ImageFile"`
       - ... *(todas as extensões de imagem)*
       - `.maimage = "MaestriniDev.ImageProject"`
   - `Software\RegisteredApplications`
     - `"Maestrini Dev" = "Software\\MaestriniDev\\Capabilities"`

5. **Menu de Contexto Clássico (Botão Direito no Explorer):**
   - `Software\Classes\SystemFileAssociations\text\shell\MaestriniDevEdit`
     - `(Default) = "Editar no Maestrini Dev"`
     - `Icon = "<exe>",0`
     - `command` → `"<exe>" --open-text "%1"`
   - `Software\Classes\SystemFileAssociations\image\shell\MaestriniDevEdit`
     - `(Default) = "Editar imagem no Maestrini Dev"`
     - `Icon = "<exe>",0`
     - `command` → `"<exe>" --open-image "%1"`
   - *Observação Windows 11:* Menus baseados em Registro clássico aparecem em *"Mostrar mais opções"* (ou `Shift + Clique Direito`). Para figurar no menu de primeiro nível moderno do Windows 11, será necessário empacotamento com identidade (**Sparse MSIX**) + COM `IExplorerCommand` (tratado como evolução opcional na Fase 5).

### 5.3 Serviço `WindowsIntegrationRegistryService` (Dentro do App)

Para que tudo funcione mesmo durante o desenvolvimento (sem rodar o instalador), criar `Services/WindowsIntegrationRegistryService.cs`:

- **Métodos planejados:**
  - `RegisterAllInCurrentUser(WindowsIntegrationOptions options)` — grava em `HKCU\Software\Classes`, `HKCU\Software\MaestriniDev\Capabilities` e `HKCU\Software\RegisteredApplications` apontando para `Environment.ProcessPath`.
  - `UnregisterAllFromCurrentUser()` — remove apenas as chaves/valores criados pelo Maestrini Dev, sem apagar extensões do sistema.
  - `GetRegistrationStatus()` — verifica se os ProgIDs, `Capabilities` e `Default` atuais (`.txt`, `.png`, `.manote`, `.maimage`) apontam para o app e se o caminho do executável está atualizado.
  - `NotifyShellAssociationsChanged()` — chama P/Invoke `SHChangeNotify(0x08000000 /* SHCNE_ASSOCCHANGED */, 0x0000 /* SHCNF_IDLIST */, IntPtr.Zero, IntPtr.Zero)`.
  - `OpenWindowsDefaultAppsSettings()` — executa `ProcessStartInfo("ms-settings:defaultapps") { UseShellExecute = true }`.

### 5.4 Atualização Planejada do [`installer.iss`](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/installer.iss)

- Em `[Setup]`: adicionar `ChangesAssociations=yes`.
- Em `[Tasks]`:
  - `registerassoc`: *"Registrar suporte a arquivos de texto, código e imagens (Abrir com / Aplicativos Padrão)"* (marcada por padrão).
  - `contextmenu`: *"Adicionar 'Editar no Maestrini Dev' ao menu de contexto"* (marcada por padrão).
  - `autostart`: *"Iniciar minimizado na bandeja com o Windows (para Print Screen rápido)"* (opcional, desmarcada ou marcada conforme preferência).
- Em `[Registry]`:
  - Declarar os ProgIDs, `.manote`, `.maimage`, `OpenWithProgids`, `Applications\Maestrini Dev.exe`, `Capabilities`, `RegisteredApplications` e `SystemFileAssociations` usando `Root: HKA` (adapta-se a instalação admin `HKLM` ou usuário `HKCU`) com flags `uninsdeletekey` / `uninsdeletevalue` nas chaves criadas pelo app.
  - *Cuidado crítico na desinstalação:* Nunca colocar `uninsdeletekey` em `.txt`, `.png`, `OpenWithProgids` ou `SystemFileAssociations\image\shell`; usar `uninsdeletevalue` apenas no valor específico do `MaestriniDev.*` ou `uninsdeletekey` apenas na subchave `MaestriniDevEdit`.

---

## 6. Fase 3 — Integração de Print Screen e Prévia no Editor de Imagem (`Page1Window`)

O Windows não permite substituir nativamente o toast da Ferramenta de Captura (`Win + Shift + S`). Por isso, o planejamento adota uma estratégia híbrida configurável com **dois modos complementares**:

### 6.1 Modo 1 — Captura Própria (Recomendado como Principal)

Aproveita diretamente o código já existente de [`Windows/Editor/DesktopImageCapture.cs`](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Windows/Editor/DesktopImageCapture.cs) e [`Windows/Editor/CaptureRegionWindow.cs`](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Windows/Editor/CaptureRegionWindow.cs).

- **Serviço `GlobalScreenshotHotkeyService`:**
  - Registra atalhos globais via Win32 `RegisterHotKey` (com fallback/opção de `WH_KEYBOARD_LL` quando necessário):
    - `PrintScreen` → captura de região (ou tela inteira, configurável).
    - `Alt + PrintScreen` → captura da janela ativa em primeiro plano (`GetForegroundWindow` + `GetWindowRect` / `DwmGetWindowAttribute` `DWMWA_EXTENDED_FRAME_BOUNDS`).
    - Atalho secundário configurável (ex.: `Ctrl + Shift + PrintScreen` ou `Ctrl + Alt + S`) garantido mesmo se o usuário mantiver o PrintScreen preso ao Snipping Tool.
  - **Conflito conhecido no Windows 11:** Se *"Usar a tecla Print Screen para abrir a captura de tela"* estiver ativa em *Configurações → Acessibilidade → Teclado*, o Windows intercepta `VK_SNAPSHOT` antes de `RegisterHotKey`.
    - *Mitigação:* Quando `RegisterHotKey` retornar erro `ERROR_HOTKEY_ALREADY_REGISTERED` (`1409`), o painel de configurações deve alertar claramente o usuário e oferecer um botão que abre `ms-settings:easeofaccess-keyboard` (ou alternar para `WH_KEYBOARD_LL` / atalho alternativo).
- **Integração com [`MousePrintGestureService`](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Services/MousePrintGestureService.cs):**
  - Substituir o `SendInput(Win + PrintScreen)` hardcoded por um evento `PrintGestureTriggered` (ou callback configurável) ligado ao `ScreenshotCoordinatorService`.

### 6.2 Modo 2 — Reagir a Capturas Nativas do Windows (`Win + Shift + S` e `Win + PrintScreen`)

Para quem quer continuar usando os atalhos nativos do Windows, mas abrir a prévia no editor do Maestrini Dev:

1. **Via Área de Transferência (`ClipboardCacheService`):**
   - Estender [`ClipboardCacheService`](file:///D:/Laboratorio/02-Desenvolvimento/Desktop/Maestrini%20Dev/Panda/Services/ClipboardCacheService.cs) para disparar um evento interno `ScreenshotImageDetected(BitmapSource image, string source)` quando uma nova imagem entrar via `WM_CLIPBOARDUPDATE`.
   - **Filtragem para não abrir prévia em todo `Ctrl+C` de imagem (ex.: navegador):**
     - Verificar dono do clipboard via `GetClipboardOwner()` → `GetWindowThreadProcessId` → nome do processo (`ScreenClippingHost`, `SnippingTool`), **ou**
     - Verificar se a opção *"Reagir a qualquer imagem copiada"* / *"Apenas capturas do Windows"* está selecionada nas preferências.
   - **Deduplicação:** calcular hash rápido (ex.: SHA-256 dos bytes PNG ou cabeçalho + dimensões) para ignorar atualizações duplicadas do mesmo print ou imagens que o próprio `Page1Window` acabou de copiar.
2. **Via Pasta de Capturas (`ScreenshotsFolderWatcherService`):**
   - Resolver `FOLDERID_Screenshots` (`{B7BEDE81-DF94-4682-A7D8-57A52620B8F6}`) via `SHGetKnownFolderPath` (com fallback para `Pictures\Screenshots`).
   - Usar `FileSystemWatcher` monitorando `Created` / `Renamed` para `*.png`.
   - Implementar debounce + retry curto (ex.: até 10 tentativas a cada `80 ms`) porque o Windows cria o arquivo antes de terminar de gravá-lo, gerando `IOException` de compartilhamento se lido imediatamente.

### 6.3 Fluxo da Prévia (`ScreenshotPreviewWindow`)

Quando uma captura chega pelo Modo 1 ou Modo 2:

- **Comportamento configurável:**
  - **Opção A (padrão):** Exibir `ScreenshotPreviewWindow` — uma janela flutuante compacta (sem roubar o foco da janela onde o usuário está trabalhando, usando `ShowActivated = false` e estilo toast no canto inferior direito do monitor onde está o cursor/captura).
  - **Opção B:** Abrir imediatamente no editor `Page1Window` via `OpenCapturedBitmap(bitmap, label)`.
- **Conteúdo e ações da `ScreenshotPreviewWindow`:**
  - Miniatura da captura + resolução (`L x A px`) + origem (*Captura*, *Win+Shift+S*, *Gesto*).
  - **Temporizador de fechamento automático** (ex.: 6 segundos), pausado automaticamente enquanto o mouse estiver sobre a prévia (`MouseEnter` / `MouseLeave`).
  - Botões de ação rápida:
    1. **Editar no Maestrini Dev** → abre/ativa `Page1Window` com a captura carregada e fecha a prévia.
    2. **Copiar** → garante que o bitmap esteja no clipboard (sem reativar o próprio detector!).
    3. **Salvar em Capturas** → grava `.png` na pasta de capturas com timestamp.
    4. **Descartar / Fechar**.

---

## 7. Fase 4 — Modo Residente (Bandeja), Autostart e Painel de Configurações

### 7.1 Bandeja do Sistema (`SystemTrayService`)

Para que abrir arquivos pelo Explorer seja instantâneo e o Print Screen funcione mesmo sem nenhuma janela aberta:

- Criar ícone na área de notificação (usando `System.Windows.Forms.NotifyIcon` habilitando `<UseWindowsForms>true</UseWindowsForms>` apenas quando implementado, ou API Win32 `Shell_NotifyIcon` via P/Invoke para manter WPF puro).
- **Menu de contexto da bandeja:**
  - *Abrir Editor de Texto* (`ConsoleWindow`)
  - *Abrir Editor de Imagem* (`Page1Window`)
  - *Capturar Região da Tela*
  - *Mostrar / Ocultar Pet* (`PetWindow`)
  - *Integração com o Windows…* (abre janela/aba de configurações)
  - *Sair* (encerra `MousePrintGestureService`, `GlobalScreenshotHotkeyService`, `ClipboardCacheService` e `Application.Current.Shutdown()`).

### 7.2 Autostart (`--background`)

- Chave `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`, valor `"Maestrini Dev"` = `"\"<caminho>\Maestrini Dev.exe\" --background"`.
- Quando iniciado com `--background`, o app não abre `PetWindow` nem editores; sobe apenas a bandeja e os listeners habilitados pelo usuário.

### 7.3 Painel de "Integração com o Windows" e Persistência

- Arquivo de preferências: `%LOCALAPPDATA%\MaestriniDev\windows-integration.json` (seguindo o mesmo padrão de armazenamento já usado por `ClipboardCacheService` em `%LOCALAPPDATA%\MaestriniDev`).
- Controles previstos na interface:
  1. **Associações de Arquivos:** status atual (Registrado / Não registrado / Caminho desatualizado), botão *"Registrar no Windows (usuário atual)"*, botão *"Remover registros"*, botão *"Abrir Aplicativos Padrão do Windows"* (`ms-settings:defaultapps`).
  2. **Captura e Prévia de Print:**
     - Ativar captura própria por atalho (`PrintScreen` / `Alt+PrintScreen` / atalho customizado) + indicador se `PrintScreen` está reservado pelo Windows 11.
     - Ativar detecção de `Win + Shift + S` (clipboard) e `Win + PrintScreen` (pasta de capturas).
     - Ação ao capturar: *Mostrar prévia flutuante* vs *Abrir direto no Editor de Imagem*.
     - Duração da prévia flutuante e opção de auto-cópia para o clipboard.
  3. **Comportamento do Aplicativo:**
     - Manter ícone na bandeja ao fechar janelas.
     - Iniciar com o Windows (`--background`).

---

## 8. Fase 5 — Estratégia de Empacotamento, Desinstalação e Segurança

### 8.1 Comparativo de Empacotamento

| Critério | Inno Setup (Atual — **Recomendado**) | Sparse MSIX (Híbrido Futuro) | MSIX Completo |
| :--- | :--- | :--- | :--- |
| Compatibilidade com hooks (`WH_MOUSE_LL`, `RegisterHotKey`) | Total | Total (roda full-trust fora do AppContainer) | Restrições de virtualização e permissões |
| Compatibilidade com Python/Whisper, Prettier e Proxy local | Total | Total | Pode exigir ajustes de caminhos graváveis/VFS |
| Menu "Abrir com" e "Aplicativos Padrão" | Total via Registro | Total via Manifesto `.appx` | Total via Manifesto `.appx` |
| Menu de contexto de 1º nível no Windows 11 | Aparece em *"Mostrar mais opções"* | **Suporta 1º nível** via `IExplorerCommand` | **Suporta 1º nível** via `IExplorerCommand` |
| Requisito de assinatura de código | Recomendado (SmartScreen) | **Obrigatório** (certificado confiável ou sideload) | **Obrigatório** |

**Decisão recomendada:** Manter o **Inno Setup** (`installer.iss`) como empacotador principal nas Fases 1–4. Caso o menu de contexto de primeiro nível no Windows 11 seja prioridade futura, evoluir para um **Sparse MSIX** mantendo o mesmo binário e instalador.

### 8.2 Segurança e Limpeza

- **IPC seguro:** `NamedPipeServerStream` com `PipeOptions.CurrentUserOnly` para impedir que outros usuários da máquina injetem comandos na sessão.
- **Sanitização de argumentos:** validar existência do arquivo, resolver caminho completo e limitar quantidade/tamanho do payload do pipe; nunca executar caminhos vindos da CLI como comandos shell.
- **Desinstalação limpa:** o desinstalador (e a função de remover registro no app) deve limpar `MaestriniDev.*`, `Capabilities`, `RegisteredApplications`, `Applications\Maestrini Dev.exe`, `Run\Maestrini Dev` e chamar `SHChangeNotify`.

---

## 9. Plano de Testes e Critérios de Aceite

### 9.1 Testes Automatizados (Camada Testável em `Tests/`)

1. **Parser e roteador CLI (`AppActivationCommandTests`):**
   - Flag explícita `--open-text`, `--open-image`, `--open-tasknote`, `--open-image-project`, `--capture-region`, `--background`.
   - Argumento posicional sem flag classificando corretamente `.txt`, `.md`, `.cs`, `.json`, `.rtf`, `.manote`, `.png`, `.jpg`, `.maimage`.
   - Caminhos com espaços, acentos, aspas e múltiplos arquivos na mesma chamada.
2. **Deduplicação e filtragem de print (`ScreenshotDetectorTests`):**
   - Não disparar prévia quando a imagem veio de cópia interna do próprio app.
   - Não disparar duas vezes para o mesmo hash em janela curta de tempo.
3. **Construtor de entradas de registro (`WindowsRegistrySpecTests`):**
   - Validar que todos os ProgIDs, extensões e comandos gerados possuem `"%1"` entre aspas e apontam para o executável correto.

### 9.2 Checklist de Validação Manual no Windows 10/11

- [ ] **App fechado + duplo clique:** abrir `.manote` e `.maimage` diretamente no `TaskNoteWindow` e `Page1Window`.
- [ ] **App fechado + "Abrir com":** abrir `.txt`, `.md`, `.cs`, `.png`, `.jpg` selecionando *Maestrini Dev*.
- [ ] **App já aberto + novo arquivo:** abrir um segundo `.txt` e uma imagem pelo Explorer e confirmar que **não** cria um segundo processo no Gerenciador de Tarefas (o arquivo abre na instância existente e a janela ganha foco).
- [ ] **Aplicativos Padrão:** abrir *Configurações → Aplicativos Padrão*, localizar *Maestrini Dev* e definir como padrão para `.txt` e `.png`; confirmar ícone e abertura por duplo clique.
- [ ] **Menu de contexto:** clicar com botão direito em `.txt` e `.png` e testar *"Editar no Maestrini Dev"*.
- [ ] **Print Screen próprio:** testar atalho global e gesto de mouse (`MousePrintGestureService`) → prévia flutuante aparece → clicar *Editar* → imagem abre como camada na `Page1Window`.
- [ ] **Print nativo do Windows:** testar `Win + Shift + S` e `Win + PrintScreen` com a opção habilitada → prévia flutuante aparece sem duplicidade e sem congelar por lock de arquivo.
- [ ] **Autostart + Bandeja:** reiniciar com `--background`, confirmar ausência de janela na inicialização e funcionamento imediato do Print Screen e abertura de arquivos.
- [ ] **Desinstalação:** desinstalar via `MaestriniDevSetup` e verificar que as chaves do Maestrini Dev sumiram do Registro e extensões do sistema (`.txt`, `.png`) continuam íntegras.

---

## 10. Riscos, Armadilhas Comuns e Mitigações

| Risco / Armadilha | Impacto | Mitigação Planejada |
| :--- | :--- | :--- |
| Tentar gravar `UserChoice` no Registro | Windows invalida o hash e reseta o padrão de volta para Bloco de Notas / Fotos. | Nunca escrever em `UserChoice`; usar `Capabilities` + `RegisteredApplications` + botão `ms-settings:defaultapps`. |
| Windows 11 captura `PrintScreen` antes do app | Atalho global de print falha silenciosamente. | Checar retorno de `RegisterHotKey`, exibir aviso claro com link `ms-settings:easeofaccess-keyboard` e oferecer atalho secundário + `WH_KEYBOARD_LL` opcional. |
| Arquivo `.png` ainda bloqueado no `FileSystemWatcher` | Erro de leitura ao reagir a `Win + PrintScreen`. | Fila com backoff/retry curto (`80 ms`, até 10x) verificando abertura com `FileShare.Read`. |
| Windows bloqueia roubo de foco (`Activate()`) | Janela abre piscando na barra de tarefas atrás do Explorer. | Ativar via thread da UI com restauração de `Minimized` e pulso seguro de `Topmost` apenas durante a ativação. |
| Dupla prévia (`Snipping Tool` + `ScreenshotPreviewWindow`) | Experiência visual confusa ao usar `Win + Shift + S`. | Documentar toggle nas configurações (e sugerir desativar notificações da Ferramenta de Captura quando usar o detector de clipboard). |
| Caminhos com espaços sem aspas nos comandos | Explorer envia apenas a primeira palavra do caminho (`C:\Arquivos`). | Garantir `"\"<exe>\" --flag \"%1\""` em todas as chaves do Registro e no `installer.iss`. |
| Duas instâncias iniciando ao mesmo tempo | Uma falha ao conectar no `NamedPipe` antes do servidor subir. | Loop de retry curto no cliente IPC antes de encerrar ou assumir erro. |

---

## 11. Cronograma Incremental de Entregas

1. **Etapa 1 — Núcleo de Ativação e Abertura Direta:**
   - `SingleInstanceService`, `AppActivationCommand`, `AppActivationRouter`, ajustes em `App.xaml` / `App.xaml.cs`, métodos públicos em `ConsoleWindow` e `Page1Window`.
2. **Etapa 2 — Registro no Windows e Instalador:**
   - `WindowsIntegrationRegistryService`, chamada `SHChangeNotify`, atualização de `installer.iss` (`ChangesAssociations=yes`, `[Tasks]`, `[Registry]`).
3. **Etapa 3 — Print Screen e Prévia Flutuante:**
   - `GlobalScreenshotHotkeyService`, `ScreenshotsFolderWatcherService`, extensão de detecção no `ClipboardCacheService`, integração com `MousePrintGestureService`, `ScreenshotPreviewWindow` conectada à `Page1Window`.
4. **Etapa 4 — Bandeja, Autostart e Painel de Configurações:**
   - `SystemTrayService`, suporte a `--background` + `Run`, janela/aba de configurações *Integração com o Windows* e bateria final de testes manuais/automatizados.
