# Relatório de Fluxo, Abas, Agrupamentos, Botões e Campos — MusicTutor (`Panda · Tutor de Violão`)

Este documento descreve exclusivamente os agrupamentos, abas, subseções internas, campos, botões, opções, tabelas, modais e o fluxo de navegação do **MusicTutor** (`Panda · Tutor de Violão`).

---

## 1. Pontos de Entrada no Pet (Área de Trabalho)

- **Menu de contexto do Pet → `Tutor de Violão`**: abre ou traz para o primeiro plano a janela principal **Panda · Tutor de Violão**.
- **Interação direta na cabeça do Pet (duplo clique)**: abre ou ativa a janela principal **Panda · Tutor de Violão**.

---

## 2. Janela Principal: `Panda · Tutor de Violão` — Controles Globais

### 2.1 Agrupamento: Entrada de Áudio (44.1 kHz Mono)
- **Microfone** *(lista suspensa)*: seleciona o dispositivo de entrada de áudio.
- **Atualizar** *(botão)*: recarrega a lista de dispositivos de entrada disponíveis.
- **Nível de entrada** *(indicador somente leitura, escala de 0 a 1)*: mostra a intensidade atual do sinal captado.
- **Status do áudio** *(campo informativo somente leitura)*: exibe o estado da gravação ou o arquivo WAV carregado.

### 2.2 Agrupamento: Captura e Execução de Análise
- **Gravar Violão** *(botão)*: inicia a gravação de áudio pelo microfone selecionado.
- **Parar** *(botão)*: encerra a gravação em andamento.
- **Abrir WAV** *(botão)*: abre o diálogo de seleção de arquivo `.wav`.
- **Modo de análise** *(lista suspensa)*:
  - `Completo (Tudo)` *(afinação, acordes e Basic Pitch no mesmo áudio)*
  - `Somente Afinação` *(SwiftF0 e PESTO)*
  - `Somente Acordes` *(Chordino e BTC)*
  - `Transcrição (Basic Pitch)` *(notas de instrumentos, como guitarra e violão)*
  - `Transcrição (Piano)` *(analisa ritmo e depois estima notas e pedal do piano)*
- **Corda alvo** *(lista suspensa)*: define a corda esperada na afinação (`Auto`, `E2`, `A2`, `D3`, `G3`, `B3`, `E4`).
- **Analisar** *(botão)*: executa a análise conforme o modo selecionado.
- **Cancelar** *(botão)*: interrompe a operação de análise em andamento.
- **Verificar Motores** *(botão)*: verifica a disponibilidade dos motores de áudio e IA.

### 2.3 Agrupamento: Quantização e Estrutura de Sistemas
- **Quantização** *(lista suspensa)*: define a grade aplicada na transcrição, prévia e exportação da partitura:
  - `Auto · piano 1/16`
  - `Desativada`
  - `1/1 · semibreve`
  - `1/2 · mínima`
  - `1/4 · semínima`
  - `1/8 · colcheia`
  - `1/16 · semicolcheia`
  - `1/32 · fusa`
  - `1/64 · semifusa`
- **Total de sistemas** *(campo de texto numérico, até 3 caracteres)*: define a quantidade total de sistemas da partitura (em branco usa distribuição automática).

### 2.4 Agrupamento: Perfil IA e Base de Conhecimento
- **Perfil IA** *(lista suspensa)*: seleciona um perfil salvo de parâmetros dos motores de IA.
- **Nome do novo perfil IA** *(campo de texto)*: informa o nome para salvar os parâmetros atuais como novo perfil.
- **Salvar perfil** *(botão)*: grava o perfil com o nome informado.
- **Padrões IA** *(botão)*: restaura todos os parâmetros de IA para os valores de fábrica.
- **Base de Conhecimento (RAG)…** *(botão)*: abre o modal **Panda · Base de Conhecimento Musical (RAG por Música)**.

### 2.5 Rodapé da Janela Principal
- **Status** *(campo informativo somente leitura)*: exibe mensagens de progresso, confirmações, avisos e erros das operações.

---

## 3. Abas da Janela Principal (`Panda · Tutor de Violão`)

### 3.1 Aba: `Afinador (SwiftF0 + PESTO)`

#### Subseção recolhível: Parâmetros do Motor IA e Descrições (Pré-filtro, SwiftF0, PESTO) *(inicialmente recolhida)*
- **Predefinições rápidas** *(botões)*: **Padrão**, **Baixo / afinação grave**, **Ambiente ruidoso**.
- **Motor offline** *(lista suspensa)*: `SwiftF0 + PESTO`, `Somente SwiftF0`, `Somente PESTO`.
- **Filtro passa-altas** *(caixa de seleção)*: ativa ou desativa a atenuação de graves antes do SwiftF0/PESTO.
- **Corte (Hz)** *(campo de texto numérico)*: frequência de corte do filtro passa-altas (`15–300 Hz`).
- **Ordem** *(campo de texto numérico)*: ordem Butterworth (`1–8`).
- **F0 Mín (Hz)** *(campo de texto numérico)*: menor fundamental aceita no pós-filtro (`20–500 Hz`).
- **F0 Máx (Hz)** *(campo de texto numérico)*: maior fundamental aceita (até `5000 Hz`).
- **Confiança SwiftF0** *(campo de texto numérico)*: confiança mínima (`0,01–0,99`).
- **Confiança PESTO** *(campo de texto numérico)*: confiança mínima (`0,01–0,99`).
- **Passo PESTO (ms)** *(campo de texto numérico)*: resolução temporal (`5–100 ms`; padrão `10 ms`).

