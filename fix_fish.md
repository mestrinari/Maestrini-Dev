# Plano de execução do fluxo de voz do Panda

**Próxima entrega — Etapa 07, telemetria e diagnóstico.** O botão **Ouvir** e a leitura automática usam o catálogo da Etapa 04. A Etapa 05 separou as sessões residentes, o cache de referência e a configuração Vulkan. A Etapa 06 vinculou reprodução, replay e exportação à fala concluída.

## Ponto de partida

| Etapa | Evidência disponível | O que levar para as próximas etapas |
|---|---|---|
| 01 — Motor e voz | O seletor usa IDs estáveis. O teste WPF reordena o Vulkan e verifica a restauração de v1 e v2. | Manter os IDs mesmo que rótulos ou ordem visual mudem. |
| 02 — Entrada | Captura/importação estão em `PetAudioInput`. Os dois Whisper passam pela preparação PCM. Cancelamento e nova transcrição foram exercitados no Windows e no WSL. | Repetir a captura física em uma sessão com microfone. Na última tentativa documentada, a sessão não expunha dispositivo de entrada. |
| 03 — Turno | `PetVoiceTurn` controla revisões, operação ativa, cancelamento e passagem da síntese local à reprodução. Há regressão para resposta atrasada e áudio entregue depois de cancelar. | Usar o mesmo turno e o mesmo dono da operação nos novos adaptadores. |

Na última validação da Etapa 03, passaram 343 verificações do núcleo e 32 da janela. Com a referência Panda e o perfil Máximo Vulkan, o primeiro avanço do dispositivo ocorreu em **19,92 s na primeira fala**, **14,21 s na segunda** e **15,14 s após reconstruir o perfil**. São três condições diferentes com uma observação cada. Servem para reproduzir o cenário; uma meta de desempenho exige repetições.

### Etapa 00 — Fechar a referência de comparação antes de medir ganhos

- [ ] Identificar os arquivos originais de `Panda` e `Panda - Acolhimento` por hash do WAV e do LAB. Para Piper, registrar o par ONNX/JSON de `pt_BR-panda-experimental` (v1) e `pt_BR-panda-v2`. Guardar resultados novos em diretório separado dos modelos e referências.
- [ ] Fixar uma frase curta, uma fala longa com pausas e uma frase repetida sem tag, com `[sad]` e com `[happy]`. Registrar o texto enviado **depois** da formatação e o perfil efetivo de execução.
- [ ] Separar três custos: processo novo com referência nova, processo novo com referência já codificada e processo residente com referência já codificada. Exercitar corrupção em uma cópia isolada.
- [ ] Registrar versão do app, binário do motor, modelo, dispositivo, threads, camadas, backend efetivo do codec, carga concorrente e duração da saída. Repetir pelo menos cinco vezes por condição para comparar mediana e faixa observada. Usar o mesmo limite de quadros ao comparar somente o motor.
- **Aceite:** outra pessoa consegue repetir uma linha da comparação e identificar exatamente o WAV, a referência, o perfil e os intervalos medidos.

## Etapa 04 — Adaptadores de síntese

**Dependência:** IDs da Etapa 01 e ciclo de cancelamento da Etapa 03. Pontos de entrada: [janela de voz](Windows/PetVoiceWindow.xaml.cs), [seleção](Services/PetAi/PetVoiceSelection.cs) e [coordenador](Services/PetAi/PetVoiceTurn.cs).

