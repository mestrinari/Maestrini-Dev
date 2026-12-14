# Relatório de Fluxo, Agrupamentos, Botões e Campos — Pet AI

Este documento descreve exclusivamente os agrupamentos, campos, botões, opções e o fluxo entre janelas, modais e diálogos do **Pet AI**.

---

## 1. Pontos de Entrada no Pet (Área de Trabalho)

- **Menu de contexto do Pet → `Pet AI · Voz e transcrição`**: abre ou traz para o primeiro plano a janela principal **Pet AI · Voz e transcrição**.
- **Interação direta na barriga do Pet (pressionar e segurar)**: inicia a gravação de áudio pelo microfone; ao soltar o clique, exibe e ativa a janela principal **Pet AI · Voz e transcrição**, encerra a gravação e dispara automaticamente a transcrição.

---

## 2. Janela Principal: `Pet AI · Voz e transcrição`

### 2.1 Agrupamento: Áudio e transcrição

#### Subgrupo: Microfone
- **Microfone** *(lista suspensa)*: seleciona o dispositivo de entrada de áudio.
- **Atualizar** *(botão)*: recarrega a lista de microfones disponíveis.

#### Subgrupo: Captura e seleção de áudio e modelo local
- **Gravar** *(botão)*: inicia a captura de áudio pelo microfone selecionado.
- **Parar gravação** *(botão)*: encerra a gravação em andamento.
- **Abrir WAV** *(botão)*: abre o diálogo de seleção de arquivo `.wav`.
- **Selecionar GGML** *(botão)*: habilitado quando o modo WSL está desmarcado; abre o diálogo de seleção de modelo Whisper local (`.bin`).
- **Status do áudio selecionado** *(campo informativo somente leitura)*: exibe o estado ou arquivo de áudio carregado no momento.

#### Subgrupo: Motor de transcrição
- **Usar faster-whisper no WSL** *(caixa de seleção)*: alterna entre o motor Whisper local (GGML) e o motor `faster-whisper` via WSL.
- **Modelo de transcrição do WSL** *(lista suspensa)*: habilitado quando o modo WSL está marcado; lista os modelos do catálogo `faster-whisper` (como `Tiny`, `Base`, `Small`, `Medium`, com padrão `Small`).
- **Status do modelo de transcrição** *(campo informativo somente leitura)*: exibe o modelo Whisper selecionado ou instrução para seleção.

#### Subgrupo: Ações de transcrição, revisão e configuração
- **Transcrever** *(botão)*: executa a transcrição do áudio selecionado e preenche o campo **Transcrição editável**.
- **Revisar PT-BR** *(botão)*: envia o texto de **Transcrição editável** para a IA revisora PT-BR.
- **Restaurar bruto** *(botão condicional)*: exibido apenas quando o texto atual difere da transcrição bruta original; restaura o texto bruto.
- **Revisar PT-BR após transcrever** *(caixa de seleção)*: quando marcada, executa a revisão PT-BR automaticamente logo após concluir a transcrição.
- **Configurar IAs…** *(botão)*: abre o modal **Configurar IAs — Pet AI**.
- **Cancelar operação** *(botão)*: interrompe a operação de transcrição, revisão ou consulta em andamento.

---

### 2.2 Agrupamento: Transcrição editável

- **Transcrição editável** *(campo de texto multilinha editável)*: recebe o resultado da transcrição e da revisão; permite edição manual e seleção parcial de trecho para uso pelos botões **Enviar ao Pet** e **Ler transcrição**.

---

### 2.3 Agrupamento: Voz, Envio ao Pet e Resposta

#### Subgrupo: Seleção de motor e voz
- **Motor de voz** *(lista suspensa)*: seleciona o sintetizador de voz utilizado:
  - `Voz do Windows`
  - `Voz natural (WSL)`
  - `Fish Audio (API)` / `Po Kung Fu Panda (Fish Audio API)`
  - `Fish Speech 1.5 local (WSL)`
  - `Fish S2 Pro local (WSL)`
  - `Fish S2 Pro (GPU Vulkan)`
