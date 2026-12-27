# Pergunte ao Maestro IA

## Uso

No painel de karaokê, abra **Pergunte ao Maestro IA…** e clique em **Gerar resumo**. A janela recebe os dados da mesa automaticamente. Quando aberto pelo tutor, usa o áudio original se disponível; caso contrário, prepara um WAV temporário da mesa, sem alterar a reprodução. **Selecionar música…** continua disponível para trocar o áudio explicitamente.

A janela oferece os quatro tópicos: tipo de música e estética, contexto histórico, curiosidades e avaliação musical. A letra reconhecida completa, acordes já analisados, título, artista, autores, álbum, instrumentos identificados pelos nomes das faixas e relatórios já disponíveis de ritmo, estrutura e loudness entram no contexto quando existem. Acordes, andamento e identificação ausentes não são inventados. Nomes de stems não são prova automática de instrumentação.

Importe as fichas usando **Importar fichas JSON…** na biblioteca (vários arquivos) ou **Importar ficha desta música (JSON)…** na janela do Maestro (vínculo explícito). A base local fica em `%LOCALAPPDATA%\Panda\Maestro\Referencias`. A consulta é automática por songId ou título/artista normalizados; títulos com gravações ambíguas não são vinculados silenciosamente. A seleção explícita da ficha preenche os dados de identificação, autores e álbum sem digitação.

O contexto manual é opcional e complementa os dados existentes. O aplicativo registra as fontes e seus fatos, mas não verifica os links automaticamente nem faz busca geral de artigos na internet. Estados pendente, confirmado, divergente e descartado são preservados; fatos descartados são retirados do prompt. Fichas inteiramente pendentes recebem uma indicação explícita no tópico histórico. As citações usam `[songId:sourceId]`; referências desconhecidas na resposta são recusadas.

A consulta opcional **Buscar no MusicBrainz…** acrescenta uma fonte externa de metadados ao fluxo. Ela exige escolher a gravação e a edição, salva os dados como pendentes e mantém letra e áudio locais. Consulte [MusicBrainz no Maestro](MUSICBRAINZ.md). A consulta de links arbitrários e a busca geral de artigos continuam fora deste fluxo.

Sem contexto histórico nem ficha correspondente, o tópico informa que não há informação confirmada disponível. Sem dados de estilo ou instrumentos, o modelo deve explicitar a limitação. A avaliação utiliza os resultados existentes, identificando origem e incerteza, sem simular audição pelo modelo textual.

**Refazer análise** força nova inferência. **Cancelar** interrompe a tarefa; fechar a janela também cancela. O aplicativo lê o arquivo e não modifica o áudio nem os ajustes da mesa.

## Inventário local observado

- Ollama: `qwen3:8b`, 8,2 bilhões de parâmetros, Q4_K_M, arquivo de aproximadamente 5,2 GB.
- Ollama: `qwen3:4b`, 4 bilhões de parâmetros, Q4_K_M, arquivo de aproximadamente 2,5 GB.
- CPU: AMD Ryzen 9 7900, 12 núcleos; memória física observada: 33.407.700.992 bytes, aproximadamente 31,1 GiB.
- GPUs reportadas pelo Windows: AMD Radeon integrada e AMD Radeon RX 580 2048SP. No teste de inferência, `ollama ps` informou execução em CPU para o 8B. A configuração não força uma GPU nem modifica o servidor do usuário.

Os dois modelos declararam `completion`, `tools` e `thinking`; não declararam entrada de áudio. O Maestro envia um relatório textual do áudio, não um anexo de áudio que o modelo supostamente ouviria.

## Configuração inicial

O 8B é selecionado por padrão, priorizando capacidade do modelo entre os dois instalados. O usuário pode selecionar 4B para reduzir a espera. A escolha não resulta de um benchmark amplo de qualidade musical.