1. **04.1 — Caracterizar o comportamento atual.** Criar testes para leitura da transcrição inteira, trecho selecionado, resposta automática do Pet, leitura manual e replay. Para cada caminho, registrar motor, voz, prompt efetivo e origem do áudio. Usar transporte HTTP simulado nos testes da API.
2. **04.2 — Definir o contrato mínimo.** O pedido leva ID de motor, ID de voz, texto e cancelamento. O resultado identifica o motor e o prompt efetivo e declara quem encerra a reprodução e quem libera o áudio. A voz do Windows usa reprodução nativa; Piper e Fish local entregam WAV; Fish API pode entregar arquivo em outro formato. Expressar essas diferenças no contrato.
3. **04.3 — Migrar um motor por entrega.** Com o Piper integrado, seguir com Windows, Fish API e Fish 1.5, depois S2 WSL e, por último, S2 Vulkan. Reaproveitar os serviços existentes. Manter a preparação de tags específica do motor e validar os limites antes de adquirir o worker. Incluir Unicode, texto vazio e limite excedido.
4. **04.4 — Reduzir a janela ao despacho por ID.** O catálogo deve informar se o motor usa região, referência, GPU, tags e exportação. O botão Ouvir, a leitura automática e o seletor devem consultar a mesma definição. A seleção de Fish API conserva o modelo e o ID remoto configurados, inclusive `s3-pro-free`.

**Teste decisivo:** reordenar motores, selecionar a v2, alternar para Vulkan com Acolhimento e voltar. Conferir qual modelo ou referência chegou ao adaptador em cada chamada. Cancelar antes do primeiro byte e depois da síntese; a resposta antiga não pode falar nem substituir o replay. **Reversão:** retornar o despacho daquele ID ao serviço anterior, mantendo a seleção e os arquivos do usuário.

## Etapa 05 — Sessões residentes, referências e hardware

**Dependência — adaptadores S2 estabilizados.** [Sessão Vulkan](Services/PetAi/FishVulkanSession.cs), [sessão WSL](Services/PetAi/WslFishS2Session.cs), [processo residente](Services/PetAi/FishResidentProcess.cs), [cache Vulkan](Services/PetAi/FishVulkanReferenceCache.cs) e [perfis de hardware](Services/PetAi/FishVulkanHardware.cs).

1. **05.1 — Separar configuração, transporte e processo.** Isolar o servidor Vulkan no Windows e o protocolo binário do S2 no WSL. Manter uma síntese por sessão. Definir o que ocorre ao cancelar na fila, durante a inicialização, durante a inferência e no fechamento da janela. Registrar PID, prontidão e motivo da saída.
2. **05.2 — Consolidar a identidade da referência.** No WSL, implementar cache limitado dos tokens codificados com invalidação por mudança de WAV, transcrição, modelo ou codec. No Vulkan, verificar a integridade do perfil antes do uso e testar atualização concorrente do perfil e do checksum. Uma falha de reconstrução precisa permitir nova tentativa sem tocar o original.
3. **05.3 — Declarar perfis de hardware em um único lugar.** Usar a mesma configuração no seletor, no servidor residente e no benchmark. Máximo Vulkan solicita 36 camadas, codec Vulkan e todos os threads disponíveis. Conservar o híbrido 24 GPU/12 CPU, o perfil de 36 camadas com codec CPU e o de CPU limitada. Ler o backend efetivo no log nativo, inclusive quando houver fallback.
4. **05.4 — Medir pressão de memória e concorrência.** Na RX 580, comparar uma fala isolada com Fish e Ollama ativos. Registrar VRAM dedicada, memória compartilhada quando observável, RAM do processo, espera na fila e tempo por quadro. Avaliar memória virtual pelo efeito sobre paginação e latência. Reservar memória ociosa não é critério de sucesso.

**Aceite:** duas falas com o mesmo perfil usam uma inicialização; trocar a referência usa a voz certa; trocar o perfil aplica os parâmetros novos; erro de entrada preserva a sessão; morte do worker permite recuperação; cancelar ou fechar libera os recursos previstos. Injetar perfil truncado, byte alterado, falha de gravação e duas janelas requisitando a mesma referência. **Reversão:** selecionar o adaptador ou perfil anterior. Recriar apenas caches derivados.

### Resultado da Etapa 05

