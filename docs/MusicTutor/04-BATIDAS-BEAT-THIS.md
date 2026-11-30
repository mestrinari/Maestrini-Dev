# Batidas e tempos fortes com Beat This!

O serviço C# recebe o WAV canônico, executa o worker Python em CPU, valida os
timestamps e guarda o resultado pelo hash do áudio, checkpoint, versão do worker
e modo de entrada. O resultado informa áudio direto ou HPSS. Tempos fortes
formam um subconjunto das batidas. O worker não fornece confiança por evento.

## Ambiente no WSL

Com `uv` instalado no WSL, os comandos abaixo criam um ambiente dedicado com
Python 3.14 e instalam a variante CPU do PyTorch antes das demais dependências.

```bash
BEAT_ENV="$HOME/AI-LAB/venvs/audio-rhythm"
uv venv --python 3.14 "$BEAT_ENV"
uv pip install --python "$BEAT_ENV/bin/python" --index https://download.pytorch.org/whl/cpu torch torchaudio
uv pip install --python "$BEAT_ENV/bin/python" 'git+https://github.com/CPJKU/beat_this.git@b95c8ab0c58c2d9fcfd40508ae8dffbc05ac4f5c' soundfile librosa
```

Use um checkpoint local conhecido, como `final0.ckpt` da publicação oficial.
No Panda, abra **Tutor de Violão → Ritmo → Escolher checkpoint…**. O arquivo
precisa estar em uma unidade Windows que o WSL consegue ler, como C: ou D:.
A janela mostra o caminho completo e guarda a escolha no perfil do usuário.
Também é possível colocar o arquivo em
`%LOCALAPPDATA%\MaestriniDev\MusicTutor\Models\BeatThis\final0.ckpt`.
A variável `MAESTRINI_BEAT_THIS_CHECKPOINT`, quando definida, tem prioridade ao
abrir a janela. O Panda usa o caminho local e deixa o download a cargo do usuário.
O teste geral usa respostas simuladas e não verifica a instalação dos pesos.
[Repositório e pesos oficiais](https://github.com/CPJKU/beat_this)

No PowerShell, informe o caminho absoluto do Python no WSL e o caminho Windows
do checkpoint em uma unidade montada. O FFmpeg também deve estar disponível no WSL.

```powershell
$env:MAESTRINI_BEAT_THIS_PYTHON = '/home/mestrinari/AI-LAB/venvs/audio-rhythm/bin/python'
dotnet run --project .\Tests\MusicRhythm.Core\MusicRhythm.Core.Tests.csproj -c Release -- --benchmark-beats 'D:\Modelos\final0.ckpt'
```

O benchmark compara áudio direto e HPSS nos cliques anotados em 3/4, 4/4 e 6/8.
A tabela mostra F1 de batidas e tempos fortes com tolerância de 70 ms, além do
tempo decorrido da chamada C# em cache frio. Para escolher a entrada padrão,
complemente esses cliques com gravações reais anotadas e compare os dois modos.
Os testes normais usam respostas simuladas e dispensam a instalação do modelo.

## Verificar o checkpoint

Na aba **Ritmo**, escolha seu arquivo local e clique em **Verificar checkpoint**.
O diagnóstico carrega os pesos em CPU e mostra as versões do Beat This! e do
PyTorch. Ele funciona antes de abrir um WAV. Carregar os pesos confirma que o
modelo e o ambiente são compatíveis. Para medir precisão, use o benchmark
com amostras anotadas.

O mesmo diagnóstico pode ser executado no PowerShell:

```powershell
dotnet run --project .\Tests\MusicRhythm.Core\MusicRhythm.Core.Tests.csproj -c Release -- --check-checkpoint 'D:\Modelos\BeatThis\final0.ckpt'
```