- **Região da voz** *(lista suspensa)*: filtra a região para vozes Piper (`Brasil`, `Norte`, `Nordeste`, `Centro-Oeste`, `Sudeste`, `Sul`; padrão `Brasil`).
- **Modelo de voz** *(lista suspensa)*: lista as vozes Piper ou as referências Fish disponíveis conforme o motor selecionado.
- **Atualizar vozes** *(botão)*: recarrega a lista de vozes e referências disponíveis.
- **Disponibilidade do motor de voz** *(campo informativo somente leitura)*: exibe a descrição ou situação de disponibilidade do motor selecionado.

#### Subgrupo condicional: Nova referência *(exibido apenas nos motores Fish locais)*
- **Nome da referência Fish** *(campo de texto, até 80 caracteres)*: define o nome da nova referência de voz.
- **Salvar WAV e transcrição** *(botão)*: salva o áudio WAV atual junto com a transcrição revisada como uma nova referência de voz Fish.

#### Subgrupo condicional: Exportação e hardware Fish *(exibido apenas nos motores Fish locais)*
- **Salvar áudio…** *(botão)*: habilitado após uma síntese local; abre o diálogo para salvar o arquivo `.wav` gerado.
- **Salvar prompt…** *(botão)*: abre o diálogo para salvar em `.txt` o texto enviado na última síntese (ou a resposta editável antes da primeira síntese).
- **Perfil de processamento Vulkan** *(lista suspensa condicional, exibida apenas no motor Fish S2 Pro (GPU Vulkan))*:
  - `Máximo Vulkan · 36 camadas e codec na GPU · todos os threads`
  - `36 camadas na GPU · CPU completa no codec`
  - `Híbrido · 24 camadas na GPU, 12 na CPU · todos os threads`
  - `36 camadas na GPU · até 12 threads de CPU`
- **GPU no codec S2, se disponível** *(caixa de seleção condicional, exibida apenas no motor Fish S2 Pro local (WSL))*: habilita o uso de GPU compatível para codificação da referência e decodificação do WAV.

#### Subgrupo: Conversa com o Pet e reprodução de voz
- **Enviar ao Pet** *(botão)*: envia o trecho selecionado em **Transcrição editável** (ou toda a transcrição, se não houver seleção) ao Pet; pode preencher **Resposta do Pet (editável)**, atualizar o **Campo Vivo** ou abrir o modal **Confirmar tarefa**.
- **Falar a resposta** *(caixa de seleção)*: sintetiza e reproduz automaticamente a resposta recebida do Pet.
- **Ouvir** *(botão)*: lê em voz alta o texto de **Resposta do Pet (editável)** (ou o trecho selecionado).
- **Ler transcrição** *(botão)*: lê em voz alta o trecho selecionado em **Transcrição editável** ou toda a transcrição.
- **Reproduzir último áudio** *(botão)*: reproduz novamente o último áudio sintetizado.
- **Parar voz** *(botão)*: interrompe imediatamente a fala ou reprodução em andamento.

#### Subgrupo: Resposta do Pet (editável)
- **Formatar p/ Fish** *(botão)*: aplica tags progressivas de emoção Fish Audio sobre o texto da resposta para revisão antes de ouvir.
- **Direcionar IA (Fish)** *(botão)*: envia o texto atual da resposta para a IA inserir tags de emoção, pausas e tom compatíveis com Fish Audio.
- **Abrir tarefa salva** *(botão condicional)*: exibido apenas quando ocorre falha ao abrir automaticamente uma tarefa recém-salva, permitindo tentar abri-la novamente.
- **Resposta do Pet (editável)** *(campo de texto multilinha editável)*: exibe a resposta do Pet e permite edição manual ou seleção parcial de trecho para leitura pelo botão **Ouvir**.

---

