# Planejamento 1 — Testes Reais em Áudio (CLI)

> **Escopo:** Validar empiricamente em CPU os 4 motores já instalados (`SwiftF0`, `PESTO`, `Chordino` e `BTC-170`) usando gravações reais de violão antes de construir captura ao vivo ou interface WPF.  
> **Ferramenta principal:** `Tools/MusicAudio/analyze_music.py` executada no venv `/home/mestrinari/AI-LAB/venvs/audio-fast/bin/python` (WSL Ubuntu).

---

## 1. Pré-requisitos e Estado Atual

- **Health-check validado:** `swiftf0: true`, `pesto: true`, `chordino: true`, `btc: true`, Python `3.14.4`, PyTorch `2.15.0+cpu`, Librosa `0.11.0`.
- **Calculador determinístico pronto:** `Services/MusicTutor/GuitarTuningCalculator.cs` (`EADGBE`, cálculo de `cents`, detecção de erro de oitava e ação mecânica na tarraxa).
- **Bridge C# pronta:** `Services/MusicTutor/WslMusicAnalysisService.cs`.

---

## 2. Dataset de Referência Controlado (Mini-Corpus)

Grave fora do repositório Git (ex.: `D:\Laboratorio\03-Inteligencia-Artificial\Datasets\ViolaoTeste\`, acessível no WSL em `/mnt/d/Laboratorio/03-Inteligencia-Artificial/Datasets/ViolaoTeste/`) no formato **WAV PCM 44.1 kHz, mono, 16-bit**:

| Arquivo | Conteúdo Musical | Objetivo Principal |
| :--- | :--- | :--- |
| `01_cordas_isoladas.wav` | E2, A2, D3, G3, B3, E4 soltas com ~2 s de silêncio entre cada | Medir precisão em cents e verificar 0 falsos positivos no silêncio |
| `02_cordas_sequencia.wav` | E2→E4 tocadas em sequência sem pausa longa | Avaliar decaimento, sobreposição de ressonância e rejeição de ataque |
| `03_E2_desafinada.wav` | Corda E2 propositalmente ~15 cents baixa e depois ~15 cents alta | Validar sinal de `cents` e detecção de erro de oitava (2º harmônico ~164,8 Hz) |
| `04_strumming_C_Am_F_G.wav` | Batida simples em C → Am → F → G (2 compassos por acorde) | Comparar atraso de fronteira e estabilidade entre Chordino e BTC |
| `05_dedilhado_C_Am_F_G.wav` | Mesma progressão tocada em arpejo/dedilhado | Testar qual motor sustenta o acorde mesmo com notas tocadas uma por vez |
| `06_extensoes_G7_Dsus4_Em7.wav` | Acordes com sétima e suspensos (G7, Dsus4, Em7, Cadd9) | Verificar ganho real do vocabulário `large_voca` (170 classes) do BTC vs. Chordino |
| `07_pestanas_F_Bm.wav` | Troca envolvendo pestanas (F, Bm) | Medir robustez durante ruído de traste/abafamento de troca de mão |

---

## 3. Roteiro de Execução no Terminal WSL

Defina o caminho base no Ubuntu:
```bash
PY="/home/mestrinari/AI-LAB/venvs/audio-fast/bin/python"
CLI="/mnt/d/Laboratorio/02-Desenvolvimento/Desktop/Maestrini Dev/Panda/Tools/MusicAudio/analyze_music.py"
DS="/mnt/d/Laboratorio/03-Inteligencia-Artificial/Datasets/ViolaoTeste"
```

### 3.1 Teste 1 — Afinação Monofônica (`SwiftF0` vs. `PESTO`)
```bash
for f in "$DS"/01_cordas_isoladas.wav "$DS"/02_cordas_sequencia.wav "$DS"/03_E2_desafinada.wav; do
  echo "=== $f ==="
  "$PY" "$CLI" --mode tuner --engines swiftf0,pesto --wav "$f"
done
```

**O que observar no JSON:**
- `tuner.engines.swiftf0.median_hz` vs. `tuner.engines.pesto.median_hz` (e `confidence`).
- `latency_ms` de cada motor em CPU pura.
- Comportamento nos primeiros frames (`frames[0..3]` — ataque da palheta/dedo) vs. frames de sustentação, principalmente em `E2 (82.41 Hz)` e `A2 (110.00 Hz)`.

### 3.2 Teste 2 — Reconhecimento de Acordes (`Chordino` vs. `BTC-170`)
```bash
for f in "$DS"/04_strumming_C_Am_F_G.wav "$DS"/05_dedilhado_C_Am_F_G.wav "$DS"/06_extensoes_G7_Dsus4_Em7.wav "$DS"/07_pestanas_F_Bm.wav; do
  echo "=== $f ==="
  "$PY" "$CLI" --mode chords --engines chordino,btc --wav "$f"
done
```

**O que observar no JSON:**
- `chords.engines.chordino.segments` vs. `chords.engines.btc.segments`.
- Número de segmentos espúrios (*flicker* durante troca de dedos ou ataque de cordas de aço).
- Precisão de `start` / `end` na mudança real de acorde e reconhecimento de `7` / `sus4` / `m7`.

### 3.3 Teste 3 — Pipeline Completo (`--mode full`) + Smoke Test C#
```bash
"$PY" "$CLI" --mode full --wav "$DS/04_strumming_C_Am_F_G.wav"
```
Validar também a chamada via `stdin` (como o C# `WslMusicAnalysisService` envia):
```bash
"$PY" "$CLI" --mode full < "$DS/04_strumming_C_Am_F_G.wav"
```

---

## 4. Métricas Objetivas e Critérios de Decisão (Gates)

| Critério | Meta / Gate de Aprovação | Decisão Decorrente |
| :--- | :--- | :--- |
| **Precisão de afinação** | Desvio $\le \pm 3$ cents em nota sustentada vs. referência | Escolher **SwiftF0** como padrão rápido se atingir a meta; usar **PESTO** como fallback/confirmação |
| **Erro de oitava (E2/A2)** | Taxa de erro de oitava $\le 5\%$ após passa-alta 55 Hz | Se persistir, ajustar corte passa-alta ou adicionar mediana ponderada por confiança nos frames |
| **Latência CPU (Tuner)** | `SwiftF0` < 150 ms por trecho curto de validação | Confirmar viabilidade para futuro afinador em tempo real |
| **Estabilidade de acordes** | Menos de 1 troca espúria a cada 4 s em strumming limpo | Calibrar duração mínima de segmento (ex.: filtro de estabilização 250–350 ms) |
| **Fusão Chordino + BTC** | Identificar qual acerta mais fronteiras vs. extensões (7ª/sus) | Definir regra de fusão determinística na Fase 2 antes de enviar ao Ollama |

---

## 5. Entregáveis desta Etapa

1. Tabela comparativa preenchida com `latency_ms`, erro em cents e taxa de acerto de acordes nos 7 WAVs.
2. Ajustes finos em `Tools/MusicAudio/analyze_music.py` caso os dados reais mostrem necessidade (ex.: limiar de confiança `min_confidence`, filtro de duração mínima de acorde, janela de ataque).
3. Decisão fechada de qual motor assume cada papel na etapa de captura + tutor.

