#!/usr/bin/env python3
"""Panda: transcricao de piano solo, WAV/STDIN -> JSON e MIDI opcional."""
from __future__ import annotations

import argparse
import contextlib
import importlib.metadata
import io
import hashlib
import os
import tempfile
import urllib.request
import uuid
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
# True permite download explicito por HTTPS (requer internet).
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


# =============================================================================
# 04. INTEGRIDADE E EXPERIMENTACAO (opt-in para preservar contrato de producao)
# =============================================================================
SHA256_CHECKPOINT_ESPERADO = ''  # Hash de fonte confiavel; vazio nao autentica.
REGISTRAR_SHA256_CHECKPOINT = False  # Le o arquivo completo; custo de I/O.
REGISTRAR_CONFIGURACAO_EFETIVA = False  # Acrescenta metadados ao JSON.
REGISTRAR_VERSOES_BIBLIOTECAS = False  # Acrescenta versoes das dependencias.
REGISTRAR_TEMPOS_POR_ETAPA = False  # Acrescenta tempos de processamento.
ATIVAR_MODO_EXPERIMENTAL = False  # Grava artefatos em diretorio unico.
SALVAR_SAIDAS_NEURAIS_BRUTAS = True  # Apenas no modo experimental.
SALVAR_EVENTOS_BRUTOS = True  # Apenas no modo experimental.
DIRETORIO_EXPERIMENTOS = 'experimentos_piano'
URL_CHECKPOINT = 'https://zenodo.org/record/4034264/files/CRNN_note_F1%3D0.9677_pedal_F1%3D0.9186.pth?download=1'
TIMEOUT_DOWNLOAD_S = 120


def sha256_arquivo(path):
    h = hashlib.sha256()
    with open(path, 'rb') as f:
        for bloco in iter(lambda: f.read(1024 * 1024), b''):
            h.update(bloco)
    return h.hexdigest()


def validar_configuracao(args):
    if args.device not in ('cpu', 'cuda') and not (args.device.startswith('cuda:') and args.device[5:].isdigit()):
        raise ValueError('Dispositivo invalido.')
    if TIPO_MODELO != 'Note_pedal' or TAXA_AMOSTRAGEM_MODELO_HZ != 16000 or DURACAO_BLOCO_INFERENCIA_S != 10:
        raise ValueError('Esta versao suporta Note_pedal, 16 kHz e blocos de 10 s.')
    if THREADS_CPU is not None and (type(THREADS_CPU) is not int or THREADS_CPU < 1):
        raise ValueError('THREADS_CPU deve ser None ou inteiro positivo.')
    if not math.isfinite(DURACAO_MINIMA_NOTA_MS) or DURACAO_MINIMA_NOTA_MS < 0:
        raise ValueError('Duracao minima invalida.')
    for v in (CASAS_DECIMAIS_TEMPO, CASAS_DECIMAIS_AMPLITUDE, CASAS_DECIMAIS_LATENCIA):
        if type(v) is not int or not 0 <= v <= 12:
            raise ValueError('Casas decimais devem estar entre 0 e 12.')
    if len(NOMES_NOTAS_MIDI) != 12 or not all(isinstance(n, str) and n for n in NOMES_NOTAS_MIDI):
        raise ValueError('NOMES_NOTAS_MIDI deve conter 12 nomes.')
    if TAMANHO_MINIMO_CHECKPOINT_BYTES < 160_000_000:
        raise ValueError('Limite de checkpoint inferior ao minimo da biblioteca.')
    if SHA256_CHECKPOINT_ESPERADO and (len(SHA256_CHECKPOINT_ESPERADO) != 64 or any(c not in '0123456789abcdefABCDEF' for c in SHA256_CHECKPOINT_ESPERADO)):
        raise ValueError('SHA256 esperado invalido.')
    for v in (LIMIAR_ATAQUE_NOTA, LIMIAR_TERMINO_NOTA, LIMIAR_ATIVACAO_NOTA, LIMIAR_TERMINO_PEDAL):
        if not 0 <= v <= 1:
            raise ValueError('Limiares devem estar entre 0 e 1.')
    for v in (LIMITE_NOTAS_JSON, LIMITE_PEDAIS_JSON):
        if v is not None and (type(v) is not int or v <= 0):
            raise ValueError('Limites JSON devem ser None ou inteiros positivos.')


