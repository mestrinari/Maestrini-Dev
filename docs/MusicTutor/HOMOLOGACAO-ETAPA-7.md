# Homologação do karaokê e das IAs — etapa 7

## Entradas e ambiente

Os workers foram executados em CPU no Ubuntu/WSL, nos ambientes `audio-fast`, `audio-piano`, `audio-rhythm`, `audio-stems` e `ia-base`. As execuções usaram arquivos e modelos locais, com o acesso do Hugging Face desativado. O Maestro foi exercitado separadamente pelo teste de integração com Ollama local.

| Entrada | Uso |
| --- | --- |
| `ViolaoTeste/04_strumming_C_Am_F_G.wav` | Exemplo sintético de violão de 8 s já existente no laboratório. Referência para verificar a execução dos motores. |
| `entrada.wav` | WAV estéreo local de 44,1 kHz. Os workers receberam o trecho de 30 a 60 s, sem alteração no arquivo original. |
| `fish-audio-corpus/tts_20261211_022518_379.wav` | Amostra local de fala sintetizada para exercitar a transcrição e o alinhamento em português. |

Os JSONs, saídas de diagnóstico, códigos de saída e WAVs derivados ficam em `artifacts/karaoke-etapa7-motores/`, uma pasta local ignorada pelo Git. O arquivo `entradas-sha256.txt` identifica os WAVs usados na rodada.

## Resultados dos motores

| Motor | Violão sintético, 8 s | Trecho de `entrada.wav`, 30 s |
| --- | --- | --- |
| SwiftF0 | 2 quadros de afinação | 1 quadro de afinação |
| PESTO | 991 quadros de afinação | 1.941 quadros de afinação |
| Chordino | C, Am, F e G, entre dois segmentos `N` | `N` nos 30 s |
| BTC | C, Am, F e G | `N` nos 30 s |
| Basic Pitch | 22 notas | Execução concluída com saída vazia de notas |
| Piano Transcription Inference | 30 notas e 4 eventos de pedal | 12 notas e 22 eventos de pedal. Checkpoint local carregado em CPU. |
| Beat This! direto | 7 batidas e 4 inícios de compasso | 54 batidas e 14 inícios de compasso |
| Beat This! com HPSS | 4 batidas e 4 inícios de compasso | 55 batidas e 14 inícios de compasso |
| MSAF/Foote | 1 limite de seção | 6 limites de seção |
| Demucs HTDemucs 6s | 6 WAVs estéreo de 8 s a 44,1 kHz | 6 WAVs estéreo de 30 s a 44,1 kHz |

SwiftF0 e PESTO também foram executados sobre os primeiros 12 s do stem vocal do Demucs. Ambos concluíram com zero quadros de afinação nesse recorte.

O **BANQUET** concluiu as duas consultas sobre o exemplo de violão em 124,5 s, com seis threads e salto de 3 s. Foram confirmados dois WAVs mono de 8 s a 44,1 kHz. O pico registrado pelo worker foi de 1.578 MiB. A primeira tentativa, com duas threads e limite de 180 s, gravou uma saída antes de expirar. As consultas vieram de dois trechos do mesmo violão sintético, portanto essa execução cobre o processamento das duas consultas e a duração das saídas.

### Reconhecimento de letra e alinhamento

- **Primeira execução em português:** o Faster Whisper large-v3 produziu 24 linhas e 205 palavras na amostra de fala sintetizada de 110,60 s. Sem `pyctcdecode` e `kenlm`, o worker preservou os tempos do Whisper e retornou zero sílabas. A execução independente com `--mode syllables --language pt` falhou com código 1.
- **Faster Whisper large-v3, idioma automático:** os primeiros 12 s do stem vocal produziram uma linha com quatro palavras e idioma `nn` (norueguês nynorsk). O worker executou CTC com `facebook/wav2vec2-base-960h` e retornou as quatro palavras sem sílabas. Essa execução confirma que o worker percorreu o caminho do CTC, com o resultado de idioma e sílabas ainda sem validação por referência.

No `ia-base` com Python 3.14, o `kenlm 0.3.0` foi compilado após regenerar `python/kenlm.cpp` a partir de `python/kenlm.pyx` com Cython 3.3.2. O `pyctcdecode 0.5.0` publicado funcionou com NumPy 2.5.5 durante o primeiro reteste, mas sua restrição `numpy<2` deixou um conflito no `pip check`.