### 2.4 Agrupamento: Controles do campo (`Campo Vivo · Chamado / Tarefa / Texto`)

- **Status do Campo Vivo** *(campo informativo somente leitura)*: exibe orientações e estado atual do preenchimento dos campos.

#### Subgrupo: Modo e campos dinâmicos
- **Chamado** *(botão)*: inicia ou alterna o rascunho para o modo **Chamado**.
- **Tarefa** *(botão)*: inicia ou alterna o rascunho para o modo **Tarefa**.
- **Texto** *(botão)*: inicia ou alterna o rascunho para o modo **Texto**.
- **+ Campo** *(botão condicional)*: exibido nos modos **Tarefa** e **Texto**; adiciona um novo passo ou parágrafo em branco.

#### Subgrupo: Histórico e consolidação
- **Desfazer** *(botão)*: desfaz a última alteração realizada nos campos do rascunho.
- **Refazer** *(botão)*: refaz a alteração desfeita.
- **Juntar Tudo** *(botão)*: consolida os campos individuais preenchidos no campo **Resultado Consolidado (Juntar Tudo)**.

---

### 2.5 Agrupamento: Campos e resultado consolidado

#### Subgrupo: Lista dinâmica de campos individuais
Cada item da lista contém:
- **Cabeçalho do campo** *(rótulo somente leitura)*: nome do campo com indicação de obrigatório (`*`) ou opcional.
- **Pergunta-guia** *(texto informativo somente leitura)*: orientação sobre o que preencher no campo.
- **Gravar / Parar** *(botão por campo)*: grava áudio e transcreve a resposta diretamente para o respectivo campo.
- **Valor do campo** *(campo de texto multilinha editável)*: conteúdo digitado ou transcrito para aquele campo.

Campos exibidos conforme o modo ativo:
- **Modo Chamado**: `Título *`, `Sistema / Módulo *`, `Problema / Objetivo *`, `Comportamento Esperado *`, `Passos / Detalhes (opcional)` e `Urgência (opcional, padrão Média)`.
- **Modo Tarefa**: `Título da Tarefa *`, `Passo 1 *`, `Passo 2 (opcional)`, `Passo 3 (opcional)`, `Observações (opcional)` e passos adicionais (`Passo N`) criados pelo botão **+ Campo**.
- **Modo Texto**: `Título (opcional)`, `Parágrafo 1 *`, `Parágrafo 2 (opcional)`, `Parágrafo 3 (opcional)` e parágrafos adicionais (`Parágrafo N`) criados pelo botão **+ Campo**.
- **Campos personalizados**: regras configuradas na seção **Gatilhos e Estruturas Personalizadas (Array)** podem adicionar campos extras dinamicamente conforme a estrutura definida.

#### Subgrupo: Resultado Consolidado (Juntar Tudo)
- **Resultado Consolidado (Juntar Tudo)** *(campo de texto multilinha somente leitura)*: exibe o texto final unificado a partir dos campos individuais.

---

### 2.6 Agrupamento: Ações do texto consolidado

- **Copiar** *(botão)*: copia o conteúdo de **Resultado Consolidado (Juntar Tudo)** para a área de transferência.
- **Abrir no Editor** *(botão)*: abre a janela do Editor com o conteúdo consolidado.
- **Abrir na Lista de Tarefas** *(botão)*: abre o modal **Confirmar tarefa** para revisar e criar a tarefa na Lista de Tarefas.
- **Limpar** *(botão)*: limpa os campos individuais e o resultado consolidado.

---

### 2.7 Agrupamento: Raio-X do Pipeline *(inicialmente recolhido)*

- **Raio-X do Pipeline** *(campo de texto multilinha somente leitura)*: exibe o rastreamento detalhado do processamento (`Bruto`, `Revisado`, `Gatilho`, `RAG` e `Patches`).

---

### 2.8 Agrupamento: Monitor de IA e hardware *(inicialmente recolhido)*