#### Subgrupo: Afinador Ao Vivo e Leituras
- **Iniciar Afinador Ao Vivo** *(botão)*: inicia ou interrompe a detecção de afinação em tempo real.
- **Sensibilidade do afinador ao vivo** *(lista suspensa)*: `Ao vivo · notas suaves`, `Ao vivo · padrão`, `Ao vivo · ambiente ruidoso`.
- **Corda** *(indicador somente leitura)*: exibe a corda detectada.
- **Detectado (Hz) e Desvio (cents)** *(indicador somente leitura)*: exibe frequência e desvio em cents.
- **Medidor de desvio** *(indicador somente leitura de `-50` a `+50` cents)*: exibe a posição entre `-50 cents (baixo)`, `0 (afinado)` e `+50 cents (alto)`.
- **Ação** *(indicador somente leitura)*: orienta o ajuste da corda.
- **Aviso de oitava** *(indicador condicional somente leitura)*: exibido quando há possível erro de oitava (2º harmônico detectado).

#### Subgrupo: Detalhes da afinação
- **Detalhes comparativos** *(campo de texto multilinha somente leitura)*: apresenta o detalhamento das estimativas SwiftF0 e PESTO.

---

### 3.2 Aba: `Acordes & Harmonia (Chordino + BTC)`

#### Subseção recolhível: Parâmetros do Motor IA e Descrições (Chordino, BTC-170, Sumarizador) *(inicialmente recolhida)*
- **Predefinições rápidas** *(botões)*: **Padrão**, **Acordes de passagem**, **Cifra estável**.
- **Motor offline** *(lista suspensa)*: `Chordino + BTC`, `Somente Chordino`, `Somente BTC`.
- **Duração mín. acorde (s)** *(campo de texto numérico)*: filtro mínimo de duração (`0,05–3,0 s`).
- **Unificar consecutivos** *(caixa de seleção)*: junta segmentos idênticos seguidos.
- **Confiança mín. tom** *(campo de texto numérico)*: confiança mínima (`0,10–0,95`) para estimar a tonalidade.
- **Chordino** *(lista suspensa)*: `simplechord`, `chordnotes`.
- **Vocabulário BTC** *(lista suspensa)*: `auto`, `170 (Ampliado)`, `25 (Maior/Menor)`.
- **Tol. final BTC** *(campo de texto numérico)*: margem em frames no fim do áudio (`0–10`).

#### Subgrupo: Resultado harmônico e comparativo
- **Tonalidade estimada** *(campo informativo somente leitura)*: exibe a tonalidade identificada.
- **Sequência de acordes** *(campo de texto multilinha somente leitura)*: lista os acordes sumarizados.
- **Comparativo bruto (Chordino vs. BTC-170)** *(campo de texto multilinha somente leitura)*: compara as saídas brutas dos dois motores.

---

### 3.3 Aba: `Ritmo`

#### Subgrupo: Análise rítmica, checkpoint e exportação
- **Analisar ritmo** *(botão)*: executa a análise rítmica do áudio atual.
- **Entrada para análise rítmica** *(lista suspensa)*: `Áudio direto`, `Percussão (HPSS)`.
- **Escolher checkpoint…** *(botão)*: abre o diálogo para selecionar arquivo de checkpoint `.ckpt`.
- **Verificar checkpoint** *(botão)*: valida o checkpoint configurado.
- **Verificar ambiente** *(botão)*: verifica as dependências do ambiente rítmico.
- **Exportar guia de cliques…** *(botão)*: abre o diálogo para salvar a guia de cliques em `.wav`.
- **Exportar relatório JSON…** *(botão)*: abre o diálogo para salvar o relatório de análise em `.json`.
- **Ouvir com cliques** *(botão)*: reproduz o áudio acompanhado pelos cliques detectados.
- **Pausar prévia** *(botão)*: pausa a prévia rítmica.
- **Parar prévia** *(botão)*: interrompe a prévia rítmica.
- **Campos informativos somente leitura**: status do checkpoint, resultado da verificação do checkpoint, status do ambiente, resumo rítmico, status da guia de cliques e status da exportação do relatório JSON.

#### Subgrupo: Posição atual e marcação rápida
- **Posição atual na gravação original** *(indicador somente leitura)*: mostra o instante atual durante a reprodução.
- **Marcar início aqui** *(botão)*: define o início da prévia na posição atual.
- **Marcar fim aqui** *(botão)*: define o fim do loop na posição atual.

#### Subgrupo: Ajustes de estudo
- **Nome do ajuste de estudo** *(lista suspensa editável; padrão `Padrão`)*: seleciona ou informa o nome do ajuste de estudo.
- **Listar ajustes** *(botão)*: lista os ajustes salvos para o áudio atual.
- **Salvar ajuste de estudo** *(botão)*: salva os parâmetros atuais de estudo.
- **Carregar ajuste de estudo** *(botão)*: aplica o ajuste selecionado.
- **Renomear…** *(botão)*: abre o modal **Renomear ajuste de estudo**.
- **Excluir…** *(botão)*: abre a confirmação **Excluir ajuste de estudo** (`Sim` / `Não`).
- **Exportar ajustes…** *(botão)*: abre o diálogo para exportar backup de ajustes (`.json`).
- **Importar ajustes…** *(botão)*: abre o diálogo para importar backup de ajustes (`.json`).
- **Status dos ajustes de estudo** *(campo informativo somente leitura)*: informa o resultado das operações de ajuste.

