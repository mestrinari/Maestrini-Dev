"""
CLI de análise musical (100% CPU) para o ecossistema Maestrini Dev / Panda.

Suporta SwiftF0, PESTO, Chordino (via sonic-annotator + nnls-chroma) BTC (BTC-ISMIR19) e Basic Pitch,
recebendo áudio WAV via stdin (ou --wav) e emitindo um único objeto JSON (schema_version 1.0) em stdout.
"""

from __future__ import annotations

import argparse
import contextlib
import csv
import hashlib
import io
import json
import math
import os
import pickle
import shutil
import subprocess
import sys
import tempfile
import time
from pathlib import Path
from typing import Any

# Checkpoints BTC locais inspecionados na baseline. Apenas esses pesos precisam do escalar
# NumPy legado e recebem a extensão da lista restrita de tipos durante a leitura.
TRUSTED_LEGACY_BTC_SHA256 = frozenset({
    "71c2c5db17e8c43b8a9a9da5db36ef2d667158c07a214eba16344c154c00bf54",
    "1673d23f8f9a55ae7f9e8b80a51da616debb22675b8d8b67ea6ce0ef37b0ab51",
})
MAXIMUM_INPUT_BYTES = 256 * 1024 * 1024

# =============================================================================
# 01. CONFIGURAÇÕES GERAIS DE EXECUÇÃO
# =============================================================================

# Função: Define a versão do contrato de comunicação JSON.
# Aplicação: Identificação da estrutura dos resultados enviados ao Panda.
# Alteração: Não modifica a análise musical. Pode causar incompatibilidade
# com o frontend ou backend que interpreta os resultados.
# Não alterar sem implementar uma migração do contrato.
VERSAO_ESQUEMA_JSON = "1.0"


# Função: Define o modo de análise utilizado quando nenhum modo é informado.
# Aplicação: Seleção dos motores de inferência durante a inicialização da CLI.
# Alteração:
#   "health"     = verifica a disponibilidade dos motores e dependências.
#   "tuner"      = executa a detecção de frequência fundamental (F0).
#   "chords"     = executa o reconhecimento de acordes.
#   "transcribe" = executa a transcrição de notas musicais.
#   "full"       = executa todos os motores configurados para análise completa.
# Modos com menos motores tendem a consumir menos CPU, memória e tempo.
MODO_PADRAO = "full"


# Função: Permite selecionar explicitamente os motores que serão executados.
# Aplicação: Resolução dos motores antes do processamento do áudio.
# Alteração: Uma string vazia utiliza os motores definidos pelo modo selecionado.
# Informar motores separados por vírgula substitui essa seleção automática,
# exceto no modo "health", que possui fluxo próprio.
# Exemplo: "swiftf0,basic_pitch"
MOTORES_EXPLICITOS_PADRAO = ""


# Função: Define um arquivo WAV de entrada padrão.
# Aplicação: Carregamento do áudio antes de qualquer inferência.
# Alteração: Uma string vazia faz o programa receber os bytes WAV via stdin.
# Um caminho válido permite analisar diretamente um arquivo local.
# Um caminho inválido provoca falha no carregamento.
CAMINHO_WAV_PADRAO = ""


# Função: Associa cada modalidade de análise aos respectivos motores.
# Aplicação: Seleção automática dos motores durante a execução da CLI.
# Alteração: Adicionar ou remover motores modifica quais inferências são
# realizadas em cada modalidade, afetando latência, consumo de recursos
# e disponibilidade dos resultados JSON.
MOTORES_POR_MODO = {

    # Verificação de disponibilidade.
    # Não realiza inferência musical; utiliza uma rotina própria de diagnóstico.
    "health": (),

    # Detecção monofônica de frequência fundamental.
    # SwiftF0 e PESTO produzem estimativas independentes de frequência.
    # Remover um motor reduz o processamento, mas elimina sua estimativa.
    "tuner": ("swiftf0", "pesto"),

    # Reconhecimento harmônico.
    # Chordino e BTC produzem segmentações independentes de acordes.
    # Remover um motor reduz o processamento e impede a comparação entre ambos.
    "chords": ("chordino", "btc"),

    # Transcrição musical polifônica.
    # Basic Pitch identifica notas, duração, altura MIDI e amplitude.
    # Removê-lo elimina a transcrição neste modo.
    "transcribe": ("basic_pitch",),

    # Análise musical completa.
    # Executa todos os cinco motores disponíveis.
    # Remover motores reduz o custo computacional e os resultados produzidos.
    "full": ("swiftf0", "pesto", "chordino", "btc", "basic_pitch"),
}


# Função: Define o diretório que contém o código-fonte do modelo BTC.
# Aplicação: Importação da arquitetura neural, utilitários e configurações.
# Alteração: Permite utilizar outra instalação ou versão do repositório.
# O diretório precisa conter a estrutura esperada pela implementação.
# Caminhos incorretos impedem a inicialização do BTC.
CAMINHO_REPOSITORIO_BTC = "/home/mestrinari/AI-LAB/repos/BTC-ISMIR19"


# Função: Define o arquivo de pesos treinados do modelo neural BTC.
# Aplicação: Carregamento dos parâmetros aprendidos durante o treinamento.
# Alteração: Permite trocar o modelo treinado, seu vocabulário harmônico
# e potencialmente seu desempenho de reconhecimento.
# O checkpoint deve ser compatível com a arquitetura e as configurações.
# Utilizar exclusivamente checkpoints de origem confiável.
CAMINHO_CHECKPOINT_BTC = "/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos/Audio/BTC/btc_model_large_voca.pt"


# Função: Define o caminho do executável sonic-annotator.
# Aplicação: Execução externa do plugin Chordino via subprocesso.
# Alteração: Permite utilizar outra instalação ou versão do executável.
# Caminhos incorretos impedem a análise pelo Chordino.
CAMINHO_SONIC_ANNOTATOR = "/usr/local/bin/sonic-annotator"


# Função: Define o diretório de bibliotecas e plugins do ecossistema Vamp.
# Aplicação: Configuração da variável de ambiente VAMP_PATH para o Chordino.
# Alteração: Permite carregar plugins de outra instalação.
# Um diretório incorreto pode impedir a localização do plugin NNLS Chroma.
CAMINHO_PLUGINS_VAMP = "/usr/local/lib/vamp"


# =============================================================================
# 02. PRÉ-PROCESSAMENTO DO ÁUDIO
# Aplicado exclusivamente aos motores SwiftF0 e PESTO.
# =============================================================================

# Função: Habilita ou desabilita o filtro digital passa-altas.
# Aplicação: Pré-processamento do áudio antes da detecção de frequência F0.
# Alteração:
#   True  = atenua componentes de baixa frequência, incluindo rumble e DC.
#   False = preserva o conteúdo espectral original do áudio mono.
# Desativar pode beneficiar instrumentos muito graves, mas também preservar
# ruídos de baixa frequência que prejudicam a detecção.
ATIVAR_FILTRO_PASSA_ALTAS = True


# Função: Define a frequência de corte do filtro passa-altas, em Hertz.
# Aplicação: Atenuação das frequências graves antes do SwiftF0 e PESTO.
# Alteração:
#   Aumentar = maior atenuação de componentes graves e ruídos de baixa frequência.
#   Diminuir = maior preservação das fundamentais de instrumentos graves.
# Valores excessivamente altos podem prejudicar a detecção de baixos,
# contrabaixos, violoncelos, tubas e vozes graves.
# Não representa um corte abrupto; existe uma região de transição.
FREQUENCIA_CORTE_PASSA_ALTAS_HZ = 55.0


# Função: Define a ordem do filtro digital Butterworth.
# Aplicação: Construção do filtro passa-altas utilizado no pré-processamento.
# Alteração:
#   Aumentar = transição mais acentuada entre frequências atenuadas e preservadas.
#   Diminuir = transição mais gradual e menor seletividade espectral.
# Ordens maiores podem aumentar efeitos de borda e requisitos de comprimento
# mínimo do sinal. A filtragem bidirecional sosfiltfilt elimina a defasagem
# líquida, mas também torna a resposta de magnitude mais acentuada.
ORDEM_FILTRO_PASSA_ALTAS = 4


# Função: Define a quantidade mínima de amostras exigida para aplicar o filtro.
# Aplicação: Validação do comprimento do áudio antes da filtragem.
# Alteração:
#   Aumentar = mais fragmentos curtos ignoram a filtragem.
#   Diminuir = permite tentar filtrar fragmentos menores.
# Valores muito baixos podem provocar erros no sosfiltfilt, cujo preenchimento
# de bordas exige um comprimento mínimo dependente da ordem do filtro.
# O valor representa amostras, não milissegundos.
# A filtragem ocorre somente acima deste limite.
MINIMO_AMOSTRAS_PARA_FILTRAGEM = 32


# Função: Define uma margem mínima entre a taxa de amostragem e o corte.
# Aplicação: Validação das condições para construir o filtro passa-altas.
# O filtro é ignorado quando:
#   taxa_amostragem <= frequencia_corte * fator
# Alteração:
#   Aumentar = condição mais conservadora; mais sinais ignoram o filtro.
#   Diminuir = permite filtrar sinais com taxas de amostragem menores.
# Evitar valores abaixo de 2.0, pois o corte precisa estar abaixo da
# frequência de Nyquist (metade da taxa de amostragem).
FATOR_MINIMO_TAXA_AMOSTRAGEM_PARA_FILTRO = 2.5


