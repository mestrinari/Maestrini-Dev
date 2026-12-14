#!/usr/bin/env python3
"""Panda: transcricao de piano solo, WAV/STDIN -> JSON e MIDI opcional."""
from __future__ import annotations

import argparse
import contextlib
import hashlib
import importlib.metadata
import io
import json
import math
import sys
import time
from pathlib import Path

# =============================================================================
# 01. EXECUCAO E INTEGRACAO
# =============================================================================
# Identifica o contrato JSON; mudar exige migracao do consumidor.
VERSAO_ESQUEMA_JSON = '1.0'
# Seleciona o fluxo da CLI: transcribe/full analisam; health diagnostica.
MODO_PADRAO = 'transcribe'
# Arquivo WAV de entrada; vazio recebe os bytes pelo stdin.
CAMINHO_WAV_PADRAO = ''
# Arquivo MIDI opcional; vazio nao grava MIDI. Nao altera a inferencia.
CAMINHO_MIDI_PADRAO = ''
# Checkpoint local confiavel. Alterar troca os pesos; deve ser compativel.
CAMINHO_CHECKPOINT = str(Path.home() / 'piano_transcription_inference_data' / 'note_F1=0.9677_pedal_F1=0.9186.pth')
# False impede download automatico quando o checkpoint estiver ausente.
# True permite a biblioteca baixar o modelo (requer internet e wget).
PERMITIR_DOWNLOAD_CHECKPOINT = False
# CPU por padrao; cuda requer PyTorch e GPU compativeis.
DISPOSITIVO = 'cpu'
# Numero de threads PyTorch; None preserva o padrao. Mais threads podem
# acelerar ou causar concorrencia excessiva com outros processos.
THREADS_CPU = None
# Arquitetura treinada para notas e pedal. Nao alterar sem pesos compativeis.
TIPO_MODELO = 'Note_pedal'
# Tamanho minimo exigido pela biblioteca antes de tentar baixar os pesos.
# Nao e uma verificacao de integridade; nao reduzir arbitrariamente.
TAMANHO_MINIMO_CHECKPOINT_BYTES = 160_000_000

# =============================================================================
# 02. AUDIO E INFERENCIA
# =============================================================================
# Taxa nativa do modelo. Nao alterar: deve coincidir com a biblioteca.
TAXA_AMOSTRAGEM_MODELO_HZ = 16000
# Duracao dos blocos internos; maior aumenta memoria/contexto, menor pode
# prejudicar bordas. Manter 10 s salvo testes de compatibilidade.
DURACAO_BLOCO_INFERENCIA_S = 10
# Limiar de ataque: maior rejeita ataques incertos; menor recupera ataques
# suaves, mas pode criar rearticulacoes ou notas espurias.
LIMIAR_ATAQUE_NOTA = 0.3
# Limiar de termino: maior exige evidencia mais forte de termino;
# pode prolongar notas. Menor pode antecipar terminos espurios.
LIMIAR_TERMINO_NOTA = 0.3
# Limiar de ativacao: maior pode encurtar notas e rejeitar decaimentos;
# menor pode prolongar ressonancias. Nao equivale a confianca de ataque.
LIMIAR_ATIVACAO_NOTA = 0.1
# Limiar de termino do pedal: maior pode perder liberacoes mais fracas;
# menor pode criar liberacoes espurias. Nao controla o ataque do pedal.
LIMIAR_TERMINO_PEDAL = 0.2

# =============================================================================
# 03. SAIDA E POS-PROCESSAMENTO CONSERVADOR
# =============================================================================
# None preserva todas as notas. Inteiro positivo limita apenas o JSON;
# MIDI opcional continua integral. Evitar limites em obras completas.
LIMITE_NOTAS_JSON = None
# None preserva todos os pedais. Inteiro positivo limita apenas o JSON.
LIMITE_PEDAIS_JSON = None
# True recorta eventos ao intervalo real do audio, evitando padding final.
# False preserva timestamps finitos mesmo que ultrapassem a duracao.
RECORTAR_EVENTOS_DURACAO_AUDIO = True
# Duracao minima em ms para notas exportadas no JSON. Zero nao aplica
# filtro adicional. Aumentar pode remover artefatos e notas rapidas reais.
DURACAO_MINIMA_NOTA_MS = 0.0
# Casas decimais de tempos em segundos. Mais digitos nao melhoram o modelo.
CASAS_DECIMAIS_TEMPO = 6
# Casas decimais da amplitude derivada da velocidade MIDI (nao e confianca).
CASAS_DECIMAIS_AMPLITUDE = 4
# Casas decimais da latencia em milissegundos; nao muda o desempenho.
CASAS_DECIMAIS_LATENCIA = 2
# Nomes cromaticos usados na saida; alterar afeta apenas a grafia.
NOMES_NOTAS_MIDI = ('C','C#','D','D#','E','F','F#','G','G#','A','A#','B')