#### Subgrupo: Controles de prévia, loop, velocidade e cliques
- **Início da prévia** *(controle deslizante em segundos + leitura numérica)*: define o ponto inicial da prévia.
- **Repetir trecho** *(caixa de seleção)*: ativa o loop entre início e fim.
- **Fim** *(controle deslizante em segundos + leitura numérica)*: define o ponto final do trecho repetido.
- **Contagem inicial (4)** *(caixa de seleção)*: toca quatro cliques antes do início da prévia.
- **Velocidade da prévia** *(lista suspensa)*: `100% · original`, `85%`, `75%`, `60%`.
- **Volume dos cliques** *(controle deslizante de `0%` a `200%`, padrão `80%` + leitura percentual)*: ajusta o volume dos cliques.

#### Subgrupo: Loudness
- **Medir loudness** *(botão)*: mede a intensidade sonora integrada do áudio.
- **Resultado do loudness** *(campo informativo somente leitura)*: exibe os valores medidos.

#### Subgrupo: Parâmetros manuais na exportação da partitura
- **BPM (semínima)** *(campo de texto numérico)*: define andamento manual para exportação (em branco usa o automático).
- **Compasso** *(campo de texto, ex.: `6/8`)*: define fórmula de compasso manual (em branco usa a automática).

#### Subseção recolhível: Parâmetros do Motor IA e Descrições (Beat This!, Onsets, Ruptures) *(inicialmente recolhida)*
- **Predefinições rápidas** *(botões)*: **Padrão**, **Pulso constante**, **Rubato**.
- **DBN (regularizar batida)** *(caixa de seleção)*: estabiliza andamentos fixos ou acompanha rubato quando desligada.
- **Onsets HPF (Hz)** *(campo de texto numérico)*: corte passa-altas (`20–500 Hz`).
- **Onsets Proem.** *(campo de texto numérico)*: sensibilidade dos picos de ataque (`0,005–0,50`).
- **Dist. mín (ms)** *(campo de texto numérico)*: tempo mínimo entre ataques (`10–250 ms`).
- **Ruptures pen** *(campo de texto numérico)*: penalidade para mudança de BPM (`0,0001–0,2`).
- **Mín. batidas** *(campo de texto numérico)*: mínimo de intervalos para nova seção (`2–64`).
- **Pulsos/compasso** *(campo de texto numérico)*: fixa pulsos por compasso (`2–12`, ou vazio para inferir).

#### Subgrupo: Resultado de andamento e compasso
- **Andamento e compasso por trecho** *(campo de texto multilinha somente leitura)*: exibe as seções rítmicas e batidas detectadas.

---

### 3.4 Aba: `Estrutura`

#### Subgrupo: Detecção, exportação e reprodução de seções
- **Detectar seções** *(botão)*: executa a segmentação estrutural do áudio.
- **Exportar marcadores do Audacity…** *(botão)*: abre o diálogo para salvar marcadores em `.txt`.
- **Ouvir seção** *(botão)*: reproduz a seção selecionada na lista.
- **Preparar loop** *(botão)*: configura o intervalo de loop com base na seção selecionada.
- **Praticar com cliques** *(botão)*: repete a seção com os cliques da análise rítmica.
- **Parar seção** *(botão)*: interrompe a reprodução da seção.
- **Campos informativos somente leitura**: resumo da detecção estrutural e status da exportação de marcadores.

#### Subgrupo: Navegação por grupo de seção
- **Anterior do grupo** *(botão)*: seleciona a seção anterior do mesmo grupo.
- **Próxima do grupo** *(botão)*: seleciona a próxima seção do mesmo grupo.

#### Subseção recolhível: Parâmetros do Motor IA e Descrições (MSAF Foote) *(inicialmente recolhida)*
- **Predefinições rápidas** *(botões)*: **Padrão**, **Mudanças curtas**, **Verso e refrão**.
- **M_gaussian** *(campo de texto numérico)*: largura do kernel de novidade (`4–96`).
- **m_median** *(campo de texto numérico)*: suavização mediana (`1–15`).
- **L_peaks** *(campo de texto numérico)*: distância mínima entre fronteiras (`4–96`).

#### Subgrupo: Lista de seções estimadas
- **Seções estimadas do áudio** *(lista de seleção)*: exibe os trechos detectados; aceita seleção simples ou duplo clique para navegar/reproduzir.

---

### 3.5 Aba: `Transcrição`

#### Subgrupo: Resumo, vozes e ações de edição e exportação
- **Resumo da transcrição** *(campo informativo somente leitura)*: exibe o resumo das notas transcritas.
- **Quantidade de vozes** *(campo de texto numérico, até 2 caracteres; padrão `1`)*: define o número de vozes na notação.
- **Adicionar nota** *(botão)*: insere nova nota na tabela.
- **Adicionar pausa** *(botão)*: insere nova pausa na tabela.
- **Remover selecionadas** *(botão)*: exclui as linhas selecionadas na tabela.
- **Desfazer** *(botão)*: desfaz a última edição feita na tabela.
- **Selecionar todas** *(botão)*: seleciona todas as linhas da tabela.
- **Aplicar edições** *(botão)*: consolida as alterações da tabela na análise atual.
- **Exportar JSON** *(botão)*: abre o diálogo para salvar a transcrição em `.json`.
- **Exportar MusicXML** *(botão)*: abre o diálogo para salvar em `.xml` ou `.musicxml`.
- **Exportar Partitura (.pdf)** *(botão)*: abre o diálogo para salvar a partitura em `.pdf`.
- **Figura das selecionadas** *(lista suspensa)* + **Aplicar à seleção** *(botão)*: aplica em lote uma figura musical (`Automática`, `Semibreve`, `Mínima`, `Semínima`, `Colcheia`, `Semicolcheia`, `Fusa`, `Semifusa`) às linhas selecionadas.
- **Piano em duas pautas automáticas** *(caixa de seleção, marcada por padrão)*: divide notas por altura quando não há separação manual.

