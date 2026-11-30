# Arquitetura DDD, Idempotência e Catálogo de IA Musical Local

Este documento define o desenho arquitetural para construir um ecossistema local de **MIR (Music Information Retrieval)** e processamento musical com IA, seguindo os princípios de **Domain-Driven Design (DDD)** e **execução idempotente**, além de apresentar um catálogo técnico de modelos e bibliotecas locais para cada etapa do pipeline.

---

## 1. Princípios Fundamentais: Idempotência e Isolamento

Pipelines de áudio com IA local sofrem de dois problemas clássicos: **alto custo computacional** (reprocessar *stems* ou inferências pesadas sem necessidade) e **conflito de dependências** (bibliotecas como `madmom`, `essentia`, `torch` e `tensorflow` frequentemente exigem versões incompatíveis de Python e NumPy).

### 1.1. Como Garantir Idempotência no Pipeline
Uma operação é **idempotente** quando executá-la $1$ ou $N$ vezes sobre a mesma entrada produz exatamente o mesmo estado e resultado, sem duplicar artefatos ou reexecutar cálculos já concluídos.

Para atingir idempotência real em áudio:
1. **Padronização Determinística na Entrada:** Converta qualquer áudio de entrada (`.mp3`, `.flac`, `.m4a`, `.wav`) para um formato canônico (ex.: WAV PCM 16-bit, $44100\text{ Hz}$) usando `ffmpeg` com parâmetros fixos.
2. **Content-Addressable Storage (Chave por Hash):** Calcule o hash `SHA-256` do arquivo padronizado.
3. **Chave Composta por Estágio (Stage Cache Key):** Cada estágio do pipeline gera uma assinatura única combinando:
   $$K_{\text{stage}} = \text{SHA256}(\text{audio\_hash} \parallel \text{stage\_name} \parallel \text{model\_version} \parallel \text{canonical\_params\_json})$$
4. **Short-Circuit Seguro:** Antes de invocar qualquer modelo de IA, o caso de uso consulta o `ArtifactRepository` usando $K_{\text{stage}}$. Se existir um artefato válido e íntegro (com `checksum` verificado), o estágio retorna o resultado armazenado sem acionar CPU/GPU.
5. **Escrita Atômica:** Todo arquivo gerado (áudio de *stem*, MIDI ou JSON) deve ser gravado em arquivo temporário (`.tmp`) e movido via `os.replace()` para o destino final, evitando arquivos corrompidos em caso de interrupção.

### 1.2. Isolamento de Ambientes (Multi-Worker)
Não tente instalar todas as IAs musicais em um único `venv`. Adote o padrão de **Adapters via Subprocesso ou Micro-Workers**:
* O núcleo da aplicação (**Domain + Application**) roda em um ambiente Python limpo e moderno (ex.: Python 3.11+ com `uv`).
* Modelos legados ou com conflito de CUDA/NumPy rodam em ambientes isolados (`venvs` dedicados ou containers Docker) invocados por *Adapters* na camada de **Infrastructure**.

---

## 2. Estrutura de Código em DDD (Domain-Driven Design)

A separação de responsabilidades garante que a lógica musical (fórmulas de BPM, classificação de *accelerando*, regras de compasso) fique totalmente desacoplada de bibliotecas externas (`librosa`, `torch`, `madmom`, `ffmpeg`).

### 2.1. Árvore de Diretórios