- As sessões têm fila serial e cancelamento ao fechar. O Vulkan publica o perfil e seu checksum sob bloqueio por referência. Depois de verificar o perfil, entrega ao motor uma cópia privada. A sessão WSL guarda até oito referências codificadas na RAM e descarta a que está há mais tempo sem uso. A chave verifica o conteúdo do WAV, a transcrição e o backend do codec. Trocar o worker também troca o cache.
- O seletor e os testes usam as mesmas definições de camadas, threads e codec. Máximo segue com 36 camadas na RX 580 e codec Vulkan solicitado. Híbrido segue com 24 camadas na GPU, 12 na CPU e codec CPU. O diagnóstico registra o backend informado pelo motor.
- No teste real de reprodução, a corrupção do perfil foi reparada com o mesmo PID e a morte do worker foi seguida de reinicialização e nova fala. Os testes automatizados cobriram truncamento, espera cancelável de uma segunda sessão e falha na publicação do checksum.
- No WSL, duas falas do Panda com o mesmo texto devolveram WAVs idênticos. A primeira levou 158,89 s com o carregamento do modelo. A segunda levou 36,47 s e o worker confirmou o reaproveitamento dos tokens de referência. O teste `--fish-s2-cancel-smoke Panda` encerra a sessão durante a inicialização e verifica também o cancelamento de um pedido na fila.

| Máximo Vulkan com Panda, mesma frase | Primeira síntese | Segunda síntese | Geração por quadro |
|---|---:|---:|---:|
| Isolado | 17,14 s | 11,59 s | 334 e 356 ms |
| Com chamadas ao Ollama iniciadas em paralelo | 42,28 s | 35,52 s | 1.030 e 502 ms |

As tomadas produziram quantidades diferentes de quadros. A fila do app ficou abaixo de 18 ms nos dois cenários. As amostras do Windows, coletadas em pontos diferentes de cada execução, mostraram 3.768 MiB de memória dedicada, 267 MiB compartilhados e 378 MiB de RAM residente no teste isolado. No cenário com Ollama, uma amostra mostrou 1.723 MiB dedicados, 267 MiB compartilhados e 3.934 MiB de RAM residente. A leitura de páginas do sistema subiu de 0 para 1.409 páginas/s nessa amostra. O contador inclui leitura de arquivos mapeados, então o teste não identifica quanto veio do arquivo de paginação. Os números representam amostras pontuais.

Para repetir, executar `--fish-vulkan-max-smoke Panda <prefixo-wav>` primeiro isolado e depois durante chamadas locais ao Ollama. As métricas nativas e os registros JSON de inferência informam tempo por quadro, backend e fila. `--fish-playback-recovery Panda` testa reprodução, referência corrompida e recuperação após morte do worker.

## Etapa 06 — Reprodução, replay e exportação

**Dependência:** sessão e cancelamento previsíveis. Partir de [PiperPlaybackAudio](Services/PetAi/PiperPlaybackAudio.cs) e [PiperPlaybackSession](Services/PetAi/PiperPlaybackSession.cs).

1. **06.1 — Definir o artefato da fala.** Vincular áudio, formato, prompt efetivo, voz, revisão e turno. O player, o medidor de animação, o replay e os botões de salvar devem ler o mesmo resultado concluído.
2. **06.2 — Reduzir cópias.** Medir memória durante falas longas. Comparar buffer em memória com arquivo temporário para áudio grande. Definir limites de bytes antes de acumular a resposta. Na exportação, escrever em temporário e publicar após o último byte.
3. **06.3 — Experimentar reprodução progressiva no Vulkan.** Introduzir primeiro como opção de benchmark. Testar frase curta e parágrafo longo com diferentes tamanhos de buffer. Medir pedido → primeiro PCM → primeiro avanço do dispositivo → fim, além de contar interrupções. Quando a geração é mais lenta que a fala, o tamanho do buffer muda diretamente a experiência.

**Aceite:** cancelar antes do primeiro bloco ou no meio da fala, parar duas vezes, perder o dispositivo e fechar a janela não deixam áudio tardio, WAV parcial publicado ou animação presa. Replay funciona sem nova inferência. **Decisão de promoção:** habilitar reprodução progressiva por padrão somente se reduzir a espera e passar na escuta sem cortes ou pausas inesperadas. **Reversão:** continuar com WAV completo.

### Resultado da Etapa 06