#### Subseção recolhível: Transcrição de instrumentos · Basic Pitch *(inicialmente recolhida)*
- **Predefinições rápidas** *(botões)*: **Padrão**, **Dedilhado suave**, **Palhetada firme**.
- **[Basic Pitch] Onset** *(campo de texto numérico)*: limiar de ataque (`0,05–0,95`).
- **Frame** *(campo de texto numérico)*: limiar de sustentação (`0,05–0,95`).
- **Mín (ms)** *(campo de texto numérico)*: duração mínima aceita (`10–500 ms`).
- **melodia_trick** *(caixa de seleção)*: recupera notas residuais ligadas.
- **Hz mín/máx** *(dois campos de texto numéricos)*: frequência mínima e máxima em Hz (até `5000 Hz`).
- **Pitch bends** *(caixa de seleção)*: habilita bends polifônicos internos.

#### Subseção recolhível: Transcrição de piano · Piano Note_pedal *(inicialmente recolhida)*
- **Predefinições rápidas** *(botões)*: **Padrão**, **Piano expressivo**, **Notas mais limpas**.
- **[Piano] Onset** *(campo de texto numérico)*: ataque da tecla (`0,02–0,95`).
- **Offset** *(campo de texto numérico)*: soltura da tecla (`0,02–0,95`).
- **Frame** *(campo de texto numérico)*: ativação de frame (`0,02–0,80`).
- **Pedal CC64** *(campo de texto numérico)*: limiar de soltura do pedal (`0,02–0,80`).
- **Mín (ms)** *(campo de texto numérico)*: duração mínima pós-filtro (`0–300 ms`).
- **Threads CPU** *(campo de texto numérico)*: quantidade fixa de threads PyTorch (ou vazio para automático).

#### Subseção recolhível: Configuração da partitura PDF *(inicialmente expandida)*
- **Título** *(campo de texto, até 64 caracteres)*: título impresso na partitura.
- **Autor** *(campo de texto, até 40 caracteres)*: autor impresso na partitura.
- **Instrumento** *(campo de texto, até 28 caracteres)*: nome do instrumento.
- **Exibir acordes** *(caixa de seleção, marcada por padrão)*: inclui cifras na partitura.
- **Início (s)** *(campo de texto numérico)*: desloca o início da partitura exportada em relação ao áudio.
- **Compassos por sistema** *(campo de texto numérico; padrão `4`)*: quantidade de compassos por linha.
- **Sistemas por página** *(campo de texto numérico; padrão `6`)*: quantidade máxima de sistemas por página.

#### Subgrupo: Tabela de notas editáveis da transcrição
Tabela com seleção múltipla de linhas e colunas editáveis:
- **Início (s)** *(texto numérico)*
- **Fim (s)** *(texto numérico)*
- **Pausa** *(caixa de seleção)*
- **Nota** *(texto somente leitura)*
- **Nota MIDI** *(texto numérico)*
- **Amplitude (0–1)** *(texto numérico)*
- **Velocidade MIDI** *(texto numérico)*
- **Voz (1–16)** *(texto numérico)*
- **Pauta (1–2)** *(texto numérico)*
- **Figura** *(lista suspensa por linha: `Automática`, `Semibreve`, `Mínima`, `Semínima`, `Colcheia`, `Semicolcheia`, `Fusa`, `Semifusa`)*
- **Haste** *(texto)*
- **Sistema** *(texto numérico)*

#### Subgrupo: Prévia da partitura
- **Prévia da partitura** *(rótulo + campo informativo de status somente leitura)*: indica o estado da geração da prévia.
- **Visualizador de prévia PDF** *(área de visualização somente leitura)*: exibe a partitura PDF atualizada conforme edições e parâmetros.

---

### 3.6 Aba: `MusicXML`
- **Gerar da tabela** *(botão)*: preenche o editor com o MusicXML gerado a partir da tabela da aba **Transcrição**.
- **Validar XML** *(botão)*: verifica a validade estrutural do XML editado.
- **Exportar XML editado** *(botão)*: valida e abre o diálogo para salvar o arquivo `.musicxml` ou `.xml`.
- **Código MusicXML editável** *(campo de texto multilinha editável)*: permite inspeção e edição direta do código MusicXML.

---

### 3.7 Aba: `Tutor Panda (Ollama + Piper)`

#### Subgrupo: Feedback do Tutor e síntese de voz
- **Pedir Feedback ao Panda** *(botão)*: solicita análise pedagógica ao modelo LLM com base nos resultados musicais.
- **Região da voz** *(lista suspensa)*: seleciona a região da voz Piper.
- **Modelo de voz** *(lista suspensa)*: seleciona o modelo de voz Piper.
- **Ouvir Panda** *(botão)*: sintetiza e reproduz o feedback exibido.
- **Parar Voz** *(botão)*: interrompe a fala em andamento.