```text
music-ai-platform/
├── envs/                              # Scripts de criação de venvs isolados por motor de IA
│   ├── setup_rhythm.sh
│   ├── setup_stems.sh
│   └── setup_transcription.sh
├── storage/                           # Armazenamento idempotente (endereçado por hash)
│   ├── canonical_audio/
│   ├── stems/
│   └── analyses/
├── src/
│   ├── domain/                        # NÚCLEO PURO (Zero dependências de IA ou I/O)
│   │   ├── entities/
│   │   │   ├── audio_track.py         # Aggregate Root (identidade por AudioHash)
│   │   │   └── rhythmic_analysis.py   # Resultado consolidado de ritmo/compasso
│   │   ├── value_objects/
│   │   │   ├── audio_hash.py          # SHA-256 imutável
│   │   │   ├── beat_event.py          # Timestamp (s), confiança, força métrica
│   │   │   ├── tempo_segment.py       # Trecho com BPM inicial/final e tendência
│   │   │   └── time_signature.py      # Numerador, denominador (ex: 3/4, 4/4, 6/8)
│   │   ├── services/
│   │   │   ├── tempo_analyzer.py      # Cálculo de IOI, suavização e detecção de variação
│   │   │   └── meter_inferer.py       # Inferência de fórmula de compasso por seção
│   │   └── ports/                     # Interfaces (Protocol / ABC)
│   │       ├── audio_normalizer_port.py
│   │       ├── stem_separator_port.py
│   │       ├── beat_tracker_port.py
│   │       └── analysis_repository_port.py
│   │
│   ├── application/                   # ORQUESTRAÇÃO E IDEMPOTÊNCIA
│   │   ├── dto/
│   │   │   └── rhythm_pipeline_dto.py
│   │   ├── services/
│   │   │   └── idempotency_guard.py   # Geração de K_stage e verificação de cache
│   │   └── use_cases/
│   │       └── analyze_rhythm_use_case.py
│   │
│   ├── infrastructure/                # IMPLEMENTAÇÕES CONCRETAS (Adapters)
│   │   ├── audio/
│   │   │   └── ffmpeg_normalizer.py
│   │   ├── ai_adapters/
│   │   │   ├── demucs_stem_adapter.py
│   │   │   ├── librosa_hpss_adapter.py
│   │   │   ├── beat_this_adapter.py
│   │   │   └── madmom_worker_adapter.py
│   │   └── persistence/
│   │       ├── sqlite_analysis_repo.py
│   │       └── local_artifact_store.py
│   │
│   └── interfaces/                    # PONTOS DE ENTRADA
│       ├── cli/
│       │   └── main.py                # Interface de linha de comando (Typer)
│       └── api/
│           └── app.py                 # API local opcional (FastAPI)
└── tests/
    ├── unit/domain/                   # Testes 100% rápidos sem carregar modelos de IA
    └── integration/                   # Testes de idempotência e adapters
```

---

## 3. Detalhamento Técnico do Pipeline Rítmico (Passos 1 a 4)

### Passo 1: Separação de Percussão / Ritmo (Quando Necessário)
* **Objetivo:** Evitar que *pads*, reverberação longa, piano sustentado ou cordas de orquestra mascarem os transientes rítmicos.
* **Estratégia em dois níveis:**
  1. **Leve (DSP):** Aplicar *Harmonic-Percussive Source Separation* (HPSS) para isolar a componente percussiva ($x_{\text{perc}}$) em CPU em poucos segundos.
  2. **Profunda (IA):** Quando a mixagem for densa, extrair o *stem* de bateria/percussão (ou combinar `drums + bass` em faixas sem bateria explícita) usando modelos neurais locais (ex.: Demucs).

### Passo 2: Extração de Timestamps de *Beats* e *Downbeats*
* **Entrada:** Áudio padronizado ou *stem* rítmico.
* **Saída bruta:** Sequência ordenada de instantes de batida $T = \{t_0, t_1, \dots, t_n\}$ em segundos e subconjunto de tempos fortes (*downbeats*) $D \subseteq T$.
* **Cálculo de IOI e BPM Instantâneo (Domain Service):**
  Para cada par consecutivo de batidas, calcula-se o *Inter-Onset / Inter-Beat Interval* ($\Delta t_i$):
  $$\Delta t_i = t_i - t_{i-1}$$
  $$\text{BPM}_i = \frac{60}{\Delta t_i}$$
  *Regra de sanidade (Domain Rule):* Descartar ou sinalizar *outliers* causados por erro de oitava rítmica (*half-time* ou *double-time*, quando $\text{BPM}_i \approx 2 \cdot \text{BPM}_{i-1}$ ou $\frac{1}{2} \cdot \text{BPM}_{i-1}$).