# =============================================================================
# 03. AFINADOR — FILTRAGEM E PÓS-PROCESSAMENTO DO PITCH
# Estes parâmetros NÃO alteram diretamente a arquitetura dos modelos.
# =============================================================================

# Função: Define a menor frequência fundamental aceita nos resultados.
# Aplicação: Filtragem posterior das estimativas do SwiftF0 e PESTO.
# Alteração:
#   Aumentar = rejeita mais estimativas de frequências graves.
#   Diminuir = aceita frequências mais graves, inclusive possíveis erros.
# Exemplos:
#   B0 (baixo de cinco cordas) = aproximadamente 30,87 Hz.
#   E1 (baixo de quatro cordas) = aproximadamente 41,20 Hz.
#   E2 (violão) = aproximadamente 82,41 Hz.
# O limite é exclusivo: frequências iguais ao valor também são rejeitadas.
# Reduzir este limite não amplia a capacidade interna do modelo.
FREQUENCIA_MINIMA_PITCH_HZ = 40.0


# Função: Define a maior frequência fundamental aceita nos resultados.
# Aplicação: Filtragem posterior das estimativas do SwiftF0 e PESTO.
# Alteração:
#   Aumentar = permite aceitar estimativas mais agudas, inclusive erros.
#   Diminuir = rejeita frequências agudas e possíveis erros de oitava.
# Valores muito baixos podem excluir notas legítimas de instrumentos
# agudos, como violinos, flautins e determinadas regiões do piano.
# O limite é exclusivo: frequências iguais ao valor também são rejeitadas.
FREQUENCIA_MAXIMA_PITCH_HZ = 2000.0


# Função: Define o limiar padrão de confiança para aceitar uma estimativa F0.
# Aplicação: Valor padrão da função compartilhada de sumarização do pitch.
# Alteração:
#   Aumentar = aceita menos frames, exigindo maior confiança.
#   Diminuir = aceita mais frames, incluindo estimativas menos confiáveis.
# Faixa usual: 0.0 a 1.0.
# Atenção: SwiftF0 e PESTO fornecem explicitamente seus próprios limiares.
# Portanto, alterar somente este valor não modifica as chamadas atuais
# desses dois motores.
CONFIANCA_MINIMA_PITCH_PADRAO = 0.80


# Função: Define a quantidade máxima de frames de pitch exportados no JSON.
# Aplicação: Redução da quantidade de dados após calcular a frequência
# mediana e a confiança média.
# Alteração:
#   Aumentar = maior resolução temporal e JSON potencialmente maior.
#   Diminuir = menor resolução temporal e menor volume de comunicação.
# Não modifica a frequência mediana nem a confiança média calculadas.
# Também não reduz diretamente o custo da inferência neural.
# A seleção dos frames é distribuída ao longo da sequência de frames válidos.
LIMITE_FRAMES_PITCH_JSON = 20000


# =============================================================================
# 04. SWIFTF0 — DETECÇÃO DE FREQUÊNCIA FUNDAMENTAL
# =============================================================================

# Função: Define a taxa de amostragem utilizada na entrada do SwiftF0.
# Aplicação: Reamostragem do áudio antes da execução do detector.
# Alteração: Uma taxa diferente pode ser incompatível com o modelo,
# provocar erros ou alterar incorretamente a interpretação temporal
# e espectral do sinal, dependendo da implementação instalada.
# Não representa a frequência máxima de pitch detectável.
# Manter 16000 Hz para preservar o fluxo original.
TAXA_AMOSTRAGEM_SWIFTF0_HZ = 16000


# Função: Define a confiança mínima aceita nos resultados do SwiftF0.
# Aplicação: Seleção dos frames válidos após a inferência do modelo.
# Alteração:
#   Aumentar = rejeita mais estimativas incertas.
#   Diminuir = aceita mais estimativas, com maior risco de falsos positivos.
# Pode afetar a estabilidade da frequência mediana apresentada pelo afinador.
# Um valor muito alto pode fazer o afinador não retornar nenhuma frequência.
# Faixa usual: 0.0 a 1.0.
CONFIANCA_MINIMA_SWIFTF0 = 0.85


# Função: Permite fornecer argumentos adicionais ao construtor SwiftF0().
# Aplicação: Configuração interna do detector durante sua inicialização.
# Alteração: Depende exclusivamente dos argumentos suportados pela versão
# instalada da biblioteca.
# Pode permitir ajustar características internas de detecção, caso expostas
# pela biblioteca.
# Um dicionário vazio preserva as configurações nativas.
# Argumentos inexistentes ou incompatíveis podem provocar TypeError.
PARAMETROS_ADICIONAIS_SWIFTF0 = {}


# =============================================================================
# 05. PESTO — DETECÇÃO DE FREQUÊNCIA FUNDAMENTAL
# =============================================================================

# Função: Define a confiança mínima aceita nos resultados do PESTO.
# Aplicação: Seleção dos frames válidos após a inferência do modelo.
# Alteração:
#   Aumentar = maior rejeição de estimativas incertas.
#   Diminuir = maior sensibilidade, mas também maior risco de falsos positivos.
# Pode alterar a quantidade de frames válidos e a frequência mediana.
# Faixa usual: 0.0 a 1.0.
# Não presumir equivalência estatística entre a confiança do PESTO
# e a confiança do SwiftF0, mesmo utilizando valores numéricos iguais.
CONFIANCA_MINIMA_PESTO = 0.80


# Função: Define a unidade temporal dos timestamps retornados pelo PESTO.
# Aplicação: Conversão dos timestamps para segundos antes da saída JSON.
# Alteração:
#   "auto" = utiliza uma heurística baseada na duração do áudio.
#   "ms"   = divide os timestamps por 1000.
#   "s"    = preserva os timestamps sem conversão.
# Uma unidade incorreta pode produzir erros temporais de fator 1000.
# Não altera as frequências detectadas pelo modelo.
# Preferir uma unidade explícita quando a versão instalada for conhecida.
UNIDADE_TEMPO_PESTO = "auto"


# Função: Define a margem utilizada para identificar timestamps em ms.
# Aplicação: Heurística executada exclusivamente no modo de unidade "auto".
# O timestamp final é comparado à duração do áudio multiplicada pelo fator.
# Alteração:
#   Aumentar = dificulta classificar os timestamps como milissegundos.
#   Diminuir = facilita classificar os timestamps como milissegundos.
# Valores muito baixos podem converter erroneamente timestamps em segundos.
# Valores muito altos podem impedir uma conversão necessária.
# Não tem efeito quando UNIDADE_TEMPO_PESTO é "ms" ou "s".
FATOR_DETECCAO_TEMPO_PESTO_EM_MS = 5.0


# Função: Permite fornecer argumentos adicionais à função pesto.predict().
# Aplicação: Configuração interna da inferência de pitch pelo PESTO.
# Alteração: Depende dos parâmetros suportados pela versão instalada.
# Caso disponíveis, esses argumentos podem modificar o modelo selecionado,
# a resolução temporal e outros aspectos internos da inferência.
# Um dicionário vazio preserva o comportamento nativo.
# Argumentos incompatíveis podem provocar erros de execução.
# Não incluir "convert_to_freq", pois já é informado explicitamente pelo código.
PARAMETROS_ADICIONAIS_PESTO = {"step_size": 5.0}


# =============================================================================
# 06. CHORDINO — RECONHECIMENTO HARMÔNICO
# Inclui configurações compartilhadas com a segmentação do BTC.
# =============================================================================

# Função: Identifica o plugin Chordino dentro do ecossistema Vamp.
# Aplicação: Verificação da disponibilidade do plugin durante o health check.
# Alteração: Modifica o identificador procurado na listagem do sonic-annotator.
# Um identificador incorreto pode produzir um diagnóstico de indisponibilidade
# mesmo quando o plugin correto está instalado.
# Não modifica diretamente o algoritmo de reconhecimento harmônico.
IDENTIFICADOR_PLUGIN_CHORDINO = "vamp:nnls-chroma:chordino"


# Função: Define o plugin e a saída específica utilizados na análise harmônica.
# Aplicação: Argumento de transformação enviado ao sonic-annotator.
# Alteração: Permite selecionar outra saída do plugin, caso disponível.
# Diferentes saídas podem produzir estruturas de dados incompatíveis
# com o parser CSV atual.
# A saída "simplechord" é utilizada para obter eventos de acordes.
IDENTIFICADOR_SAIDA_CHORDINO = "vamp:nnls-chroma:chordino:simplechord"


# Função: Define o tempo máximo, em segundos, da verificação do Chordino.
# Aplicação: Timeout do subprocesso que lista os plugins disponíveis.
# Alteração:
#   Aumentar = tolera inicializações e verificações mais demoradas.
#   Diminuir = identifica processos demorados mais rapidamente como falha.
# Valores muito baixos podem gerar falsos diagnósticos de indisponibilidade.
# Não modifica a velocidade ou precisão do reconhecimento de acordes.
TEMPO_LIMITE_HEALTH_CHORDINO_S = 150