#### Subgrupo: Consulta RAG Musical e Modelos Ollama
- **Modelo LLM** *(lista suspensa editável; padrão `qwen3:4b`)*: seleciona o modelo de chat no Ollama.
- **Embedding** *(lista suspensa editável; padrão `nomic-embed-text`)*: seleciona o modelo de embeddings no Ollama.
- **Listar Ollama** *(botão)*: consulta e atualiza a lista de modelos disponíveis no Ollama.
- **Isolar na música atual** *(caixa de seleção, marcada por padrão)*: restringe a busca RAG à música aberta.
- **Indexar Vetores** *(botão)*: gera vetores de embedding para os chunks da música atual.
- **Status da base RAG** *(campo informativo somente leitura)*: exibe o estado do índice RAG musical.
- **Pergunta ao RAG musical** *(campo de texto)*: entrada para perguntas sobre compassos, acordes ou comparação entre execuções.
- **Perguntar à Base (RAG)** *(botão)*: executa a busca híbrida e responde com base nos chunks recuperados.

#### Subgrupo: Resposta e Fontes Recuperadas
- **Feedback / Resposta do Panda** *(campo de texto multilinha somente leitura)*: exibe o retorno do tutor ou da consulta RAG.
- **Fontes RAG Recuperadas** *(lista de seleção)*: exibe os chunks recuperados (posição `#`, título da música, compassos, intervalo de tempo e pontuação RRF).
- **Ir ao trecho** *(botão)*: navega para o trecho correspondente à fonte RAG selecionada.

---

### 3.8 Aba: `Laboratório IA & Fusão`

#### Subgrupo: Catálogo de Parâmetros e Impacto
- **Filtro do catálogo** *(campo de texto)*: filtra parâmetros por motor ou palavra-chave.
- **Tabela do catálogo** *(somente leitura)*: colunas **Motor**, **Parâmetro**, **Padrão**, **Faixa**, **Descrição e Efeito**.

#### Subgrupo: Fusão de Análises da Música Atual
- **Afinação** *(lista suspensa)*: seleciona a execução (Run) de afinação.
- **Harmonia** *(lista suspensa)*: seleciona a execução (Run) de harmonia.
- **Transcrição** *(lista suspensa)*: seleciona a execução (Run) de transcrição.
- **Ritmo** *(lista suspensa)*: seleciona a execução (Run) de ritmo.
- **Somar todos os ritmos desta música** *(caixa de seleção)*: combina batidas do áudio principal e dos stems por proximidade temporal.
- **Estrutura** *(lista suspensa)*: seleciona a execução (Run) de estrutura.
- **Loudness** *(lista suspensa)*: seleciona a execução (Run) de loudness.
- **Fundir Análises Selecionadas (Partitura + RAG)** *(botão)*: combina as execuções escolhidas e atualiza partitura e base RAG.

#### Subgrupo: Execuções (Runs) desta música
- **Execuções (Runs) desta música** *(lista somente leitura)*: lista todas as análises registradas para a música atual.

---

### 3.9 Aba: `Stems (Demucs)`

#### Subgrupo: Entrada, separação, reprodução e mesa
- **Escolher Música...** *(botão)*: abre o diálogo de seleção de arquivo (`.wav`, `.mp3`, `.flac`, `.ogg`, `.m4a`).
- **Modelo Demucs** *(lista suspensa)*:
  - `6 Stems (inclui guitarra)` (`htdemucs_6s`)
  - `4 Stems (mais rápido)` (`htdemucs`)
- **Separar Instrumentos** *(botão)*: executa a separação em stems com o modelo Demucs selecionado.
- **Analisar Stem Selecionado** *(botão)*: carrega o stem selecionado como áudio ativo para análise nas demais abas.
- **Separar guitarra…** *(botão)*: gera componentes do stem de guitarra conforme o modo configurado.
- **Ouvir Stem** *(botão)*: reproduz o stem selecionado.
- **Parar Stem** *(botão)*: interrompe a reprodução do stem.
- **Mesa de stems…** *(botão)*: abre o modal **Panda · Mesa de stems** com os stems disponíveis.
- **Abrir sessão da mesa…** *(botão)*: abre uma sessão salva da mesa (incluindo fluxo de relink de WAVs ausentes/incompatíveis antes de abrir o modal **Panda · Mesa de stems**).
- **Abrir Pasta** *(botão)*: abre a pasta de saída dos stems no Explorador de Arquivos.
- **Música selecionada** *(campo informativo somente leitura)*: exibe o arquivo escolhido ou indica o uso do áudio já aberto.
- **Posição no stem em segundos** *(controle deslizante)* + **Tempo atual / total** *(indicador somente leitura, ex.: `0:00 / 0:00`)*.
- **Status da separação de guitarra** *(campo informativo somente leitura)*: exibe progresso e resultado da separação de guitarra.

#### Subseção recolhível: Parâmetros do Motor IA e Descrições (Demucs v4) *(inicialmente recolhida)*
- **Predefinições rápidas** *(botões)*: **Rápido**, **Padrão**, **Detalhado**, **Blocos menores**.
- **shifts** *(campo de texto numérico)*: deslocamentos aleatórios promediados (`0–6`).
- **overlap** *(campo de texto numérico)*: sobreposição entre blocos (`0,05–0,60`).
- **segment (s)** *(campo de texto numérico)*: duração de cada bloco em segundos (`5–7`, ou vazio para padrão).