### Passo 3: Detecção de Variações de Tempo
* **Suavização:** A curva bruta de $\text{BPM}_i$ contém micro-oscilações humanas (*microtiming*). Aplica-se um filtro de mediana seguido de suavização (Savitzky-Golay ou média móvel em janela de $4$ a $8$ batidas) para obter $\widetilde{\text{BPM}}(t)$.
* **Segmentação de Mudanças Abruptas:** Usa-se um algoritmo de *Change-Point Detection* (ex.: PELT via biblioteca `ruptures`) sobre $\widetilde{\text{BPM}}(t)$ para dividir a música em segmentos de andamento.
* **Classificação de Tendência por Segmento:** Calcula-se a inclinação linear (regressão linear simples) $m = \frac{d\widetilde{\text{BPM}}}{dt}$ em $\text{BPM/s}$ dentro de cada janela:
  * **Estável (`STABLE`):** $|m| < \epsilon$ (ex.: $\epsilon = 0.15\text{ BPM/s}$) e desvio padrão baixo.
  * **Accelerando (`ACCELERANDO`):** $m \ge \epsilon$ sustentado por pelo menos $1$ ou $2$ compassos.
  * **Ritardando (`RITARDANDO`):** $m \le -\epsilon$ sustentado.
  * **Mudança Abrupta (`ABRUPT_CHANGE`):** Salto instantâneo $|\widetilde{\text{BPM}}_{\text{novo}} - \widetilde{\text{BPM}}_{\text{ant}}| \ge \delta$ (ex.: $\delta = 6\text{ BPM}$) detectado na fronteira do *change-point*.

### Passo 4: Inferência da Fórmula de Compasso por Seção
* **Contagem de Ciclos:** Para cada intervalo entre dois *downbeats* consecutivos $[d_k, d_{k+1})$, conta-se o número de batidas $C_k = |\{t \in T : d_k \le t < d_{k+1}\}|$.
* **Estabilização por Seção:** Aplica-se a moda estatística de $C_k$ em janelas de $4$ compassos (ou alinhado às seções estruturais da música) para evitar falsos positivos em viradas de bateria (*fills*).
* **Cruzamento com Acentuação Métrica:**
  * $C_k = 4 \rightarrow$ Compasso quaternário ($4/4$), verificando acento primário no tempo $1$ e secundário no tempo $3$.
  * $C_k = 3 \rightarrow$ Compasso ternário ($3/4$), verificando acento predominante no tempo $1$ e tempos $2, 3$ fracos.
  * $C_k = 6$ (ou $C_k = 2$ com subdivisão ternária forte no envelope de *onset*) $\rightarrow$ Compasso composto ($6/8$), verificando acento principal no pulso $1$ e acento secundário no pulso $4$.

### 3.1. Esboço de Implementação DDD + Idempotência (Python)

```python
# src/domain/value_objects/beat_event.py
from dataclasses import dataclass
from enum import Enum

class TempoTrend(str, Enum):
    STABLE = "stable"
    ACCELERANDO = "accelerando"
    RITARDANDO = "ritardando"
    ABRUPT_CHANGE = "abrupt_change"

@dataclass(frozen=True)
class BeatEvent:
    timestamp_sec: float
    is_downbeat: bool
    beat_position: int | None = None  # 1, 2, 3, 4...
    confidence: float = 1.0

@dataclass(frozen=True)
class TimeSignature:
    numerator: int
    denominator: int

    def __str__(self) -> str:
        return f"{self.numerator}/{self.denominator}"
```