#### Subgrupo: IA de Voz · Diagnóstico
- **Estado atual** *(indicador somente leitura)*: mostra o estágio da síntese (`Pronto`, `Pronto (Residente)`, `Gerando`, `Falando`).
- **Motor** *(campo somente leitura)*: motor de voz em uso.
- **Voz / Perfil** *(campo somente leitura)*: voz ou referência Fish ativa.
- **Hardware** *(campo somente leitura)*: dispositivo/perfil de processamento usado na voz.
- **Worker / Cache** *(campo somente leitura)*: situação do processo residente ou cache.
- **Desempenho** *(campo somente leitura)*: métricas de tempo/latência da geração.
- **Etapa** *(campo somente leitura)*: descrição da etapa atual da síntese.

#### Subgrupo: Recursos · GPU / CPU / RAM
- **Idade da medição** *(indicador somente leitura)*: tempo decorrido desde a última coleta de sensores.
- **GPU / VRAM** *(campo somente leitura)*: uso e memória da GPU.
- **CPU / Threads** *(campo somente leitura)*: uso de CPU e threads.
- **RAM / Processos** *(campo somente leitura)*: consumo de memória RAM e processos relacionados.

#### Subgrupo: Logs
- **Filtro de logs** *(seleção exclusiva)*: `IA de Voz`, `Ollama / ASR` ou `Todos`.
- **Copiar log** *(botão)*: copia o conteúdo filtrado do log para a área de transferência.
- **Limpar** *(botão)*: limpa o histórico de logs exibido.
- **Logs** *(campo de texto multilinha somente leitura)*: exibe os registros filtrados conforme a opção selecionada.

---

### 2.9 Rodapé da Janela Principal

- **Status** *(campo informativo somente leitura)*: apresenta mensagens de progresso, confirmações, avisos e erros das operações executadas.

---

## 3. Modal 1: `Configurar IAs — Pet AI`

Aberto pelo botão **Configurar IAs…** na janela principal.

### 3.1 Agrupamento: 1. Carga de Modelos (Ollama)
- **Modelo principal** *(lista suspensa editável)*: define o modelo principal do Ollama.
- **Manter na VRAM (keep_alive)** *(lista suspensa editável)*: define o tempo de permanência na VRAM (`2m`, `5m`, `10m`, `30m`, `0`).
- **Status dos modelos Ollama** *(campo informativo somente leitura)*: exibe o resultado da consulta aos modelos instalados no Ollama.

### 3.2 Agrupamento: 2. IA Revisora PT-BR, Sintaxe e Sentido (Pós-STT)
- **Habilitar IA Revisora de texto** *(caixa de seleção)*: ativa ou desativa a etapa de revisão PT-BR.
- **Revisar automaticamente logo após transcrever o áudio** *(caixa de seleção)*: executa a revisão automaticamente ao fim de cada transcrição.
- **Modelo da Revisora** *(lista suspensa editável)*: define um modelo específico para revisão (ou vazio para reutilizar o modelo principal).
- **Estilo de revisão** *(lista suspensa)*: `Fluente (sintaxe + clareza)` ou `Conservador (pontuação/ortografia)`.
- **Temperatura** *(campo de texto/número)*: define a temperatura de geração da revisora.
- **System Prompt customizado** *(campo de texto multilinha)*: permite sobrescrever o prompt padrão da revisora.
- **Restaurar padrão** *(botão)*: limpa/restaura o System Prompt para o comportamento padrão.
- **Glossário / Termos técnicos preferenciais** *(campo de texto multilinha)*: lista de termos e substituições (1 por linha).

### 3.3 Agrupamento: 3. Base de Conhecimento (RAG & Chunks)
- **Estatísticas do índice RAG** *(campo informativo somente leitura)*: mostra a contagem de chunks indexados (`Glossário`, `Templates`, `Documentos`).
- **Importar Doc (.md/.txt/.manote)** *(botão)*: abre o diálogo de seleção múltipla de arquivos para indexação na base RAG.
- **Sincronizar Glossário no RAG** *(botão)*: atualiza os termos do glossário dentro da base RAG.
- **Limpar Base RAG** *(botão)*: remove todos os chunks indexados da base RAG.