def preparar_checkpoint(path, permitir_download=False):
    if not checkpoint_pronto(path):
        if not permitir_download:
            raise FileNotFoundError(f'Checkpoint indisponivel ou invalido: {path}.')
        if path.exists():
            raise ValueError(f'Checkpoint existente invalido; revise ou mova manualmente: {path}')
        path.parent.mkdir(parents=True, exist_ok=True)
        with tempfile.NamedTemporaryFile(dir=path.parent, delete=False) as f:
            temp = Path(f.name)
        try:
            with urllib.request.urlopen(URL_CHECKPOINT, timeout=TIMEOUT_DOWNLOAD_S) as response, temp.open('wb') as f:
                import shutil
                shutil.copyfileobj(response, f)
            if not checkpoint_pronto(temp):
                raise ValueError('Checkpoint baixado invalido.')
            os.replace(temp, path)
        finally:
            temp.unlink(missing_ok=True)
    return path


def carregar_modelo(args, checkpoint):
    import torch
    from piano_transcription_inference import PianoTranscription, sample_rate
    if sample_rate != TAXA_AMOSTRAGEM_MODELO_HZ:
        raise ValueError('Taxa nativa divergente.')
    if args.device.startswith('cuda') and not torch.cuda.is_available():
        raise RuntimeError('CUDA indisponivel.')
    if THREADS_CPU is not None:
        torch.set_num_threads(THREADS_CPU)
    modelo = PianoTranscription(model_type=TIPO_MODELO, checkpoint_path=str(checkpoint),
                                segment_samples=int(sample_rate * DURACAO_BLOCO_INFERENCIA_S), device=args.device)
    for atributo, valor in [('onset_threshold', LIMIAR_ATAQUE_NOTA), ('frame_threshold', LIMIAR_ATIVACAO_NOTA), ('pedal_offset_threshold', LIMIAR_TERMINO_PEDAL)]:
        if not hasattr(modelo, atributo):
            raise RuntimeError(f'Versao incompativel: {atributo} ausente.')
        setattr(modelo, atributo, valor)
    atributo = 'offset_threshod' if hasattr(modelo, 'offset_threshod') else 'offset_threshold'
    if not hasattr(modelo, atributo):
        raise RuntimeError('Limiar de termino ausente.')
    setattr(modelo, atributo, LIMIAR_TERMINO_NOTA)
    return modelo


def argumentos():
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument('--mode', choices=('health','transcribe','full'), default=MODO_PADRAO)
    p.add_argument('--wav', default=CAMINHO_WAV_PADRAO)
    p.add_argument('--midi', default=CAMINHO_MIDI_PADRAO)
    p.add_argument('--checkpoint', default=CAMINHO_CHECKPOINT)
    p.add_argument('--device', default=DISPOSITIVO)
    p.add_argument('--allow-download', action='store_true', default=PERMITIR_DOWNLOAD_CHECKPOINT)
    p.add_argument('--health-level', choices=('imports','model','inference'), default='imports')
    p.add_argument('--experiment-dir', default='')
    return p.parse_args()


def checkpoint_pronto(path):
    return (path.is_file() and path.stat().st_size >= TAMANHO_MINIMO_CHECKPOINT_BYTES
            and (not SHA256_CHECKPOINT_ESPERADO or sha256_arquivo(path).lower() == SHA256_CHECKPOINT_ESPERADO.lower()))