#### Subseção recolhível: Ajustes da separação de guitarra *(inicialmente recolhida)*
- **Modo de separação da guitarra** *(lista suspensa)* + **Descrição do modo** *(campo informativo somente leitura)*:
  - `Canais originais`: extrai esquerda e direita sem parâmetros extras.
  - `Por dominância`: exibe os campos **Dominância (dB)** (`3`), **Redução (dB)** (`6`) e **Janela (ms)** (`120`).
  - `Reduzir centro` *(selecionado por padrão)*: exibe os campos **Redução do centro (dB)** (`6`) e **Janela de correlação (ms)** (`120`).
  - `Timbre (corpo e brilho)`: exibe os campos **Divisão (Hz)** (`1200`) e **Fator Q** (`0.707107`).
  - `Centro e laterais`: exibe o campo **Ganho lateral (dB)** (`0`).
  - `Guiada por referências A/B`: exibe os campos **Iterações** (`18`), **Suavização** (`0.25`), **Potência da máscara** (`2`) e o subgrupo **Referências A/B**.
  - `BANQUET · teste A/B (CPU)`: exibe o subgrupo **Referências A/B** e os campos **Início do teste (s)** (`0`), **Duração do teste (s)** (`20`), **Threads CPU** (`2`) e **Salto** (`3 s`, `1,5 s`).
- **Subgrupo condicional: Referências A/B** *(exibido nos modos `Guiada por referências A/B` e `BANQUET · teste A/B (CPU)`)*:
  - **Início da referência A** e **Fim da referência A** *(campos de texto numéricos)* + botão **Ouvir A**.
  - **Início da referência B** e **Fim da referência B** *(campos de texto numéricos)* + botão **Ouvir B**.
  - **Sugerir referências** *(botão)*: sugere automaticamente trechos A e B.

#### Subgrupo: Lista de stems gerados
- **Lista de stems** *(lista de seleção)*: exibe os stems gerados para seleção antes de ouvir, analisar ou separar guitarra.

---

## 4. Modal 1: `Panda · Base de Conhecimento Musical (RAG por Música)`

Aberto pelo botão **Base de Conhecimento (RAG)…** no topo da janela principal.

### 4.1 Cabeçalho do Modal
- **Resumo do catálogo** *(campo informativo somente leitura)*: exibe estatísticas gerais da base.
- **Importar (.pandakb.zip)...** *(botão)*: abre o diálogo para importar pacote de conhecimento musical.
- **Atualizar** *(botão)*: recarrega o catálogo de músicas indexadas.

### 4.2 Painel Lateral de Catálogo de Músicas
- **Filtrar músicas na base** *(campo de texto)*: filtra músicas por nome ou tonalidade.
- **Músicas indexadas na base** *(lista de seleção)*: seleciona a música a ser inspecionada nas abas internas.

### 4.3 Abas Internas de Inspeção

#### Aba interna 1: `Música & Experimentos (Runs)`
- **Cabeçalho da música selecionada** *(campos informativos somente leitura)*: título da música, metadados e hashes vinculados.
- **Nova anotação para a música** *(campo de texto)* + **Adicionar Anotação** *(botão)*: registra observações de estudo no RAG.
- **Tabela de execuções (Runs)** *(somente leitura)*: colunas **Data/Hora**, **Tipo**, **Perfil IA**, **Métricas**, **Arquivo**.
- **Excluir Run Selecionado** *(botão)*: remove o Run selecionado.
- **Parâmetros do Run selecionado** *(campo de texto multilinha somente leitura)*: exibe os parâmetros completos da execução selecionada.

#### Aba interna 2: `Chunks & Vetores`
- **Tipo** *(lista suspensa)*: filtra os chunks por tipo (`Todos os tipos`, `SongProfile (Ficha)`, `SectionSummary (Seção)`, `MeasureWindow (Compassos)`, `ExperimentDiff (Runs)`, `UserAnnotation (Notas)`).
- **Buscar texto** *(campo de texto)*: filtra os chunks por texto.
- **Tabela de Chunks** *(somente leitura)*: colunas **Tipo**, **Compassos**, **Tempo**, **Seção**, **Tokens**, **Vetor** *(caixa de seleção somente leitura)*, **Resumo**.
- **Conteúdo do chunk selecionado** *(campo de texto multilinha somente leitura)*: exibe o texto integral do chunk selecionado.

#### Aba interna 3: `Simulador de Busca RAG (Top-K)`
- **Consulta de teste** *(campo de texto; padrão `Quais acordes aparecem no compasso 1?`)*: texto da consulta simulada.
- **Top-K** *(lista suspensa: `3`, `5`, `8`, `12`; padrão `5`)*: quantidade de resultados retornados.
- **Somente música selecionada** *(caixa de seleção, marcada por padrão)*: restringe a simulação à música selecionada.
- **Simular Recuperação** *(botão)*: executa a busca híbrida (Vetorial + BM25) e preenche resultados e contexto.
- **Tabela de resultados recuperados** *(somente leitura)*: colunas **#**, **RRF**, **Vetorial**, **BM25**, **Escopo** *(caixa de seleção somente leitura)*, **Compassos**, **Tipo**, **Fonte**.
- **Contexto formatado** *(campo de texto multilinha somente leitura)*: exibe o bloco de contexto montado para o LLM.