### 3.4 Agrupamento: 4. Gatilhos e Estruturas Personalizadas (Array)
- **+ Novo Gatilho** *(botão)*: adiciona uma nova regra de gatilho à lista.
- **Remover** *(botão)*: remove a regra selecionada na lista.
- **Restaurar Padrões** *(botão)*: restaura as regras padrão de gatilhos e estruturas.
- **Lista de regras cadastradas** *(lista de seleção)*: exibe as regras existentes; selecionar um item carrega seus campos para edição abaixo.
- **Nome da regra** *(campo de texto)*: nome identificador da regra selecionada.
- **Modo** *(lista suspensa)*: define o modo de destino (`Chamado`, `Tarefa`, `Texto / Anotação`).
- **Gatilhos (com |)** *(campo de texto)*: frases gatilho separadas por `|`.
- **Estrutura de saída** *(campo de texto multilinha)*: define o formato final usando placeholders (como `{titulo}`, `{passo_1}`, `{paragrafo_1}` ou campos personalizados).

### 3.5 Agrupamento: 5. Formatação Automática por Gatilho de Voz
- **Aplicar regras de formatação automaticamente após transcrever/revisar** *(caixa de seleção)*: habilita a aplicação automática de regras em linha após transcrição ou revisão.
- **Restaurar exemplos** *(botão)*: restaura os exemplos padrão de regras em linha.
- **Regras em linha** *(campo de texto multilinha)*: lista de regras no formato `gatilho1 | gatilho2 => saída esperada` (com placeholders `{n}` e `{texto}`).

### 3.6 Agrupamento: 6. Voz Fish Audio (API)
- **Abrir pasta de áudios** *(botão)*: abre no Explorador de Arquivos o diretório onde os áudios da Fish Audio são salvos.
- **API Key** *(campo de senha)*: armazena localmente o token Bearer da Fish Audio API.
- **Modelo (header)** *(campo de texto)*: define o identificador de modelo enviado no cabeçalho da API.
- **Reference ID** *(campo de texto)*: define o identificador da voz de referência na Fish Audio API.
- **Pasta dos áudios** *(campo de texto)*: caminho da pasta de destino dos áudios salvos.
- **Formatar texto automaticamente para Fish Audio (escalar animosidade em listas)** *(caixa de seleção)*: aplica formatação automática com progressão emocional em listas.
- **Normalizar volume na Fish Audio (desmarcado preserva mais contraste entre sussurro e grito)** *(caixa de seleção)*: controla a normalização de volume da API.
- **Intensidade em listas** *(lista suspensa)*: `Desligado`, `Suave (calm → frustrated)`, `Moderada (calm → angry)`, `Intensa (serious → furious)`, `Explosiva (annoyed → shouting)`.
- **Tags personalizadas** *(campo de texto)*: lista de tags separadas por vírgula que substitui a progressão padrão.

### 3.7 Rodapé do Modal
- **Feedback** *(campo informativo somente leitura)*: exibe mensagens de confirmação ou erro ao salvar/executar ações.
- **Salvar** *(botão)*: persiste as configurações e atualiza a janela principal.
- **Fechar** *(botão)*: fecha o modal sem salvar alterações pendentes.

---

## 4. Modal 2: `Confirmar tarefa`

Aberto pelo botão **Enviar ao Pet** (quando a IA propõe a criação de uma tarefa) ou pelo botão **Abrir na Lista de Tarefas**.