# Função: Define o tempo máximo, em segundos, da execução do Chordino.
# Aplicação: Timeout do subprocesso responsável pela análise do áudio.
# Alteração:
#   Aumentar = permite análises mais demoradas e potencialmente áudios maiores.
#   Diminuir = interrompe mais cedo processos lentos ou bloqueados.
# Valores muito baixos podem interromper análises legítimas.
# Valores muito altos aumentam o tempo de espera diante de travamentos.
# Não representa um limite de duração do arquivo de áudio.
TEMPO_LIMITE_ANALISE_CHORDINO_S = 1200


# Função: Define o rótulo substituto para eventos com nome de acorde vazio.
# Aplicação: Normalização dos rótulos na segmentação de Chordino e BTC.
# Alteração: Modifica a representação textual de eventos sem rótulo.
# "N" representa convencionalmente ausência de acorde (No Chord).
# Não força o modelo a reconhecer mais ou menos acordes.
# Também não substitui automaticamente todos os rótulos "N" já emitidos
# pelos motores.
# Alterar pode exigir adaptação do frontend que interpreta os acordes.
ROTULO_SEM_ACORDE = "N"


# Função: Controla a consolidação de eventos consecutivos com o mesmo acorde.
# Aplicação: Pós-processamento compartilhado por Chordino e BTC.
# Alteração:
#   True  = une eventos consecutivos iguais em um único segmento.
#   False = preserva os eventos separados recebidos pela função.
# Exemplo com True:
#   C [0s-1s] + C [1s-2s] = C [0s-2s].
# Exemplo com False:
#   C [0s-1s] e C [1s-2s] permanecem separados.
# Reduz redundância no JSON, mas não corrige acordes incorretos.
# No BTC, eventos já são emitidos apenas quando ocorre mudança de acorde;
# portanto, desativar esta opção não recupera todos os frames de inferência.
UNIFICAR_ACORDES_CONSECUTIVOS = True


# =============================================================================
# 07. BTC — MODELO NEURAL DE RECONHECIMENTO DE ACORDES
# ATENÇÃO: diversos parâmetros estão vinculados ao treinamento do checkpoint.
# =============================================================================

# Função: Define o nome do arquivo YAML de configuração do BTC.
# Aplicação: Carregamento dos parâmetros de arquitetura e extração de features.
# Alteração: Permite utilizar outro arquivo de configuração compatível.
# Pode modificar taxa de amostragem, CQT, arquitetura e processamento temporal.
# Um YAML incompatível pode impedir o carregamento do checkpoint ou gerar
# resultados musicalmente incorretos, mesmo quando a inferência executa.
ARQUIVO_CONFIGURACAO_BTC = "run_config.yaml"


# Função: Define o vocabulário harmônico utilizado pelo modelo BTC.
# Aplicação: Configuração da camada de saída e do mapeamento índice-acorde.
# Alteração:
#   "auto" = identifica o vocabulário pelo nome do checkpoint.
#   "25"   = utiliza o vocabulário harmônico reduzido.
#   "170"  = utiliza o vocabulário harmônico ampliado.
# O vocabulário reduzido contempla principalmente acordes maiores e menores.
# O ampliado permite representar um conjunto mais diversificado de acordes.
# Um vocabulário maior não garante maior precisão.
# O valor precisa corresponder ao checkpoint efetivamente treinado.
VOCABULARIO_BTC = "auto"


# Função: Define o texto procurado no nome do checkpoint BTC.
# Aplicação: Identificação automática do vocabulário harmônico ampliado.
# Alteração: Permite reconhecer outra convenção de nomes de checkpoints.
# Um marcador incorreto pode selecionar o vocabulário errado, provocando
# incompatibilidade dimensional ou interpretação incorreta das classes.
# Só possui efeito quando VOCABULARIO_BTC é "auto".
MARCADOR_CHECKPOINT_VOCABULARIO_AMPLIADO = "large_voca"


# Função: Define o número de classes de saída do vocabulário ampliado.
# Aplicação: Dimensionamento da camada de classificação harmônica do BTC.
# Alteração: Modifica a dimensão esperada da saída do modelo.
# Aumentar não cria novas classes de acordes automaticamente.
# Diminuir não simplifica corretamente um checkpoint já treinado.
# Deve corresponder à arquitetura, aos pesos e ao mapeamento de classes.
# Manter 170 para o checkpoint ampliado correspondente.
QUANTIDADE_ACORDES_BTC_AMPLIADO = 170


# Função: Define o número de classes de saída do vocabulário reduzido.
# Aplicação: Dimensionamento da camada de classificação harmônica do BTC.
# Alteração: Modifica a dimensão esperada da saída do modelo.
# O vocabulário reduzido convencional contém 12 classes maiores,
# 12 classes menores e uma classe de ausência de acorde.
# Alterar este número exige pesos e mapeamento de classes compatíveis.
# Manter 25 para o checkpoint reduzido correspondente.
QUANTIDADE_ACORDES_BTC_REDUZIDO = 25


# Função: Define o dispositivo computacional utilizado pelo BTC.
# Aplicação: Carregamento e execução do modelo neural PyTorch.
# Alteração:
#   "cpu"    = utiliza o processador.
#   "cuda"   = tenta utilizar uma GPU compatível com CUDA.
#   "cuda:0" = seleciona explicitamente a primeira GPU CUDA.
# Utilizar GPU exige hardware, drivers, PyTorch e movimentação de tensores
# compatíveis com o dispositivo selecionado.
# Alterar apenas esta constante não garante suporte a GPU em todo o pipeline.
# Manter "cpu" para preservar o objetivo de execução exclusivamente em CPU.
DISPOSITIVO_BTC = "cpu"


# Função: Define uma constante positiva de estabilização numérica.
# Aplicação: Adicionada à magnitude da CQT antes do logaritmo natural.
# Evita calcular log(0), que produziria infinito negativo.
# Alteração:
#   Aumentar = eleva o piso espectral e reduz a distinção entre magnitudes
#              extremamente pequenas.
#   Diminuir = preserva maior distinção entre magnitudes pequenas, mas pode
#              aumentar a magnitude dos valores negativos do logaritmo.
# Valores iguais ou inferiores a zero podem provocar resultados inválidos.
# Alterar também modifica a distribuição das features recebidas pelo modelo.
# Deve permanecer compatível com o pré-processamento do treinamento.
EPSILON_LOGARITMO_CQT_BTC = 1e-6


# Função: Define o valor utilizado no preenchimento de frames incompletos.
# Aplicação: Padding das features normalizadas para completar o último
# bloco temporal processado pelo modelo BTC.
# Alteração: Modifica os valores artificiais inseridos após o áudio real.
# Valores diferentes podem influenciar as previsões próximas ao final
# da gravação devido ao mecanismo de atenção do modelo.
# Zero é neutro em relação à média no espaço normalizado, mas não
# representa necessariamente silêncio acústico.
VALOR_PREENCHIMENTO_FRAMES_BTC = 0


# Função: Define a margem temporal aceita após o final do áudio.
# Aplicação: Validação dos timestamps produzidos pelos frames do BTC.
# A margem equivale à duração de um frame multiplicada por este valor.
# Alteração:
#   Aumentar = aceita previsões temporalmente mais distantes do final real.
#   Diminuir = torna a exclusão dos frames finais mais restritiva.
# Valores elevados podem permitir eventos que ultrapassam a duração
# real da gravação ou provenientes do preenchimento artificial.
# Zero restringe a aceitação de timestamps à duração informada do áudio.
TOLERANCIA_FINAL_BTC_EM_FRAMES = 0.0


# -----------------------------------------------------------------------------
# 07.1. SOBRESCRITA DOS PARÂMETROS ORIGINAIS DO YAML
#
# None = utiliza a configuração original do modelo.
#
# ATENÇÃO: alterar estes parâmetros pode modificar a representação
# espectral e temporal esperada pelo checkpoint treinado.
# -----------------------------------------------------------------------------

# Função: Define a taxa de amostragem utilizada pelo BTC.
# Aplicação: Carregamento e reamostragem do áudio antes da extração CQT.
# Alteração:
#   None     = utiliza config.mp3["song_hz"] do YAML.
#   Aumentar = eleva a frequência de Nyquist e modifica a duração temporal
#              de cada frame quando o hop permanece constante.
#   Diminuir = reduz a frequência de Nyquist e aumenta a duração temporal
#              dos frames quando o hop permanece constante.
# Pode modificar o custo computacional e tornar determinadas bandas
# da CQT incompatíveis com a frequência de Nyquist.
# Não garante melhoria de precisão com taxas mais elevadas.
TAXA_AMOSTRAGEM_BTC_HZ = None


