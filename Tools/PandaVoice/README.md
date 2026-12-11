# Pipeline local de voz do Panda

`perfil-v1.json` é o perfil de referência para inspecionar originais, preparar trechos, treinar Piper e exportar ONNX. Os parâmetros são validados antes de carregar os motores. Para ajustar valores, copie o perfil e passe o novo arquivo com `--perfil`. Perfis salvos na Etapa 01 recebem os valores padrão da seção `inspecao` no registro efetivo.

Execute a partir do WSL. Use o Python do ASR em `preparar` e o ambiente de treino do Piper, com a extensão de alinhamento compilada, em `treinar` e `exportar`.

```bash
ASR_PY="$HOME/AI-LAB/venvs/ia-base/bin/python"
CTC_PY="$HOME/AI-LAB/venvs/panda-align/bin/python"
PROSODY_PY="$HOME/AI-LAB/venvs/panda-prosody/bin/python"
TTS_PY="$HOME/AI-LAB/venvs/tts-piper/bin/python"
PIPER_PY="$HOME/AI-LAB/venvs/panda-piper-train/bin/python"
PIPELINE="Tools/PandaVoice/pipeline.py"

"$ASR_PY" "$PIPELINE" inspecionar --baseline "$BASELINE" --saida "$EXECUCOES"
"$ASR_PY" "$PIPELINE" segmentar --baseline "$BASELINE" --inspecao "$EXECUCAO_INSPECAO" \
  --modelo-asr "$SNAPSHOT_LOCAL_WHISPER" --saida "$EXECUCOES"
"$ASR_PY" "$PIPELINE" transcrever --baseline "$BASELINE" --segmentacao "$EXECUCAO_SEGMENTAR" \
  --modelo-a "$SNAPSHOT_WHISPER_MEDIUM" --modelo-b "$SNAPSHOT_WHISPER_SMALL" --saida "$EXECUCOES"
"$CTC_PY" "$PIPELINE" alinhar --segmentacao "$EXECUCAO_SEGMENTAR" --transcricao "$EXECUCAO_TRANSCRICAO" \
  --modelo-ctc "$SNAPSHOT_CTC_PORTUGUES" --saida "$EXECUCOES"
"$PROSODY_PY" "$PIPELINE" analisar-prosodia --segmentacao "$EXECUCAO_SEGMENTAR" --alinhamento "$EXECUCAO_ALINHAR" \
  --modelo-identidade "$MODELO_WESPEAKER_ONNX" --saida "$EXECUCOES"
"$CTC_PY" "$PIPELINE" classificar-emocao --segmentacao "$EXECUCAO_SEGMENTAR" --prosodia "$EXECUCAO_PROSODIA" \
  --modelo-emocao "$SNAPSHOT_EMOCAO" --saida "$EXECUCOES"
"$TTS_PY" "$PIPELINE" medir-fonetica --alinhamento "$EXECUCAO_ALINHAR" --saida "$EXECUCOES"
"$ASR_PY" "$PIPELINE" avaliar-qualidade --inspecao "$EXECUCAO_INSPECAO" --segmentacao "$EXECUCAO_SEGMENTAR" \
  --transcricao "$EXECUCAO_TRANSCRICAO" --alinhamento "$EXECUCAO_ALINHAR" --prosodia "$EXECUCAO_PROSODIA" \
  --emocao "$EXECUCAO_EMOCAO" --fonetica "$EXECUCAO_FONETICA" --saida "$EXECUCOES"
"$CTC_PY" "$PIPELINE" preparar-curadoria --gate "$EXECUCAO_GATE" --saida "$EXECUCOES"
"$CTC_PY" "$PIPELINE" reavaliar-curadoria --gate "$EXECUCAO_GATE" \
  --decisoes "$DECISOES_CURADORIA" --saida "$EXECUCOES"
"$ASR_PY" "$PIPELINE" construir-dataset --gate "$EXECUCAO_GATE" \
  --curadoria "$EXECUCAO_REAVALIAR" --saida "$EXECUCOES"
"$PIPER_PY" "$PIPELINE" treinar-benchmark --dataset "$EXECUCAO_DATASET/dataset" --baseline "$BASELINE" \
  --checkpoint-base "$CHECKPOINT_PIPER" --modelo-asr "$SNAPSHOT_LOCAL_WHISPER" \
  --python-asr "$ASR_PY" --python-piper "$TTS_PY" --saida "$EXECUCOES"
"$ASR_PY" "$PIPELINE" publicar-voz --benchmark "$EXECUCAO_BENCHMARK" \
  --aprovacao "$APROVACAO_MODELO" --saida "$EXECUCOES"
"$ASR_PY" "$PIPELINE" preparar --origem "$BASELINE/datasets/v1" \
  --modelo-asr "$SNAPSHOT_LOCAL_WHISPER" --saida "$EXECUCOES"
"$PIPER_PY" "$PIPELINE" treinar --dataset "$EXECUCAO_PREPARAR/dataset" \
  --checkpoint-base "$CHECKPOINT_PIPER" --saida "$EXECUCOES"
"$PIPER_PY" "$PIPELINE" exportar --treino "$EXECUCAO_TREINAR" --saida "$EXECUCOES"
```