O ambiente usa agora o wheel local `pyctcdecode 0.5.0+numpy2.1`, construído a partir da revisão oficial `0ca5ccc213dd26b7950a86d67938f8937b9c4486`. A alteração de empacotamento define `numpy>=1.15.0,<3.0.0` e identifica a versão local. O código do decodificador é o da versão 0.5.0. O wheel, o patch e o SHA-256 estão na pasta de evidências. [Versão 0.5.0](https://github.com/kensho-technologies/pyctcdecode/releases/tag/v0.5.0) · [Proposta de compatibilidade com NumPy 2](https://github.com/kensho-technologies/pyctcdecode/pull/118)

O `pip check` passou com `No broken requirements found.`. A comparação das listas de pacotes mostrou que apenas o `pyctcdecode` mudou de versão. NumPy 2.5.5, KenLM e as versões dos demais pacotes foram preservados. Passaram 36 testes do decodificador de origem e dois testes unitários do CTC do Panda. As verificações de interoperabilidade também passaram para NumPy e PyTorch, SciPy, pandas, ONNX Runtime em CPU e CTranslate2 em CPU. Os diagnósticos de `audio-fast` e `audio-stems` retornaram `ok: true` sem avisos.

O cache foi completado com os pesos e os arquivos do processador de `jonatasgrosman/wav2vec2-large-xlsr-53-portuguese`, na revisão `634ac655299bcdc46c83bc01da9bab52d2987e4f`. Os retestes usam o WAV original, verificado pelo SHA-256 de `entradas-sha256.txt`, com rede desativada no Hugging Face durante a inferência.

- **Reteste Whisper + CTC (`whisper-pt-reteste.json`):** código 0, 172,9 s de execução. O modelo CTC português preservou o texto e atualizou os tempos das 205 palavras em 24 linhas. O JSON final contém 434 sílabas distribuídas por 195 palavras. Todos os intervalos silábicos gravados ficaram dentro da palavra correspondente.
- **Reteste independente de sílabas (`syllables-pt-reteste.json`):** código 0, 54,9 s de execução. Foram geradas 452 sílabas em 202 das 205 palavras. Uma comparação com o JSON de entrada confirmou que o texto e os tempos das palavras foram preservados e que todos os intervalos silábicos ficaram dentro da palavra correspondente.

Com o wheel local e o mesmo WAV verificado por SHA-256, o Whisper + CTC concluiu em 156,5 s (`whisper-pt-numpy2.json`) e o modo independente de sílabas em 62,3 s (`syllables-pt-numpy2.json`). Ambos saíram com código 0. A comparação dos JSONs com a rodada anterior encontrou diferença somente na latência. O CTC manteve as 205 palavras e 434 sílabas em 195 palavras. O modo independente manteve as 452 sílabas em 202 palavras, com os tempos originais das 205 palavras preservados.

O Maestro respondeu aos testes de integração com `qwen3:8b` (51,7 s) e `qwen3:4b` (35,7 s). O teste usa os dados de áudio e contexto da fixture da suíte.

### Comandos de referência

Os caminhos de áudio, saída e checkpoint devem ser passados na forma WSL. Os comandos abaixo são relativos a `Tools/MusicAudio`, exceto o teste do Maestro, executado na raiz do repositório.

| Ambiente | Comando |
| --- | --- |
| `audio-fast` | `python analyze_music.py --mode full --engines swiftf0,pesto,chordino,btc,basic_pitch --wav "$wav"` |
| `audio-piano` | `python analyze_piano.py --mode transcribe --wav "$wav"` |
| `audio-rhythm` | `python track_beats.py --mode direct --audio "$wav" --checkpoint "$checkpoint"` (repetir com `--mode hpss`) |
| `audio-rhythm` | `python segment_structure.py --audio "$wav"` |
| `audio-stems` | `python separate_stems.py --mode separate --model htdemucs_6s --input "$wav" --output-dir "$stems"` |
| `audio-banquet` | `python separate_guitar_banquet.py "$wav" --output "$saida" --repo "$repo" --checkpoint "$checkpoint" --references 0 2 2 4 --preview 4 4 --threads 6` |
| `ia-base` | `python transcribe_lyrics.py --mode transcribe --model large-v3 --language pt --input "$voz"` (usar `auto` para detecção automática) |
| Windows/Ollama | `dotnet run --project Tests/MusicTutor.Core -c Release -- --maestro-live` |

## Verificações pendentes em campo

| Recurso | O que medir e registrar |
| --- | --- |
| **Corpus autorizado e anotado** | Anotar palavras e sílabas com início/fim, notas de voz e instrumentos, acordes, batidas, inícios de compasso e limites de seções. Separar resultados por idioma, motor, instrumento e tipo de gravação. Medir erro temporal, detecção de voz e erros de oitava, precisão e revocação de notas, acerto de acordes ponderado por duração e F1 de batidas em tolerância explícita. Para separação, usar multitrilhas de referência e medir interferência e artefatos. Definir os limiares antes da aprovação. |
| **Microfones físicos e Bluetooth** | Usar um sinal de referência para medir latência de entrada e saída, dispersão e deriva. Repetir em fio, USB e Bluetooth, incluindo troca de dispositivo, interrupção e reconexão. Confirmar que a mesma amostra acústica chega ao gráfico e ao placar com a compensação esperada. |
| **Windows limpo** | Instalar a publicação win-x64 em uma máquina sem cache de desenvolvimento. Verificar primeiro início, FFmpeg publicado, diagnóstico sem WSL, instalação das dependências e checkpoints documentados, análise com áudio autorizado e salvamento/reabertura de `.panda`. Repetir após reiniciar e registrar a versão do Windows, artefatos instalados e mensagens de falha. |

A publicação autocontida e o FFmpeg já foram verificados no ambiente de desenvolvimento. As contagens de saída registram execução funcional. A precisão musical depende das referências anotadas.