# Função: Define o intervalo, em amostras, entre frames consecutivos da CQT.
# Aplicação: Parâmetro hop_length da extração de características espectrais.
# Alteração:
#   None     = utiliza config.feature["hop_length"] do YAML.
#   Aumentar = menos frames por segundo, menor resolução temporal
#              e potencial redução de processamento.
#   Diminuir = mais frames por segundo, maior resolução temporal
#              e potencial aumento de processamento.
# Duração de cada frame em segundos = hop_length / taxa_amostragem.
# Alterações podem afetar a identificação temporal das mudanças de acorde
# e tornar o contexto temporal diferente daquele utilizado no treinamento.
SALTO_CQT_BTC_AMOSTRAS = None


# Função: Define a quantidade de bandas espectrais da CQT em cada oitava.
# Aplicação: Parâmetro bins_per_octave da Constant-Q Transform.
# Alteração:
#   None     = utiliza config.feature["bins_per_octave"] do YAML.
#   Aumentar = maior detalhamento espectral dentro de cada oitava,
#              mas menor cobertura total de oitavas se n_bins for fixo.
#   Diminuir = menor detalhamento espectral dentro de cada oitava,
#              mas maior cobertura total se n_bins for fixo.
# Exemplos:
#   12 = uma banda por semitom.
#   24 = duas bandas por semitom.
#   36 = três bandas por semitom.
# Resolução espectral adicional não garante melhor reconhecimento harmônico.
# Alterar modifica a representação aprendida durante o treinamento.
BANDAS_CQT_BTC_POR_OITAVA = None


# Função: Define a quantidade total de bandas espectrais extraídas pela CQT.
# Aplicação: Parâmetro n_bins da extração de features do BTC.
# Alteração:
#   None     = utiliza config.feature["n_bins"] do YAML.
#   Aumentar = amplia a quantidade de bandas e, mantendo as bandas por
#              oitava constantes, amplia a cobertura espectral.
#   Diminuir = reduz a quantidade de bandas e a cobertura espectral.
# Pode alterar o consumo de memória e processamento.
# Também modifica a dimensão das features de entrada e pode causar
# incompatibilidade direta com a arquitetura e a normalização do checkpoint.
QUANTIDADE_BANDAS_CQT_BTC = None


# Função: Define a quantidade de frames processados em cada bloco temporal.
# Aplicação: Divisão das features em sequências para inferência do BTC.
# Alteração:
#   None     = utiliza config.model["timestep"] do YAML.
#   Aumentar = fornece potencialmente maior contexto temporal por bloco,
#              com maior custo de memória e atenção.
#   Diminuir = reduz o contexto temporal e o tamanho dos blocos.
# A duração aproximada do contexto em segundos é:
#   quantidade_frames * hop_length / taxa_amostragem.
# Blocos menores podem prejudicar a compreensão de progressões harmônicas.
# Blocos maiores não garantem melhoria e podem exceder as dimensões
# suportadas pela arquitetura ou aumentar substancialmente o processamento.
QUANTIDADE_FRAMES_POR_BLOCO_BTC = None


# =============================================================================
# 08. BASIC PITCH — TRANSCRIÇÃO MUSICAL POLIFÔNICA
# =============================================================================

# Função: Define um caminho personalizado para o modelo Basic Pitch.
# Aplicação: Seleção e carregamento do modelo antes da transcrição.
# Alteração:
#   ""            = utiliza o modelo distribuído com a biblioteca.
#   Caminho válido = utiliza o modelo indicado pelo usuário.
# Permite experimentar outras versões ou formatos de modelo.
# O modelo precisa ser compatível com a interface de inferência instalada.
# Um caminho incorreto ou modelo incompatível impede a transcrição.
CAMINHO_MODELO_BASIC_PITCH = ""


# Função: Define a preferência pelo modelo no formato ONNX.
# Aplicação: Seleção automática do arquivo de modelo padrão do Basic Pitch.
# Alteração:
#   True  = prefere o arquivo ONNX quando disponível.
#   False = utiliza o caminho padrão distribuído pela biblioteca.
# ONNX pode reduzir dependências e melhorar a eficiência em determinados
# ambientes de execução.
# Não existe garantia universal de que ONNX será mais rápido.
# A preferência depende da disponibilidade do arquivo e do runtime.
# Um caminho de modelo explicitamente configurado possui precedência.
PREFERIR_MODELO_ONNX_BASIC_PITCH = True


# Função: Define a quantidade máxima de notas transcritas exportadas no JSON.
# Aplicação: Limitação dos resultados após a inferência do Basic Pitch.
# Alteração:
#   Aumentar = preserva mais notas detectadas, produzindo JSON maior.
#   Diminuir = reduz a quantidade de notas exportadas e o tamanho do JSON.
# As notas são organizadas cronologicamente; o limite pode descartar
# todas as notas posteriores ao ponto em que for atingido.
# Não reduz diretamente o custo da inferência neural.
# Valores baixos podem truncar músicas completas; o payload reporta total_notes e truncated.


# Função: Permite fornecer configurações adicionais à função predict().
# Aplicação: Inferência e pós-processamento de notas do Basic Pitch.
# Alteração: Depende dos parâmetros fornecidos neste dicionário e da
# compatibilidade com a versão instalada da biblioteca.
#
# Parâmetros frequentemente disponíveis:
#
# onset_threshold:
#   Controla o limiar de identificação dos inícios das notas.
#   Aumentar = exige evidência mais forte para iniciar uma nota.
#   Diminuir = aumenta a sensibilidade a ataques, inclusive falsos positivos.
#
# frame_threshold:
#   Controla o limiar de ativação dos frames utilizados na detecção de notas.
#   Aumentar = tende a rejeitar ativações mais fracas e pode encurtar notas.
#   Diminuir = tende a preservar ativações mais fracas, podendo alongar
#              notas ou aumentar falsos positivos.
#
# minimum_note_length:
#   Define a duração mínima das notas, em milissegundos.
#   Aumentar = elimina mais eventos curtos, inclusive notas legítimas rápidas.
#   Diminuir = preserva eventos curtos, incluindo possíveis artefatos.
#
# minimum_frequency:
#   Define a frequência mínima considerada na transcrição, em Hertz.
#   Aumentar = restringe a região grave aceita.
#   Diminuir = permite considerar regiões mais graves dentro do suporte do modelo.
#
# maximum_frequency:
#   Define a frequência máxima considerada na transcrição, em Hertz.
#   Aumentar = permite considerar regiões mais agudas dentro do suporte do modelo.
#   Diminuir = restringe a região aguda aceita.
#
# Um dicionário vazio preserva todos os valores padrão da versão instalada.
# Os parâmetros acima não devem ser presumidos como universais entre versões.

# =============================================================================
# BASIC PITCH — PERFIL DE ALTA PRECISÃO (BAIXO FALSO POSITIVO)
# =============================================================================

PARAMETROS_ADICIONAIS_BASIC_PITCH = {

    # Limiar mínimo de evidência para detectar o ataque de uma nota.
    # Original: 0.50
    # Aumentar: exige evidência forte de ataque e reduz notas fantasmas/ruído.
    "onset_threshold": 0.75,

    # Limiar de ativação para manutenção de uma nota.
    # Original: 0.30
    # Aumentar: rejeita ressonâncias fracas, vazamento harmônico e reverberação.
    "frame_threshold": 0.45,

    # Duração mínima de uma nota, em milissegundos.
    # Original: 127.7 ms (58 frames)
    # Mantido no piso calibrado da biblioteca para descartar micro-artefatos.
    "minimum_note_length": 127.7,

    # Desativa a recuperação adicional de notas por energia residual.
    # Original: True
    # Pode reduzir notas espúrias sem ataques bem definidos.
    # Também pode eliminar notas legítimas com ataques pouco evidentes.
    "melodia_trick": False,

    # Limite inferior da extensão convencional do piano: A0.
    "minimum_frequency": 27.5,

    # Limite superior da extensão convencional do piano: C8.
    "maximum_frequency": 4186.01,

    # Desabilita pitch bends simultâneos na representação MIDI.
    # Não interfere diretamente na detecção de harmônicos.
    "multiple_pitch_bends": False,
}

# Evita truncar prematuramente a transcrição de uma obra completa.
LIMITE_NOTAS_BASIC_PITCH_JSON = 100000



# Função: Define os nomes das 12 classes de altura musical cromática.
# Aplicação: Conversão dos números MIDI detectados para nomes de notas.
# Alteração: Modifica exclusivamente a representação textual das notas.
# Exemplo:
#   MIDI 60 -> C4
#   MIDI 61 -> C#4
# Permite substituir a nomenclatura inglesa por nomes em português.
# Também permite representar acidentes utilizando bemóis em vez de sustenidos.
# Não modifica as frequências, a afinação ou os números MIDI detectados.
# Deve conter exatamente 12 elementos na ordem cromática correta.
NOMES_NOTAS_MIDI = (
    "C",   # Classe MIDI 0  — Dó
    "C#",  # Classe MIDI 1  — Dó sustenido / Ré bemol
    "D",   # Classe MIDI 2  — Ré
    "D#",  # Classe MIDI 3  — Ré sustenido / Mi bemol
    "E",   # Classe MIDI 4  — Mi
    "F",   # Classe MIDI 5  — Fá
    "F#",  # Classe MIDI 6  — Fá sustenido / Sol bemol
    "G",   # Classe MIDI 7  — Sol
    "G#",  # Classe MIDI 8  — Sol sustenido / Lá bemol
    "A",   # Classe MIDI 9  — Lá
    "A#",  # Classe MIDI 10 — Lá sustenido / Si bemol
    "B",   # Classe MIDI 11 — Si
)