### 4.4 Rodapé do Modal
- **Reindexar Chunks** *(botão)*: reconstrói os chunks da música selecionada.
- **Modelo Embedding** *(lista suspensa editável; padrão `nomic-embed-text`)*: modelo usado para gerar vetores.
- **Gerar Embeddings (Ollama)** *(botão)*: gera ou atualiza embeddings da música selecionada.
- **Exportar Música...** *(botão)*: abre o diálogo para salvar o pacote `.pandakb.zip`.
- **Excluir Música** *(botão)*: remove a música selecionada da base.
- **Status do modal** *(campo informativo somente leitura)*: exibe retorno das ações executadas.
- **Fechar** *(botão)*: fecha o modal.

---

## 5. Modal 2: `Panda · Mesa de stems`

Aberto pelos botões **Mesa de stems…** ou **Abrir sessão da mesa…** na aba **Stems (Demucs)**.

### 5.1 Subgrupo: Transporte, Histórico, Saída e Volume Master
- **Ouvir mixagem** *(botão)*: inicia a reprodução da mesa.
- **Parar** *(botão)*: interrompe a reprodução.
- **Salvar sessão…** *(botão)*: abre o diálogo para salvar posição, ajustes e caminhos dos WAVs.
- **Desfazer** *(botão)*: desfaz o último corte, deslocamento ou fade aplicado.
- **Refazer** *(botão)*: refaz a edição desfeita.
- **Saída de áudio** *(lista suspensa)*: `WASAPI compartilhado`, `WaveOut`.
- **Reserva de áudio da mesa** *(lista suspensa)*: `Reserva · 120 ms`, `Reserva · 200 ms`, `Reserva · 400 ms`.
- **Latência do dispositivo** *(lista suspensa)*: `Driver · baixa`, `Driver · padrão`, `Driver · estável`.
- **Volume master** *(controle deslizante de `-60` a `+6 dB`, padrão `-6 dB` + leitura em dB)*.
- **Pico da mixagem** *(indicador somente leitura)* + **Indicador condicional de saturação** (`Saturação`).

### 5.2 Subgrupo: Linha do Tempo da Mixagem
- **Posição da mixagem em segundos** *(controle deslizante)* + **Tempo atual / total** *(indicador somente leitura)*.

### 5.3 Subgrupo: Loop e Exportação / Medição de Mixdown
- **Repetir trecho** *(caixa de seleção)*: ativa a repetição do intervalo definido.
- **Início (s)** *(campo de texto numérico; padrão `0`)*: início do loop em segundos.
- **Fim (s)** *(campo de texto numérico)*: fim do loop em segundos (em branco usa o fim da mixagem).
- **Trecho para medir ou exportar** *(lista suspensa)*: `Mixagem inteira`, `Trecho do loop`.
- **Formato de amostra do WAV** *(lista suspensa)*: `32 bits float`, `24 bits PCM`, `16 bits PCM`.
- **Normalização de pico** *(lista suspensa)*: `Ganho da mesa`, `Pico em −1 dBFS`, `Pico em −3 dBFS`, `Pico em −6 dBFS`.
- **Medir pico** *(botão)*: mede o pico do trecho escolhido antes da saturação de saída.
- **Exportar WAV…** *(botão)*: abre o diálogo para exportar o WAV estéreo renderizado.
- **Cancelar processamento** *(botão condicional)*: exibido durante a medição ou exportação para cancelamento.
- **Campos informativos somente leitura**: status condicional de medição/exportação, status geral da mesa e diagnósticos de buffer/latência.

### 5.4 Subgrupo condicional: Forma de onda *(exibido ao clicar em `Forma de onda…` em uma faixa)*
- **Ação ao clicar na forma de onda** *(lista suspensa)*: `Ir ao ponto`, `Marcar início do corte`, `Marcar fim do corte`, `Marcar início do loop`, `Marcar fim do loop`.
- **Título da faixa** *(indicador somente leitura)* e botão **Fechar forma de onda**.
- **Área interativa da forma de onda** *(clicável para aplicar a ação escolhida)* e **Legenda da forma de onda** *(campo informativo somente leitura)*.

### 5.5 Subgrupo: Lista Dinâmica de Faixas (Stems)
Cada faixa exibida na mesa contém:
- **Ativar faixa** *(caixa de seleção com o nome da faixa)*: inclui ou remove a faixa da soma.
- **Mudo** *(caixa de seleção)*: silencia a faixa.
- **Solo** *(caixa de seleção)*: isola a reprodução nas faixas marcadas.
- **Volume da faixa em dB** *(controle deslizante de `-60` a `+6 dB` + leitura em dB)*.
- **Pan/Balanço** *(controle deslizante de `-1` a `+1` + leitura numérica)* e indicador de **Pico da faixa**.
- **Subseção recolhível: Posição, cortes e fades (segundos)**:
  - **Posição** *(campo de texto numérico)*
  - **Início no WAV** *(campo de texto numérico)*
  - **Fim no WAV** *(campo de texto numérico)*
  - **Fade in** *(campo de texto numérico)*
  - **Fade out** *(campo de texto numérico)*
  - **Aplicar** *(botão)*: valida e aplica posição, cortes e fades à faixa.
  - **Forma de onda…** *(botão)*: abre o painel de forma de onda para a faixa.

---

## 6. Modal 3: `Renomear ajuste de estudo`

Aberto pelo botão **Renomear…** na aba **Ritmo**.

