# Pandoke com o fluxo atual de karaokê

O executável do Pandoke usa o player, a mesa de edição e o laboratório musical do Panda. As três telas compartilham os serviços de áudio e o formato de pacote .panda.

| Tela | Uso |
| --- | --- |
| **Player** | Abrir .panda, tocar, acompanhar letra silábica com acordes, ler curiosidades e enfileirar músicas. |
| **Mesa de edição** | Importar e separar WAV, analisar letra, voz, notas, acordes, ritmo e estrutura, consultar o Maestro, revisar eventos, gerar partitura e salvar o pacote. A geração de sílabas para o player fica separada da análise para partitura. |
| **Laboratório de áudio** | Acessar o Tutor, os diagnósticos dos motores, os parâmetros avançados e as ferramentas de áudio e separação de guitarra. |

Abra **Pandoke.exe** para iniciar no player ou passe o caminho de um .panda como argumento. Com vários caminhos, o primeiro abre no player e os demais entram na fila. As opções **--mesa** e **--laboratorio** abrem diretamente as outras telas. O menu do player também dá acesso à mesa e ao laboratório.

O Pandoke guarda a recuperação de abas em **%LOCALAPPDATA%/Pandoke/Karaoke/Workspace**. O runtime .NET e o FFmpeg acompanham a publicação. Os motores usam os ambientes WSL, modelos e checkpoints já configurados para o Panda. O Maestro usa o Ollama local. Use os diagnósticos do laboratório para identificar dependências ausentes.

Publique a partir da raiz do código do Panda. A saída deve ficar em uma pasta própria dentro do Pandoke.

```powershell
dotnet publish apps/Pandoke/Pandoke.csproj -c Release -r win-x64 --self-contained true -o "D:/Laboratorio/02-Desenvolvimento/Desktop/Pandoke/Novo fluxo"
```