def argumentos():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--mode', choices=('health','transcribe','full','identity'), default=MODO_PADRAO)
    p.add_argument('--wav', default=CAMINHO_WAV_PADRAO)
    p.add_argument('--midi', default=CAMINHO_MIDI_PADRAO)
    p.add_argument('--checkpoint', default=CAMINHO_CHECKPOINT)
    p.add_argument('--device', default=DISPOSITIVO)
    p.add_argument('--allow-download', action='store_true', default=PERMITIR_DOWNLOAD_CHECKPOINT)
    p.add_argument('--config-json', default='')
    return p.parse_args()


def aplicar_config(raw_json):
    if not raw_json or not raw_json.strip():
        return
    cfg = json.loads(raw_json)
    global LIMIAR_ATAQUE_NOTA, LIMIAR_TERMINO_NOTA, LIMIAR_ATIVACAO_NOTA, LIMIAR_TERMINO_PEDAL
    global DURACAO_MINIMA_NOTA_MS, THREADS_CPU
    if 'onset_threshold' in cfg:
        LIMIAR_ATAQUE_NOTA = float(cfg['onset_threshold'])
    if 'offset_threshold' in cfg:
        LIMIAR_TERMINO_NOTA = float(cfg['offset_threshold'])
    if 'frame_threshold' in cfg:
        LIMIAR_ATIVACAO_NOTA = float(cfg['frame_threshold'])
    if 'pedal_offset_threshold' in cfg:
        LIMIAR_TERMINO_PEDAL = float(cfg['pedal_offset_threshold'])
    if 'min_note_ms' in cfg:
        DURACAO_MINIMA_NOTA_MS = float(cfg['min_note_ms'])
    if 'cpu_threads' in cfg and cfg['cpu_threads'] is not None:
        THREADS_CPU = int(cfg['cpu_threads'])


def checkpoint_pronto(path):
    return path.is_file() and path.stat().st_size >= TAMANHO_MINIMO_CHECKPOINT_BYTES


def health(args):
    avisos = []
    versoes = {'python': sys.version.split()[0]}
    disponivel = False
    try:
        import torch
        import soundfile
        import librosa
        from piano_transcription_inference import PianoTranscription, sample_rate
        versoes['torch'] = str(torch.__version__)
        versoes['librosa'] = str(librosa.__version__)
        versoes['piano_transcription_inference'] = importlib.metadata.version('piano-transcription-inference')
        disponivel = sample_rate == TAXA_AMOSTRAGEM_MODELO_HZ
        if not disponivel:
            avisos.append('Taxa nativa do modelo divergente.')
        if args.device.startswith('cuda') and not torch.cuda.is_available():
            disponivel = False
            avisos.append('CUDA indisponivel.')
    except Exception as exc:
        avisos.append(f'Dependencias: {exc}')
    pronto = checkpoint_pronto(Path(args.checkpoint).expanduser())
    if not pronto:
        avisos.append('Checkpoint ausente ou abaixo do tamanho minimo.')
    return {'schema_version': VERSAO_ESQUEMA_JSON, 'ok': disponivel and pronto,
            'engines': {'piano_transcription': disponivel and pronto},
            'versions': versoes, 'checkpoint_ready': pronto, 'warnings': avisos}


def intervalo(evento, duracao):
    inicio, fim = float(evento['onset_time']), float(evento['offset_time'])
    if not math.isfinite(inicio) or not math.isfinite(fim):
        return None
    if RECORTAR_EVENTOS_DURACAO_AUDIO:
        inicio, fim = max(0., inicio), min(duracao, fim)
    if fim <= inicio or inicio < 0:
        return None
    a, b = round(inicio, CASAS_DECIMAIS_TEMPO), round(fim, CASAS_DECIMAIS_TEMPO)
    return (a, b) if b > a else None