# =============================================================================
# 09. PRECISÃO NUMÉRICA DA SERIALIZAÇÃO JSON
# Controla o arredondamento dos resultados, não a precisão dos modelos.
# =============================================================================

# Função: Define o número de casas decimais dos timestamps de pitch.
# Aplicação: Serialização dos frames temporais do SwiftF0 e PESTO.
# Alteração:
#   Aumentar = preserva mais detalhes numéricos do timestamp.
#   Diminuir = aumenta o arredondamento temporal.
# Exemplos:
#   2 = resolução de representação de 10 ms.
#   3 = resolução de representação de 1 ms.
#   4 = resolução de representação de 0,1 ms.
# Não modifica o intervalo temporal real entre as inferências.
CASAS_DECIMAIS_TEMPO_PITCH = 4


# Função: Define o número de casas decimais das frequências em Hertz.
# Aplicação: Exportação das frequências individuais e da frequência mediana.
# Alteração:
#   Aumentar = preserva mais dígitos das estimativas de frequência.
#   Diminuir = produz valores mais arredondados e potencialmente menores.
# Exemplos:
#   1 = 440.1 Hz.
#   2 = 440.12 Hz.
#   3 = 440.123 Hz.
# Mais casas decimais não significam maior exatidão do afinador.
CASAS_DECIMAIS_FREQUENCIA_HZ = 3


# Função: Define o número de casas decimais dos valores de confiança.
# Aplicação: Exportação da confiança individual dos frames e da média.
# Alteração:
#   Aumentar = preserva diferenças numéricas menores entre os scores.
#   Diminuir = reduz o detalhamento numérico apresentado.
# A filtragem por confiança acontece antes desse arredondamento.
# Não modifica diretamente quais estimativas são aceitas.
CASAS_DECIMAIS_CONFIANCA = 4


# Função: Define o número de casas decimais dos limites temporais dos eventos.
# Aplicação: Serialização dos segmentos de acordes do Chordino e BTC
# e dos tempos de início e término das notas do Basic Pitch.
# Alteração:
#   Aumentar = preserva maior detalhamento numérico temporal.
#   Diminuir = torna os limites temporais mais arredondados.
# Valores muito baixos podem fazer eventos curtos apresentarem início
# e término numericamente iguais após o arredondamento.
# Não aumenta a resolução temporal original dos modelos.
CASAS_DECIMAIS_TEMPO_SEGMENTOS = 4


# Função: Define o número de casas decimais da amplitude das notas.
# Aplicação: Exportação da amplitude estimada pelo Basic Pitch.
# Alteração:
#   Aumentar = preserva diferenças menores entre amplitudes.
#   Diminuir = reduz a diferenciação numérica entre amplitudes semelhantes.
# Não altera diretamente a sensibilidade da transcrição.
# A amplitude fornecida pelo modelo não equivale necessariamente a
# decibéis, intensidade acústica absoluta ou velocidade MIDI calibrada.
CASAS_DECIMAIS_AMPLITUDE_NOTAS = 4


# Função: Define o número de casas decimais da duração total do áudio.
# Aplicação: Serialização da propriedade duration_s no JSON principal.
# Alteração:
#   Aumentar = preserva maior detalhamento numérico da duração.
#   Diminuir = apresenta uma duração mais arredondada.
# Com 3 casas decimais, a representação possui resolução de 1 ms.
# Não modifica a quantidade de amostras nem a duração real do áudio.
CASAS_DECIMAIS_DURACAO_AUDIO = 3


# Função: Define o número de casas decimais da latência de processamento.
# Aplicação: Serialização do tempo de execução de cada motor, em milissegundos.
# Alteração:
#   Aumentar = preserva mais dígitos do tempo medido.
#   Diminuir = simplifica a representação do tempo de processamento.
# Exemplos:
#   0 = resolução de representação de 1 ms.
#   1 = resolução de representação de 0,1 ms.
#   2 = resolução de representação de 0,01 ms.
# Não modifica a velocidade real de execução.
# A latência medida pode incluir importações, carregamento do modelo,
# pré-processamento e inferência, conforme a posição do cronômetro.
CASAS_DECIMAIS_LATENCIA_MS = 2


# Fim das configuracoes editaveis.


def parse_args() -> argparse.Namespace:
    parser = argparse.ArgumentParser(description="Analisador musical CPU (SwiftF0, PESTO, Chordino, BTC, Basic Pitch)")
    parser.add_argument("--mode", choices=tuple(MOTORES_POR_MODO), default=MODO_PADRAO)
    parser.add_argument("--engines", default=MOTORES_EXPLICITOS_PADRAO, help="Lista separada por vírgula: swiftf0,pesto,chordino,btc,basic_pitch")
    parser.add_argument("--wav", default=CAMINHO_WAV_PADRAO, help="Caminho opcional de WAV; se omitido, lê bytes WAV do stdin")
    parser.add_argument("--btc-repo", default=CAMINHO_REPOSITORIO_BTC)
    parser.add_argument("--btc-checkpoint", default=CAMINHO_CHECKPOINT_BTC)
    parser.add_argument("--sonic-annotator", default=CAMINHO_SONIC_ANNOTATOR)
    parser.add_argument("--vamp-path", default=CAMINHO_PLUGINS_VAMP)
    parser.add_argument("--config-json", default="", help="JSON opcional para sobrescrever parâmetros dos motores")
    return parser.parse_args()


def aplicar_configuracao_json(raw_json: str) -> None:
    if not raw_json or not raw_json.strip():
        return
    cfg = json.loads(raw_json)
    if not isinstance(cfg, dict):
        raise ValueError("A configuração dos motores deve ser um objeto JSON.")
    global ATIVAR_FILTRO_PASSA_ALTAS, FREQUENCIA_CORTE_PASSA_ALTAS_HZ, ORDEM_FILTRO_PASSA_ALTAS
    global FREQUENCIA_MINIMA_PITCH_HZ, FREQUENCIA_MAXIMA_PITCH_HZ, CONFIANCA_MINIMA_SWIFTF0, CONFIANCA_MINIMA_PESTO
    global IDENTIFICADOR_SAIDA_CHORDINO, UNIFICAR_ACORDES_CONSECUTIVOS, VOCABULARIO_BTC, TOLERANCIA_FINAL_BTC_EM_FRAMES

    if "enable_highpass" in cfg:
        ATIVAR_FILTRO_PASSA_ALTAS = bool(cfg["enable_highpass"])
    if "highpass_cutoff_hz" in cfg:
        FREQUENCIA_CORTE_PASSA_ALTAS_HZ = float(cfg["highpass_cutoff_hz"])
    if "highpass_order" in cfg:
        ORDEM_FILTRO_PASSA_ALTAS = int(cfg["highpass_order"])
    if "min_pitch_hz" in cfg:
        FREQUENCIA_MINIMA_PITCH_HZ = float(cfg["min_pitch_hz"])
    if "max_pitch_hz" in cfg:
        FREQUENCIA_MAXIMA_PITCH_HZ = float(cfg["max_pitch_hz"])
    if "swiftf0_confidence" in cfg:
        CONFIANCA_MINIMA_SWIFTF0 = float(cfg["swiftf0_confidence"])
    if "pesto_confidence" in cfg:
        CONFIANCA_MINIMA_PESTO = float(cfg["pesto_confidence"])
    if "pesto_step_size_ms" in cfg and float(cfg["pesto_step_size_ms"]) != 10.0:
        PARAMETROS_ADICIONAIS_PESTO["step_size"] = float(cfg["pesto_step_size_ms"])
    if "merge_consecutive_chords" in cfg:
        UNIFICAR_ACORDES_CONSECUTIVOS = bool(cfg["merge_consecutive_chords"])
    if "chordino_output" in cfg:
        saida = str(cfg["chordino_output"])
        if saida == "chordnotes":
            IDENTIFICADOR_SAIDA_CHORDINO = "vamp:nnls-chroma:chordino:chordnotes"
        elif saida == "simplechord":
            IDENTIFICADOR_SAIDA_CHORDINO = "vamp:nnls-chroma:chordino:simplechord"
        else:
            raise ValueError(f"chordino_output inválido: {saida}")
    if "btc_vocabulary" in cfg:
        VOCABULARIO_BTC = str(cfg["btc_vocabulary"])
    if "btc_end_tolerance_frames" in cfg:
        TOLERANCIA_FINAL_BTC_EM_FRAMES = float(cfg["btc_end_tolerance_frames"])
    for dst, src in (
        ("onset_threshold", "basic_pitch_onset"),
        ("frame_threshold", "basic_pitch_frame"),
        ("minimum_note_length", "basic_pitch_min_note_ms"),
        ("melodia_trick", "basic_pitch_melodia_trick"),
        ("minimum_frequency", "basic_pitch_min_freq"),
        ("maximum_frequency", "basic_pitch_max_freq"),
        ("multiple_pitch_bends", "basic_pitch_multiple_pitch_bends"),
    ):
        if src in cfg:
            PARAMETROS_ADICIONAIS_BASIC_PITCH[dst] = cfg[src]


