# Planejamento — Pet AI Multi-Agente (Revisão PT-BR, Campo Vivo, Templates e RAG)

> **Escopo:** Evolução do módulo `Pet AI · Voz e transcrição` (`PetVoiceWindow`) para um pipeline multi-estágio local com revisão gramatical/sintática pós-STT, campo vivo incremental via patches JSON, gatilhos por palavra-chave para montagem de chamados/prompts com preenchimento progressivo de slots, RAG híbrido e painel de controle/raio-X de cada IA.

---

## 1. Diagnóstico do Fluxo Atual

Hoje o módulo funciona de forma linear e sem memória entre turnos (*stateless*):

```mermaid
flowchart LR
    Mic["Microfone (NAudio) / WAV"] --> STT["STT: Whisper.net ou faster-whisper (WSL)"]
    STT --> Box["TextBox: Transcrição editável"]
    Box -->|"Enviar ao Pet (1 turno)"| LLM["Ollama: qwen3:4b (PetChatService)"]
    LLM -->|"JSON: chat ou create_task"| Out["Reply / TaskNote"]
    Out --> TTS["TTS: SAPI Windows ou Piper (WSL)"]
```

### IAs e componentes existentes
- **STT:** `WhisperTranscriptionService` (`Whisper.net` local com GGML em `%LOCALAPPDATA%\MaestriniDev\PetAi\Models`) e `WslWhisperService` (`faster-whisper` no WSL).
- **LLM:** `PetChatService` + `OllamaRuntimeService` (`127.0.0.1:11434`, padrão `qwen3:4b`, resposta restrita a `chat` ou `create_task`).
- **TTS:** voz SAPI do Windows ou `WslPiperVoice` (Piper ONNX no WSL).
- **Ativo RAG já validado no projeto:** `Services/MusicTutor/Knowledge/` já possui `MusicalChunkBuilder`, `MusicBm25Index`, `MusicEmbeddingClient`, `MusicKnowledgeStore` e `MusicRagRetriever`.

---

## 2. Arquitetura Alvo Multi-IA

```mermaid
flowchart TD
    Audio["Áudio (Mic / WAV)"] --> IA1["IA 1 · STT (Whisper.net / faster-whisper)"]
    IA1 -->|"Texto bruto"| IA2["IA 2 · Revisora PT-BR & Sintaxe"]
    RagGloss[("RAG · Glossário")] -.-> IA2
    IA2 -->|"Texto revisado + sentido validado"| Router["Camada 3 · Detector de Gatilhos & Intenção"]

    Router -->|"Chat comum"| Chat["IA 4A · Conversa Pet"]
    Router -->|"Edição / acréscimo no rascunho"| Patch["IA 4B · Editor Incremental (Patches)"]
    Router -->|"Gatilho: 'Panda, anota isso'..."| Tpl["IA 4C · Construtor de Chamado/Prompt (Slots)"]

    RagTpl[("RAG · Templates & Docs")] -.-> Patch
    RagTpl -.-> Tpl

    Patch -->|"Patch cirúrgico"| Field["Campo Vivo Estruturado"]
    Tpl -->|"Preenche slots + detecta lacunas"| Field
    Tpl -->|"Se faltar campo obrigatório"| Ask["Pergunta curta (Texto + TTS)"]
    Ask -->|"Próxima fala"| Audio
```

---

## 3. Especificação das Camadas

### 3.1 IA 2 — Revisora de Português, Sintaxe e Sentido (Pós-STT)
- Recebe a transcrição bruta do Whisper e devolve JSON estruturado: `{ corrected_text, changes_summary, ambiguous_terms }`.
- **Modos:**
  - `Conservative`: corrige ortografia, acentuação, pontuação e termos do glossário mantendo a estrutura original.
  - `Fluent` (padrão): corrige também concordância, sintaxe e remove vícios de oralidade preservando 100% do sentido, sem inventar fatos nem responder ao conteúdo.
- O texto bruto continua preservado para restauração rápida com 1 clique.