```python
# src/application/use_cases/analyze_rhythm_use_case.py
import hashlib
import json
from dataclasses import asdict

class AnalyzeRhythmUseCase:
    def __init__(self, normalizer, stem_separator, beat_tracker,
                 tempo_analyzer, meter_inferer, repo):
        self.normalizer = normalizer
        self.stem_separator = stem_separator
        self.beat_tracker = beat_tracker
        self.tempo_analyzer = tempo_analyzer
        self.meter_inferer = meter_inferer
        self.repo = repo

    @staticmethod
    def _build_stage_key(audio_hash: str, stage: str, version: str, params: dict) -> str:
        payload = f"{audio_hash}:{stage}:{version}:{json.dumps(params, sort_keys=True)}"
        return hashlib.sha256(payload.encode("utf-8")).hexdigest()

    def execute(self, input_path: str, isolate_percussion: bool = True) -> dict:
        # 1. Padronização e Hash Determinístico
        canonical_audio = self.normalizer.normalize(input_path)
        audio_hash = canonical_audio.sha256

        # Chave de idempotência do pipeline completo
        pipeline_key = self._build_stage_key(
            audio_hash,
            stage="rhythm_full_pipeline",
            version="v1.0",
            params={"isolate_percussion": isolate_percussion}
        )

        # Short-circuit idempotente
        cached = self.repo.get_by_key(pipeline_key)
        if cached is not None:
            return cached

        # Passo 1: Separação rítmica (com cache próprio por estágio)
        target_audio_path = canonical_audio.path
        if isolate_percussion:
            stem_key = self._build_stage_key(audio_hash, "percussion_stem", "demucs_htdemucs", {})
            target_audio_path = self.repo.get_or_create_artifact(
                stem_key, lambda: self.stem_separator.extract_percussion(canonical_audio.path)
            )

        # Passo 2: Extração de beats e downbeats
        beats = self.beat_tracker.extract_beats(target_audio_path)

        # Passo 3: Análise de curva de BPM e variações (Domain Service puro)
        tempo_segments = self.tempo_analyzer.analyze_variations(beats)

        # Passo 4: Inferência de fórmula de compasso por seção (Domain Service puro)
        meter_sections = self.meter_inferer.infer_by_section(beats, target_audio_path)

        result = {
            "audio_hash": audio_hash,
            "beats": [asdict(b) for b in beats],
            "tempo_segments": [asdict(s) for s in tempo_segments],
            "meter_sections": [asdict(m) for m in meter_sections],
        }

        # Persistência atômica
        self.repo.save(pipeline_key, result)
        return result
```

---

## 4. Catálogo Completo de Ferramentas e IAs Locais

A tabela abaixo reúne múltiplos exemplos práticos para cada etapa do pipeline rítmico e para cada categoria de IA musical local, com scripts de instalação voltados para **Linux / WSL2 (Ubuntu)**, funcionalidades e notas de performance.

### 4.1. Pipeline Rítmico (Passos 1 a 4)

