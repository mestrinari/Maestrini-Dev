# Maestrini Dev — versão nativa WPF/XAML

Esta versão abre diretamente o painel WPF. O build usa npm apenas para restaurar o Prettier quando necessário.

## Abrir

Feche a versão antiga antes de executar no Visual Studio ou:

```powershell
cd "D:\Software\dev\Maestrini Dev"
dotnet run --project "Maestrini Dev.csproj"
```

Instale o SDK .NET 10 e o Node.js com npm para compilar a aplicação. A pasta React permanece preservada, mas fica fora do build. Os arquivos antigos ReactWindow.cs, NativeHttpBridge.cs e DesktopContracts.cs estão excluídos da compilação como referência da branch anterior.

## Módulos do Cubo 3D Principal

1. **HTTP (`ApiWindow`)**: Cliente HTTP nativo em C#/WPF com `HttpClient`, sincronização URL/query params, autenticação Bearer/Basic/API Key, importação cURL Bash, visualização JSON formatada/árvore e chamadas salvas.
2. **FLOW (`WorkflowsWindow` — Flow · Network)**: Monitor de conexões TCP/UDP IPv4/IPv6 por processo/PID, proxy HTTP/HTTPS local com CA temporária de sessão (`Titanium.Web.Proxy`) e captura de pacotes via `Pktmon` (`.etl` / `.pcapng`).
3. **Notes / LOG (`ConsoleWindow` + `EditorCubeWindow`)**: Editor de código e notas baseado em `AvalonEdit` com realce sintático, tipografia customizável por categoria de token, formatação via Roslyn (C#) e Prettier/Node.js (JSON, JS, JSX, TS, TSX, CSS, Markdown), rascunhos locais e cubo 3D auxiliar de ferramentas.
4. **IMG (`Page1Window` + `FloatingCanvasWindow`)**: Editor de imagem por camadas com lápis, borracha com remoção de alfa sequencial, formas geométricas (retângulo, linha, círculo, triângulo), texto multilinha, recorte, passos de rastreamento numerados, captura de tela/região, projeto `.maimage` (ZIP com deduplicação SHA-256) e Canvas Flutuante sincronizado ou autônomo.
5. **PÁG 2 (`Page2Window`)**: Cubo 3D de ferramentas sincronizado em tempo real com o Editor de Imagem e o Canvas Flutuante.

As janelas abrem de forma independente (`Show()`) e suportam o modo compacto **Picture-in-Picture (PiP)** sempre no topo (`Ctrl+Alt+P`).

## Guitar Tutor

Consulte o [guia de estudo e validação](docs/MusicTutor/06-GUIA-ESTUDO-E-VALIDACAO.md)
para configurar os workers no WSL, praticar por seções e validar o fluxo com um WAV real.

## Cliente de API

- GET, POST, PUT, PATCH, DELETE, HEAD e OPTIONS.
- URL e parâmetros sincronizados; headers; Bearer, Basic e API Key.
- JSON, texto, GraphQL, formulário URL Encoded, multipart e arquivo binário.
- Timeout, latência adicional, redirecionamentos e cancelamento ao clicar ou fechar a janela.
- Resposta textual/JSON formatada, árvore JSON expansível, headers, status, duração e bytes recebidos.
- Importação cURL Bash: URL, -X, -H, -d/--data/--data-raw/--data-binary com dados inline, -u, -L e --max-time. Opções não suportadas geram mensagem, sem execução do comando no shell.
- Salvar nova chamada, atualizar, abrir e excluir pela aba Salvas do cliente.
- Autenticação global apenas em memória, durante a sessão.

## Dados e limites desta versão

As chamadas são gravadas em `%LOCALAPPDATA%/MaestriniDev/Native/requests.json`. Não há migração automática do localStorage do React. Os campos token, senha e valor da API Key não são persistidos; ao reabrir o aplicativo, preencha-os novamente ou aplique a autenticação da sessão. O arquivo de chamadas é protegido pela DPAPI da conta atual do Windows. A próxima alteração bem-sucedida migra arquivos legados em texto simples.

Arquivos são referenciados pelo caminho original. Cookies não são persistidos automaticamente. A prévia da resposta tem limite de 1 MiB. Use **Enviar e salvar** para gravar o corpo em disco, até 128 MiB após a descompressão automática. As regras avançadas de simulação do protótipo React não foram portadas; somente a latência adicional está disponível.

## Validação integrada e publicação

Na raiz do projeto, execute no Windows:

```powershell
.\Tests\Run-Validation.ps1 -Configuration Release -CleanPublish
```

O script executa as suítes automatizadas e gera uma publicação Windows x64 em uma pasta temporária nova. Ele confere o executável, os arquivos de runtime, o Prettier, os componentes nativos do Whisper e os manifestos Metal Panda. O caminho da publicação aparece no final. Para abrir o executável publicado, instale o .NET 10 Desktop Runtime x64. A formatação com Prettier usa o Node.js da máquina.

A validação automatizada usa loopback e chaves temporárias de teste. A homologação do proxy do sistema, da confiança da CA e do Pktmon real requer uma sessão separada em uma VM Windows descartável.