### 3.2 Campo Vivo Incremental (Patches JSON)
- Documento estruturado em memória (`titulo`, `secoes`, `itens` com IDs estáveis, `observacoes`) renderizado no Campo Vivo.
- Em vez de reescrever tudo a cada fala, a IA devolve operações cirúrgicas (`adicionar_item`, `atualizar_campo`, `alterar_item`, `remover_item`, `anexar_detalhe`) aplicadas deterministicamente com histórico de Desfazer/Refazer.

### 3.3 Gatilhos por Palavra-Chave + Templates (*Slot-Filling*)
- Camada determinística tolerante a ruído de STT (normalização de acentos + fuzzy match) para frases como *"Panda, anota isso"*, *"Panda anota aí"*, *"Panta anota isso"*, *"Panda monta um chamado"*, *"Panda prepara o prompt"*.
- Templates com slots obrigatórios e opcionais: a IA preenche o que já foi dito, identifica o que falta e faz **uma pergunta curta por vez** (lida opcionalmente via TTS) até concluir o chamado/prompt.

---

## 4. Fluxo de Carga das IAs (RAM, VRAM e Latência)

1. **Compartilhamento de modelo no Ollama (`keep_alive`):**
   - **Perfil Padrão (Baixa Latência):** usar o mesmo modelo base (`PrimaryModel`) para Revisora + Agente com `keep_alive: "10m"`, variando apenas `system prompt`, `temperature` e `format` JSON para evitar *cold start* / swap de VRAM entre estágios.
   - **Perfil Especializado (Opcional):** configurar modelo dedicado por estágio (ex.: modelo menor na Revisora e maior no Construtor de Chamado).
2. **Startup e Sob Demanda:**
   - `OllamaRuntimeService` garante o servidor ativo; `PetAiConfigWindow` lista modelos instalados via `/api/tags`.
   - Embeddings (RAG) carregados sob demanda com `keep_alive: "2m"`.

---

## 5. Arquitetura de RAG e Chunks (`%LOCALAPPDATA%\MaestriniDev\PetAi\Knowledge\`)

| Coleção | Conteúdo | Estratégia de Chunking | Consumidor |
| :--- | :--- | :--- | :--- |
| `glossary` | Siglas, termos técnicos, correções recorrentes do Whisper (`"se charp" -> "C#"`). | Atômico (1 termo/regra por chunk). | IA 2 (Revisora) |
| `templates` | Definições de templates e exemplos *few-shot* de chamados/prompts. | Por template / por slot. | IA 4C (Chamado) |
| `workspace_docs` | Notas `.md`, `.txt`, `.manote`, chamados anteriores e docs locais. | Semântico por seção (300–500 tokens, overlap 50–80). | IA 4B / IA 4C |

Recuperação híbrida **BM25 + Embeddings (`/api/embed`) + Fusão RRF** com teto de `Top-K = 4` chunks por chamada e reindexação incremental por hash.

---

## 6. Controle e Raio-X do Pipeline (`%LOCALAPPDATA%\MaestriniDev\PetAi\pipeline-config.json`)

- **Configuração por estágio:** toggle ativo/inativo, modelo Ollama, `temperature`, `keep_alive`, `System Prompt` editável com *Restaurar padrão*, lista de glossário e gatilhos.
- **Raio-X do Turno:** exibição transparente de: Texto Bruto → Texto Revisado → Gatilho/Intenção → Chunks RAG → Patch aplicado.

---

## 7. Roadmap em 5 Etapas

1. **Etapa 1 (Atual):** IA Revisora PT-BR (`TranscriptProofreaderService`), configuração persistida (`PetAiPipelineConfig`), tela `PetAiConfigWindow` e integração no `PetVoiceWindow`.
2. **Etapa 2:** Campo Vivo Incremental com modelo estruturado, patches JSON e Desfazer/Refazer.
3. **Etapa 3:** Detector fuzzy de palavras-chave (`"Panda, anota isso"` e variações) + Motor de Templates com *Slot-Filling* e perguntas via TTS.
4. **Etapa 4:** RAG Híbrido do Pet AI (`glossary`, `templates`, `workspace_docs`) com BM25 + Embeddings + RRF.
5. **Etapa 5:** Painel completo de Chunks/Templates + Raio-X interativo do turno no `PetVoiceWindow`.