Cada comando informa o caminho do seu `execucao.json`. `EXECUCAO_PREPARAR` e `EXECUCAO_TREINAR` são as pastas que contêm esses registros. A preparação recebe a cópia da v1 congelada na Etapa 00. O VAD configurado precisa corresponder ao manifesto histórico usado como entrada. A exportação grava o par ONNX e JSON apenas dentro da pasta da execução.

## Contratos v1

| Documento | Discriminador | Conteúdo |
|---|---|---|
| Perfil | `versao_contrato: 1` | Seções obrigatórias, com validação de chaves, tipos, limites e motores suportados |
| Dataset | `versao_contrato: 1`, `tipo: dataset-voz` | Taxa, VAD, gravações de validação e lista de trechos com origem, intervalos, texto, transcrições, destino e SHA-256 |
| Dataset da curadoria | `versao_contrato: 2`, `tipo: dataset-voz` | Versão por conteúdo, evidências, estado de disponibilidade, partições por gravação e hashes dos WAVs aprovados |
| Execução | `versao_contrato: 1`, `tipo: execucao-voz` | Etapa, horários UTC, status, perfil efetivo, versões, hashes, entradas e artefatos |
| Inspeção | `versao_contrato: 1`, `tipo: inspecao-acustica-voz` | Resultados por original e por canal, alertas, bloqueios, métodos e versões do FFmpeg |
| Segmentação | `versao_contrato: 1`, `tipo: segmentacao-voz` | Regiões VAD, limites de palavras, candidatos, verificações, trechos e descartes por original |
| Transcrição | `versao_contrato: 1`, `tipo: consenso-transcricao-voz` | Roteiro original, referência ao ASR bruto por passe, textos normalizados, texto para treino quando houver consenso e motivos de revisão |
| Alinhamento | `versao_contrato: 1`, `tipo: alinhamento-forcado-voz` | Hipóteses, limites confirmados por palavra, confiança, intervalos sem cobertura e texto livre do CTC sem correspondência |
| Prosódia | `versao_contrato: 1`, `tipo: prosodia-identidade-voz` | Contorno de F0, energia, ritmo, pausas, similaridade de locutor e alertas por trecho |
| Emoção | `versao_contrato: 1`, `tipo: classificacao-emocional-voz` | Escores por janela, sugestão acústica, estilos prosódicos, indicações da origem e motivos de revisão |
| Fonética | `versao_contrato: 1`, `tipo: cobertura-fonetica-voz` | Inventário, contagens por subconjunto, variantes, palavras prevendo cada som e limites de palavra |
| Quality Gate | `versao_contrato: 1`, `tipo: quality-gate-voz` | Decisão, motivos, métricas, identidade do WAV e texto liberado por trecho |
| Curadoria | `versao_contrato: 1`, tipos `fila-curadoria-voz`, `decisoes-curadoria-voz` e `curadoria-voz` | Fila de escuta, decisões vinculadas ao WAV e ao Gate, resultado reavaliado |

O treino usa o manifesto como fonte do texto e verifica os hashes dos WAVs e a separação por gravação. A exportação exige registro de treino concluído e confere os hashes do checkpoint e da configuração Piper antes de exportar. Falhas ficam registradas com status `falhou`.

## Inspeção acústica

O comando usa NumPy, FFprobe e FFmpeg. Confere o inventário da Etapa 00, decodifica os originais em memória na taxa e nos canais de origem e gera `qualidade.json` e `qualidade.csv`. O JSON preserva resultados por canal e intervalos de dropouts suspeitos. O CSV resume os piores valores de cada clipe para triagem. A taxa diferente da taxa TTS fica registrada como conversão necessária.