| Etapa / Item | Ferramenta / Modelo | Script de Instalação (Linux / WSL) | Funcionalidades Principais | Notas de Performance e Ambiente |
| :--- | :--- | :--- | :--- | :--- |
| **1. Separar Percussão / Ritmo** | **Librosa (HPSS)** | `pip install librosa soundfile` | Separação harmônico-percussiva via filtro de mediana no espectrograma (isola transientes sem IA pesada). | **CPU-only, muito rápido** (poucos segundos por faixa). Excelente como pré-filtro leve para piano/orquestra; não separa instrumentos complexos individualmente. |
| **1. Separar Percussão / Ritmo** | **Demucs (HTDemucs / Meta)** | `pip install demucs` *(requer `ffmpeg`)* | Separação neural em 4 stems (`drums`, `bass`, `vocals`, `other`) ou 6 stems (`+guitar`, `+piano`). | **GPU recomendada** (CUDA 4–6 GB VRAM processa 3 min em ~10–20s). Em CPU leva de 1 a 4 minutos por música. Altíssima qualidade para isolar bateria. |
| **1. Separar Percussão / Ritmo** | **Open-Unmix (UMX)** | `pip install openunmix torch torchaudio` | Separação neural de fontes (`drums`, `bass`, `vocals`, `other`) com arquitetura PyTorch limpa. | Mais leve que o HTDemucs em VRAM e CPU, porém com fidelidade ligeiramente inferior em mixagens muito densas. |
| **2. Timestamps de Beats e Downbeats** | **Beat This! (CPJKU)** | `pip install torch torchaudio einops soxr`<br>`pip install https://github.com/CPJKU/beat_this/archive/main.zip` | Sucessor moderno do `madmom`; modelo neural treinado para extrair *beats* e *downbeats* com alta precisão sem pós-processamento DBN pesado. | **Muito rápido em GPU** e viável em CPU. Lida bem com músicas sem bateria, *rubato* e gêneros acústicos/orquestrais. |
| **2. Timestamps de Beats e Downbeats** | **madmom (CPJKU)** | `pip install Cython "numpy<1.24"`<br>`pip install git+https://github.com/CPJKU/madmom.git` | Referência clássica com `RNNDownBeatProcessor` + `DBNDownBeatTrackingProcessor` para extrair tempos e tempos fortes em compassos configuráveis (ex.: 3/4, 4/4). | **Roda bem em CPU.** Exige ambiente isolado devido à dependência de versões antigas de NumPy/Cython. Precisão excelente em músicas com pulso definido. |
| **2. Timestamps de Beats e Downbeats** | **All-In-One (`allin1`)** | `pip install natten -f https://shi-labs.com/natten/wheels/cu121/torch2.1/index.html`<br>`pip install allin1` | Extrai simultaneamente BPM, *beats*, *downbeats* e segmentos estruturais (intro, verso, refrão) em uma única passada. | **GPU recomendada** (suporta CPU mais lento). Muito prático por unificar ritmo e estrutura, mas requer cuidado na instalação do `natten` conforme a versão do PyTorch/CUDA. |
| **2. Timestamps de Beats e Downbeats** | **Essentia (MTG/UPF)** | `pip install essentia` *(ou `essentia-tensorflow`)* | `RhythmExtractor2013` e `BeatTrackerMultiFeature` escritos em C++ com bindings Python para extração veloz de batidas e confiança rítmica. | **Extremamente rápido em CPU** (C++ nativo). Ideal para grandes lotes; para *downbeats* precisos, recomenda-se combinar com modelos neurais. |
| **3. Detectar Variações de Tempo** | **SciPy + Ruptures** | `pip install numpy scipy ruptures` | Suavização de curva de $\text{BPM}_i$ (Savitzky-Golay / mediana) e detecção de pontos de mudança abrupta (algoritmo PELT) para classificar *accelerando*, *ritardando* e platôs. | **Instantâneo em CPU** (milissegundos sobre o vetor de *timestamps*). 100% determinístico e ideal para viver na camada de Domínio/Serviço matemático. |
| **3. Detectar Variações de Tempo** | **Librosa (Tempogram + PLP)** | `pip install librosa` | *Predominant Local Pulse* (`librosa.beat.plp`) e *Tempogram* para estimar variações contínuas de andamento mesmo com *rubato* intenso. | **Rápido em CPU.** Excelente para gerar curvas contínuas de andamento local e validar a saída dos trackers discretos. |
| **4. Inferir Fórmula de Compasso por Seção** | **madmom (DBN com `beats_per_bar=[3, 4, 6]`)** | *(mesmo ambiente do item 2)* | Permite passar lista de hipóteses de compasso ao decodificador bayesiano (DBN), retornando o agrupamento métrico mais provável por trecho. | **CPU.** Funciona muito bem para 3/4 e 4/4; em compassos compostos (6/8 vs 3/4) ou assimétricos (5/4, 7/8), exige validação cruzada de acentuação. |
| **4. Inferir Fórmula de Compasso por Seção** | **Beat-Transformer / BeatNet** | `pip install BeatNet` *(requer `pyaudio`/`madmom` em env isolado)* | Estima *beat*, *downbeat* e métrica (inclusive em modo *streaming*/tempo real no BeatNet) com base em espectrogramas e atenção temporal. | Leve em GPU/CPU (BeatNet roda em tempo real em CPU moderna). Útil para validar mudanças de compasso ao longo da música. |
| **4. Inferir Fórmula de Compasso por Seção** | **Motor Próprio (Domain Service + Librosa Onset)** | `pip install librosa numpy` | Agrupa batidas entre *downbeats* consecutivos e cruza com o perfil de energia do *onset envelope* para diferenciar $3/4$, $4/4$ e $6/8$ por seção. | **Instantâneo em CPU.** Essencial para aplicar regras musicais explícitas e resolver ambiguidades de compasso composto. |

---

### 4.2. Outras IAs Locais por Funcionalidade Musical