def resolve_requested_engines(mode: str, engines_arg: str) -> set[str]:
    requested = ({part.strip().lower() for part in engines_arg.split(",") if part.strip()}
                 if engines_arg.strip() else set(MOTORES_POR_MODO.get(mode, ())))
    supported = set().union(*MOTORES_POR_MODO.values())
    unknown = requested - supported
    if unknown:
        raise ValueError(f"Motores desconhecidos: {', '.join(sorted(unknown))}.")
    if not requested:
        raise ValueError("Escolha pelo menos um motor para análise.")
    return requested


def check_health(args: argparse.Namespace) -> dict[str, Any]:
    versions: dict[str, str] = {"python": sys.version.split()[0]}
    engines: dict[str, bool] = {
        "swiftf0": False,
        "pesto": False,
        "chordino": False,
        "btc": False,
        "basic_pitch": False,
    }
    warnings: list[str] = []

    try:
        import torch
        versions["torch"] = str(torch.__version__)
    except Exception as exc:
        warnings.append(f"PyTorch indisponível: {exc}")

    try:
        import swift_f0  # noqa: F401
        engines["swiftf0"] = True
    except Exception as exc:
        warnings.append(f"SwiftF0 indisponível: {exc}")

    try:
        import pesto  # noqa: F401
        engines["pesto"] = True
    except Exception as exc:
        warnings.append(f"PESTO indisponível: {exc}")

    try:
        import librosa
        versions["librosa"] = str(librosa.__version__)
        btc_repo_ok = Path(args.btc_repo).is_dir() and (Path(args.btc_repo) / "btc_model.py").is_file()
        btc_ckpt_ok = Path(args.btc_checkpoint).is_file()
        engines["btc"] = btc_repo_ok and btc_ckpt_ok
        if not btc_repo_ok:
            warnings.append(f"Repositório BTC não encontrado em {args.btc_repo}")
        if not btc_ckpt_ok:
            warnings.append(f"Checkpoint BTC não encontrado em {args.btc_checkpoint}")
    except Exception as exc:
        warnings.append(f"Librosa/BTC indisponível: {exc}")

    sonic_bin = shutil.which(args.sonic_annotator) or (args.sonic_annotator if os.path.isfile(args.sonic_annotator) else None)
    if sonic_bin:
        env = os.environ.copy()
        env["VAMP_PATH"] = args.vamp_path
        try:
            proc = subprocess.run([sonic_bin, "-l"], env=env, capture_output=True, text=True, timeout=TEMPO_LIMITE_HEALTH_CHORDINO_S)
            has_chordino = proc.returncode == 0 and IDENTIFICADOR_PLUGIN_CHORDINO.lower() in proc.stdout.lower()
            engines["chordino"] = has_chordino
            if not has_chordino:
                warnings.append("sonic-annotator executou, mas o plugin vamp:nnls-chroma:chordino não foi listado.")
        except Exception as exc:
            warnings.append(f"Falha ao consultar sonic-annotator: {exc}")
    else:
        warnings.append(f"sonic-annotator não encontrado em {args.sonic_annotator}")

    try:
        from basic_pitch import ICASSP_2022_MODEL_PATH
        from basic_pitch.inference import predict  # noqa: F401
        engines["basic_pitch"] = Path(resolver_modelo_basic_pitch(ICASSP_2022_MODEL_PATH)).exists()
    except Exception as exc:
        warnings.append(f"Basic Pitch indisponível: {exc}")

    return {
        "schema_version": VERSAO_ESQUEMA_JSON,
        "ok": any(engines.values()),
        "engines": engines,
        "versions": versions,
        "warnings": warnings,
    }


def load_mono_audio(wav_path: str) -> tuple[Any, int, float]:
    import numpy as np
    import soundfile as sf

    data, sr = sf.read(wav_path, dtype="float32", always_2d=True)
    if len(data) == 0 or sr <= 0 or not np.isfinite(data).all():
        raise ValueError("Áudio vazio ou com amostras inválidas.")
    mono = np.mean(data, axis=1).astype(np.float32)
    duration = float(len(mono) / sr)
    return mono, int(sr), duration


def read_audio_metadata(wav_path: str) -> tuple[int, float]:
    import soundfile as sf

    info = sf.info(wav_path)
    if info.frames <= 0 or info.samplerate <= 0:
        raise ValueError("Áudio vazio ou com taxa de amostragem inválida.")
    return int(info.samplerate), float(info.frames / info.samplerate)


def highpass_filter(mono: Any, sr: int, cutoff_hz: float | None = None) -> Any:
    import numpy as np
    from scipy.signal import butter, sosfiltfilt

    if cutoff_hz is None:
        cutoff_hz = FREQUENCIA_CORTE_PASSA_ALTAS_HZ
    if not ATIVAR_FILTRO_PASSA_ALTAS or len(mono) <= MINIMO_AMOSTRAS_PARA_FILTRAGEM or sr <= cutoff_hz * FATOR_MINIMO_TAXA_AMOSTRAGEM_PARA_FILTRO:
        return mono
    sos = butter(ORDEM_FILTRO_PASSA_ALTAS, cutoff_hz, btype="highpass", fs=sr, output="sos")
    return sosfiltfilt(sos, mono).astype(np.float32)


