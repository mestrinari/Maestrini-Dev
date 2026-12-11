# Fish Audio local no Panda

Em **Voz**, selecione **Fish Audio local (WSL)**, escolha a referência e clique em **Ouvir**. O app executa o Fish Speech 1.5 em CPU pelo Python do WSL. Ele envia o texto pela entrada padrão e recebe um WAV PCM pela saída padrão.

O worker usa até 16 threads de CPU, conforme os processadores disponíveis no WSL. O Fish Speech 1.5 reproduz o estilo do áudio de referência. O app omite marcadores Fish conhecidos como `[sad]`, `[happy]` e `[whispering]` antes da síntese local.

A instalação usa o [Fish Speech v1.5.1](https://github.com/fishaudio/fish-speech/tree/v1.5.1) e os [pesos oficiais Fish Speech 1.5](https://huggingface.co/fishaudio/fish-speech-1.5) sob a licença CC BY-NC-SA 4.0.

| Variável | Caminho padrão |
| --- | --- |
| `MAESTRINI_FISH_PYTHON` | `/home/mestrinari/AI-LAB/venvs/fish-speech-local/bin/python` |
| `MAESTRINI_FISH_SOURCE_WSL` | `/home/mestrinari/AI-LAB/repos/fish-speech-v1.5.1` |
| `MAESTRINI_FISH_CHECKPOINT_WSL` | `/home/mestrinari/AI-LAB/experimentos/panda-fish-local/checkpoints/fish-speech-1.5` |
| `MAESTRINI_FISH_REFERENCES_WINDOWS` | `D:\Laboratorio\03-Inteligencia-Artificial\Modelos\FishSpeech\Referencias` |
| `MAESTRINI_FISH_REFERENCES_WSL` | `/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos/FishSpeech/Referencias` |

Os caminhos de referências devem apontar para a mesma pasta. Para cadastrar outra voz, crie uma subpasta com o nome a exibir e inclua `reference.wav` (WAV PCM com 1 a 30 segundos de fala) e `reference.lab` (transcrição em UTF-8). Clique em **Atualizar vozes**. O nome da pasta pode conter letras ASCII, números, espaços, hífens e sublinhados e precisa começar com uma letra ou um número.

Para cadastrar pelo app, abra ou grave um WAV PCM de 1 a 30 segundos, selecione o Whisper e clique em **Transcrever**. O WSL oferece Tiny, Base, Small e Medium. O botão **Selecionar GGML** permite escolher os arquivos Whisper locais do Windows quando a opção WSL está desmarcada. Revise a fala no campo de transcrição, selecione **Fish Audio local (WSL)**, dê um nome à nova referência e clique em **Salvar WAV e transcrição**. A referência entra no seletor ao salvar.

| Perfil Fish | Referência copiada da baseline v2 |
| --- | --- |
| Panda | `panda_02_01.wav` |
| Panda - Acolhimento | `panda_26_03.wav` |

As versões treinadas do Panda continuam em **Voz natural (WSL)**, na região **Brasil**.