| Categoria Funcional | Ferramenta / Modelo | Script de Instalação (Linux / WSL) | Funcionalidades Principais | Notas de Performance e Ambiente |
| :--- | :--- | :--- | :--- | :--- |
| **Separação de Stems e Isolamento** | **Audio-Separator (UVR5 CLI)** | `pip install "audio-separator[gpu]"` *(ou `[cpu]`)* | Executa modelos estado-da-arte do ecossistema UVR5 (BS-RoFormer, Mel-Band RoFormer, MDX-Net) para separar voz, instrumental, eco/reverb e instrumentos específicos. | **GPU recomendada (6–8 GB VRAM)** para modelos RoFormer. Qualidade superior em separação vocal e limpeza de reverb/ruído. |
| **Separação de Stems e Isolamento** | **Demucs (`htdemucs_6s`)** | `pip install demucs` | Separação de 6 fontes: voz, bateria, baixo, guitarra, piano e outros. | **GPU 4–6 GB VRAM** (ou CPU mais lento). Ótimo equilíbrio entre facilidade de uso em CLI/Python e separação multi-instrumento. |
| **Transcrição (MIDI, Tablatura e Partitura)** | **Basic Pitch (Spotify)** | `pip install basic-pitch` | Transcrição polifônica agnóstica a instrumento (piano, violão, voz, metais) para MIDI com suporte a *pitch bend*. | **Muito leve; roda bem em CPU** (ONNX/TensorFlow/CoreML). Excelente ponto de partida geral para áudio-para-MIDI. |
| **Transcrição (MIDI, Tablatura e Partitura)** | **ByteDance Piano Transcription** | `pip install piano_transcription_inference torch` | Transcrição especializada de piano solo com detecção de *onset*, *offset*, *velocity* e pedal de sustentação. | **GPU recomendada** (funciona em CPU com tempo maior). Precisão muito superior ao Basic Pitch especificamente para piano. |
| **Transcrição (MIDI, Tablatura e Partitura)** | **TorchCREPE / SwiftF0 / pYIN** | `pip install torchcrepe` *(ou `librosa` para pYIN)* | Estimativa de frequência fundamental ($f_0$ em Hz) frame a frame para instrumentos monofônicos (voz, flauta, contrabaixo, solo de guitarra). | `torchcrepe` é muito preciso em **GPU** (modelos `tiny` rodam bem em CPU). Ideal para gerar curvas de afinação e vibrato. |
| **Transcrição (MIDI, Tablatura e Partitura)** | **music21 (Pós-processamento)** | `pip install music21` | Converte MIDI e listas de notas em MusicXML, partituras quantizadas, análise de intervalos e transposição. | **CPU puro, muito rápido.** Não é IA, mas é a ponte indispensável entre modelos de transcrição e notação musical formal. |
| **Harmonia, Acordes e Análise Tonal** | **Essentia (`KeyExtractor` + `ChordsDetection`)** | `pip install essentia` | Estimativa de tonalidade global (perfil Temperley/Krumhansl/EDMA), modo (maior/menor) e sequência de acordes básicos via HPCP (cromagrama). | **Extremamente rápido em CPU.** Ótimo para catalogação em massa e linha de base harmônica. |
| **Harmonia, Acordes e Análise Tonal** | **BTC (Bi-directional Transformer for Chords)** | `git clone https://github.com/jayg996/BTC-ISMIR19`<br>`pip install torch librosa pyyaml` | Reconhecimento neural de acordes com vocabulário expandido (até 170 classes de acordes, incluindo tétrades e inversões) com *timestamps*. | **Rápido em GPU e aceitável em CPU.** Precisão muito superior a métodos puramente baseados em *template matching*. |
| **Harmonia, Acordes e Análise Tonal** | **Chordino (Vamp Plugin via `chord-extractor`)** | `sudo apt install vamp-plugin-sdk`<br>`pip install chord-extractor` | Extração robusta de cifras de acordes ao longo do tempo usando NNLS Chroma. | **Rápido em CPU.** Muito estável para música popular, violão e piano; requer biblioteca nativa Vamp no Linux. |
| **Estrutura Musical e Segmentação** | **All-In-One (`allin1`)** | `pip install allin1` *(ver nota `natten` acima)* | Detecta fronteiras e rótulos funcionais (`intro`, `verse`, `chorus`, `bridge`, `solo`, `outro`) alinhados aos *downbeats*. | **GPU recomendada.** Atualmente uma das soluções locais mais precisas para rotulagem funcional completa. |
| **Estrutura Musical e Segmentação** | **MSAF (Music Structure Analysis Framework)** | `pip install msaf` | Framework clássico com múltiplos algoritmos de segmentação por matriz de autossimilaridade (Foote, SF, CNMF, SCluster). | **CPU-only, rápido.** Não gera rótulos semânticos ("refrão"), mas agrupa seções repetidas (`A`, `B`, `A`, `C`) com boa confiabilidade. |
| **Geração e Continuação de Áudio / Música** | **MusicGen (Meta AudioCraft)** | `pip install torch torchaudio`<br>`pip install -U audiocraft` | Geração de música e continuação de trechos a partir de *prompts* de texto e/ou condicionamento por melodia de referência. | **Exige GPU (8 GB+ VRAM** para modelos `small`/`medium`; 16 GB+ para `large`). Inviável em CPU para uso interativo. |
| **Geração e Continuação de Áudio / Música** | **Stable Audio Open 1.0** | `pip install diffusers transformers accelerate torch` | Geração local de áudio estéreo em $44.1\text{ kHz}$ (até 47s) focado em texturas, loops instrumentais, *stems* e efeitos sonoros. | **Exige GPU (8–12 GB VRAM).** Excelente qualidade de áudio e controle de BPM/estilo via *prompt*; requer aceitar licença no Hugging Face. |
| **Geração e Continuação de Áudio / Música** | **ACE-Step / YuE (Open Music Gen)** | `git clone https://github.com/ace-step/ACE-Step`<br>`pip install -e .` | Modelos locais modernos para geração de faixas mais longas com estrutura musical coerente e opção de vocais/acompanhamento. | **Exige GPU (12–24 GB VRAM** dependendo da quantização). Alternativa local mais recente para criação de demos completas. |
| **Análise de Timbre, Loudness e Qualidade** | **pyloudnorm + FFmpeg (`ebur128`)** | `pip install pyloudnorm soundfile`<br>`sudo apt install ffmpeg` | Medição precisa de *Loudness* integrado (LUFS), *True Peak* (dBTP) e faixa dinâmica (LRA) seguindo a norma ITU-R BS.1770-4. | **Instantâneo em CPU.** Padrão de indústria para diagnóstico de mixagem, masterização e normalização. |
| **Análise de Timbre, Loudness e Qualidade** | **LAION-CLAP** | `pip install laion-clap torch` | Gera *embeddings* multimodais (áudio + texto) para busca semântica de timbres, classificação *zero-shot* de instrumentos, humor (*mood*) e gênero. | **Rápido em GPU; viável em CPU** para inferência pontual (~2 GB VRAM). Ideal para catalogação inteligente de bibliotecas de áudio. |
| **Análise de Timbre, Loudness e Qualidade** | **Essentia (Discogs-EffNet / MusiCNN)** | `pip install essentia-tensorflow` | Modelos pré-treinados para *auto-tagging* (gênero, instrumentos, humor, dançabilidade, características acústicas/espectrais). | **Rápido em CPU e GPU.** Fornece dezenas de descritores de timbre e qualidade em um único fluxo estruturado. |

---

## 5. Checklist de Implantação Local (WSL2 / Ubuntu)

1. **Dependências de Sistema Base:**
   ```bash
   sudo apt update && sudo apt install -y ffmpeg libsndfile1 build-essential git
   ```
2. **Gerenciador de Ambientes Rápido (`uv`):**
   ```bash
   curl -LsSf https://astral.sh/uv/install.sh | sh
   ```
3. **Estratégia de Execução Recomendada:**
   * Crie um ambiente principal para o **Core DDD + Librosa + SciPy + Ruptures + PyLoudnorm**.
   * Crie ambientes dedicados (ex.: `.venv_stems`, `.venv_rhythm_nn`, `.venv_transcription`) apenas para modelos com exigências específicas de PyTorch/CUDA ou NumPy legado (`madmom`).
   * Armazene os resultados intermediários em **JSON padronizado + SQLite** indexados por `SHA-256`, garantindo reexecução instantânea e rastreabilidade completa para alimentar LLMs locais ou interfaces de notação.