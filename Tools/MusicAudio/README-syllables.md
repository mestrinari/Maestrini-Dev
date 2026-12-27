# Sílabas sincronizadas

O worker de letras usa o wav2vec2 CTC já configurado para localizar caracteres no áudio. O Pyphen sugere limites linguísticos para português, inglês e espanhol; os tempos vêm dos caracteres alinhados, sem dividir palavras em intervalos iguais. A divisão é uma sugestão para revisão, especialmente em canto, elisões e melismas.

Instale `requirements-lyrics-syllables.txt` no mesmo ambiente Python configurado em `MAESTRINI_LYRICS_PYTHON`. O botão **Reconhecer sílabas (tempo)** usa a letra sincronizada atual e os modelos já presentes no cache; não altera palavras ou seus limites. Para modelos ausentes, use o reconhecimento/alinhamento de letra existente, que já permite baixar seus modelos.

O modo `--mode syllables --input voz.wav --lyrics-file letra.json --language pt` aceita o JSON de karaokê existente e acrescenta `syllables` às palavras, com texto, início/fim, faixa de caracteres UTF-16 e confiança. O aplicativo valida o resultado, mantém o documento original e a análise recebida, e salva tudo no `.panda` e nas sessões.

No gráfico, **Encaixar no ritmo** usa o BPM, a origem e a subdivisão selecionada. **Encaixar voz/letra** usa limites de palavras e sílabas reconhecidas; Alt permite arrastar livremente. Os controles e a subdivisão são salvos no layout de cada onda.

## Edição temporal na partitura

Na prévia, arraste o centro de uma nota ou sílaba para mover seu intervalo. As alças nas bordas ajustam início e fim; Alt libera o encaixe e Esc cancela o gesto. A alteração é confirmada ao soltar, usando o BPM e a grade selecionada, com desfazer/refazer e salvamento no `.panda`. Sílabas vinculadas a notas têm campos próprios `LyricStart`/`LyricEnd`, apresentados na tabela e nas ondas, sem deslocar a altura vocal.

Se o CTC produzir uma divisão com duração nula, caracteres incompatíveis ou tempos fora da palavra, a proposta daquela palavra é ignorada, preservando divisões anteriores válidas. As demais palavras são mantidas e um aviso informa a ocorrência; o alinhamento não é descartado por uma única sílaba inválida.