- O replay e a exportação do Fish local compartilham o WAV da fala concluída, identificado pelo motor, pela voz, pelo prompt efetivo e pelo turno. A reprodução e a exportação têm cursores independentes. Cancelar, parar ou falhar durante a reprodução preserva a última fala concluída.
- A exportação grava em um temporário no diretório de destino e publica o arquivo depois de escrever todos os bytes. O Vulkan e a Fish Audio API limitam a entrada a 64 MiB. Acima de 1 MiB, ou quando o tamanho HTTP é desconhecido, o buffer vai para um arquivo temporário. Em uma comparação controlada de escrita de 8 MiB, o buffer em memória alocou cerca de 8,38 MiB no heap gerenciado e o arquivo temporário alocou cerca de 0,34 MiB. Essa medição descreve os buffers do cliente, sem incluir RAM ou VRAM do motor.
- A medição de início usa o primeiro avanço de posição informado pelo dispositivo Windows. A reprodução progressiva fica restrita ao benchmark porque a frase curta apresentou interrupções. Isso preserva a reprodução contínua do WAV completo no app.

| WAV completo com a referência Panda | WAV recebido | Primeiro avanço | Fim da reprodução |
|---|---:|---:|---:|
| Máximo, frase curta, processo frio | 16,34 s | 16,40 s | 18,33 s |
| Máximo, frase curta, processo residente | 11,46 s | 11,50 s | 12,98 s |
| Máximo, parágrafo, processo residente | 52,22 s | 52,26 s | 59,14 s |
| Híbrido, frase curta, processo frio | 23,62 s | 23,69 s | 25,03 s |
| Híbrido, frase curta, processo residente | 29,37 s | 29,40 s | 31,18 s |

Todos os pedidos reutilizaram o perfil de referência já preparado. Houve uma execução por condição e a duração gerada variou. O teste progressivo por quadros iniciou a frase curta em 5,20 s, com duas faltas de áudio e 7,19 s de silêncio inserido. A geração do parágrafo por quadros foi interrompida após demorar mais de três minutos. O parágrafo com WAV completo no Híbrido também foi interrompido. O comando normal do Híbrido agora mede apenas a frase curta.

Para repetir, usar `--fish-playback-latency MaximumVulkan Panda` ou `--fish-playback-latency Hybrid Panda` na suíte do núcleo. `--fish-progressive-latency MaximumVulkan Panda` envia PCM progressivo por frases e testa búfer inicial de 250 e 1.500 ms.

## Etapa 07 — Telemetria do turno e diagnóstico

**Dependência:** iniciar a coleta na Etapa 00 e consolidar o painel após definir os eventos de sessão e reprodução. Reutilizar [InferenceRun](Services/PetAi/InferenceRun.cs) e [PetProcessRunner](Services/PetAi/PetProcessRunner.cs).

1. **07.1 — Correlacionar eventos.** Associar turno, execução, motor, voz e perfil a ASR, revisão, chat, síntese e reprodução. Usar relógio monotônico para durações e horário local para apresentação. Registrar erro nativo relevante antes do resumo HTTP, inclusive nos casos de HTTP 500.
2. **07.2 — Separar medições.** Ollama informa tokens quando disponíveis; Fish informa quadros e tempo do codec; Whisper informa segmentos. Distinguir `Play` solicitado do primeiro avanço do dispositivo. Exibir fonte e idade da última leitura de hardware. Tratar sensor ausente como indisponível.
3. **07.3 — Extrair a apresentação da coleta.** Atualizar o modal em lotes de um segundo e limitar o histórico. Preservar a posição de leitura, limpeza do log e acompanhamento da rolagem. Recolher o monitor não deve prejudicar a coleta ou a reprodução.

**Aceite:** intercalar duas operações, produzir saída fragmentada, limpar o histórico no meio da fala e induzir falha de worker. Deve ser possível descobrir qual execução falhou, em qual etapa, com qual perfil e qual foi o último diagnóstico. Conferir visualmente o painel com texto longo e sem sensores de temperatura. Comparar a latência com o painel aberto e fechado.