- **Tarefa e checklist** *(campo de texto multilinha somente leitura)*: exibe o título e os itens numerados da tarefa a ser criada.
- **Texto que será salvo nas anotações** *(campo de texto multilinha somente leitura)*: exibe o conteúdo completo que será gravado nas anotações da tarefa.
- **Cancelar** *(botão)*: fecha o modal sem criar a tarefa.
- **Criar e abrir tarefa** *(botão)*: grava a tarefa e tenta abri-la na janela da Lista de Tarefas:
  - Em erro de gravação, exibe a caixa de diálogo **Falha ao salvar tarefa** com botões **Sim / Não** para tentar novamente.
  - Se gravar com sucesso, mas falhar ao abrir a janela de destino, habilita o botão **Abrir tarefa salva** na janela principal.

---

## 5. Diálogos do Sistema e Janelas de Destino

| Botão disparador | Origem | Diálogo ou janela aberta |
| :--- | :--- | :--- |
| **Abrir WAV** | Janela principal | Diálogo de seleção de arquivo (`.wav`) |
| **Selecionar GGML** | Janela principal | Diálogo de seleção de arquivo de modelo (`.bin`) |
| **Salvar áudio…** | Janela principal | Diálogo para salvar arquivo (`fish-audio.wav`) |
| **Salvar prompt…** | Janela principal | Diálogo para salvar arquivo (`fish-prompt.txt`) |
| **Configurar IAs…** | Janela principal | Modal **Configurar IAs — Pet AI** |
| **Importar Doc (.md/.txt/.manote)** | Modal `Configurar IAs — Pet AI` | Diálogo de seleção múltipla de arquivos (`.md`, `.txt`, `.manote`) |
| **Abrir pasta de áudios** | Modal `Configurar IAs — Pet AI` | Explorador de Arquivos na pasta configurada |
| **Abrir no Editor** | Janela principal | Janela do Editor com o texto consolidado |
| **Abrir na Lista de Tarefas** | Janela principal | Modal **Confirmar tarefa** → Janela da Lista de Tarefas |
| **Criar e abrir tarefa** | Modal `Confirmar tarefa` | Janela da Lista de Tarefas (ou diálogo **Falha ao salvar tarefa** com **Sim / Não**) |
| **Abrir tarefa salva** | Janela principal | Janela da Lista de Tarefas para reabrir a tarefa salva |

---

## 6. Resumo do Fluxo de Navegação

1. **Entrada**: Menu de contexto do Pet (`Pet AI · Voz e transcrição`) ou segurar clique na barriga do Pet.
2. **Captura / Seleção**: Escolher microfone (**Atualizar** / **Microfone**), gravar (**Gravar** → **Parar gravação**) ou carregar arquivo (**Abrir WAV**), e definir motor (**Usar faster-whisper no WSL**, **Modelo de transcrição do WSL** ou **Selecionar GGML**).
3. **Transcrição e Revisão**: Executar **Transcrever** (com ou sem **Revisar PT-BR após transcrever**), ajustar via **Revisar PT-BR** ou **Restaurar bruto**, editar em **Transcrição editável** e ajustar parâmetros no modal **Configurar IAs…**.
4. **Envio, Voz e Resposta**: Selecionar **Motor de voz**, **Região da voz** e **Modelo de voz**; opcionalmente salvar referência (**Salvar WAV e transcrição**), exportar (**Salvar áudio…**, **Salvar prompt…**), enviar (**Enviar ao Pet**), formatar (**Formatar p/ Fish**, **Direcionar IA (Fish)**) e ouvir (**Ouvir**, **Ler transcrição**, **Reproduzir último áudio**, **Parar voz**).
5. **Campo Vivo e Consolidação**: Escolher modo (**Chamado**, **Tarefa**, **Texto**), gravar ou editar campos individuais (**Gravar / Parar**, **+ Campo**, **Desfazer**, **Refazer**) e gerar o texto final (**Juntar Tudo**).
6. **Destino Final**: **Copiar**, **Abrir no Editor**, **Abrir na Lista de Tarefas** (via modal **Confirmar tarefa**) ou **Limpar**, com acompanhamento opcional em **Raio-X do Pipeline** e **Monitor de IA e hardware**.

