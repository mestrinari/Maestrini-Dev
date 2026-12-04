# Comparar guitarras com BANQUET em CPU

Na aba **Stems (Demucs)**, gere o stem de guitarra e marque duas referências nos campos A e B. As referências podem vir de fora do trecho de teste. Selecione **BANQUET · teste A/B (CPU)**, escolha o início e a duração de 1 a 30 segundos e clique em **Separar guitarra…**. A Mesa de stems permite ouvir as duas candidatas na posição original da música. Fora do trecho de teste, os WAVs das candidatas contêm silêncio.

O Panda usa a entrada pública `inference_byoq` do repositório query-bandit, consultado para a integração no commit `79ed5bb75e5c3a40cd319d9d990cee913fc65c26`. A prévia usa lote 1 e janelas de 6 s. O salto padrão é 3 s e a inferência usa 2 threads. Na aba Stems, selecione 1,5 s para aumentar a sobreposição ou ajuste o número de threads entre 1 e 8. O arquivo `banquet-diagnostico.json`, na pasta das candidatas, registra a duração do processamento, o pico de memória do worker e os trechos escolhidos. [Código oficial](https://github.com/kwatcharasupat/query-bandit/tree/79ed5bb75e5c3a40cd319d9d990cee913fc65c26)

## Ambiente local no WSL

Na raiz do Panda, execute no PowerShell. O script cria o ambiente separado sem alterar o ambiente de ritmo, instala as dependências para CPU e verifica a importação da entrada oficial de inferência.

```powershell
wsl.exe -- bash ./Tools/MusicAudio/setup_banquet_wsl.sh --download-weights
```

O script tenta usar um Python 3.10 a 3.12 que já funcione com `venv`. Se ele estiver indisponível, usa o uv para instalar um Python 3.12 privado. Quando necessário, baixa o uv do instalador oficial para a pasta de suporte do BANQUET. A opção `--download-weights` baixa apenas os arquivos ausentes. Se um servidor recusar a conexão, o script imprime a URL e o destino para colocar o peso manualmente. A opção `--check` verifica o ambiente e a presença dos pesos sem instalar dependências.

Use no comando a mesma distribuição e o mesmo usuário que o Panda usa. Para instalações personalizadas, passe as variáveis da tabela ao script também no WSL. A saída do script mostra os caminhos que precisam coincidir com a configuração do Panda.

As variáveis são lidas pelo Panda no Windows. Os valores são caminhos absolutos vistos do WSL.

| Variável | Valor padrão |
| --- | --- |
| `MAESTRINI_BANQUET_REPO` | `/home/mestrinari/AI-LAB/repos/query-bandit` |
| `MAESTRINI_BANQUET_PYTHON` | `/home/mestrinari/AI-LAB/venvs/audio-banquet/bin/python` |
| `MAESTRINI_BANQUET_CHECKPOINT` | `/mnt/d/Laboratorio/03-Inteligencia-Artificial/Modelos/Audio/Banquet/ev-pre-aug.ckpt` |

Baixe o checkpoint recomendado da publicação oficial uma vez e coloque o arquivo no caminho configurado. O encoder PaSST também precisa do arquivo `openmic-passt-s-f128-10sec-p16-s10-ap.85.pt` no diretório `checkpoints` retornado pelo cache `torch.hub.get_dir()` no WSL. O worker bloqueia o download automático desses pesos. [Pesos BANQUET](https://zenodo.org/records/13694558) · [Pesos PaSST](https://github.com/kkoutini/PaSST/releases/download/v0.0.5/openmic-passt-s-f128-10sec-p16-s10-ap.85.pt)

Para comparar a qualidade, use as mesmas referências no modo **Guiada por referências A/B** e escute o mesmo trecho dos dois resultados. As duas consultas BANQUET geram estimativas independentes. Se as referências corresponderem à mesma guitarra ou contiverem uma mistura, as saídas podem compartilhar material.