## Etapa 08 — Comparação final e liberação

| Frente | Execução | Evidência de aceite |
|---|---|---|
| Fluxo funcional | Gravar/importar → transcrever → revisar → perguntar → ouvir → exportar → reproduzir novamente. Repetir com leitura direta e com trecho selecionado. | A resposta e o áudio correspondem à revisão atual. Edição, cancelamento e fechamento funcionam em cada etapa. |
| Compatibilidade | Testar v1 e v2 do Piper, Panda e Acolhimento nos Fish locais, S2 Vulkan Máximo e híbrido. Exercitar Fish API por transporte simulado e integração remota apenas quando autorizada. | ID, referência, idioma, formato e destino conferem com o catálogo. |
| Qualidade vocal | Escuta cega A/B com as mesmas frases em PT-BR, várias tomadas e volume de reprodução comparável. Avaliar identidade do Panda, dicção, prosódia, cortes e leitura literal de tags. | Registrar a decisão do usuário por amostra. WAV tecnicamente válido não encerra a avaliação de identidade. |
| Desempenho e estabilidade | Repetir a matriz da Etapa 00, alternar perfis e executar uma sequência prolongada de falas. | Comparação por duração de áudio e por quadro; nenhuma reprodução tardia, vazamento crescente demonstrável ou falha recorrente sem diagnóstico. |
| Publicação e retorno | Liberar um adaptador ou perfil por vez. Registrar a configuração anterior e fazer um ensaio de retorno. | O app volta ao comportamento anterior com as mesmas vozes, referências, prompts e áudios salvos. |

### Validação prática por entrega

Executar os comandos a partir da raiz, no PowerShell. Usar uma pasta de saída separada quando o app estiver aberto. Os três primeiros comandos cobrem build, regressões do núcleo e janela WPF:

```powershell
dotnet build 'Maestrini Dev.csproj'
dotnet run --project Tests/PandaAi.Core/PandaAi.Core.Tests.csproj
dotnet run --project Tests/TaskNotes/TaskNotes.Tests.csproj -- --pet-voice-checks
```

Para uma alteração de sessão, hardware ou playback, acrescentar o teste correspondente:

```powershell
dotnet run --project Tests/PandaAi.Core/PandaAi.Core.Tests.csproj -- --fish-playback-recovery Panda
dotnet run --project Tests/PandaAi.Core/PandaAi.Core.Tests.csproj -- --fish-vulkan-hybrid-smoke Panda "$env:TEMP\panda-hibrido"
dotnet run --project Tests/PandaAi.Core/PandaAi.Core.Tests.csproj -- --ollama-stream-smoke
```

Para captura e ASR, a suíte WPF aceita `--pet-capture-integration` e `--pet-asr-integration <wav-inicial> <wav-substituto> <modelo-ggml>`. Usar duas gravações diferentes. Registrar separadamente testes aprovados, falhos e pulados por ausência de microfone, dispositivo de saída ou modelo. Mudanças no worker também exigem a suíte Python em `Tests/PandaAi.Core`, incluindo a integração Piper/eSpeak no ambiente que a disponibiliza. Antes da liberação, executar a validação do repositório em [Tests/Run-Validation.ps1](Tests/Run-Validation.ps1).

As etapas 04.1 a 04.4 podem ser verificadas pelos seguintes comandos da suíte WPF:

- `--pet-voice-checks` cobre leitura, seleção, resposta automática, cancelamento e Fish Audio API com HTTP simulado.
- `--pet-speech-integration` aciona **Ouvir** com Piper v1 e v2. Depois move o Vulkan para a primeira posição e aciona **Ouvir** no perfil Máximo, com a referência Panda, e a leitura automática no perfil Híbrido, com Panda − Acolhimento. Um player de teste consome o PCM e compara as amostras da síntese e do replay.
- `--pet-speech-wsl` aciona **Ouvir** com os modelos reais Fish 1.5 e Fish S2 no WSL.
- `--pet-speech-windows` aciona **Ouvir** usando a voz nativa em português do Windows.
