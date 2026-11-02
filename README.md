# Maestrini Dev — versão nativa WPF/XAML

Esta branch abre somente o painel WPF. Não há inicialização React/WebView2, dependência WebView2 nem targets npm no projeto C#.

## Abrir

Feche a versão antiga antes de executar no Visual Studio ou:

```powershell
cd "D:\Software\dev\Maestrini Dev"
dotnet run --project "Maestrini Dev.csproj"
```

Não execute npm. A pasta React permanece preservada, mas não participa desta versão. Os arquivos antigos ReactWindow.cs, NativeHttpBridge.cs e DesktopContracts.cs estão excluídos da compilação como referência da branch anterior.

## Modais do painel

1. Cliente HTTP: ApiWindow, interface XAML e execução com HttpClient em C#.
2. Workflows: nova modal XAML com Lorem ipsum.
3. Coleções: nova modal XAML com Lorem ipsum.
4. Console: nova modal XAML com Lorem ipsum.

Todas usam Owner e ShowDialog: enquanto uma modal está aberta, o painel principal fica bloqueado. Feche a modal para escolher outro módulo.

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