- **Novo nome do ajuste** *(campo de texto, até 48 caracteres, iniciado com o nome atual)*: define o novo nome do ajuste.
- **Renomear** *(botão)*: confirma a renomeação.
- **Cancelar** *(botão)*: fecha o modal sem alterar o nome.

---

## 7. Diálogos do Sistema, Caixas de Confirmação e Destinos

| Botão disparador | Origem | Diálogo, modal ou janela aberta |
| :--- | :--- | :--- |
| **Abrir WAV** | Cabeçalho principal | Diálogo de seleção de arquivo (`.wav`) |
| **Base de Conhecimento (RAG)…** | Cabeçalho principal | Modal **Panda · Base de Conhecimento Musical (RAG por Música)** |
| **Escolher checkpoint…** | Aba `Ritmo` | Diálogo de seleção de checkpoint Beat This! (`.ckpt`) |
| **Exportar guia de cliques…** | Aba `Ritmo` | Diálogo para salvar arquivo `.wav` |
| **Exportar relatório JSON…** | Aba `Ritmo` | Diálogo para salvar arquivo `.json` |
| **Renomear…** | Aba `Ritmo` | Modal **Renomear ajuste de estudo** |
| **Excluir…** | Aba `Ritmo` | Caixa de confirmação **Excluir ajuste de estudo** (`Sim` / `Não`) |
| **Exportar ajustes…** | Aba `Ritmo` | Diálogo para salvar backup de ajustes (`.json`) |
| **Importar ajustes…** | Aba `Ritmo` | Diálogo para abrir backup de ajustes (`.json`) |
| **Exportar marcadores do Audacity…** | Aba `Estrutura` | Diálogo para salvar marcadores (`.txt`) |
| **Exportar JSON** | Aba `Transcrição` | Diálogo para salvar transcrição (`.json`) |
| **Exportar MusicXML** | Aba `Transcrição` | Diálogo para salvar MusicXML (`.xml` / `.musicxml`) |
| **Exportar Partitura (.pdf)** | Aba `Transcrição` | Diálogo para salvar partitura (`.pdf`) |
| **Exportar XML editado** | Aba `MusicXML` | Diálogo para salvar XML editado (`.musicxml` / `.xml`) |
| **Escolher Música...** | Aba `Stems (Demucs)` | Diálogo de seleção de áudio (`.wav`, `.mp3`, `.flac`, `.ogg`, `.m4a`) |
| **Mesa de stems…** | Aba `Stems (Demucs)` | Modal **Panda · Mesa de stems** |
| **Abrir sessão da mesa…** | Aba `Stems (Demucs)` | Diálogo para abrir sessão; se faltar WAV, exibe aviso **WAV incompatível com a sessão** (`OK`) e diálogo **Localizar WAV** (`.wav`) antes de abrir o modal **Panda · Mesa de stems** |
| **Abrir Pasta** | Aba `Stems (Demucs)` | Explorador de Arquivos na pasta de stems |
| **Importar (.pandakb.zip)...** | Modal RAG | Diálogo para abrir pacote `.pandakb.zip` |
| **Exportar Música...** | Modal RAG | Diálogo para salvar pacote `.pandakb.zip` |
| **Salvar sessão…** | Modal `Mesa de stems` | Diálogo para salvar sessão da mesa |
| **Exportar WAV…** | Modal `Mesa de stems` | Diálogo para salvar mixagem (`mixagem.wav`) |

---

## 8. Resumo do Fluxo de Navegação

1. **Entrada**: Menu de contexto do Pet (`Tutor de Violão`) ou duplo clique na cabeça do Pet.
2. **Captura / Seleção Global**: Selecionar microfone, gravar (**Gravar Violão** → **Parar**) ou abrir arquivo (**Abrir WAV**), escolher **Modo de análise**, **Corda alvo**, **Quantização**, **Total de sistemas** e **Perfil IA**, e executar **Analisar**.
3. **Análise por Abas**:
   - **Afinador (SwiftF0 + PESTO)**: leitura ao vivo e detalhes comparativos de afinação.
   - **Acordes & Harmonia (Chordino + BTC)**: tonalidade estimada, sequência de acordes e comparativo bruto.
   - **Ritmo**: análise de batidas/BPM, prévia com cliques e loop, ajustes de estudo, loudness e parâmetros manuais de exportação.
   - **Estrutura**: detecção de seções, navegação por grupo, preparo de loop e exportação de marcadores.
   - **Transcrição** e **MusicXML**: edição de notas/figuras na tabela, prévia dinâmica de partitura PDF, validação e edição de MusicXML.
4. **Apoio de IA, Fusão e RAG**:
   - **Tutor Panda (Ollama + Piper)**: feedback pedagógico falado e perguntas à base RAG com salto para o trecho.
   - **Laboratório IA & Fusão**: consulta ao catálogo de parâmetros e fusão de múltiplas execuções (Runs).
   - **Modal `Base de Conhecimento Musical (RAG por Música)`**: inspeção de Runs, chunks/vetores, anotações, simulação Top-K e importação/exportação `.pandakb.zip`.
5. **Separação e Mixagem**:
   - **Stems (Demucs)**: separação em 4 ou 6 stems, análise individual de stem, separação específica de guitarra em 7 modos e abertura de sessões.
   - **Modal `Panda · Mesa de stems`**: ajuste de volume, pan, mudo/solo, posição, cortes, fades, forma de onda interativa, medição de pico e exportação da mixagem final em WAV.