def normalizar_eventos(resultado, duracao):
    notas, pedais = [], []
    for evento in resultado['est_note_events']:
        tempos = intervalo(evento, duracao)
        if tempos is None:
            continue
        inicio, fim = tempos
        midi, velocidade = int(evento['midi_note']), int(evento['velocity'])
        if not 21 <= midi <= 108 or not 1 <= velocidade <= 127:
            continue
        if (fim - inicio) * 1000 < DURACAO_MINIMA_NOTA_MS:
            continue
        notas.append({'start': inicio, 'end': fim, 'midi': midi,
                      'note': f'{NOMES_NOTAS_MIDI[midi % 12]}{midi // 12 - 1}',
                      'velocity': velocidade,
                      'amplitude': round(velocidade / 127, CASAS_DECIMAIS_AMPLITUDE)})
    for evento in resultado['est_pedal_events']:
        tempos = intervalo(evento, duracao)
        if tempos is not None:
            pedais.append({'start': tempos[0], 'end': tempos[1], 'control': 64})
    notas.sort(key=lambda n: (n['start'], n['midi'], n['end']))
    pedais.sort(key=lambda p: p['start'])
    return notas, pedais


def analisar(args):
    import numpy as np
    import soundfile as sf
    import librosa
    import torch
    from piano_transcription_inference import PianoTranscription, sample_rate
    if sample_rate != TAXA_AMOSTRAGEM_MODELO_HZ:
        raise ValueError('Taxa de amostragem incompativel com o modelo.')
    for limiar in (LIMIAR_ATAQUE_NOTA, LIMIAR_TERMINO_NOTA, LIMIAR_ATIVACAO_NOTA, LIMIAR_TERMINO_PEDAL):
        if not 0 <= limiar <= 1:
            raise ValueError('Limiares devem estar entre 0 e 1.')
    for limite in (LIMITE_NOTAS_JSON, LIMITE_PEDAIS_JSON):
        if limite is not None and (not isinstance(limite, int) or limite <= 0):
            raise ValueError('Limites JSON devem ser None ou inteiros positivos.')
    for tempo in (DURACAO_MINIMA_NOTA_MS,):
        if tempo < 0:
            raise ValueError('Duracao minima da nota deve ser nao negativa.')
    if THREADS_CPU is not None:
        if THREADS_CPU <= 0:
            raise ValueError('Threads CPU deve ser inteiro positivo.')
        torch.set_num_threads(THREADS_CPU)
    if args.device.startswith('cuda') and not torch.cuda.is_available():
        raise RuntimeError('CUDA indisponivel.')
    checkpoint = Path(args.checkpoint).expanduser().resolve()
    if not checkpoint_pronto(checkpoint) and not args.allow_download:
        raise FileNotFoundError(f'Checkpoint indisponivel: {checkpoint}. Use --allow-download para baixar.')
    if args.wav:
        fonte = args.wav
    else:
        max_input = 256 * 1024 * 1024
        buf = io.BytesIO()
        total = 0
        while chunk := sys.stdin.buffer.read(64 * 1024):
            total += len(chunk)
            if total > max_input:
                raise ValueError('O WAV recebido excede 256 MiB.')
            buf.write(chunk)
        if total == 0:
            raise ValueError('Nenhum byte WAV recebido em stdin.')
        buf.seek(0)
        fonte = buf
    if args.wav and args.midi and Path(args.wav).resolve() == Path(args.midi).resolve():
        raise ValueError('O MIDI nao pode sobrescrever o audio de entrada.')
    dados, sr = sf.read(fonte, dtype='float32', always_2d=True)
    if not len(dados) or sr <= 0 or not np.isfinite(dados).all():
        raise ValueError('Audio vazio ou invalido.')
    duracao = len(dados) / sr
    audio = dados.mean(axis=1, dtype=np.float32)
    del dados, fonte
    if sr != sample_rate:
        audio = librosa.resample(audio, orig_sr=sr, target_sr=sample_rate)
    audio = np.ascontiguousarray(audio, dtype=np.float32)
    inicio = time.perf_counter()
    modelo = PianoTranscription(model_type=TIPO_MODELO, checkpoint_path=str(checkpoint),
                               segment_samples=int(sample_rate * DURACAO_BLOCO_INFERENCIA_S), device=args.device)
    # A grafia offset_threshod (sem l) e a utilizada pela implementacao original.
    for atributo, valor in [('onset_threshold', LIMIAR_ATAQUE_NOTA),
                            ('frame_threshold', LIMIAR_ATIVACAO_NOTA),
                            ('pedal_offset_threshold', LIMIAR_TERMINO_PEDAL)]:
        if not hasattr(modelo, atributo):
            raise RuntimeError(f'Versao incompativel: atributo {atributo} ausente.')
        setattr(modelo, atributo, valor)
    atributo_offset = 'offset_threshod' if hasattr(modelo, 'offset_threshod') else 'offset_threshold'
    if not hasattr(modelo, atributo_offset):
        raise RuntimeError('Versao incompativel: limiar de termino ausente.')
    setattr(modelo, atributo_offset, LIMIAR_TERMINO_NOTA)
    with torch.no_grad():
        resultado = modelo.transcribe(audio, None)
    latencia = round((time.perf_counter() - inicio) * 1000, CASAS_DECIMAIS_LATENCIA)
    notas, pedais = normalizar_eventos(resultado, duracao)
    if args.midi:
        from piano_transcription_inference.utilities import write_events_to_midi
        destino = Path(args.midi).expanduser().resolve()
        destino.parent.mkdir(parents=True, exist_ok=True)
        write_events_to_midi(start_time=0, note_events=[dict(onset_time=n['start'], offset_time=n['end'], midi_note=n['midi'], velocity=n['velocity']) for n in notas],
                             pedal_events=[dict(onset_time=p['start'], offset_time=p['end']) for p in pedais], midi_path=str(destino))
    avisos = []
    if LIMITE_NOTAS_JSON is not None and len(notas) > LIMITE_NOTAS_JSON:
        avisos.append('Notas truncadas no JSON.')
    if LIMITE_PEDAIS_JSON is not None and len(pedais) > LIMITE_PEDAIS_JSON:
        avisos.append('Pedais truncados no JSON.')
    return {'schema_version': VERSAO_ESQUEMA_JSON, 'ok': True, 'sample_rate': int(sr),
            'duration_s': round(duracao, CASAS_DECIMAIS_TEMPO), 'tuner': None, 'chords': None,
            'transcription': {'engine': 'piano_transcription', 'latency_ms': latencia,
                              'notes': notas[:LIMITE_NOTAS_JSON], 'pedals': pedais[:LIMITE_PEDAIS_JSON],
                              'total_notes': len(notas), 'total_pedals': len(pedais),
                              'amplitude_source': 'midi_velocity_normalized',
                              'timing_semantics': 'model_estimated_note_onsets_offsets',
                              'midi_path': str(Path(args.midi).expanduser().resolve()) if args.midi else None},
            'warnings': avisos}


