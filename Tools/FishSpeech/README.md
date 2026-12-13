# Fish Audio local no Panda

Selecione **Fish Speech 1.5 local (WSL)** ou **Fish S2 Pro local (WSL)**, escolha a referência e clique em **Ouvir**. Ambos rodam em CPU pelo Python do WSL e usam os mesmos perfis de voz. O app envia o texto pela entrada padrão e recebe um WAV PCM pela saída padrão.

O worker configura o PyTorch para usar todos os processadores lógicos disponíveis ao processo no WSL. O Fish Speech 1.5 reproduz o estilo do áudio de referência. O app omite marcadores Fish conhecidos como `[sad]`, `[happy]` e `[whispering]` antes da síntese local.

No S2 Pro, escreva `[sad] Olá, aqui é o Panda.` ou `[happy] Olá, aqui é o Panda.` para enviar a instrução de interpretação junto com a frase. O ambiente usa o [runtime v2.0.0-beta](https://github.com/fishaudio/fish-speech/releases/tag/v2.0.0-beta) e os [pesos oficiais S2 Pro](https://huggingface.co/fishaudio/s2-pro) sob a Fish Audio Research License.

No S2 Pro, a CPU gera a fala. **GPU no codec S2, se disponível** permite usar CUDA ou ROCm para codificar a referência e decodificar o áudio. Se o PyTorch estiver em modo CPU ou o codec GPU falhar, esses passos também usam a CPU. O worker faz uma pré-leitura dos pesos S2 no cache de RAM do WSL quando há espaço para os pesos mais 6 GiB de reserva.

**Salvar áudio** exporta o último WAV gerado localmente. **Salvar prompt** exporta o texto enviado nessa geração em UTF-8, com as tags originais. Antes da primeira síntese, o botão salva a resposta editável.

Na primeira fala, o S2 carrega o modelo e o codec em um processo do WSL. As próximas falas reutilizam esse processo enquanto a janela de voz estiver aberta. Fechar a janela, cancelar uma síntese ou alterar o modo de GPU antes da próxima fala libera ou reinicia o processo.

A instalação usa o [Fish Speech v1.5.1](https://github.com/fishaudio/fish-speech/tree/v1.5.1) e os [pesos oficiais Fish Speech 1.5](https://huggingface.co/fishaudio/fish-speech-1.5) sob a licença CC BY-NC-SA 4.0.

| Variável | Caminho padrão |
| --- | --- |
| `MAESTRINI_FISH_PYTHON` | `/home/mestrinari/AI-LAB/venvs/fish-speech-local/bin/python` |
| `MAESTRINI_FISH_SOURCE_WSL` | `/home/mestrinari/AI-LAB/repos/fish-speech-v1.5.1` |
| `MAESTRINI_FISH_CHECKPOINT_WSL` | `/home/mestrinari/AI-LAB/experimentos/panda-fish-local/checkpoints/fish-speech-1.5` |
| `MAESTRINI_FISH_REFERENCES_WINDOWS` | `D:\Laboratorio\03-Inteligencia-Artificial\Modelos\FishSpeech\Referencias` |
| `MAESTRINI_FISH_REFERENCES_WSL` | `/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos/FishSpeech/Referencias` |
| `MAESTRINI_FISH_S2_PYTHON` | `/home/mestrinari/AI-LAB/venvs/fish-speech-s2/bin/python` |
| `MAESTRINI_FISH_S2_GPU_PYTHON` | Opcional. Python WSL com PyTorch CUDA ou ROCm para o codec. |
| `MAESTRINI_FISH_S2_SOURCE_WSL` | `/home/mestrinari/AI-LAB/repos/fish-speech-v2` |
| `MAESTRINI_FISH_S2_CHECKPOINT_WSL` | `/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos/FishSpeech/checkpoints/s2-pro` |

Os caminhos de referências devem apontar para a mesma pasta. Para cadastrar outra voz, crie uma subpasta com o nome a exibir e inclua `reference.wav` (WAV PCM com 1 a 30 segundos de fala) e `reference.lab` (transcrição em UTF-8). Clique em **Atualizar vozes**. O nome da pasta pode conter letras ASCII, números, espaços, hífens e sublinhados e precisa começar com uma letra ou um número.

Para cadastrar pelo app, abra ou grave um WAV PCM de 1 a 30 segundos, selecione o Whisper e clique em **Transcrever**. O WSL oferece Tiny, Base, Small e Medium. O botão **Selecionar GGML** permite escolher os arquivos Whisper locais do Windows quando a opção WSL está desmarcada. Revise a fala no campo de transcrição, selecione uma das opções Fish locais, dê um nome à nova referência e clique em **Salvar WAV e transcrição**. A referência entra no seletor ao salvar.

| Perfil Fish | Referência copiada da baseline v2 |
| --- | --- |
| Panda | `panda_02_01.wav` |
| Panda - Acolhimento | `panda_26_03.wav` |

As versões treinadas do Panda continuam em **Voz natural (WSL)**, na região **Brasil**.