def health(args):
    validar_configuracao(args)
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
    nivel = getattr(args, 'health_level', 'imports')
    if disponivel and pronto and nivel != 'imports':
        try:
            modelo = carregar_modelo(args, Path(args.checkpoint).expanduser().resolve())
            if nivel == 'inference':
                import numpy as np
                with torch.no_grad():
                    teste = modelo.transcribe(np.zeros(TAXA_AMOSTRAGEM_MODELO_HZ, dtype=np.float32), None)
                normalizar_eventos(teste, 1.0)
        except Exception as exc:
            disponivel = False
            avisos.append(f'{nivel}: {exc}')
    return {'schema_version': VERSAO_ESQUEMA_JSON, 'health_level': nivel, 'ok': disponivel and pronto,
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
    for evento in resultado['est_pedal_events'] or []:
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
    total_inicio = time.perf_counter()
    validar_configuracao(args)
    checkpoint = Path(args.checkpoint).expanduser().resolve()
    if args.midi:
        destino = Path(args.midi).expanduser().resolve()
        protegidos = [checkpoint] + ([Path(args.wav).expanduser().resolve()] if args.wav else [])
        if any(destino == x or (destino.exists() and x.exists() and destino.samefile(x)) for x in protegidos):
            raise ValueError('MIDI nao pode sobrescrever audio ou checkpoint.')
    preparar_checkpoint(checkpoint, args.allow_download)
    fonte = args.wav or io.BytesIO(sys.stdin.buffer.read())
    t_audio = time.perf_counter()
    dados, sr = sf.read(fonte, dtype='float32', always_2d=True)
    if not len(dados) or sr <= 0 or not np.isfinite(dados).all():
        raise ValueError('Audio vazio ou invalido.')
    duracao = len(dados) / sr
    audio = dados.mean(axis=1, dtype=np.float32)
    t_resample = time.perf_counter()
    if sr != sample_rate:
        audio = librosa.resample(audio, orig_sr=sr, target_sr=sample_rate)
    audio = np.ascontiguousarray(audio, dtype=np.float32)
    inicio = time.perf_counter()
    modelo = carregar_modelo(args, checkpoint)
    t_inferencia = time.perf_counter()
    with torch.no_grad():
        resultado = modelo.transcribe(audio, None)
    latencia = round((time.perf_counter() - inicio) * 1000, CASAS_DECIMAIS_LATENCIA)
    t_pos = time.perf_counter()
    notas, pedais = normalizar_eventos(resultado, duracao)
    t_midi = time.perf_counter()
    if args.midi:
        from piano_transcription_inference.utilities import write_events_to_midi
        destino = Path(args.midi).expanduser().resolve()
        destino.parent.mkdir(parents=True, exist_ok=True)
        with tempfile.NamedTemporaryFile(dir=destino.parent, suffix='.mid', delete=False) as f:
            temp = Path(f.name)
        try:
            write_events_to_midi(start_time=0, note_events=[dict(onset_time=n['start'], offset_time=n['end'], midi_note=n['midi'], velocity=n['velocity']) for n in notas],
                                 pedal_events=[dict(onset_time=p['start'], offset_time=p['end']) for p in pedais], midi_path=str(temp))
            os.replace(temp, destino)
        finally:
            temp.unlink(missing_ok=True)
    t_fim = time.perf_counter()
    avisos = []
    if LIMITE_NOTAS_JSON is not None and len(notas) > LIMITE_NOTAS_JSON:
        avisos.append('Notas truncadas no JSON.')
    if LIMITE_PEDAIS_JSON is not None and len(pedais) > LIMITE_PEDAIS_JSON:
        avisos.append('Pedais truncados no JSON.')
    payload = {'schema_version': VERSAO_ESQUEMA_JSON, 'ok': True, 'sample_rate': int(sr),
            'duration_s': round(duracao, CASAS_DECIMAIS_TEMPO), 'tuner': None, 'chords': None,
            'transcription': {'engine': 'piano_transcription', 'latency_ms': latencia,
                              'notes': notas[:LIMITE_NOTAS_JSON], 'pedals': pedais[:LIMITE_PEDAIS_JSON],
                              'total_notes': len(notas), 'total_pedals': len(pedais),
                              'amplitude_source': 'midi_velocity_normalized',
                              'timing_semantics': 'model_estimated_note_onsets_offsets',
                              'midi_path': str(Path(args.midi).expanduser().resolve()) if args.midi else None},
            'warnings': avisos}

    experimental = ATIVAR_MODO_EXPERIMENTAL or bool(getattr(args, 'experiment_dir', ''))
    if experimental or REGISTRAR_CONFIGURACAO_EFETIVA:
        payload['config'] = {k: v for k, v in globals().items() if k.isupper() and isinstance(v, (str, int, float, bool, tuple, list, dict, type(None)))}
        payload['config'].update(checkpoint=str(checkpoint), device=args.device, allow_download=args.allow_download)
    if experimental or REGISTRAR_SHA256_CHECKPOINT:
        payload['checkpoint_sha256'] = sha256_arquivo(checkpoint)
    if experimental or REGISTRAR_VERSOES_BIBLIOTECAS:
        payload['versions'] = {'python': sys.version.split()[0], 'torch': str(torch.__version__), 'librosa': str(librosa.__version__), 'piano_transcription_inference': importlib.metadata.version('piano-transcription-inference')}
    if experimental or REGISTRAR_TEMPOS_POR_ETAPA:
        tempos = {'audio_loading_ms': t_resample-t_audio, 'resampling_ms': inicio-t_resample, 'model_loading_ms': t_inferencia-inicio, 'inference_and_decode_ms': t_pos-t_inferencia, 'normalization_ms': t_midi-t_pos, 'midi_export_ms': t_fim-t_midi, 'processing_ms': t_fim-total_inicio}
        payload['performance'] = {k: round(v*1000, 2) for k,v in tempos.items()}
    if experimental:
        pasta = Path(getattr(args, 'experiment_dir', '') or DIRETORIO_EXPERIMENTOS).expanduser().resolve() / uuid.uuid4().hex
        pasta.mkdir(parents=True)
        payload['artifacts'] = {'directory': str(pasta)}
        if SALVAR_SAIDAS_NEURAIS_BRUTAS:
            # Somente as saidas da rede, nao as matrizes derivadas do decodificador.
            chaves = ('reg_onset_output','reg_offset_output','frame_output','velocity_output','reg_pedal_onset_output','reg_pedal_offset_output','pedal_frame_output')
            arrays = {k: np.asarray(resultado['output_dict'][k]) for k in chaves if k in resultado['output_dict']}
            if any(a.dtype.hasobject for a in arrays.values()):
                raise ValueError('Ativacoes com dtype object nao suportadas.')
            np.savez_compressed(pasta / 'ativacoes.npz', **arrays)
            payload['artifacts']['activations'] = str(pasta / 'ativacoes.npz')
            payload['frames_per_second'] = modelo.frames_per_second
            payload['classes_num'] = modelo.classes_num
        if SALVAR_EVENTOS_BRUTOS:
            def converter(v):
                if isinstance(v, np.generic): return v.item()
                if isinstance(v, np.ndarray): return v.tolist()
                raise TypeError(type(v).__name__)
            (pasta / 'eventos_brutos.json').write_text(json.dumps({k: resultado[k] for k in ('est_note_events','est_pedal_events')}, default=converter, allow_nan=False), encoding='utf-8')
            payload['artifacts']['raw_events'] = str(pasta / 'eventos_brutos.json')
        (pasta / 'run.json').write_text(json.dumps(payload, ensure_ascii=False, indent=2, allow_nan=False), encoding='utf-8')
    return payload


def main():
    args = argumentos()
    try:
        # Bibliotecas podem imprimir mensagens; stdout fica reservado ao JSON.
        with contextlib.redirect_stdout(sys.stderr):
            payload = health(args) if args.mode == 'health' else analisar(args)
        codigo = 0 if payload['ok'] else 1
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