- Contexto: dimensionado entre 4096 e 32768 tokens conforme os dados disponíveis. O prompt de dados completo tem limite de 60 KB UTF-8; excesso gera uma mensagem sem cortar silenciosamente a letra ou enviar contexto parcial. O contexto manual aceita até 3000 caracteres.
- Resposta: até 1100 tokens, quatro campos obrigatórios e até 700 caracteres por campo.
- Temperatura: 0,2; modo de pensamento desativado; permanência do modelo: 2 minutos.
- Limite de geração: 5 minutos; fila e telemetria utilizam a infraestrutura de inferência existente.
- `MAESTRINI_MAESTRO_MODEL` permite definir explicitamente um modelo instalado, independentemente do modelo usado pelo pet/tutor. A porta local reutiliza `MAESTRINI_OLLAMA_PORT`.

O programa não baixa modelos. Modelos removidos ou sem capacidade de geração de texto não podem ser selecionados a partir da lista local.

## Medições e cache

O leitor percorre toda a gravação em blocos, sem carregar a música inteira em RAM. Mede duração, taxa de amostragem, canais, pico em dBFS, RMS em dBFS, percentual de amostras de amplitude menor que 0,001 e energia por décimo da gravação.

Essas medições não identificam gênero ou instrumentos. RMS não é LUFS; percentual de amostras pequenas não é duração exata de silêncio; amplitude digital não determina o volume percebido. Resultados do LLM continuam sendo comentários automáticos e podem conter interpretações equivocadas.

Os resumos ficam em `%LOCALAPPDATA%\Panda\Maestro\Resumos`. A identidade do cache inclui o conteúdo do áudio, título, artista, contexto musical completo, fichas consultadas, nome e digest do modelo, configuração e versão do contrato. Alterar uma ficha, letra ou análise invalida o cache. Arquivos de cache inválidos são regenerados. O botão de refazer ignora o cache sem destruir o resumo anterior se a nova geração falhar.

## Validação

Testes automatizados cobrem leitura integral do áudio, variação ao longo da gravação, seleção dos modelos instalados, quatro campos obrigatórios, recusa de respostas incompletas, cancelamento, histórico ausente e invalidação/reutilização do cache.

Também foram executadas consultas reais aos dois modelos locais com um sinal técnico sintético, sem conteúdo musical protegido. Na primeira rodada, o 8B levou 36,5 segundos e o 4B 24,0 segundos. Esses tempos incluem carregamento e geração desse exemplo; não estimam o tempo de análise de uma música específica. O teste revelou interpretações imprecisas de níveis digitais, motivando instruções adicionais sobre limites das medições antes da rodada final.

Na rodada final, com as instruções ampliadas, o 8B levou 26,6 segundos e o 4B 17,8 segundos. Ambos preencheram os quatro campos e atenderam aos limites estruturais. A geração foi validada tecnicamente; estilo, história e qualidade artística não foram validados em um repertório real nesta comparação.

## Continuidade

A detecção independente de acordes e a integração com SongChart continuam descritas no planejamento anterior. Ainda não foram ligadas ao Maestro.

O pacote .panda transporta `maestro.summary.json` e o documento opcional `maestro.context.json`, identificados pelo manifesto. Preservam os quatro tópicos, título, artista, autores, modelo, data, medições, contexto musical, fichas e fontes consultadas. O contexto pode viajar mesmo antes de gerar o resumo. Na importação, o painel mostra os tópicos e fontes sem chamar o Ollama nem exigir o arquivo completo original. As fichas do pacote ficam vinculadas à música, sem sobrescrever automaticamente a base global. Reexportar preserva os documentos; pacotes antigos continuam abrindo.

A biblioteca no painel do karaokê lista os arquivos .panda diretamente na pasta escolhida, lembra a última pasta e permite atualizar a lista e carregar a seleção com duplo clique. A listagem não extrai nem analisa todos os pacotes: a importação ocorre ao abrir uma música. O botão de importação continua aceitando .zip.

Para montar o contexto documental e importar JSON, consulte [Base de referências do Maestro](BASE-DE-REFERENCIAS-MAESTRO.md). A ficha fornecida de Fuel foi preservada em `exemplos/fuel.referencia.json`, com os fatos pendentes de revisão.

API de referência: [chat do Ollama](https://docs.ollama.com/api/chat), [modelos instalados](https://docs.ollama.com/api/tags) e [saída estruturada](https://docs.ollama.com/capabilities/structured-outputs).