Hash divergente, falha de leitura, duração incompatível e silêncio digital integral bloqueiam o clipe no relatório. O resultado global da execução indica se o relatório foi produzido. Consulte o status de cada clipe para decidir se pode seguir. As leituras de SNR e dropout são heurísticas, o limite de clipping é aplicado ao PCM decodificado e a profundidade de bits de PCM fica vazia para MP3. A reverberação fica para escuta. Nenhum ganho, filtro, reamostragem ou restauração é gravado nos originais.

Rode os testes no ambiente do ASR com `python -m unittest discover -s Tests/PandaAi.Core -p 'test_voice*.py'`.

## Segmentação inteligente

`EXECUCAO_INSPECAO` aponta para a pasta da Etapa 02 com `execucao.json` e `qualidade.json`. O comando confere a integridade e a cobertura do inventário, usa VAD Silero com limiar 0,35 por padrão e procura pausas de pelo menos 300 ms. Entre palavras, preserva 200 ms após a anterior e 120 ms antes da seguinte. Pontuação e duração orientam a escolha entre cortes elegíveis. A duração preferencial nunca força um corte.

Cada trecho proposto é transcrito separadamente e comparado palavra por palavra com a transcrição integral da gravação. Divergências ou tempos de palavras inválidos preservam a gravação inteira. A transcrição automática valida apenas o texto que o ASR reconheceu. A conferência fonética pertence à etapa de alinhamento.

O relatório `segmentacao.json` registra intervalos em amostras no formato `[início, fim)`, com a taxa de origem de cada arquivo. Registra candidatos rejeitados e contabiliza separadamente descartes físicos e originais bloqueados pela inspeção. Os WAVs em ponto flutuante preservam a taxa, os canais e as amostras do PCM decodificado. Os resultados da Etapa 03 são artefatos intermediários. O dataset já publicado continua a ser reproduzido pelo comando `preparar`.

## Transcrição e consenso

`EXECUCAO_SEGMENTAR` aponta para o diretório da Etapa 03. O comando valida o manifesto e os hashes dos WAVs, exige dois checkpoints locais distintos e transcreve cada WAV com ambos. Os passes usam o mesmo perfil de ASR, sem usar texto do outro passe. `asr-bruto.jsonl` preserva o texto, tempos e confiança que cada modelo retornou. O relatório `transcricao.json` registra os hashes dos modelos e aponta para as entradas desse arquivo pelo trecho e pelo passe. `revisao.csv` resume os casos para triagem.

WER, CER e MER entre passes usam A como referência e B como hipótese, com contagem de inserções, remoções e substituições. O roteiro é comparado à concatenação dos trechos do original e pode divergir da fala real. Equivalências explícitas como `dez` e `10` entram na normalização. Divergências lexicais, pontuação, ausência de roteiro e indícios de baixa evidência acústica deixam `training_text` vazio e pedem revisão. A confiança do alinhamento fica pendente até a Etapa 05.

Para retomar uma execução interrompida, repita o comando com `--retomar "$EXECUCAO_INTERROMPIDA"` depois que o processo anterior tiver parado. A retomada confere o perfil e os hashes das entradas, reaproveita os registros brutos e grava uma nova execução.

## Alinhamento forçado

