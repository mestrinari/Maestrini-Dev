# Maestrini Dev — versão nativa WPF/XAML

Esta branch abre somente o painel WPF. Não há inicialização React/WebView2, dependência WebView2 nem targets npm no projeto C#.

## Abrir

Feche a versão antiga antes de executar no Visual Studio ou:

```powershell
cd "D:\Software\dev\Maestrini Dev"
dotnet run --project "Maestrini Dev.csproj"
```

Não execute npm. A pasta React permanece preservada, mas não participa desta versão. Os arquivos antigos ReactWindow.cs, NativeHttpBridge.cs e DesktopContracts.cs estão excluídos da compilação como referência da branch anterior.

## Módulos do Cubo 3D Principal

1. **HTTP (`ApiWindow`)**: Cliente HTTP nativo em C#/WPF com `HttpClient`, sincronização URL/query params, autenticação Bearer/Basic/API Key, importação cURL Bash, visualização JSON formatada/árvore e chamadas salvas.
2. **FLOW (`WorkflowsWindow` — Flow · Network)**: Monitor de conexões TCP/UDP IPv4/IPv6 por processo/PID, proxy HTTP/HTTPS local com CA temporária de sessão (`Titanium.Web.Proxy`) e captura de pacotes via `Pktmon` (`.etl` / `.pcapng`).
3. **Notes / LOG (`ConsoleWindow` + `EditorCubeWindow`)**: Editor de código e notas baseado em `AvalonEdit` com realce sintático, tipografia customizável por categoria de token, formatação via Roslyn (C#) e Prettier/Node.js (JSON, JS, JSX, TS, TSX, CSS, Markdown), rascunhos locais e cubo 3D auxiliar de ferramentas.
4. **IMG (`Page1Window` + `FloatingCanvasWindow`)**: Editor de imagem por camadas com lápis, borracha com remoção de alfa sequencial, formas geométricas (retângulo, linha, círculo, triângulo), texto multilinha, recorte, passos de rastreamento numerados, captura de tela/região, projeto `.maimage` (ZIP com deduplicação SHA-256) e Canvas Flutuante sincronizado ou autônomo.
5. **PÁG 2 (`Page2Window`)**: Cubo 3D de ferramentas sincronizado em tempo real com o Editor de Imagem e o Canvas Flutuante.

As janelas abrem de forma independente (`Show()`) e suportam o modo compacto **Picture-in-Picture (PiP)** sempre no topo (`Ctrl+Alt+P`).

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

As chamadas são gravadas em `%LOCALAPPDATA%/MaestriniDev/Native/requests.json`. Não há migração automática do localStorage do React. Os campos token, senha e valor da API Key não são persistidos; ao reabrir o aplicativo, preencha-os novamente ou aplique a autenticação da sessão. Headers e body são salvos como digitados, incluindo qualquer segredo inserido manualmente nesses campos.

Arquivos são referenciados pelo caminho original. Cookies não são persistidos automaticamente. Respostas são exibidas como texto; não há visualizador/download binário nesta etapa. As regras avançadas de simulação do protótipo React não foram portadas; somente a latência adicional está disponível. Os três outros módulos são páginas de exemplo, conforme solicitado.

## Validação pendente pelo usuário

Não foram executados build, lint, typecheck ou testes nesta alteração. Valide a abertura dos quatro botões, GET/POST, auth, importação cURL, timeout/cancelamento e gravação de chamadas antes de aprovar a próxima etapa.