def resample_audio(mono: Any, src_sr: int, dst_sr: int) -> Any:
    if src_sr == dst_sr:
        return mono
    try:
        import soxr
        return soxr.resample(mono, src_sr, dst_sr).astype("float32")
    except Exception:
        from scipy.signal import resample_poly
        divisor = math.gcd(src_sr, dst_sr)
        return resample_poly(mono, dst_sr // divisor, src_sr // divisor).astype("float32")


def downsample_frames(frames: list[dict[str, float]], limit: int | None = None) -> list[dict[str, float]]:
    if limit is None:
        limit = LIMITE_FRAMES_PITCH_JSON
    if limit == 0:
        return []
    if len(frames) <= limit:
        return frames
    step = len(frames) / limit
    return [frames[int(i * step)] for i in range(limit)]


def summarize_pitch_frames(
    timestamps: list[float],
    pitches: list[float],
    confidences: list[float],
    min_confidence: float = CONFIANCA_MINIMA_PITCH_PADRAO,
) -> tuple[float | None, float, list[dict[str, float]]]:
    import numpy as np

    valid_pitches: list[float] = []
    valid_confs: list[float] = []
    frames: list[dict[str, float]] = []

    for t, f0, conf in zip(timestamps, pitches, confidences):
        if math.isfinite(f0) and math.isfinite(conf) and f0 > FREQUENCIA_MINIMA_PITCH_HZ and f0 < FREQUENCIA_MAXIMA_PITCH_HZ and conf >= min_confidence:
            valid_pitches.append(float(f0))
            valid_confs.append(float(conf))
            frames.append({
                "time_s": round(float(t), CASAS_DECIMAIS_TEMPO_PITCH),
                "hz": round(float(f0), CASAS_DECIMAIS_FREQUENCIA_HZ),
                "confidence": round(float(conf), CASAS_DECIMAIS_CONFIANCA),
            })

    if not valid_pitches:
        return None, 0.0, []

    median_hz = float(np.median(valid_pitches))
    mean_conf = float(np.mean(valid_confs))
    return round(median_hz, CASAS_DECIMAIS_FREQUENCIA_HZ), round(mean_conf, CASAS_DECIMAIS_CONFIANCA), downsample_frames(frames)


def run_swiftf0(filtered_mono: Any, sr: int) -> dict[str, Any]:
    started = time.perf_counter()
    from swift_f0 import SwiftF0

    audio_swiftf0 = resample_audio(filtered_mono, sr, TAXA_AMOSTRAGEM_SWIFTF0_HZ)
    detector = SwiftF0(**PARAMETROS_ADICIONAIS_SWIFTF0)
    res = detector.detect(audio_swiftf0, TAXA_AMOSTRAGEM_SWIFTF0_HZ)

    timestamps = [float(x) for x in res.timestamps]
    pitches = [float(x) for x in res.pitch_hz]
    confs = [float(x) for x in res.confidence]
    median_hz, mean_conf, frames = summarize_pitch_frames(timestamps, pitches, confs, min_confidence=CONFIANCA_MINIMA_SWIFTF0)

    return {
        "engine": "swiftf0",
        "median_hz": median_hz,
        "confidence": mean_conf,
        "latency_ms": round((time.perf_counter() - started) * 1000.0, CASAS_DECIMAIS_LATENCIA_MS),
        "frames": frames,
    }


def run_pesto(filtered_mono: Any, sr: int) -> dict[str, Any]:
    started = time.perf_counter()
    import torch
    import pesto

    tensor = torch.from_numpy(filtered_mono).unsqueeze(0).to(dtype=torch.float32)
    timesteps, pitch, confidence, _ = pesto.predict(tensor, sr, convert_to_freq=True, **PARAMETROS_ADICIONAIS_PESTO)

    def to_list(value: Any) -> list[float]:
        if hasattr(value, "detach"):
            value = value.detach().cpu().numpy()
        return [float(x) for x in value.reshape(-1)]

    ts_list = to_list(timesteps)
    # pesto pode retornar timesteps em ms ou s dependendo da versão; se > duração estimada * 2, converte de ms para s
    duration_s = len(filtered_mono) / float(sr) if sr > 0 else 0.0
    if UNIDADE_TEMPO_PESTO == "ms" or (UNIDADE_TEMPO_PESTO == "auto" and ts_list and duration_s > 0 and ts_list[-1] > duration_s * FATOR_DETECCAO_TEMPO_PESTO_EM_MS):
        ts_list = [t / 1000.0 for t in ts_list]

    median_hz, mean_conf, frames = summarize_pitch_frames(
        ts_list, to_list(pitch), to_list(confidence), min_confidence=CONFIANCA_MINIMA_PESTO
    )

    return {
        "engine": "pesto",
        "median_hz": median_hz,
        "confidence": mean_conf,
        "latency_ms": round((time.perf_counter() - started) * 1000.0, CASAS_DECIMAIS_LATENCIA_MS),
        "frames": frames,
    }


def merge_chord_events(events: list[tuple[float, str]], total_duration: float) -> list[dict[str, Any]]:
    if not events:
        return []

    events.sort(key=lambda item: item[0])
    segments: list[dict[str, Any]] = []
    for idx, (start, label) in enumerate(events):
        end = events[idx + 1][0] if idx + 1 < len(events) else max(total_duration, start)
        if end <= start:
            continue
        clean_label = label.strip() or ROTULO_SEM_ACORDE
        if UNIFICAR_ACORDES_CONSECUTIVOS and segments and segments[-1]["chord"] == clean_label:
            segments[-1]["end"] = round(float(end), CASAS_DECIMAIS_TEMPO_SEGMENTOS)
        else:
            segments.append({
                "chord": clean_label,
                "start": round(float(start), CASAS_DECIMAIS_TEMPO_SEGMENTOS),
                "end": round(float(end), CASAS_DECIMAIS_TEMPO_SEGMENTOS),
            })
    return segments


def run_chordino(wav_path: str, total_duration: float, sonic_bin: str, vamp_path: str) -> dict[str, Any]:
    started = time.perf_counter()
    env = os.environ.copy()
    env["VAMP_PATH"] = vamp_path

    proc = subprocess.run(
        [sonic_bin, "-d", IDENTIFICADOR_SAIDA_CHORDINO, "-w", "csv", "--csv-stdout", wav_path],
        env=env,
        capture_output=True,
        text=True,
        timeout=TEMPO_LIMITE_ANALISE_CHORDINO_S,
    )
    if proc.returncode != 0:
        raise RuntimeError(f"sonic-annotator retornou código {proc.returncode}: {proc.stderr.strip()}")

    events: list[tuple[float, str]] = []
    reader = csv.reader(io.StringIO(proc.stdout))
    is_chordnotes = IDENTIFICADOR_SAIDA_CHORDINO.endswith(":chordnotes")
    grouped_notes: dict[float, list[str]] = {}
    for row in reader:
        if is_chordnotes and len(row) >= 4:
            try:
                ts = float(row[1])
                midi_val = int(round(float(row[3])))
                if not math.isfinite(ts) or not (0 <= midi_val <= 127):
                    continue
                grouped_notes.setdefault(round(ts, 4), []).append(midi_to_note_name(midi_val))
            except ValueError:
                continue
            continue
        if len(row) == 2:
            ts_str, label = row[0], row[1]
        elif len(row) >= 3:
            ts_str, label = row[1], row[2]
        else:
            continue
        try:
            ts = float(ts_str)
            if math.isfinite(ts):
                events.append((ts, label))
        except ValueError:
            continue
    if is_chordnotes and grouped_notes:
        for ts in sorted(grouped_notes):
            events.append((ts, "+".join(dict.fromkeys(grouped_notes[ts]))))

    return {
        "engine": "chordino",
        "latency_ms": round((time.perf_counter() - started) * 1000.0, CASAS_DECIMAIS_LATENCIA_MS),
        "segments": merge_chord_events(events, total_duration),
    }


def load_btc_checkpoint(path: Path, torch: Any, np: Any) -> dict[str, Any]:
    with path.open("rb") as checkpoint:
        digest = hashlib.file_digest(checkpoint, "sha256").hexdigest()
        checkpoint.seek(0)
        try:
            if digest in TRUSTED_LEGACY_BTC_SHA256:
                # Load the exact bytes that were verified even if the open file is modified in place.
                verified = checkpoint.read(16 * 1024 * 1024 + 1)
                if hashlib.sha256(verified).hexdigest() != digest:
                    raise ValueError("O checkpoint BTC foi alterado durante a verificação.")
                multiarray = getattr(getattr(np, "_core", None), "multiarray", None)
                if multiarray is None:
                    multiarray = np.core.multiarray
                types = [(multiarray.scalar, "numpy.core.multiarray.scalar"),
                         np.dtype, type(np.dtype(np.float64))]
                with torch.serialization.safe_globals(types):
                    return torch.load(io.BytesIO(verified), map_location=DISPOSITIVO_BTC, weights_only=True)
            return torch.load(checkpoint, map_location=DISPOSITIVO_BTC, weights_only=True)
        except (pickle.UnpicklingError, RuntimeError) as exc:
            raise ValueError("O checkpoint BTC foi rejeitado pelo carregamento restrito. "
                             "Use os pesos verificados do Panda ou um checkpoint compatível.") from exc


def run_btc(wav_path: str, total_duration: float, btc_repo: str, btc_checkpoint: str) -> dict[str, Any]:
    started = time.perf_counter()
    import librosa
    import numpy as np
    import torch

    if not hasattr(np, "float"):
        np.float = float  # type: ignore[attr-defined]
    if not hasattr(np, "int"):
        np.int = int  # type: ignore[attr-defined]

    import types
    import yaml

    if btc_repo not in sys.path:
        sys.path.insert(0, btc_repo)

    from btc_model import BTC_model
    from utils.mir_eval_modules import idx2chord, idx2voca_chord

    config_path = Path(btc_repo) / ARQUIVO_CONFIGURACAO_BTC
    with open(config_path, "r", encoding="utf-8") as cfg_file:
        raw_cfg = yaml.safe_load(cfg_file)
    config = types.SimpleNamespace(**raw_cfg)
    for grupo, chave, valor in (
        (config.mp3, "song_hz", TAXA_AMOSTRAGEM_BTC_HZ),
        (config.feature, "hop_length", SALTO_CQT_BTC_AMOSTRAS),
        (config.feature, "bins_per_octave", BANDAS_CQT_BTC_POR_OITAVA),
        (config.feature, "n_bins", QUANTIDADE_BANDAS_CQT_BTC),
        (config.model, "timestep", QUANTIDADE_FRAMES_POR_BLOCO_BTC),
    ):
        if valor is not None:
            grupo[chave] = valor
    large_voca = (MARCADOR_CHECKPOINT_VOCABULARIO_AMPLIADO in Path(btc_checkpoint).name.lower() if VOCABULARIO_BTC == "auto" else VOCABULARIO_BTC == "170")
    if large_voca:
        config.model["num_chords"] = QUANTIDADE_ACORDES_BTC_AMPLIADO
        idx_map = idx2voca_chord()
    else:
        config.model["num_chords"] = QUANTIDADE_ACORDES_BTC_REDUZIDO
        idx_map = idx2chord

    checkpoint = load_btc_checkpoint(Path(btc_checkpoint), torch, np)
    if not isinstance(checkpoint, dict) or not isinstance(checkpoint.get("model"), dict):
        raise ValueError("O checkpoint BTC não contém os pesos do modelo.")
    for key, tensor in checkpoint["model"].items():
        if key.endswith("output_layer.weight") and hasattr(tensor, "shape") and len(tensor.shape) >= 1:
            expected_classes = int(tensor.shape[0])
            if expected_classes != config.model["num_chords"]:
                raise ValueError(
                    f"O checkpoint BTC possui {expected_classes} classes, mas o vocabulário configurado exige {config.model['num_chords']}. "
                    "Use 'auto' ou '170', ou configure um checkpoint compatível."
                )
            break
    mean = float(checkpoint["mean"])
    std = float(checkpoint["std"])
    if not math.isfinite(mean) or not math.isfinite(std) or std <= 0:
        raise ValueError("O checkpoint BTC contém estatísticas de normalização inválidas.")

    model = BTC_model(config=config.model).to(DISPOSITIVO_BTC)
    model.load_state_dict(checkpoint["model"])
    model.eval()

    sr = int(config.mp3["song_hz"])
    hop_length = int(config.feature["hop_length"])
    bins_per_octave = int(config.feature["bins_per_octave"])
    n_bins = int(config.feature["n_bins"])
    timestep = int(config.model["timestep"])

    y, _ = librosa.load(wav_path, sr=sr, mono=True)
    # CQT compatível com librosa >= 0.10 e numpy < 2
    feature = np.abs(librosa.cqt(y, sr=sr, hop_length=hop_length, n_bins=n_bins, bins_per_octave=bins_per_octave))
    feature = np.log(feature + EPSILON_LOGARITMO_CQT_BTC).T
    feature = (feature - mean) / std
    frame_duration = hop_length / float(sr)

    num_pad = timestep - (feature.shape[0] % timestep) if feature.shape[0] % timestep != 0 else 0
    if num_pad > 0:
        feature = np.pad(feature, ((0, num_pad), (0, 0)), mode="constant", constant_values=VALOR_PREENCHIMENTO_FRAMES_BTC)

    events: list[tuple[float, str]] = []
    prev_chord: int | None = None
    with torch.no_grad():
        for offset in range(0, feature.shape[0], timestep):
            chunk = torch.from_numpy(feature[offset : offset + timestep]).unsqueeze(0).to(dtype=torch.float32)
            attn_out = model.self_attn_layers(chunk)
            prediction = attn_out[0] if isinstance(attn_out, tuple) else attn_out
            out = model.output_layer(prediction)
            first = out[0] if isinstance(out, tuple) else out
            preds = (torch.argmax(first, dim=-1) if first.ndim == 3 else first).squeeze(0).cpu().numpy()
            for local_idx, chord_idx in enumerate(preds):
                global_frame = offset + local_idx
                time_s = global_frame * frame_duration
                if time_s > total_duration + frame_duration * TOLERANCIA_FINAL_BTC_EM_FRAMES:
                    break
                chord_int = int(chord_idx)
                if prev_chord != chord_int:
                    events.append((time_s, idx_map[chord_int]))
                    prev_chord = chord_int

    return {
        "engine": "btc",
        "vocabulary": str(config.model["num_chords"]),
        "latency_ms": round((time.perf_counter() - started) * 1000.0, CASAS_DECIMAIS_LATENCIA_MS),
        "segments": merge_chord_events(events, total_duration),
    }


def midi_to_note_name(midi: int) -> str:
    names = NOMES_NOTAS_MIDI
    octave = (midi // 12) - 1
    return f"{names[midi % 12]}{octave}"


def resolver_modelo_basic_pitch(modelo_padrao: Any) -> str:
    if CAMINHO_MODELO_BASIC_PITCH:
        return CAMINHO_MODELO_BASIC_PITCH
    candidato = Path(str(modelo_padrao) + ".onnx")
    if PREFERIR_MODELO_ONNX_BASIC_PITCH and candidato.is_file():
        return str(candidato)
    return str(modelo_padrao)


def run_basic_pitch(wav_path: str) -> dict[str, Any]:
    started = time.perf_counter()
    import contextlib
    from basic_pitch import ICASSP_2022_MODEL_PATH
    from basic_pitch.inference import predict

    model_path = resolver_modelo_basic_pitch(ICASSP_2022_MODEL_PATH)
    with contextlib.redirect_stdout(sys.stderr):
        _, _, note_events = predict(wav_path, model_or_model_path=model_path, **PARAMETROS_ADICIONAIS_BASIC_PITCH)

    notes: list[dict[str, Any]] = []
    sorted_events = sorted(note_events, key=lambda item: float(item[0]))
    total_valid = 0
    for event in sorted_events:
        start_s = float(event[0])
        end_s = float(event[1])
        midi = int(event[2])
        amplitude = float(event[3])
        if not (math.isfinite(start_s) and math.isfinite(end_s) and math.isfinite(amplitude)):
            continue
        if not (0 <= midi <= 127):
            continue
        start_r = round(start_s, CASAS_DECIMAIS_TEMPO_SEGMENTOS)
        end_r = round(end_s, CASAS_DECIMAIS_TEMPO_SEGMENTOS)
        if end_r <= start_r:
            continue
        total_valid += 1
        if len(notes) >= LIMITE_NOTAS_BASIC_PITCH_JSON:
            continue
        notes.append({
            "start": start_r,
            "end": end_r,
            "midi": midi,
            "note": midi_to_note_name(midi),
            "amplitude": round(amplitude, CASAS_DECIMAIS_AMPLITUDE_NOTAS),
        })

    return {
        "engine": "basic_pitch",
        "latency_ms": round((time.perf_counter() - started) * 1000.0, CASAS_DECIMAIS_LATENCIA_MS),
        "notes": notes,
        "total_notes": total_valid,
        "truncated": total_valid > len(notes),
    }


def main() -> int:
    os.environ.setdefault("CUDA_VISIBLE_DEVICES", "")
    args = parse_args()
    try:
        aplicar_configuracao_json(args.config_json)
        if LIMITE_FRAMES_PITCH_JSON < 0 or LIMITE_NOTAS_BASIC_PITCH_JSON < 0:
            raise ValueError("Limites de saida devem ser nao negativos.")
        if UNIDADE_TEMPO_PESTO not in ("auto", "ms", "s"):
            raise ValueError("Unidade de tempo PESTO invalida.")
        if VOCABULARIO_BTC not in ("auto", "25", "170"):
            raise ValueError("Vocabulario BTC invalido.")
        requested = resolve_requested_engines(args.mode, args.engines) if args.mode != "health" else set()
    except (ValueError, TypeError, OverflowError) as exc:
        return report_analysis_failure("InvalidConfiguration", str(exc), exit_code=2)

    if args.mode == "health":
        with contextlib.redirect_stdout(sys.stderr):
            health = check_health(args)
        print(json.dumps(health, ensure_ascii=False))
        return 0

    temp_wav: str | None = None
    try:
        if args.wav:
            wav_path = args.wav
        else:
            with tempfile.NamedTemporaryFile(suffix=".wav", delete=False) as handle:
                temp_wav = handle.name
                received = 0
                while chunk := sys.stdin.buffer.read(64 * 1024):
                    received += len(chunk)
                    if received > MAXIMUM_INPUT_BYTES:
                        raise ValueError("O WAV recebido excede 256 MiB.")
                    handle.write(chunk)
            if received == 0:
                raise ValueError("Nenhum byte WAV recebido em stdin.")
            wav_path = temp_wav

        needs_pitch_filter = bool(requested & {"swiftf0", "pesto"})
        with contextlib.redirect_stdout(sys.stderr):
            if needs_pitch_filter:
                mono, sr, duration = load_mono_audio(wav_path)
                filtered = highpass_filter(mono, sr)
            else:
                sr, duration = read_audio_metadata(wav_path)
                filtered = None

        warnings: list[str] = []
        pitch_engines: dict[str, Any] = {}
        chord_engines: dict[str, Any] = {}
        transcription_result: dict[str, Any] | None = None
        engine_status: dict[str, str] = {}

        for name, label, group, run in (
            ("swiftf0", "SwiftF0", pitch_engines, lambda: run_swiftf0(filtered, sr)),
            ("pesto", "PESTO", pitch_engines, lambda: run_pesto(filtered, sr)),
            ("chordino", "Chordino", chord_engines,
             lambda: run_chordino(wav_path, duration, args.sonic_annotator, args.vamp_path)),
            ("btc", "BTC", chord_engines, lambda: run_btc(wav_path, duration, args.btc_repo, args.btc_checkpoint)),
            ("basic_pitch", "Basic Pitch", None, lambda: run_basic_pitch(wav_path)),
        ):
            if name not in requested:
                continue
            try:
                with contextlib.redirect_stdout(sys.stderr):
                    result = run()
                if group is None:
                    transcription_result = result
                else:
                    group[name] = result
                engine_status[name] = "Completed"
            except Exception as exc:
                engine_status[name] = "MissingDependency" if isinstance(exc, (ImportError, FileNotFoundError)) else "Failed"
                warnings.append(f"{label} falhou: {exc}")

        completed = sum(status == "Completed" for status in engine_status.values())
        if completed == len(requested):
            status = "Completed"
        elif completed:
            status = "PartialSuccess"
        elif all(status == "MissingDependency" for status in engine_status.values()):
            status = "MissingDependency"
        else:
            status = "Failed"

        payload = {
            "schema_version": VERSAO_ESQUEMA_JSON,
            "status": status,
            "engine_status": engine_status,
            "sample_rate": sr,
            "duration_s": round(duration, CASAS_DECIMAIS_DURACAO_AUDIO),
            "tuner": {"engines": pitch_engines} if pitch_engines else None,
            "chords": {"engines": chord_engines} if chord_engines else None,
            "transcription": transcription_result,
            "warnings": warnings,
        }
        print(json.dumps(payload, ensure_ascii=False, allow_nan=False))
        return 0 if completed else 1
    except ImportError as exc:
        return report_analysis_failure("MissingDependency", f"Dependência de áudio indisponível: {exc}")
    except (ValueError, OSError, RuntimeError) as exc:
        return report_analysis_failure("Failed", f"Não foi possível preparar o áudio: {exc}")
    finally:
        if temp_wav and os.path.exists(temp_wav):
            try:
                os.unlink(temp_wav)
            except OSError:
                pass


def report_analysis_failure(status: str, warning: str, exit_code: int = 1) -> int:
    print(json.dumps({
        "schema_version": VERSAO_ESQUEMA_JSON,
        "status": status,
        "engine_status": {},
        "warnings": [warning],
    }, ensure_ascii=False))
    return exit_code


if __name__ == "__main__":
    raise SystemExit(main())