def identidade(args):
    with Path(__file__).open('rb') as script, Path(args.checkpoint).expanduser().open('rb') as checkpoint:
        return {'ok': True, 'script_sha256': hashlib.file_digest(script, 'sha256').hexdigest(),
                'checkpoint_sha256': hashlib.file_digest(checkpoint, 'sha256').hexdigest()}


def main():
    args = argumentos()
    try:
        aplicar_config(args.config_json)
        # Bibliotecas podem imprimir mensagens; stdout fica reservado ao JSON.
        with contextlib.redirect_stdout(sys.stderr):
            if args.mode == 'health':
                payload = health(args)
            elif args.mode == 'identity':
                payload = identidade(args)
            else:
                payload = analisar(args)
        codigo = 0 if (args.mode == 'health' or payload['ok']) else 1
    except Exception as exc:
        payload = {'schema_version': VERSAO_ESQUEMA_JSON, 'ok': False,
                   'tuner': None, 'chords': None, 'transcription': None,
                   'warnings': [f'{type(exc).__name__}: {exc}']}
        codigo = 1
    if codigo != 0:
        print(' | '.join(payload['warnings']), file=sys.stderr)
    print(json.dumps(payload, ensure_ascii=False, allow_nan=False))
    return codigo


if __name__ == '__main__':
    raise SystemExit(main())
