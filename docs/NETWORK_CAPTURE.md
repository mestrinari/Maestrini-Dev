# Flow · Network

A janela reúne três fontes de rede. Nenhuma delas promete observar todas as chamadas do computador com conteúdo completo.

## Uso

1. Abra **Flow · Network**. **Conexões do Windows** começa a consultar TCP/UDP IPv4/IPv6 a cada segundo, incluindo PID, nome do processo e endpoints. A busca também filtra esses dados.
2. Para HTTP, escolha uma porta livre (padrão 8877) e clique em **Iniciar proxy**. Configure `127.0.0.1:8877` no aplicativo de origem ou marque **Usar como proxy do Windows** antes de iniciar.
3. Para ler HTTPS, marque **Inspecionar HTTPS** antes de iniciar. O aplicativo cria uma CA de sessão, instala somente seu certificado público no repositório do usuário e remove a confiança ao parar. A chave privada da CA permanece em memória. O Windows pode solicitar confirmação de confiança. Certificados dos servidores de destino continuam sendo validados.
4. Para outros protocolos, abra o aplicativo como administrador e use **Capturar pacotes…**. Escolha um ETL. Ao parar, o aplicativo também gera PCAPNG para análise externa. O ETL é circular, limitado a 128 MB; pacotes mais antigos são substituídos. Filtros existentes do Pktmon são respeitados.
5. **Exportar JSON…** grava as chamadas em memória e a última visualização de conexões. A pausa congela somente a visualização. Limpar o histórico não interrompe a captura nem apaga arquivos ETL/PCAPNG exportados.

## Cobertura e limites

- Conexões: até 5.000 registros, sem conteúdo. Conexões menores que o intervalo de amostragem podem não aparecer. UDP informa binds locais, sem destino remoto. Um endpoint reaparecido pode reutilizar o mesmo registro.
- HTTP: últimas 300 chamadas internas e do proxy. Headers de autenticação/cookies e parâmetros de URL reconhecidos como secretos são mascarados. Bodies não são automaticamente sanitizados.
- Prévias externas: texto, JSON, XML ou form-urlencoded com comprimento conhecido até 32 KiB. Binários, compressão, tamanho desconhecido, streaming/SSE e corpos maiores continuam sendo encaminhados, sem armazenamento do corpo. Frames WebSocket não são inspecionados; o handshake pode aparecer.
- `Bytes` no proxy informa Content-Length, quando disponível. Zero não prova ausência de conteúdo. CONNECT registra a tentativa de túnel, não garante conexão bem-sucedida.
- Proxy: programas que ignoram o proxy do Windows, serviços de outros usuários, QUIC/HTTP3, VPNs, pinning e repositórios de certificados próprios podem ficar fora da inspeção. A biblioteca pode passar destinos incompatíveis como túneis criptografados.
- Pacotes: o Pktmon observa os componentes e filtros disponíveis no Windows, incluindo tráfego não HTTP. TLS continua criptografado no arquivo. A captura não inclui chamadas de funções, arquivos ou registro do sistema.

## Encerramento e recuperação

Parar o proxy ou fechar a janela restaura a configuração anterior antes de desligar o listener. Se outro aplicativo trocar o endereço do proxy durante a captura, essa nova configuração é preservada.

O backup fica em `%LOCALAPPDATA%\MaestriniDev\network-proxy-backup.json`. Na próxima abertura, o aplicativo restaura uma sessão cujo processo já terminou. Registros de certificados temporários ficam em `capture-certificates` no mesmo diretório, para remoção por thumbprint na recuperação. Não exclua esses registros antes da recuperação.

Após término forçado durante captura de pacotes, execute `pktmon stop` em um terminal elevado. O ETL permanece no caminho escolhido; converta com `pktmon etl2pcap "arquivo.etl" --out "arquivo.pcapng"`. Uma captura Pktmon já ativa não é tomada pelo aplicativo: uma falha no início é apresentada ao usuário.

## Validação

```powershell
dotnet build "Maestrini Dev.csproj"
dotnet run --project Tests/NetworkCapture/NetworkCapture.csproj
# Inclui uma requisição HTTPS a example.com; confiança limitada ao cliente de teste:
dotnet run --project Tests/NetworkCapture/NetworkCapture.csproj -- --https
```

Os testes verificam endpoints/PIDs IPv4 e IPv6, retenção/limpeza, HTTP, mascaramento, limites de prévia, chunked, CONNECT/TLS, falha de origem, conflito de porta e liberação do listener. O teste HTTPS usa uma CA aceita apenas pelo cliente de teste, sem instalar confiança no Windows. Alteração/restauração do proxy real, instalação/remoção da CA no Windows e Pktmon elevado exigem validação manual; não são executados pelos testes.