O comando `alinhar` valida as execuções de segmentação e de transcrição e lê um snapshot local Wav2Vec2 para português com pesos Safetensors, configuração e vocabulário. O ambiente precisa de PyTorch, Transformers, NumPy e SciPy. O snapshot usado na validação foi `jonatasgrosman/wav2vec2-large-xlsr-53-portuguese@fc5de7b7c6c8972dc9fb72242eba23c0ef97ed85`. [Ficha do modelo](https://huggingface.co/jonatasgrosman/wav2vec2-large-xlsr-53-portuguese)

O caminho CTC é forçado sobre cada hipótese de texto. O pipeline usa o texto de treino quando disponível e conserva as hipóteses lexicais distintas nos casos em revisão. Os limites confirmados são crescentes e ficam dentro do WAV. As propostas com evidência insuficiente ficam sem limites confirmados. A confiança é heurística e usa a emissão dos caracteres e o apoio da leitura CTC livre. O motor produz intervalos de palavras a partir de caracteres.

`alinhamento.json` registra trechos completos, parciais e sem alinhamento, além das alternativas, dos intervalos sem cobertura e do deslocamento de cada WAV no áudio de origem. Parte dos intervalos sem cobertura corresponde a pausas naturais. `palavras.csv` permite triagem por trecho, hipótese, palavra e motivo.

## Prosódia e identidade vocal

`analisar-prosodia` verifica os hashes dos WAVs e o vínculo entre alinhamento e segmentação. O SwiftF0 preserva o contorno vozeado que passa pelos limiares de frequência, confiança e energia. Energia é medida em dBFS. Pausas são intervalos de baixa energia, com bordas separadas das pausas internas. O ritmo usa a contagem de palavras da hipótese principal se a cobertura do alinhamento atingir o mínimo configurado.

O WeSpeaker ResNet34 via sherpa-onnx mede similaridade cosseno em relação às sete gravações de referência configuradas no perfil. Cada origem tem o mesmo peso no centro de referência e a própria gravação fica fora da sua comparação. A pontuação é relativa ao corpus e ao modelo. [Checkpoint ONNX distribuído pelo sherpa-onnx](https://huggingface.co/csukuangfj/speaker-embedding-models)

`prosodia.json` inclui contornos, intervalos e alertas. `prosodia.csv` resume os resultados de triagem. O detector de outliers usa mediana e MAD por gravação, com piso de escala por métrica. Os alertas encaminham trechos para escuta e preservam todos os áudios.

## Classificação emocional

`classificar-emocao` valida os hashes dos WAVs e o vínculo com a prosódia. Usa um snapshot local Wav2Vec2 de classificação acústica com pesos Safetensors. O modelo foi treinado em inglês. Seus escores são sinais para triagem e ainda carecem de calibração e escuta em português brasileiro. [Ficha do classificador](https://huggingface.co/Dpngtm/wav2vec2-emotion-recognition)

As janelas cobrem o trecho inteiro e os escores são ponderados pela duração. Janelas curtas ou silenciosas são marcadas sem previsão. Escores baixos, classes próximas, transições e divergências com as indicações da gravação pedem revisão. Títulos de origem registram pistas como sussurro, ironia e grito. Os estilos prosódicos medidos vêm de energia, pausas, ritmo e registro de F0. Esses dois campos são independentes da classe emocional.

`emocao.json` preserva as evidências por janela. Se uma classe exceder a fração configurada do corpus, os trechos dessa classe sem indicação compatível da origem entram em revisão. A planilha `revisao-emocional.csv` resume os resultados por trecho e pode ser filtrada pelo status `revisao`.

## Cobertura fonética

`medir-fonetica` confere o relatório de alinhamento e usa o eSpeak do Piper com a voz `pt-br`. Mede três conjuntos, todo o texto principal, as palavras alinhadas e as palavras alinhadas nos trechos com consenso textual. O perfil sinaliza baixa representação abaixo de 10 ocorrências ou de 3 gravações distintas.

O inventário de referência cobre 31 unidades, incluindo vogais orais e nasalizadas e o `x` como representação do R forte previsto pelo motor. As africadas `tʃ` e `dʒ` contam para `t` e `d` no inventário principal e ficam também registradas como variantes. [Referência fonética de português brasileiro](https://www2.iel.unicamp.br/webdocs/iel/site/docentes/plinio/BarbosaAlbano.pdf)

Os símbolos são previstos por palavra isolada. O alinhamento situa a palavra, enquanto a pronúncia real, os limites de fonemas e os efeitos entre palavras exigem evidência adicional. `cobertura-fonetica.json` guarda os símbolos e exemplos por trecho. `cobertura-fonetica.csv` permite filtrar as unidades ausentes ou pouco representadas.

## Quality Gate

`avaliar-qualidade` confere os hashes dos relatórios, a linhagem entre execuções, a cobertura das evidências e o hash de cada WAV. Decisões usam a seção `quality_gate` do perfil. Os limites e a aplicação dos alertas acústicos, prosódicos, emocionais, fonéticos e CTC podem ser ajustados ali.

- `rejeitado` indica falha de integridade, inspeção bloqueada, ausência de fala transcrita, limites de palavra inválidos ou alinhamento abaixo do limiar de rejeição.
- `revisao` indica uma pendência recuperável, como divergência de transcrição, duração fora da faixa preferencial ou incerteza emocional.
- `aprovado` libera `texto_treino` após todas as verificações aplicáveis.

O JSON registra todos os motivos, inclusive quando a rejeição tem prioridade. O CSV permite triagem por decisão e motivo. A baixa cobertura fonética é registrada por trecho e fica informativa no perfil padrão. A decisão de revisão fica disponível para a curadoria, e esta etapa grava apenas relatórios no diretório da execução.

## Curadoria por escuta

Abra `escuta.html` na pasta gerada, mantendo o HTML na posição original para carregar os WAVs da segmentação. O formulário reúne áudio, as duas transcrições brutas, roteiro integral, rascunho editável e motivos do Gate. Ouça o trecho, escolha a decisão e informe o nome do revisor e a justificativa. Se o texto mudou lexicalmente, use **Corrigir texto**. Use **Exportar decisões** para obter o arquivo passado em `--decisoes`. A fila permite exportações parciais.

A reavaliação valida o hash do Gate, o hash do WAV e a confirmação de escuta. Mudanças lexicais refazem o alinhamento CTC com o mesmo snapshot da Etapa 05. A reavaliação reaplica a política original do Gate e mantém os bloqueios objetivos. Ela registra o texto revisado e separa o histórico de decisão dos relatórios de ASR. O comando sem `--decisoes` reavalia com as evidências disponíveis e contabiliza a escuta pendente.

## Dataset versionado

`EXECUCAO_REAVALIAR` aponta para a pasta de uma reavaliação concluída. `construir-dataset` verifica o vínculo com o Gate, o manifesto da segmentação e os hashes dos WAVs aprovados. A chave de separação é o SHA-256 da gravação original, inclusive quando nomes distintos apontam para o mesmo áudio. O perfil define a semente e as proporções por gravação, com alvo padrão de 80% para treino, 10% para validação e 10% para teste.

O estado `pronto` exige ao menos três gravações aprovadas e gera `train.csv`, `validation.csv`, `test.csv` e os WAVs em PCM16 mono na taxa do perfil. O Piper consome os registros de treino e validação. A partição de teste fica reservada para avaliação.

O estado `sem_aprovados` ou `origens_insuficientes` gera apenas o manifesto de diagnóstico, com as três partições vazias. O treino rejeita esses estados antes de carregar o modelo. A versão do dataset é o SHA-256 do conteúdo do manifesto, com hashes de entrada e saída, e se mantém em reconstruções com as mesmas evidências e parâmetros.

## Treino versionado e benchmark

`treinar-benchmark` exige o manifesto v2 da Etapa 11. Com dataset pronto, usa `train` no ajuste e `validation` para escolher o checkpoint com menor `val_mel`. O ONNX, a configuração e o manifesto com receita e hashes ficam na pasta da execução.

O benchmark usa somente os textos da partição `test` para gerar as mesmas falas com o candidato e com as cópias congeladas da v1 e da v2. O mesmo ASR local calcula WER e CER agregados por total de unidades de referência. O RTF mede o tempo do worker do Piper em relação à duração do áudio e inclui a inicialização. Os WAVs pareados ficam em `amostras/` para escuta.

O relatório `benchmark.json` sinaliza quando uma gravação de teste já aparece no corpus histórico da v1 ou no treino ou validação da v2. A separação da partição de teste vale para o candidato. Timbre e naturalidade exigem escuta.

Quando o manifesto informa `sem_aprovados` ou `origens_insuficientes`, o comando aceita apenas `--dataset`, `--baseline` e `--saida`. Nesses casos, o relatório fica bloqueado e registra que nenhum treino ou teste foi executado.

## Publicação de uma versão no app

`publicar-voz` verifica a versão, o SHA-256 dos artefatos e a aprovação explícita vinculada ao benchmark comparativo. A aprovação é um JSON com `tipo` igual a `aprovacao-modelo-voz`, `versao_contrato` igual a `1`, `decisao` igual a `aprovado` ou `rejeitado`, `versao_modelo`, `benchmark_sha256`, `responsavel` e `justificativa`. Use a versão do candidato do relatório e o SHA-256 do arquivo `benchmark.json`. Pode executar o comando sem `--aprovacao` para registrar o bloqueio sem alterar a pasta do app.

O destino padrão é a pasta `Brasil` da instalação local do Piper. Com `--destino`, pode usar outro caminho absoluto no WSL que termine em `Brasil` e corresponda à pasta usada no Windows. A publicação move o pacote completo para `Brasil/versoes/pt_BR-panda-v-<id>`. O app verifica o recibo, o ONNX e a configuração antes de listar a voz versionada. O processo WSL também verifica os hashes antes da síntese.

Para usar uma versão publicada, escolha **Voz natural (WSL) → Brasil → Atualizar vozes**. As vozes legadas continuam com seus nomes e caminhos. Repetir a publicação do mesmo pacote retorna `ja_publicado` e a colisão com outro pacote interrompe a publicação.
