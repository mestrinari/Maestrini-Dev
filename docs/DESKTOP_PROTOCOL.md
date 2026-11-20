# Contrato desktop — etapa 2 do roteiro

Status: implementação inicial, aguardando validação manual e aprovação do usuário. Não foram executados build, typecheck, lint ou testes nesta etapa.

## Responsabilidades

WPF controla instâncias e ciclo de vida das janelas. React edita e apresenta requisições. O host C# executa HTTP. Persistência centralizada e gerenciador de múltiplas janelas ficam para etapas posteriores.

## Envelope v1

Todo comando contém `version: 1`, `id` (UUID de correlação), `windowId` (UUID atribuído pelo host), `type` e `payload`.

O host injeta `window.maestriniDesktop = {version, windowId}` antes do carregamento da página. A origem continua sendo validada por ReactWindow; o ID identifica a instância, não substitui a validação de origem. Não é compatível com o executável anterior: frontend e host devem ser recompilados juntos.

| Comando         | Payload                                    | Retorno                                                             | Situação                     |
| --------------- | ------------------------------------------ | ------------------------------------------------------------------- | ---------------------------- |
| http.send       | url, method, headers, bodyBase64, redirect | status, statusText, headers, body                                   | Implementado                 |
| http.cancel     | null; id igual ao envio original           | Sem confirmação separada; envio pode terminar com request_cancelled | Implementado                 |
| window.open     | route                                      | windowId da nova instância                                          | Reservado para próxima etapa |
| window.close    | targetWindowId                             | windowId da instância                                               | Reservado para próxima etapa |
| window.activate | targetWindowId                             | windowId da instância                                               | Reservado para próxima etapa |

Respostas incluem `version`, `id`, `windowId` e exatamente um campo: `result` ou `error: {code, message}`. O id HTTP identifica tanto a operação em andamento quanto a correlação de sua resposta. Comandos futuros de janela terão id próprio, independente do targetWindowId.

Erros: unsupported_version, invalid_window, unsupported_command, duplicate_request, invalid_payload, request_cancelled e http_error. Erros de transporte retornam mensagens genéricas, sem copiar URLs ou credenciais de exceções. Status HTTP 4xx/5xx são respostas, não falhas da ponte.

URLs devem ser HTTP/HTTPS; headers são validados e redirect aceita follow/manual/error. JSON sem identificação válida é descartado. Comandos de janela ainda retornam unsupported_command. Não há alteração na política Owner nem na reutilização de janela por rota nesta etapa.

## Validação pelo usuário

1. Feche o aplicativo WPF antigo, inclusive suas janelas React.
2. Na pasta da solução, execute `dotnet run --project "Maestrini Dev.csproj"`. O build integrado recompila as duas partes.
3. No cliente desktop, envie um GET para uma API conhecida e confira status e corpo.
4. Envie um POST JSON para uma API de teste sua e confira o conteúdo recebido.
5. Use uma rota lenta sua com timeout curto e confira a mensagem de cancelamento; depois envie um GET normal.
6. Abra Coleções e confirme que as chamadas anteriormente salvas continuam acessíveis.
7. No navegador via Vite, confira que o cliente continua usando fetch.

Não use `--no-build` para esta primeira validação. A aprovação desta etapa libera a implementação do gerenciador central e de várias instâncias da mesma rota.
